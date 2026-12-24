-- ============================================================================
-- Reviewed Standalone Script: 011_controlled_role_provisioning.sql
-- Purpose: Idempotently provision baseline ASP.NET Identity roles (Customer,
--          Provider, Admin) for a fresh Availync installation without enabling
--          automatic startup schema/role writes.
-- Safety:  - Never creates or elevates any user account automatically.
--          - Never overwrites existing AspNetRoles or AspNetUserRoles rows.
--          - DO NOT execute automatically on startup or against external DBs
--            without explicit DBA authorization.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.AspNetRoles', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles WHERE NormalizedName = N'CUSTOMER')
        INSERT INTO dbo.AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        VALUES (N'Customer', N'CUSTOMER', LOWER(CONVERT(NVARCHAR(36), NEWID())));

    IF NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles WHERE NormalizedName = N'PROVIDER')
        INSERT INTO dbo.AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        VALUES (N'Provider', N'PROVIDER', LOWER(CONVERT(NVARCHAR(36), NEWID())));

    IF NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles WHERE NormalizedName = N'ADMIN')
        INSERT INTO dbo.AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        VALUES (N'Admin', N'ADMIN', LOWER(CONVERT(NVARCHAR(36), NEWID())));
END;
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM SchemaScripts WHERE ScriptName = '011_controlled_role_provisioning.sql')
    INSERT INTO SchemaScripts (ScriptName) VALUES ('011_controlled_role_provisioning.sql');
GO
