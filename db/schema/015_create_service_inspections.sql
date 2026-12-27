-- 015_create_service_inspections.sql
-- Adds dedicated two-stage Inspection -> Final Job Offer support:
--   * dbo.ServiceInspections
--   * dbo.InspectionStatusHistory (+ TR_InspectionStatusHistory_AppendOnly trigger)
--   * Nullable linkage/credit columns on dbo.RequestOffers
-- Forward-only and idempotent for SQL Server LocalDB and Azure SQL.

SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.ServiceInspections', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceInspections (
        inspection_id        INT IDENTITY(1,1) NOT NULL,
        request_id           INT               NOT NULL,
        provider_user_id     INT               NOT NULL,
        customer_user_id     INT               NOT NULL,
        fee_amount           DECIMAL(12,2)     NOT NULL,
        proposed_start_utc   DATETIME2(0)      NOT NULL,
        proposed_end_utc     DATETIME2(0)      NOT NULL,
        scope_description    NVARCHAR(1000)    NOT NULL,
        status               VARCHAR(20)       NOT NULL CONSTRAINT DF_ServiceInspections_status DEFAULT ('Pending'),
        created_at           DATETIME2(3)      NOT NULL CONSTRAINT DF_ServiceInspections_created_at DEFAULT (SYSUTCDATETIME()),
        updated_at           DATETIME2(3)      NOT NULL CONSTRAINT DF_ServiceInspections_updated_at DEFAULT (SYSUTCDATETIME()),
        accepted_at_utc      DATETIME2(3)      NULL,
        started_at_utc       DATETIME2(3)      NULL,
        completed_at_utc     DATETIME2(3)      NULL,
        rejected_at_utc      DATETIME2(3)      NULL,
        cancelled_at_utc     DATETIME2(3)      NULL,
        cancelled_by_user_id INT               NULL,
        cancellation_reason  NVARCHAR(300)     NULL,
        CONSTRAINT PK_ServiceInspections PRIMARY KEY (inspection_id),
        CONSTRAINT FK_ServiceInspections_Request     FOREIGN KEY (request_id)           REFERENCES dbo.ServiceRequests (request_id),
        CONSTRAINT FK_ServiceInspections_Provider    FOREIGN KEY (provider_user_id)     REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT FK_ServiceInspections_Customer    FOREIGN KEY (customer_user_id)     REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT FK_ServiceInspections_CancelledBy FOREIGN KEY (cancelled_by_user_id) REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT CK_ServiceInspections_fee         CHECK (fee_amount >= 0),
        CONSTRAINT CK_ServiceInspections_interval    CHECK (proposed_end_utc > proposed_start_utc),
        CONSTRAINT CK_ServiceInspections_parties     CHECK (customer_user_id <> provider_user_id),
        CONSTRAINT CK_ServiceInspections_status      CHECK (status IN ('Pending','Accepted','InProgress','Completed','Cancelled','Rejected')),
        CONSTRAINT CK_ServiceInspections_completed   CHECK (
            (status = 'Completed' AND completed_at_utc IS NOT NULL)
            OR (status <> 'Completed' AND completed_at_utc IS NULL)
        ),
        CONSTRAINT CK_ServiceInspections_cancelled   CHECK (
            (status = 'Cancelled' AND cancelled_at_utc IS NOT NULL AND cancelled_by_user_id IS NOT NULL)
            OR (status <> 'Cancelled' AND cancelled_at_utc IS NULL AND cancelled_by_user_id IS NULL AND cancellation_reason IS NULL)
        ),
        CONSTRAINT CK_ServiceInspections_rejected    CHECK (
            (status = 'Rejected' AND rejected_at_utc IS NOT NULL)
            OR (status <> 'Rejected' AND rejected_at_utc IS NULL)
        )
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ServiceInspections_one_active_per_request' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
    CREATE UNIQUE INDEX UX_ServiceInspections_one_active_per_request
        ON dbo.ServiceInspections (request_id)
        WHERE status IN ('Pending','Accepted','InProgress');
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ServiceInspections_one_completed_per_request' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
    CREATE UNIQUE INDEX UX_ServiceInspections_one_completed_per_request
        ON dbo.ServiceInspections (request_id)
        WHERE status = 'Completed';
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceInspections_provider_status_start' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
    CREATE INDEX IX_ServiceInspections_provider_status_start
        ON dbo.ServiceInspections (provider_user_id, status, proposed_start_utc);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceInspections_customer_status_created' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
    CREATE INDEX IX_ServiceInspections_customer_status_created
        ON dbo.ServiceInspections (customer_user_id, status, created_at);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceInspections_request_created' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
    CREATE INDEX IX_ServiceInspections_request_created
        ON dbo.ServiceInspections (request_id, created_at);
GO

