-- ============================================================================
-- Reviewed Standalone Schema Script: 010_ai_usage_ledger.sql
-- Purpose: Durable AI token and estimated cost accounting ledger used when
--          AI:UsageStore:Mode = 'SqlServer'.
-- Execution Policy: DO NOT execute automatically on startup.
--                   Review and apply manually via authorized DBA/release step.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.AiUsageLedger', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AiUsageLedger
    (
        ledger_id           BIGINT        IDENTITY(1,1) NOT NULL CONSTRAINT PK_AiUsageLedger PRIMARY KEY,
        utc_day             DATE          NOT NULL,
        utc_month           CHAR(7)       NOT NULL,
        provider_name       VARCHAR(32)   NOT NULL,
        input_tokens        BIGINT        NOT NULL,
        output_tokens       BIGINT        NOT NULL,
        estimated_cost_usd  DECIMAL(12,6) NULL,
        fallback_used       BIT           NOT NULL,
        account_key         NVARCHAR(100) NULL,
        recorded_at_utc     DATETIME2(3)  NOT NULL CONSTRAINT DF_AiUsageLedger_RecordedAtUtc DEFAULT SYSUTCDATETIME()
    );

    CREATE INDEX IX_AiUsageLedger_UtcMonth_UtcDay
        ON dbo.AiUsageLedger (utc_month, utc_day, provider_name);

    CREATE INDEX IX_AiUsageLedger_AccountKey
        ON dbo.AiUsageLedger (account_key, utc_day)
        WHERE account_key IS NOT NULL;
END;
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'010_ai_usage_ledger.sql')
    INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'010_ai_usage_ledger.sql');
GO
