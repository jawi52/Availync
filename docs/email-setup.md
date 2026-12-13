# Email Delivery Status

Email delivery is implemented through MailKit with Brevo SMTP as the intended production provider. SMTP configuration is validated at startup. Console and Disabled senders are development-only; production rejects Disabled email configuration and registration cannot report success when required verification email delivery fails.

See [AVAILYNC_COMPLETE_DOCUMENTATION.md](../AVAILYNC_COMPLETE_DOCUMENTATION.md) and [docs/EMAIL_AND_OTP_SETUP.md](EMAIL_AND_OTP_SETUP.md) for configuration and OTP behavior.
