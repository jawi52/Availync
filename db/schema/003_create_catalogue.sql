-- 003_create_catalogue.sql
-- Service categories, skills, which skills belong to which category, provider service listings.
-- Run ONCE after 002. Never edit after it has been run.

CREATE TABLE ServiceCategories (
    category_id         INT IDENTITY(1,1) NOT NULL,
    parent_category_id  INT               NULL,
    name                NVARCHAR(100)     NOT NULL,
    slug                VARCHAR(120)      NOT NULL,
    is_active           BIT               NOT NULL DEFAULT 1,
    CONSTRAINT PK_ServiceCategories PRIMARY KEY (category_id),
    CONSTRAINT UQ_ServiceCategories_slug UNIQUE (slug),
    CONSTRAINT FK_ServiceCategories_Parent FOREIGN KEY (parent_category_id) REFERENCES ServiceCategories (category_id),
    CONSTRAINT CK_ServiceCategories_not_own_parent CHECK (parent_category_id IS NULL OR parent_category_id <> category_id)
);
GO

CREATE INDEX IX_ServiceCategories_parent ON ServiceCategories (parent_category_id);
GO

CREATE TABLE Skills (
    skill_id   INT IDENTITY(1,1) NOT NULL,
    name       NVARCHAR(100)     NOT NULL,
    slug       VARCHAR(120)      NOT NULL,
    is_active  BIT               NOT NULL DEFAULT 1,
    CONSTRAINT PK_Skills PRIMARY KEY (skill_id),
    CONSTRAINT UQ_Skills_slug UNIQUE (slug)
);
GO

-- Which skills are relevant to which category (drives the search form and skill autocomplete).
CREATE TABLE CategorySkills (
    category_id  INT NOT NULL,
    skill_id     INT NOT NULL,
    CONSTRAINT PK_CategorySkills PRIMARY KEY (category_id, skill_id),
    CONSTRAINT FK_CategorySkills_Category FOREIGN KEY (category_id) REFERENCES ServiceCategories (category_id),
    CONSTRAINT FK_CategorySkills_Skill    FOREIGN KEY (skill_id)    REFERENCES Skills (skill_id)
);
GO

CREATE INDEX IX_CategorySkills_skill ON CategorySkills (skill_id, category_id);
GO

-- One listing per provider per category, so the price used for a budget check is never ambiguous.
-- All prices are in PKR.
CREATE TABLE ProviderServices (
    provider_service_id  INT IDENTITY(1,1) NOT NULL,
    provider_user_id     INT               NOT NULL,
    category_id          INT               NOT NULL,
    title                NVARCHAR(150)     NOT NULL,
    description          NVARCHAR(2000)    NULL,
    price_model          VARCHAR(20)       NOT NULL,
    price_amount         DECIMAL(12,2)     NULL,
    is_active            BIT               NOT NULL DEFAULT 1,
    created_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    updated_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_ProviderServices PRIMARY KEY (provider_service_id),
    CONSTRAINT UQ_ProviderServices_provider_category UNIQUE (provider_user_id, category_id),
    CONSTRAINT FK_ProviderServices_Provider FOREIGN KEY (provider_user_id) REFERENCES ProviderProfiles (user_id),
    CONSTRAINT FK_ProviderServices_Category FOREIGN KEY (category_id)      REFERENCES ServiceCategories (category_id),
    CONSTRAINT CK_ProviderServices_model CHECK (price_model IN ('Fixed','Starting','Hourly','Quote')),
    CONSTRAINT CK_ProviderServices_price CHECK (
        (price_model = 'Quote' AND (price_amount IS NULL OR price_amount >= 0))
        OR (price_model <> 'Quote' AND price_amount IS NOT NULL AND price_amount >= 0)
    )
);
GO

CREATE INDEX IX_ProviderServices_category_active ON ProviderServices (category_id, is_active) INCLUDE (provider_user_id);
GO

CREATE TABLE ProviderServiceSkills (
    provider_service_id  INT NOT NULL,
    skill_id             INT NOT NULL,
    CONSTRAINT PK_ProviderServiceSkills PRIMARY KEY (provider_service_id, skill_id),
    CONSTRAINT FK_PSS_Service FOREIGN KEY (provider_service_id) REFERENCES ProviderServices (provider_service_id) ON DELETE CASCADE,
    CONSTRAINT FK_PSS_Skill   FOREIGN KEY (skill_id)            REFERENCES Skills (skill_id)
);
GO

CREATE INDEX IX_ProviderServiceSkills_skill ON ProviderServiceSkills (skill_id, provider_service_id);
GO

-- Record this script ONLY if everything it creates exists. SSMS keeps running after an error,
-- so an unconditional INSERT here could record a script that only half ran.
IF OBJECT_ID(N'dbo.ServiceCategories', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Skills', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.CategorySkills', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.ProviderServices', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.ProviderServiceSkills', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceCategories_parent' AND object_id = OBJECT_ID(N'dbo.ServiceCategories'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CategorySkills_skill' AND object_id = OBJECT_ID(N'dbo.CategorySkills'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProviderServices_category_active' AND object_id = OBJECT_ID(N'dbo.ProviderServices'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProviderServiceSkills_skill' AND object_id = OBJECT_ID(N'dbo.ProviderServiceSkills'))
    INSERT INTO SchemaScripts (ScriptName) VALUES ('003_create_catalogue.sql');
ELSE
    RAISERROR(N'003_create_catalogue.sql did NOT complete. It was NOT recorded in SchemaScripts. Read the red errors above, clean up the partly created objects, and run it again.', 16, 1);
GO
