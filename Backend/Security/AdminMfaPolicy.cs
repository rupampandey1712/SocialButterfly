using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace SocialMediaWeb.Security
{
    /// <summary>
    /// Administrators must have two-factor authentication turned on. An admin account without it is
    /// treated as a regular member on every request: the role claim is downgraded where the session is
    /// validated (Program.cs), and <c>Audience</c> grants admin visibility only to admins with MFA on.
    /// Admins can always sign in and turn it on in Settings. Turning it off (for example to move to a new
    /// device) removes admin access until it is turned on again.
    /// </summary>
    public static class AdminMfaPolicy
    {
        /// <summary>Added to the principal of an administrator who still has to turn on MFA.</summary>
        public const string PendingClaim = "admin_mfa_required";
        public const string ErrorCode = "admin_mfa_required";
        public const string Message = "Administrators must turn on two-factor authentication before using admin tools.";

        public static bool GrantsAdmin(string? role, bool mfaEnabled) => role == "Admin" && mfaEnabled;

        public static bool IsPending(string? role, bool mfaEnabled) => role == "Admin" && !mfaEnabled;

        public static bool AdminMfaPending(this ClaimsPrincipal principal) => principal.HasClaim(PendingClaim, "true");
    }

    /// <summary>Explains a 403 to an administrator who only lacks MFA, so clients can send them to set it up.</summary>
    public sealed class AdminMfaResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Forbidden && context.User.AdminMfaPending())
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { code = AdminMfaPolicy.ErrorCode, message = AdminMfaPolicy.Message },
                    context.RequestAborted);
                return;
            }
            await _default.HandleAsync(next, context, policy, authorizeResult);
        }
    }
}
