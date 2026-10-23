-- 004_create_availability_and_portfolio.sql
-- Weekly availability rules, one-off exceptions, portfolio entries.
-- Run ONCE after 003. Never edit after it has been run.
--
-- Time handling: weekly rules are in Pakistan local time (UTC+5, no daylight saving),
-- stored as minutes since midnight so the matching engine can compare plain integers.
-- Exceptions are stored in UTC.

CREATE TABLE ProviderAvailabilityRules (
    availability_rule_id  INT IDENTITY(1,1) NOT NULL,
    provider_user_id      INT               NOT NULL,
    day_of_week           TINYINT           NOT NULL,   -- 0 = Sunday ... 6 = Saturday (same as .NET DayOfWeek)
    start_minute          SMALLINT          NOT NULL,   -- 0..1439, minutes after local midnight
    end_minute            SMALLINT          NOT NULL,   -- 1..1440 (1440 = end of day); no overnight windows
    CONSTRAINT PK_ProviderAvailabilityRules PRIMARY KEY (availability_rule_id),
    CONSTRAINT FK_ProviderAvailRules_Provider FOREIGN KEY (provider_user_id) REFERENCES ProviderProfiles (user_id) ON DELETE CASCADE,
    CONSTRAINT CK_ProviderAvailRules_day  CHECK (day_of_week BETWEEN 0 AND 6),
    CONSTRAINT CK_ProviderAvailRules_time CHECK (start_minute >= 0 AND end_minute <= 1440 AND end_minute > start_minute)
);
GO

CREATE INDEX IX_ProviderAvailRules_provider_day ON ProviderAvailabilityRules (provider_user_id, day_of_week);
GO

-- Overlapping rows are NOT an error: effective weekly availability is the UNION of a provider's rules,
-- so overlaps are harmless and no race condition is possible. Exact duplicates are blocked here.
CREATE UNIQUE INDEX UX_ProviderAvailRules_unique
    ON ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute);
GO

-- An exception changes the weekly rules for the interval it covers:
-- is_available = 0 removes availability (e.g. holiday), is_available = 1 adds extra availability.
CREATE TABLE ProviderAvailabilityExceptions (
    exception_id      INT IDENTITY(1,1) NOT NULL,
    provider_user_id  INT               NOT NULL,
    starts_at_utc     DATETIME2(0)      NOT NULL,
    ends_at_utc       DATETIME2(0)      NOT NULL,
    is_available      BIT               NOT NULL,
    reason            NVARCHAR(200)     NULL,
    CONSTRAINT PK_ProviderAvailabilityExceptions PRIMARY KEY (exception_id),
    CONSTRAINT FK_ProviderAvailExc_Provider FOREIGN KEY (provider_user_id) REFERENCES ProviderProfiles (user_id) ON DELETE CASCADE,
    CONSTRAINT CK_ProviderAvailExc_range CHECK (ends_at_utc > starts_at_utc)
);
GO

CREATE INDEX IX_ProviderAvailExc_provider_range ON ProviderAvailabilityExceptions (provider_user_id, starts_at_utc, ends_at_utc);
GO

-- Overlapping exceptions are also allowed. Resolution rule (fixed, deterministic): effective availability =
-- (weekly rules UNION extra exceptions) MINUS blocked exceptions. A block always wins over an extra.
CREATE UNIQUE INDEX UX_ProviderAvailExc_unique
    ON ProviderAvailabilityExceptions (provider_user_id, starts_at_utc, ends_at_utc, is_available);
GO

-- Provider-submitted portfolio. These entries are NOT verified.
CREATE TABLE PortfolioItems (
    portfolio_item_id  INT IDENTITY(1,1) NOT NULL,
    provider_user_id   INT               NOT NULL,
    title              NVARCHAR(150)     NOT NULL,
    description        NVARCHAR(2000)    NULL,
    media_url          NVARCHAR(500)     NOT NULL,
    created_at         DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_PortfolioItems PRIMARY KEY (portfolio_item_id),
    CONSTRAINT FK_PortfolioItems_Provider FOREIGN KEY (provider_user_id) REFERENCES ProviderProfiles (user_id) ON DELETE CASCADE
);
GO

CREATE INDEX IX_PortfolioItems_provider ON PortfolioItems (provider_user_id);
GO

-- Record this script ONLY if everything it creates exists. SSMS keeps running after an error,
-- so an unconditional INSERT here could record a script that only half ran.
IF OBJECT_ID(N'dbo.ProviderAvailabilityRules', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.ProviderAvailabilityExceptions', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.PortfolioItems', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProviderAvailRules_provider_day' AND object_id = OBJECT_ID(N'dbo.ProviderAvailabilityRules'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ProviderAvailRules_unique' AND object_id = OBJECT_ID(N'dbo.ProviderAvailabilityRules'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProviderAvailExc_provider_range' AND object_id = OBJECT_ID(N'dbo.ProviderAvailabilityExceptions'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ProviderAvailExc_unique' AND object_id = OBJECT_ID(N'dbo.ProviderAvailabilityExceptions'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PortfolioItems_provider' AND object_id = OBJECT_ID(N'dbo.PortfolioItems'))
    INSERT INTO SchemaScripts (ScriptName) VALUES ('004_create_availability_and_portfolio.sql');
ELSE
    RAISERROR(N'004_create_availability_and_portfolio.sql did NOT complete. It was NOT recorded in SchemaScripts. Read the red errors above, clean up the partly created objects, and run it again.', 16, 1);
GO
