-- Tracks which scripts have been applied to this database
CREATE TABLE SchemaScripts (
    ScriptName NVARCHAR(200) NOT NULL PRIMARY KEY,
    AppliedAt  DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
    AppliedBy  NVARCHAR(100) NOT NULL DEFAULT SUSER_SNAME()
);
GO

INSERT INTO SchemaScripts (ScriptName) VALUES ('000_create_schema_scripts.sql');
GO
