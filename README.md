# Availync

## Current authentication and setup

This phase uses Google OAuth only. Email sending and email/password account flows are disabled. Configure the Azure SQL connection string and Google OAuth credentials outside source control, then follow [the frontend integration guide](docs/frontend-integration-guide.md). Do not run EF migrations; the supplied Azure SQL schema is immutable.

A source-level audit and environment verification limitations are recorded in [the audit report](docs/audit-and-verification-report.md). The project has not been certified production-ready because .NET/SQL Server and Google OAuth runtime verification were unavailable during this repair pass.
