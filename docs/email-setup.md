# Availync email setup

Availync supports two email providers selected with `Email:Provider`:

- `Console`: development only. Links are written to the API console so local flows can be tested.
- `Smtp`: sends confirmation and password-reset emails through MailKit.

The authentication logic depends on `IEmailSender` and `IPasswordResetEmailSender`, not on MailKit. A different sender can be registered without changing password-reset logic.

## Gmail demo setup

Use a dedicated Gmail account for the demo, not a personal mailbox.

1. Sign in to the dedicated Gmail account.
2. Enable **2-Step Verification** in the Google Account security settings.
3. Create an **App Password** for the demo application. Google only offers App Passwords when 2-Step Verification is enabled. Use the generated app password, not the account's normal password.
4. Keep the address and app password out of source control.
5. Configure the API user-secrets store:

```powershell
cd backend/Availync.Api

dotnet user-secrets set "Email:Provider" "Smtp"
dotnet user-secrets set "Email:Host" "smtp.gmail.com"
dotnet user-secrets set "Email:Port" "587"
dotnet user-secrets set "Email:User" "your-demo-account@gmail.com"
dotnet user-secrets set "Email:Password" "YOUR_GOOGLE_APP_PASSWORD"
dotnet user-secrets set "Email:FromAddress" "your-demo-account@gmail.com"
dotnet user-secrets set "Email:FromName" "Availync Demo"
dotnet user-secrets set "Frontend:BaseUrl" "https://localhost:5173"
```

Replace the example address and password locally. Do not paste the app password into chat, commit it, or add it to `appsettings*.json`.

For the API to use the same frontend URL in email links, set `Frontend:BaseUrl` in user-secrets or an environment variable. The frontend must implement `/verify-email` and `/reset-password` pages that read `userId` and `token` from the query string and submit them to the corresponding API routes.

## Local console mode

For development without SMTP:

```powershell
dotnet user-secrets set "Email:Provider" "Console"
```

Console mode is rejected outside Development. It deliberately prints development links, so never enable it in a public deployment.

## Public launch

A Gmail mailbox and app password are suitable only for a controlled demonstration. A public launch should use a transactional email provider on an Availync-owned domain, with domain authentication (SPF, DKIM and DMARC), delivery monitoring and appropriate sending limits. Replace the SMTP configuration/provider implementation through dependency injection; the authentication and token logic should not need to change.

## Token and delivery notes

- Password-reset tokens use ASP.NET Core Identity's Data Protection token mechanism and expire after one hour.
- Email-confirmation tokens use the same configured default token lifetime in this first implementation (one hour).
- Tokens are single-use in practice because a successful password reset rotates the user's security stamp.
- The API never returns whether an email address belongs to an account. Delivery failures are logged server-side without logging reset links or tokens.
