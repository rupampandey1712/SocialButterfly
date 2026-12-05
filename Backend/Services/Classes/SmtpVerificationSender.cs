using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class SmtpVerificationSender(IConfiguration configuration, ILogger<SmtpVerificationSender> logger) : IVerificationSender
{
    public async Task SendAsync(VerificationCodeMessage message, CancellationToken cancellationToken = default)
    {
        if (message.Channel != VerificationChannels.Email)
        {
            // Preserve the existing local SMS test behavior. It cannot unlock an unconfirmed email account.
            logger.LogInformation("Local SMS to {Destination}: {Code} (event {EventId})", IdentityRules.Mask(message.Target), message.Code, message.EventId);
            return;
        }
        if (message.ExpiresAt <= DateTime.UtcNow) return;
        var action = message.Purpose switch
        {
            VerificationPurposes.Login => "Sign in to SocialButterfly",
            VerificationPurposes.Reset => "Reset your SocialButterfly password",
            VerificationPurposes.ChangeEmail => "Confirm your new SocialButterfly email",
            "Guardian" => "Confirm your guardian email for SocialButterfly",
            _ => "Confirm your SocialButterfly email"
        };
        var mail = new MimeMessage();
        mail.From.Add(new MailboxAddress(configuration["Smtp:FromName"] ?? "SocialButterfly", configuration["Smtp:FromAddress"] ?? "no-reply@socialbutterfly.test"));
        mail.To.Add(MailboxAddress.Parse(message.Target));
        mail.Subject = action;
        mail.MessageId = $"{message.EventId:N}@socialbutterfly.test";
        mail.Body = new BodyBuilder
        {
            TextBody = $"{action}\n\nYour confirmation code is: {message.Code}\n\nThis code expires at {message.ExpiresAt:u}. Enter it in SocialButterfly to continue.\n\nIf you didn't request this, ignore this email.",
            HtmlBody = $"<div style='font-family:Arial,sans-serif;max-width:480px;margin:32px auto;color:#161616'><h2>{action}</h2><p>Enter this code in SocialButterfly to continue:</p><p style='font-size:32px;font-weight:bold;letter-spacing:8px;padding:20px;background:#f5f5f7;border-radius:12px'>{message.Code}</p><p>This code expires at {message.ExpiresAt:u}.</p><p style='color:#737373'>If you didn't request this email, you can ignore it.</p></div>"
        }.ToMessageBody();
        using var client = new SmtpClient { Timeout = 15000 };
        await client.ConnectAsync(configuration["Smtp:Host"] ?? "localhost", configuration.GetValue("Smtp:Port", 2525),
            configuration.GetValue("Smtp:UseStartTls", false) ? SecureSocketOptions.StartTls : SecureSocketOptions.None, cancellationToken);
        var username = configuration["Smtp:Username"];
        if (!string.IsNullOrWhiteSpace(username))
            await client.AuthenticateAsync(username, configuration["Smtp:Password"] ?? "", cancellationToken);
        await client.SendAsync(mail, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
        logger.LogInformation("Delivered verification email {EventId} to {Destination}", message.EventId, IdentityRules.Mask(message.Target));
    }
}
