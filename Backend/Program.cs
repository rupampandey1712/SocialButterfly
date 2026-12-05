using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using SocialMediaWeb.Hubs;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;
using SocialMediaWeb.Services.Agents;
using SocialMediaWeb.Services.Caching;
using SocialMediaWeb.Services.Rag;
using Swashbuckle.AspNetCore.Filters;
using System.Text;
using System.Text.Json.Serialization;
using System.Security.Claims;

// The web root is host configuration: set it here, not later through builder.WebHost.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = "wwwroot" });

// Add Aspire service defaults (OpenTelemetry, health checks, resilience)
builder.AddServiceDefaults();

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 80 * 1024 * 1024);

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 80 * 1024 * 1024;
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    });

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Con")
        ?? builder.Configuration.GetConnectionString("SocialMedia")
        ?? throw new InvalidOperationException("Connection string 'Con' or 'SocialMedia' is missing.")));

builder.Services.AddHttpContextAccessor();

// Azure Blob Storage (Azurite in dev, Azure in prod)
builder.AddAzureBlobServiceClient("blobs");

// Azure Service Bus (Emulator in dev, Azure in prod)
builder.AddAzureServiceBusClient("servicebus");

builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<GuardianConsentService>();
builder.Services.AddScoped<AccountPrivacyService>();
builder.Services.AddScoped<BlockService>();
builder.Services.AddScoped<ModerationService>();
builder.Services.AddHostedService<PrivacyMaintenanceService>();
builder.Services.AddScoped<ISocialMediaPost, SocialMedia>();
builder.Services.AddScoped<ICommentService, CommentService>();
builder.Services.AddScoped<IFriendService, FriendService>();
builder.Services.AddScoped<ILikeService, LikeService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.Configure<GenAiOptions>(builder.Configuration.GetSection("GenAI"));
builder.Services.AddSingleton<IContentAgentFactory, ContentAgentFactory>();
builder.Services.AddSingleton<IContentSafetyCheck>(sp => new ContentSafetyCheck(sp.GetRequiredService<IOptions<GenAiOptions>>()));
builder.Services.AddSingleton<AiUsageQuota>(sp => new AiUsageQuota(sp.GetRequiredService<IAbuseStore>(), sp.GetRequiredService<IOptions<GenAiOptions>>()));
builder.Services.AddScoped<GenAiClientService>();
builder.Services.AddScoped<IGenAiClientService>(sp => sp.GetRequiredService<GenAiClientService>());
builder.Services.AddScoped<IAgentWorkflowService>(sp => sp.GetRequiredService<GenAiClientService>());
builder.Services.Configure<EmbeddingOptions>(builder.Configuration.GetSection("Embeddings"));
builder.Services.PostConfigure<EmbeddingOptions>(settings =>
{
    if (string.IsNullOrWhiteSpace(settings.ApiKey)) settings.ApiKey = builder.Configuration["GenAI:ApiKey"] ?? "";
});
builder.Services.Configure<ChromaOptions>(builder.Configuration.GetSection("Chroma"));
builder.Services.Configure<RedisOptions>(builder.Configuration.GetSection("Redis"));
builder.Services.Configure<RagOptions>(builder.Configuration.GetSection("Rag"));
// One shared Redis connection: RAG cache, sign-in abuse state and the SignalR backplane.
var redis = new RedisConnection(builder.Configuration["Redis:ConnectionString"] ?? new RedisOptions().ConnectionString);
builder.Services.AddSingleton(redis);
builder.Services.AddSingleton<IRagCache>(sp => new RedisRagCache(redis, sp.GetRequiredService<ILogger<RedisRagCache>>()));
builder.Services.AddSingleton<RagIndexCoordinator>();
builder.Services.AddHttpClient<ITextEmbeddings, NimTextEmbeddings>(client => client.Timeout = TimeSpan.FromSeconds(65))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<IRagVectorStore, ChromaVectorStore>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IRagCorpus, RagCorpus>();
builder.Services.AddScoped<IRagAnswerGenerator, RagAnswerGenerator>();
builder.Services.AddScoped<RagService>();
builder.Services.AddScoped<IBlobStorageService, BlobStorageService>();
builder.Services.AddScoped<IServiceBusService, ServiceBusService>();
builder.Services.AddScoped<IChatMessageStore, ChatMessageStore>();
builder.Services.AddScoped<IChatService, ChatService>();

