-- ============================================================================
-- Reviewed Standalone Schema Script: 009_user_consent_logs.sql
-- Purpose: Persist explicit Terms & Conditions / Consent acceptance logs
--          (dbo.UserConsentLogs) referenced by AdminAuditService.
-- Execution Policy: DO NOT execute automatically on startup.
--                   Review and apply manually via authorized DBA/release step.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.UserConsentLogs
    (
        consent_id      BIGINT       IDENTITY(1,1) NOT NULL CONSTRAINT PK_UserConsentLogs PRIMARY KEY,
        user_id         INT          NOT NULL,
        terms_version   VARCHAR(32)  NOT NULL,
        consent_source  NVARCHAR(40) NOT NULL,
        accepted_at_utc DATETIME2(3) NOT NULL CONSTRAINT DF_UserConsentLogs_AcceptedAtUtc DEFAULT SYSUTCDATETIME(),
        CONSTRAINT FK_UserConsentLogs_User FOREIGN KEY (user_id) REFERENCES AspNetUsers (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_UserConsentLogs_UserId_AcceptedAtUtc' AND object_id = OBJECT_ID('dbo.UserConsentLogs'))
    CREATE INDEX IX_UserConsentLogs_UserId_AcceptedAtUtc
        ON dbo.UserConsentLogs (user_id, accepted_at_utc DESC, consent_id DESC);
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM SchemaScripts WHERE ScriptName = '009_user_consent_logs.sql')
    INSERT INTO SchemaScripts (ScriptName) VALUES ('009_user_consent_logs.sql');
GO
