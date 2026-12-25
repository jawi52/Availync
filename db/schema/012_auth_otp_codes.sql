-- ============================================================================
-- Reviewed Required-When-Configured Standalone Script: 012_auth_otp_codes.sql
-- Purpose: Durable SQL OTP table for production when Otp:StoreMode='SqlServer'.
--          The application configuration uses SQL mode for production deployments.
--          In-memory mode remains development/test-only behavior.
-- Execution Policy: DO NOT execute automatically on startup or on production DB
--                   without explicit DBA authorization.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.AuthOtpCodes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuthOtpCodes
    (
        otp_id            BIGINT        IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuthOtpCodes PRIMARY KEY,
        user_id           INT           NOT NULL,
        normalized_email  NVARCHAR(256) NOT NULL,
        purpose           VARCHAR(40)   NOT NULL,
        salt_base64       VARCHAR(64)   NOT NULL,
        hash_base64       VARCHAR(128)  NOT NULL,
        failed_attempts   INT           NOT NULL CONSTRAINT DF_AuthOtpCodes_Attempts DEFAULT 0,
        is_consumed       BIT           NOT NULL CONSTRAINT DF_AuthOtpCodes_Consumed DEFAULT 0,
        issued_at_utc     DATETIME2(3)  NOT NULL CONSTRAINT DF_AuthOtpCodes_IssuedAt DEFAULT SYSUTCDATETIME(),
        expires_at_utc    DATETIME2(3)  NOT NULL,
        CONSTRAINT FK_AuthOtpCodes_User FOREIGN KEY (user_id) REFERENCES AspNetUsers (Id)
    );

    CREATE INDEX IX_AuthOtpCodes_Lookup
        ON dbo.AuthOtpCodes (normalized_email, purpose, is_consumed, expires_at_utc DESC);
END;
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'012_auth_otp_codes.sql')
    INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'012_auth_otp_codes.sql');
GO