// Real-time chat delivery. Service Bus stays the durable write pipeline; SignalR only pushes
// committed changes to browsers.
var signalR = builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 4 * 1024; // The hub is push-only; clients send nothing large.
    options.EnableDetailedErrors = false;
});
if (builder.Configuration.GetValue<bool>("SignalR:RedisBackplane"))
{
    // Required before running more than one API replica: a push from any instance reaches
    // connections on every instance. While Redis is down, pushes fail and clients fall back to polling.
    signalR.AddStackExchangeRedis(options =>
    {
        options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("sb-signalr");
        options.ConnectionFactory = async _ => await redis.GetAsync();
    });
}
builder.Services.AddSingleton<IUserIdProvider, ChatUserIdProvider>();
builder.Services.AddSingleton<IChatNotifier, SignalRChatNotifier>();
builder.Services.AddScoped<IAttachmentFiles, AttachmentFiles>();
builder.Services.AddScoped<AttachmentService>();
builder.Services.AddScoped<INotificationPublisher, NotificationPublisher>();
builder.Services.AddScoped<INotificationStore, NotificationStore>();
builder.Services.AddScoped<IVerificationService, VerificationService>();
builder.Services.AddSingleton<IVerificationSender, SmtpVerificationSender>();
builder.Services.AddScoped<IFollowService, FollowService>();
builder.Services.AddScoped<IStoryService, StoryService>();

// Bot defence for sign-in endpoints (risk scoring + proof-of-work challenges).
builder.Services.AddMemoryCache();
// Shared across API replicas through Redis; falls back to per-instance memory while Redis is down.
builder.Services.AddSingleton<IAbuseStore>(sp => new ResilientAbuseStore(
    new RedisAbuseStore(redis),
    new MemoryAbuseStore(sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()),
    sp.GetRequiredService<ILogger<ResilientAbuseStore>>()));
builder.Services.AddSingleton<BotDefense>();
builder.Services.AddSingleton<MfaSecretProtector>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, AdminMfaResultHandler>();
builder.Services.AddSingleton<MfaChallengeTokens>();
builder.Services.AddScoped<MfaService>();
builder.Services.AddScoped<ExternalLoginService>();
builder.Services.AddSingleton<ProofOfWork>();
builder.Services.AddSingleton<BotGate>();

// AI image studio: ImageGeneration:Provider = ComfyUI (local GPU) or Nim (NVIDIA hosted API).
// Generation runs in the Functions worker; the API only queues jobs and reports status.
builder.Services.AddImageGenerator(builder.Configuration);
builder.Services.AddScoped<IImageGenerationService, ImageGenerationService>();

// Behind a reverse proxy / load balancer, trust X-Forwarded-For only from known proxies so
// rate limits and bot scores use the real client IP (and clients can't spoof it).
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.RequireHeaderSymmetry = true;
    var configuredProxies = builder.Configuration.GetSection("Security:TrustedProxies").Get<string[]>() ?? [];
    var parsedProxies = configuredProxies.Select(proxy => System.Net.IPAddress.TryParse(proxy, out var address)
        ? address : throw new InvalidOperationException("Security:TrustedProxies must contain explicit IP addresses.")).ToArray();
    // Azure Container Apps / App Service front ends connect from changing addresses inside a known
    // subnet, so a deployment there trusts the platform's CIDR range instead of a single IP.
    var configuredNetworks = builder.Configuration.GetSection("Security:TrustedNetworks").Get<string[]>() ?? [];
    var parsedNetworks = configuredNetworks.Select(network => System.Net.IPNetwork.TryParse(network, out var parsed)
        ? parsed : throw new InvalidOperationException("Security:TrustedNetworks must contain CIDR ranges such as 10.0.0.0/23.")).ToArray();
    if (parsedProxies.Length > 0 || parsedNetworks.Length > 0)
    {
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in parsedProxies) options.KnownProxies.Add(proxy);
        foreach (var network in parsedNetworks) options.KnownIPNetworks.Add(network);
    }
});

builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("oauth2", new OpenApiSecurityScheme
    {
        Description = "Authorization header using the Bearer scheme. Example: \"Bearer {token}\"",
        In = ParameterLocation.Header,
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey
    });

    options.OperationFilter<SecurityRequirementsOperationFilter>();
});


builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
})

// Adding Jwt Bearer
.AddJwtBearer(options =>
{
    // Browsers authenticate with the HttpOnly session cookie; API tools may still send a Bearer header.
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            // An explicit header must be validated on its own. Never authenticate a forged
            // Bearer header using the ambient cookie (which would bypass CSRF protection).
            if (!context.Request.Headers.ContainsKey("Authorization"))
            {
                context.Token = context.Request.Cookies[AuthCookies.SessionCookie];
            }
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var userId = context.Principal?.GetUserId();
            var db = context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
            var account = userId == null ? null : await db.Users.AsNoTracking().Where(user =>
                user.Id == userId && !user.IsDeleted && user.SuspendedAt == null && (!user.EmailConfirmationRequired || user.EmailConfirmed) &&
                (user.Dob == default || user.Dob <= DateTime.UtcNow.Date.AddYears(-18) ||
                 user.GuardianConsent != null && user.GuardianConsent.RevokedAt == null && user.GuardianConsent.ConsentAt != null && user.GuardianConsent.AdultAndAuthorityVerifiedAt != null))
                .Select(user => new { user.Role, user.SessionVersion, user.MfaEnabled }).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
            var versionClaim = context.Principal?.FindFirst("session_version")?.Value;
            var version = versionClaim == null ? 0 : int.TryParse(versionClaim, out var parsed) ? parsed : -1;
            if (account == null || account.SessionVersion != version)
            {
                context.Fail("The session is no longer valid.");
                return;
            }
            // Role changes take effect immediately, including already issued tokens. Administrators
            // without two-factor authentication act as regular members until they turn it on.
            if (context.Principal?.Identity is ClaimsIdentity identity)
            {
                foreach (var claim in identity.FindAll(identity.RoleClaimType).ToArray()) identity.RemoveClaim(claim);
                foreach (var claim in identity.FindAll(AdminMfaPolicy.PendingClaim).ToArray()) identity.RemoveClaim(claim);
                identity.AddClaim(new Claim(identity.RoleClaimType, AdminMfaPolicy.GrantsAdmin(account.Role, account.MfaEnabled) ? "Admin" : "User"));
                if (AdminMfaPolicy.IsPending(account.Role, account.MfaEnabled)) identity.AddClaim(new Claim(AdminMfaPolicy.PendingClaim, "true"));
            }
        }
    };
    options.SaveToken = true;
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.TokenValidationParameters = new TokenValidationParameters()
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.Zero,

        ValidAudience = builder.Configuration["JWT:ValidAudience"]
            ?? throw new InvalidOperationException("JWT:ValidAudience is missing."),
        ValidIssuer = builder.Configuration["JWT:ValidIssuer"]
            ?? throw new InvalidOperationException("JWT:ValidIssuer is missing."),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
            builder.Configuration["JWT:Secret"]
                ?? throw new InvalidOperationException("JWT:Secret is missing.")))
    };
})
// "Continue with Google / GitHub / Facebook / Apple": each enabled when its credentials are set.
.AddExternalLogins(builder.Configuration);

// Keys for the OAuth state and the short-lived external sign-in cookie, shared by every API
// replica (a sign-in may start on one replica and return to another) and kept across restarts.
builder.Services.AddDataProtection()
    .SetApplicationName("socialbutterfly")
    .PersistKeysToStackExchangeRedis(() => redis.GetAsync().GetAwaiter().GetResult().GetDatabase(), "sb:dataprotection-keys");