IF OBJECT_ID(N'dbo.InspectionStatusHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InspectionStatusHistory (
        history_id          INT IDENTITY(1,1) NOT NULL,
        inspection_id       INT               NOT NULL,
        from_status         VARCHAR(20)       NULL,
        to_status           VARCHAR(20)       NOT NULL,
        changed_by_user_id  INT               NOT NULL,
        changed_at_utc      DATETIME2(3)      NOT NULL CONSTRAINT DF_InspectionStatusHistory_changed_at DEFAULT (SYSUTCDATETIME()),
        note                NVARCHAR(300)     NULL,
        CONSTRAINT PK_InspectionStatusHistory PRIMARY KEY (history_id),
        CONSTRAINT FK_InspectionStatusHistory_Inspection FOREIGN KEY (inspection_id)      REFERENCES dbo.ServiceInspections (inspection_id),
        CONSTRAINT FK_InspectionStatusHistory_User       FOREIGN KEY (changed_by_user_id) REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT CK_InspectionStatusHistory_to         CHECK (to_status IN ('Pending','Accepted','InProgress','Completed','Cancelled','Rejected')),
        CONSTRAINT CK_InspectionStatusHistory_from       CHECK (from_status IS NULL OR from_status IN ('Pending','Accepted','InProgress','Completed','Cancelled','Rejected')),
        CONSTRAINT CK_InspectionStatusHistory_diff       CHECK (from_status IS NULL OR from_status <> to_status)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_InspectionStatusHistory_inspection' AND object_id = OBJECT_ID(N'dbo.InspectionStatusHistory'))
    CREATE INDEX IX_InspectionStatusHistory_inspection
        ON dbo.InspectionStatusHistory (inspection_id, changed_at_utc);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_InspectionStatusHistory_user' AND object_id = OBJECT_ID(N'dbo.InspectionStatusHistory'))
    CREATE INDEX IX_InspectionStatusHistory_user
        ON dbo.InspectionStatusHistory (changed_by_user_id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_InspectionStatusHistory_AppendOnly')
    EXEC(N'
    CREATE TRIGGER dbo.TR_InspectionStatusHistory_AppendOnly
    ON dbo.InspectionStatusHistory
    INSTEAD OF UPDATE, DELETE
    AS
    BEGIN
        SET NOCOUNT ON;
        RAISERROR(N''InspectionStatusHistory is append-only: updates and deletes are not allowed.'', 16, 1);
    END;');
GO

IF COL_LENGTH(N'dbo.RequestOffers', N'source_inspection_id') IS NULL
    ALTER TABLE dbo.RequestOffers ADD source_inspection_id INT NULL;
GO

IF COL_LENGTH(N'dbo.RequestOffers', N'credit_inspection_fee') IS NULL
    ALTER TABLE dbo.RequestOffers ADD credit_inspection_fee BIT NOT NULL
        CONSTRAINT DF_RequestOffers_credit_inspection_fee DEFAULT (0);
GO

IF COL_LENGTH(N'dbo.RequestOffers', N'inspection_credit_amount') IS NULL
    ALTER TABLE dbo.RequestOffers ADD inspection_credit_amount DECIMAL(12,2) NOT NULL
        CONSTRAINT DF_RequestOffers_inspection_credit_amount DEFAULT (0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_RequestOffers_SourceInspection' AND parent_object_id = OBJECT_ID(N'dbo.RequestOffers'))
    ALTER TABLE dbo.RequestOffers
        ADD CONSTRAINT FK_RequestOffers_SourceInspection
        FOREIGN KEY (source_inspection_id) REFERENCES dbo.ServiceInspections (inspection_id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_RequestOffers_inspection_credit' AND parent_object_id = OBJECT_ID(N'dbo.RequestOffers'))
    ALTER TABLE dbo.RequestOffers
        ADD CONSTRAINT CK_RequestOffers_inspection_credit
        CHECK (inspection_credit_amount >= 0 AND (credit_inspection_fee = 1 OR inspection_credit_amount = 0));
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_live_final_offer_per_inspection' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
    CREATE UNIQUE INDEX UX_RequestOffers_one_live_final_offer_per_inspection
        ON dbo.RequestOffers (source_inspection_id)
        WHERE source_inspection_id IS NOT NULL AND status IN ('Pending','Accepted');
GO

IF OBJECT_ID(N'dbo.Notifications', N'U') IS NOT NULL
   AND EXISTS (
       SELECT 1 FROM sys.check_constraints
       WHERE name = N'CK_Notifications_entity'
         AND parent_object_id = OBJECT_ID(N'dbo.Notifications')
         AND definition NOT LIKE N'%Inspection%'
   )
BEGIN
    ALTER TABLE dbo.Notifications DROP CONSTRAINT CK_Notifications_entity;
    ALTER TABLE dbo.Notifications
        ADD CONSTRAINT CK_Notifications_entity CHECK (
            related_entity_type IS NULL
            OR related_entity_type IN ('ServiceRequest', 'RequestOffer', 'Job', 'Inspection', 'Conversation', 'Review', 'User')
        );
END;
GO

IF OBJECT_ID(N'dbo.ServiceInspections', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.InspectionStatusHistory', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_InspectionStatusHistory_AppendOnly')
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ServiceInspections_one_active_per_request' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ServiceInspections_one_completed_per_request' AND object_id = OBJECT_ID(N'dbo.ServiceInspections'))
   AND COL_LENGTH(N'dbo.RequestOffers', N'source_inspection_id') IS NOT NULL
   AND COL_LENGTH(N'dbo.RequestOffers', N'credit_inspection_fee') IS NOT NULL
   AND COL_LENGTH(N'dbo.RequestOffers', N'inspection_credit_amount') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_live_final_offer_per_inspection' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (
       SELECT 1 FROM sys.check_constraints
       WHERE name = N'CK_Notifications_entity'
         AND parent_object_id = OBJECT_ID(N'dbo.Notifications')
         AND definition LIKE N'%Inspection%'
   )
BEGIN
    IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'015_create_service_inspections.sql')
        INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'015_create_service_inspections.sql');
END
ELSE
    RAISERROR(N'015_create_service_inspections.sql did NOT complete cleanly. It was NOT recorded in SchemaScripts.', 16, 1);
GO

-- Forward-only idempotent schema script adding ServiceInspections, append-only history, and final-offer credit linkage.
