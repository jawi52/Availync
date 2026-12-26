using System.Net;
using System.Text;

namespace Availync.Api.Email;

public sealed record EmailContent(string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Central responsive HTML + plain-text email design system for Availync transactional notifications and OTPs.
/// Uses inline styles and table layout for consistent rendering across Gmail, Outlook, and mobile mail clients
/// with a publicly accessible HTTPS brand icon and readable text fallback for blocked images.
/// </summary>
public static class AvailyncEmailTemplates
{
    private const string BrandPrimary = "#1F4B3F";
    private const string BrandAccent = "#5BBB7B";
    private const string BrandInk = "#1D2421";
    private const string BrandMuted = "#58635E";
    private const string CanvasBg = "#F4F7F5";
    private const string CardBorder = "#DDE5E0";
    private const string OtpBoxBg = "#F2F7F4";
    private const string LogoIconUrl = "https://availync.app/favicon.png";

    public static EmailContent BuildWelcomeEmail(string displayName, string appBaseUrl)
    {
        var name = SafeName(displayName);
        var url = SanitizeUrl(appBaseUrl);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            "<p style=\"margin:0 0 14px;\">Welcome to <strong>Availync</strong> — Pakistan's local services marketplace for finding verified electricians, plumbers, AC technicians, carpenters, and skilled professionals.</p>" +
            "<p style=\"margin:0 0 18px;\">Your account is active. You can search nearby pros, submit service requests, compare offers, or set up your own service provider profile anytime.</p>";

        var text =
            $"Hello {name},\n\nWelcome to Availync! Your account is active.\n" +
            $"Explore local professionals or manage your requests at: {url}\n\n" +
            "— Team Availync (support@availync.app)";

        return Render(
            subject: "Welcome to Availync",
            preheader: "Your Availync account is ready.",
            eyebrow: "ACCOUNT READY",
            heading: "Welcome to Availync",
            bodyHtml: body,
            otpCode: null,
            otpExpiryMinutes: null,
            ctaLabel: "Open Availync",
            ctaUrl: url,
            securityNote: "Need help getting started? Reply to support@availync.app or use the in-app Availync support assistant.",
            textBody: text);
    }

    public static EmailContent BuildEmailVerificationOtpEmail(
        string displayName,
        string otpCode,
        int expiryMinutes,
        string? verificationLink = null)
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            "<p style=\"margin:0 0 14px;\">Enter this one-time verification code to confirm your email address and activate your Availync account:</p>";

        var linkText = !string.IsNullOrWhiteSpace(verificationLink)
            ? $"\nOr verify directly via link: {verificationLink}\n"
            : string.Empty;

        var text =
            $"Hello {name},\n\nYour Availync email verification code is: {otpCode}\n" +
            $"This code expires in {expiryMinutes} minutes and can only be used once.{linkText}\n" +
            "Never share this code with anyone. If you did not sign up for Availync, please ignore this message.\n\n" +
            "— Availync Security";

        return Render(
            subject: "Verify your Availync email address",
            preheader: $"Your Availync verification code is {otpCode} (expires in {expiryMinutes} minutes).",
            eyebrow: "EMAIL VERIFICATION",
            heading: "Confirm your email address",
            bodyHtml: body,
            otpCode: otpCode,
            otpExpiryMinutes: expiryMinutes,
            ctaLabel: string.IsNullOrWhiteSpace(verificationLink) ? null : "Verify email address",
            ctaUrl: verificationLink,
            securityNote: "For your security, Availync staff will never ask you for this code. It expires automatically and can only be used once.",
            textBody: text);
    }

    public static EmailContent BuildPasswordlessLoginOtpEmail(
        string displayName,
        string otpCode,
        int expiryMinutes,
        string? requestIp = null)
    {
        var name = SafeName(displayName);
        var ipClause = string.IsNullOrWhiteSpace(requestIp)
            ? string.Empty
            : $" (requested from IP {Encode(requestIp)})";

        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">Use the one-time sign-in code below to log in to your Availync account{ipClause}:</p>";

        var text =
            $"Hello {name},\n\nYour Availync one-time sign-in code is: {otpCode}\n" +
            $"Expires in {expiryMinutes} minutes. Single-use only.\n" +
            "If you did not try to sign in, you can safely ignore this email and consider changing your password.\n\n" +
            "— Availync Security";

        return Render(
            subject: "Your Availync sign-in verification code",
            preheader: $"One-time sign-in code: {otpCode}",
            eyebrow: "PASSWORDLESS SIGN-IN",
            heading: "One-time sign-in code",
            bodyHtml: body,
            otpCode: otpCode,
            otpExpiryMinutes: expiryMinutes,
            ctaLabel: null,
            ctaUrl: null,
            securityNote: "Did not attempt this sign-in? Do not share this code and review your account security settings.",
            textBody: text);
    }

    public static EmailContent BuildPasswordResetEmail(
        string displayName,
        string otpCode,
        int expiryMinutes,
        string? resetLink = null)
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            "<p style=\"margin:0 0 14px;\">We received a request to reset your Availync password. Enter the verification code below, or click the secure reset button:</p>";

        var linkNote = !string.IsNullOrWhiteSpace(resetLink)
            ? $"\nReset link: {resetLink}\n"
            : string.Empty;

        var text =
            $"Hello {name},\n\nYour Availync password reset code is: {otpCode}\n" +
            $"Expires in {expiryMinutes} minutes.{linkNote}\n" +
            "If you did not request a password reset, ignore this email — your password has not been changed.\n\n" +
            "— Availync Security";

        return Render(
            subject: "Reset your Availync password",
            preheader: $"Your password reset code is {otpCode}.",
            eyebrow: "PASSWORD RECOVERY",
            heading: "Reset your password",
            bodyHtml: body,
            otpCode: otpCode,
            otpExpiryMinutes: expiryMinutes,
            ctaLabel: string.IsNullOrWhiteSpace(resetLink) ? null : "Choose a new password",
            ctaUrl: resetLink,
            securityNote: "If you did not request a password reset, no action is needed and your existing password stays unchanged.",
            textBody: text);
    }

    public static EmailContent BuildPasswordChangedEmail(string displayName, DateTimeOffset changedAtUtc, string securityUrl)
    {
        var name = SafeName(displayName);
        var formattedTime = changedAtUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">Your Availync password was successfully updated on <strong>{Encode(formattedTime)}</strong>. Active sessions on other devices have been invalidated.</p>";

        var text =
            $"Hello {name},\n\nYour Availync password was changed on {formattedTime}.\n" +
            $"If this was NOT you, reset your password immediately or contact support@availync.app.\nReview security: {securityUrl}\n\n" +
            "— Availync Security";

        return Render(
            subject: "Your Availync password was changed",
            preheader: "Confirmation that your Availync password was updated.",
            eyebrow: "SECURITY NOTICE",
            heading: "Password updated",
            bodyHtml: body,
            otpCode: null,
            otpExpiryMinutes: null,
            ctaLabel: "Review Account Security",
            ctaUrl: securityUrl,
            securityNote: "If you did not authorize this change, reset your password immediately and contact support@availync.app.",
            textBody: text);
    }

    public static EmailContent BuildEmailChangeReauthOtpEmail(string displayName, string otpCode, int expiryMinutes)
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            "<p style=\"margin:0 0 14px;\">We received a request to change the email address on your Availync account. Enter this verification code to confirm your identity:</p>";

        var text =
            $"Hello {name},\n\nConfirm your identity before changing your Availync email address.\n" +
            $"Verification code: {otpCode} (expires in {expiryMinutes} minutes).\n" +
            "If you did not request this change, ignore this email.\n\n— Availync Security";

        return Render(
            subject: "Confirm your identity to change your Availync email",
            preheader: $"Security code {otpCode} to authorize an email change.",
            eyebrow: "ACCOUNT RE-AUTHENTICATION",
            heading: "Verify your current email",
            bodyHtml: body,
            otpCode: otpCode,
            otpExpiryMinutes: expiryMinutes,
            ctaLabel: null,
            ctaUrl: null,
            securityNote: "Do not share this code. Only use it if you started an email change in Account Security.",
            textBody: text);
    }

    public static EmailContent BuildEmailChangeOtpEmail(string displayName, string newEmail, string otpCode, int expiryMinutes)
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">Confirm changing your Availync account email address to <strong>{Encode(newEmail)}</strong> using the one-time verification code below:</p>";

        var text =
            $"Hello {name},\n\nConfirm changing your Availync email to {newEmail}.\n" +
            $"Verification code: {otpCode} (expires in {expiryMinutes} minutes).\n\n" +
            "— Availync Security";

        return Render(
            subject: "Confirm your new Availync email address",
            preheader: $"Verification code {otpCode} to confirm your email change.",
            eyebrow: "EMAIL CHANGE VERIFICATION",
            heading: "Verify your new email address",
            bodyHtml: body,
            otpCode: otpCode,
            otpExpiryMinutes: expiryMinutes,
            ctaLabel: null,
            ctaUrl: null,
            securityNote: "Only enter this code if you initiated an email address update inside Availync Account Security.",
            textBody: text);
    }

    public static EmailContent BuildEmailChangedSecurityAlertEmail(string displayName, string oldEmail, string newEmail, DateTimeOffset changedAtUtc)
    {
        var name = SafeName(displayName);
        var time = changedAtUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">Your Availync sign-in email was changed from <strong>{Encode(oldEmail)}</strong> to <strong>{Encode(newEmail)}</strong> on {Encode(time)}.</p>" +
            "<p style=\"margin:0 0 14px;\">Future sign-ins and notifications will use your new address.</p>";

        var text =
            $"Hello {name},\n\nSECURITY ALERT: Your Availync email was changed from {oldEmail} to {newEmail} at {time}.\n" +
            "If you did NOT make this change, contact support@availync.app immediately.\n\n— Availync Security";

        return Render(
            subject: "Security alert: Your Availync email address changed",
            preheader: "Your Availync account email address was recently changed.",
            eyebrow: "SECURITY ALERT",
            heading: "Account email address changed",
            bodyHtml: body,
            otpCode: null,
            otpExpiryMinutes: null,
            ctaLabel: null,
            ctaUrl: null,
            securityNote: "If you did not authorize this email change, contact support@availync.app immediately to lock and recover your account.",
            textBody: text);
    }

    public static EmailContent BuildSecurityAlertEmail(string displayName, string eventTitle, string eventDetails, string securityUrl)
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">{Encode(eventDetails)}</p>";

        var text =
            $"Hello {name},\n\n{eventTitle}\n{eventDetails}\n\nReview security: {securityUrl}\n\n— Availync Security";

        return Render(
            subject: $"Security notice: {eventTitle}",
            preheader: eventDetails,
            eyebrow: "ACCOUNT SECURITY",
            heading: eventTitle,
            bodyHtml: body,
            otpCode: null,
            otpExpiryMinutes: null,
            ctaLabel: "View Security Settings",
            ctaUrl: securityUrl,
            securityNote: "If you recognize this activity, no action is required.",
            textBody: text);
    }

    public static EmailContent BuildMarketplaceNotificationEmail(
        string displayName,
        string categoryLabel,
        string title,
        string description,
        string actionUrl,
        string actionLabel = "View in Availync")
    {
        var name = SafeName(displayName);
        var body =
            $"<p style=\"margin:0 0 14px;\">Hello {Encode(name)},</p>" +
            $"<p style=\"margin:0 0 14px;\">{Encode(description)}</p>";

        var text =
            $"Hello {name},\n\n[{categoryLabel}] {title}\n{description}\n\nOpen Availync: {actionUrl}\n\n" +
            "You can manage your notification preferences anytime inside Availync Notifications.\n— Team Availync";

        return Render(
            subject: $"{title} — Availync",
            preheader: description,
            eyebrow: categoryLabel.ToUpperInvariant(),
            heading: title,
            bodyHtml: body,
            otpCode: null,
            otpExpiryMinutes: null,
            ctaLabel: actionLabel,
            ctaUrl: actionUrl,
            securityNote: "Manage optional marketplace notifications anytime inside your Availync Notification Settings.",
            textBody: text);
    }

    private static EmailContent Render(
        string subject,
        string preheader,
        string eyebrow,
        string heading,
        string bodyHtml,
        string? otpCode,
        int? otpExpiryMinutes,
        string? ctaLabel,
        string? ctaUrl,
        string securityNote,
        string textBody)
    {
        var otpSection = string.IsNullOrWhiteSpace(otpCode)
            ? string.Empty
            : $"""
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:18px 0;">
                <tr>
                  <td align="center" style="background:{OtpBoxBg};border:1px solid {CardBorder};border-radius:10px;padding:18px 16px;">
                    <div style="font-size:11px;font-weight:700;letter-spacing:1.5px;color:{BrandMuted};text-transform:uppercase;margin-bottom:6px;">
                      One-Time Verification Code
                    </div>
                    <div style="font-family:'Courier New',Courier,monospace;font-size:32px;font-weight:700;letter-spacing:8px;color:{BrandPrimary};line-height:1.2;">
                      {Encode(otpCode)}
                    </div>
                    {(otpExpiryMinutes.HasValue ? $"<div style=\"font-size:12px;color:{BrandMuted};margin-top:8px;\">Expires in {otpExpiryMinutes.Value} minutes · Single-use</div>" : string.Empty)}
                  </td>
                </tr>
              </table>
              """;

        var safeUrl = SanitizeUrl(ctaUrl);
        var ctaSection = !string.IsNullOrWhiteSpace(ctaLabel) && !string.IsNullOrWhiteSpace(safeUrl)
            ? $"""
              <table role="presentation" cellpadding="0" cellspacing="0" style="margin:20px 0 8px;">
                <tr>
                  <td align="center" bgcolor="{BrandPrimary}" style="border-radius:999px;">
                    <a href="{Encode(safeUrl)}" target="_blank" rel="noopener noreferrer"
                       style="display:inline-block;padding:12px 26px;font-size:14px;font-weight:700;color:#FFFFFF;text-decoration:none;">
                      {Encode(ctaLabel)}
                    </a>
                  </td>
                </tr>
              </table>
              <p style="margin:8px 0 0;font-size:12px;color:{BrandMuted};word-break:break-all;">
                Button not working? Copy this link:<br/>
                <span style="color:{BrandInk};">{Encode(safeUrl)}</span>
              </p>
              """
            : string.Empty;

        var html = new StringBuilder()
            .Append($"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width,initial-scale=1" />
  <title>{Encode(subject)}</title>
</head>
<body style="margin:0;padding:0;background-color:{CanvasBg};font-family:'Plus Jakarta Sans',-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:{BrandInk};">
  <div style="display:none;max-height:0;overflow:hidden;opacity:0;">{Encode(preheader)}</div>
  <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color:{CanvasBg};padding:24px 12px;">
    <tr>
      <td align="center">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:580px;background-color:#FFFFFF;border:1px solid {CardBorder};border-radius:14px;overflow:hidden;">
          <tr>
            <td style="background-color:{BrandPrimary};padding:20px 28px;">
              <table role="presentation" cellpadding="0" cellspacing="0">
                <tr>
                  <td style="vertical-align:middle;padding-right:10px;">
                    <img src="{LogoIconUrl}" width="32" height="32" alt="Availync" style="display:block;width:32px;height:32px;border-radius:8px;border:1px solid rgba(255,255,255,0.22);background-color:{BrandPrimary};" />
                  </td>
                  <td style="vertical-align:middle;">
                    <span style="font-size:20px;font-weight:800;letter-spacing:-0.4px;color:#FFFFFF;font-family:'Plus Jakarta Sans',-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;">Availync</span>
                  </td>
                  <td style="vertical-align:middle;padding-left:10px;">
                    <span style="display:inline-block;padding:3px 9px;border-radius:999px;background:rgba(91,187,123,0.22);border:1px solid {BrandAccent};color:#FFFFFF;font-size:11px;font-weight:600;">Pakistan Services</span>
                  </td>
                </tr>
              </table>
            </td>
          </tr>
          <tr>
            <td style="padding:28px 28px 22px;font-size:15px;line-height:1.6;color:{BrandInk};">
              <div style="font-size:11px;font-weight:700;letter-spacing:1.4px;color:{BrandPrimary};text-transform:uppercase;margin-bottom:6px;">
                {Encode(eyebrow)}
              </div>
              <h1 style="margin:0 0 18px;font-size:22px;line-height:1.25;color:{BrandInk};font-weight:700;">
                {Encode(heading)}
              </h1>
              {bodyHtml}
              {otpSection}
              {ctaSection}
              <div style="margin-top:22px;padding-top:16px;border-top:1px solid {CardBorder};font-size:12.5px;line-height:1.5;color:{BrandMuted};">
                {Encode(securityNote)}
              </div>
            </td>
          </tr>
          <tr>
            <td style="background-color:#F2F7F4;padding:16px 28px;border-top:1px solid {CardBorder};font-size:12px;color:{BrandMuted};">
              Sent by <strong>Availync</strong> · Support: <a href="mailto:support@availync.app" style="color:{BrandPrimary};text-decoration:none;font-weight:600;">support@availync.app</a>
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>
""")
            .ToString();

        return new EmailContent(subject, html, textBody);
    }

    private static string SafeName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "there" : name.Trim();

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string SanitizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;
        return Uri.TryCreate(url, UriKind.Absolute, out var parsed) &&
               (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp)
            ? parsed.ToString()
            : string.Empty;
    }
}

// Renders branded HTML and plain-text transactional email templates for verification, login, reset, and security notices.
