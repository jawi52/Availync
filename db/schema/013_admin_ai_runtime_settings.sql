-- Forward-only SQL migration: 013_admin_ai_runtime_settings.sql
-- Purpose: Persist administrator-managed AI routing and budget settings.
-- API keys remain in external configuration/Key Vault and are never stored here.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.AdminAiRuntimeSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AdminAiRuntimeSettings
    (
        settings_id                 TINYINT       NOT NULL CONSTRAINT PK_AdminAiRuntimeSettings PRIMARY KEY,
        preferred_provider          VARCHAR(16)   NOT NULL CONSTRAINT CK_AdminAiRuntimeSettings_Provider CHECK (preferred_provider IN ('Gemini','Groq')),
        auto_fallback_enabled       BIT           NOT NULL CONSTRAINT DF_AdminAiRuntimeSettings_Fallback DEFAULT (1),
        daily_token_budget          BIGINT        NOT NULL,
        monthly_token_budget        BIGINT        NOT NULL,
        daily_spend_limit_usd       DECIMAL(12,6) NULL,
        monthly_spend_limit_usd     DECIMAL(12,6) NULL,
        warning_threshold_percent   INT           NOT NULL CONSTRAINT CK_AdminAiRuntimeSettings_Warning CHECK (warning_threshold_percent BETWEEN 1 AND 100),
        hard_stop_on_budget_exceeded BIT          NOT NULL CONSTRAINT DF_AdminAiRuntimeSettings_HardStop DEFAULT (1),
        updated_at_utc              DATETIME2(3)  NOT NULL CONSTRAINT DF_AdminAiRuntimeSettings_UpdatedAt DEFAULT SYSUTCDATETIME(),
        updated_by_user_id          INT           NULL,
        CONSTRAINT FK_AdminAiRuntimeSettings_UpdatedBy FOREIGN KEY (updated_by_user_id) REFERENCES dbo.AspNetUsers(Id)
    );
END;
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'013_admin_ai_runtime_settings.sql')
    INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'013_admin_ai_runtime_settings.sql');
GO