// Secure by default: every endpoint needs a valid JWT unless it opts out with [AllowAnonymous].
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// Slow down password guessing and one-time-code brute forcing (per client IP).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        await context.HttpContext.Response.WriteAsync("Too many attempts. Please wait a minute and try again.", token);
    };

    static string ClientKey(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        RateLimitPartition.GetFixedWindowLimiter(http.User.GetUserId()?.ToString() ?? ClientKey(http),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(ClientKey(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("ai", http => RateLimitPartition.GetFixedWindowLimiter(http.User.GetUserId()?.ToString() ?? ClientKey(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("codes", http => RateLimitPartition.GetFixedWindowLimiter(ClientKey(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("uploads", http => RateLimitPartition.GetFixedWindowLimiter(http.User.GetUserId()?.ToString() ?? ClientKey(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("writes", http => RateLimitPartition.GetFixedWindowLimiter(http.User.GetUserId()?.ToString() ?? ClientKey(http),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Only our own frontend origins may call the API from a browser, with credentials (cookies).
var allowedOrigins = AllowedOrigins.From(builder.Configuration).ToArray();
builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactJsDomain", policy => policy
        .WithOrigins(allowedOrigins)
        .AllowCredentials()
        .WithMethods("GET", "POST", "PUT", "DELETE")
        .WithHeaders("Content-Type", CsrfProtectionMiddleware.HeaderName, ProofOfWork.HeaderName));
});

builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

var jwtSecret = app.Configuration["JWT:Secret"] ?? string.Empty;
if (jwtSecret.Length < 32 || jwtSecret == "JWTRefreshTokenHIGHsecuredPasswordVVVp1OH7Xzyr")
{
    // The sample secret is public: anyone could forge login tokens with it.
    throw new InvalidOperationException("Set JWT:Secret (JWT_SECRET) to a private random value of at least 32 characters.");
}

app.UseForwardedHeaders();

// Never show stack traces or exception details to clients (Docker runs in Development).
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsync("{\"title\":\"Something went wrong. Please try again.\",\"status\":500}");
}));

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();

if (builder.Configuration.GetValue<bool>("Database:ApplyMigrations"))
{
    using var migrationScope = app.Services.CreateScope();
    await migrationScope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>()
        .Database
        .MigrateAsync();
}

{
    using var seedScope = app.Services.CreateScope();
    await AdminSeeder.EnsureAdminAsync(
        seedScope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
        app.Configuration,
        app.Logger);
}

Directory.CreateDirectory(Path.Combine(app.Environment.WebRootPath, "Images"));
Directory.CreateDirectory(Path.Combine(app.Environment.WebRootPath, "posts"));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("ReactJsDomain");
app.UseMiddleware<CsrfProtectionMiddleware>();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (context.User.GetUserId() is int id && (path.StartsWithSegments("/api/GenAI", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/Images", StringComparison.OrdinalIgnoreCase) || path.StartsWithSegments("/api/Rag", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/Gifs", StringComparison.OrdinalIgnoreCase)))
    {
        var db = context.RequestServices.GetRequiredService<ApplicationDbContext>();
        if (await db.Users.AnyAsync(u => u.Id == id && u.Dob != default && u.Dob > DateTime.UtcNow.Date.AddYears(-18), context.RequestAborted))
        {
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { message = "Hosted AI and external GIF services are unavailable for minor accounts." });
            return;
        }
    }
    await next(context);
});

app.MapControllers();
app.MapHub<ChatHub>(ChatHub.Path, options =>
{
    // Close the socket when the session token expires instead of keeping it open indefinitely.
    options.CloseOnAuthenticationExpiration = true;
});

// Map Aspire default health check endpoints
app.MapDefaultEndpoints();

app.MapFallback(async context =>
{
    var path = context.Request.Path;
    var adminPage = path.Value?.TrimEnd('/') is "/tables" or "/maps" or "/calendar" or "/guardian-reviews";
    if (adminPage && context.User.Identity?.IsAuthenticated != true) { context.Response.Redirect("/login"); return; }
    if (adminPage && !context.User.IsAdmin()) { context.Response.StatusCode = 403; return; }
    if (path.StartsWithSegments("/api")
        || path.StartsWithSegments("/Images")
        || path.StartsWithSegments("/posts")
        || path.StartsWithSegments("/swagger"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var indexPath = Path.Combine(app.Environment.WebRootPath, "index.html");
    if (!File.Exists(indexPath))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(indexPath);
}).AllowAnonymous();

app.Run();

// Allows integration tests to exercise the actual middleware and controller pipeline.
public partial class Program { }
