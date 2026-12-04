-- 008_location_catalogue_snapshots_and_announcements.sql
-- Pakistan-wide hierarchical location catalogue, immutable accepted-job destination snapshots,
-- admin announcements with audience/geographic targeting, and admin audit logs.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ============================================================================
-- 1. LocationImportBatches
-- ============================================================================
IF OBJECT_ID(N'dbo.LocationImportBatches', N'U') IS NULL
BEGIN
    CREATE TABLE LocationImportBatches (
        batch_id         INT IDENTITY(1,1) NOT NULL,
        source_name      NVARCHAR(100)     NOT NULL,
        source_version   NVARCHAR(100)     NOT NULL,
        imported_at_utc  DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        record_count     INT               NOT NULL DEFAULT 0,
        CONSTRAINT PK_LocationImportBatches PRIMARY KEY (batch_id)
    );
END;
GO

-- ============================================================================
-- 2. Locations (Pakistan-wide hierarchical catalogue)
-- ============================================================================
IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL
BEGIN
    CREATE TABLE Locations (
        location_id         INT IDENTITY(1,1) NOT NULL,
        parent_location_id  INT               NULL,
        location_type       VARCHAR(30)       NOT NULL,
        name                NVARCHAR(150)     NOT NULL,
        normalized_name     NVARCHAR(150)     NOT NULL,
        province_name       NVARCHAR(100)     NULL,
        district_name       NVARCHAR(100)     NULL,
        city_name           NVARCHAR(100)     NULL,
        latitude            DECIMAL(9,6)      NOT NULL,
        longitude           DECIMAL(9,6)      NOT NULL,
        boundary_geojson    NVARCHAR(MAX)     NULL,
        osm_type            VARCHAR(20)       NULL,
        osm_id              BIGINT            NULL,
        source_name         NVARCHAR(100)     NOT NULL DEFAULT 'Availync-Catalogue',
        source_version      NVARCHAR(60)      NOT NULL DEFAULT '1.0',
        imported_at_utc     DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        is_active           BIT               NOT NULL DEFAULT 1,
        CONSTRAINT PK_Locations PRIMARY KEY (location_id),
        CONSTRAINT FK_Locations_Parent FOREIGN KEY (parent_location_id) REFERENCES Locations (location_id),
        CONSTRAINT CK_Locations_type CHECK (location_type IN (
            'Country', 'Province', 'Division', 'District', 'Tehsil',
            'City', 'Town', 'Village', 'Locality', 'Neighbourhood', 'Suburb', 'ServiceArea'
        )),
        CONSTRAINT CK_Locations_lat CHECK (latitude BETWEEN -90 AND 90),
        CONSTRAINT CK_Locations_lng CHECK (longitude BETWEEN -180 AND 180),
        CONSTRAINT CK_Locations_osm_type CHECK (osm_type IS NULL OR osm_type IN ('node', 'way', 'relation'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Locations_osm' AND object_id = OBJECT_ID('dbo.Locations'))
    CREATE UNIQUE INDEX UX_Locations_osm
        ON Locations (osm_type, osm_id)
        WHERE osm_type IS NOT NULL AND osm_id IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Locations_parent_type_name' AND object_id = OBJECT_ID('dbo.Locations'))
    CREATE UNIQUE INDEX UX_Locations_parent_type_name
        ON Locations (parent_location_id, location_type, normalized_name);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Locations_type_name' AND object_id = OBJECT_ID('dbo.Locations'))
    CREATE INDEX IX_Locations_type_name
        ON Locations (location_type, is_active, normalized_name);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Locations_city_province' AND object_id = OBJECT_ID('dbo.Locations'))
    CREATE INDEX IX_Locations_city_province
        ON Locations (province_name, district_name, city_name)
        WHERE is_active = 1;
GO

-- ============================================================================
-- 3. LocationAlternateNames
-- ============================================================================
IF OBJECT_ID(N'dbo.LocationAlternateNames', N'U') IS NULL
BEGIN
    CREATE TABLE LocationAlternateNames (
        alt_id           INT IDENTITY(1,1) NOT NULL,
        location_id      INT               NOT NULL,
        alternate_name   NVARCHAR(150)     NOT NULL,
        normalized_name  NVARCHAR(150)     NOT NULL,
        language_code    VARCHAR(10)       NULL,
        CONSTRAINT PK_LocationAlternateNames PRIMARY KEY (alt_id),
        CONSTRAINT UQ_LocationAlternateNames_loc_name UNIQUE (location_id, normalized_name),
        CONSTRAINT FK_LocationAlternateNames_Location FOREIGN KEY (location_id) REFERENCES Locations (location_id) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_LocationAlternateNames_norm' AND object_id = OBJECT_ID('dbo.LocationAlternateNames'))
    CREATE INDEX IX_LocationAlternateNames_norm ON LocationAlternateNames (normalized_name);
GO

-- ============================================================================
-- 4. JobDestinationSnapshots (Immutable accepted-job destination)
-- ============================================================================
IF OBJECT_ID(N'dbo.JobDestinationSnapshots', N'U') IS NULL
BEGIN
    CREATE TABLE JobDestinationSnapshots (
        snapshot_id       INT IDENTITY(1,1) NOT NULL,
        job_id            INT               NOT NULL,
        request_id        INT               NOT NULL,
        location_id       INT               NULL,
        location_label    NVARCHAR(250)     NULL,
        address_text      NVARCHAR(500)     NULL,
        latitude          DECIMAL(9,6)      NOT NULL,
        longitude         DECIMAL(9,6)      NOT NULL,
        location_source   VARCHAR(10)       NOT NULL,
        confirmed_at_utc  DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_JobDestinationSnapshots PRIMARY KEY (snapshot_id),
        CONSTRAINT UQ_JobDestinationSnapshots_job UNIQUE (job_id),
        CONSTRAINT FK_JobDestinationSnapshots_Job      FOREIGN KEY (job_id)      REFERENCES Jobs (job_id),
        CONSTRAINT FK_JobDestinationSnapshots_Request  FOREIGN KEY (request_id)  REFERENCES ServiceRequests (request_id),
        CONSTRAINT FK_JobDestinationSnapshots_Location FOREIGN KEY (location_id) REFERENCES Locations (location_id),
        CONSTRAINT CK_JobDestinationSnapshots_lat CHECK (latitude BETWEEN -90 AND 90),
        CONSTRAINT CK_JobDestinationSnapshots_lng CHECK (longitude BETWEEN -180 AND 180)
    );
END;
GO

INSERT INTO JobDestinationSnapshots (job_id, request_id, location_label, address_text, latitude, longitude, location_source, confirmed_at_utc)
SELECT j.job_id, r.request_id, r.location_label, r.address_text, r.latitude, r.longitude, r.location_source, j.created_at
FROM Jobs j
INNER JOIN ServiceRequests r ON r.request_id = j.request_id
WHERE NOT EXISTS (SELECT 1 FROM JobDestinationSnapshots s WHERE s.job_id = j.job_id);
GO

-- ============================================================================
-- 5. AdminAnnouncements & Deliveries & Audit Logs
-- ============================================================================
IF OBJECT_ID(N'dbo.AdminAnnouncements', N'U') IS NULL
BEGIN
    CREATE TABLE AdminAnnouncements (
        announcement_id        INT IDENTITY(1,1) NOT NULL,
        created_by_user_id     INT               NOT NULL,
        title                  NVARCHAR(200)     NOT NULL,
        message                NVARCHAR(1500)    NOT NULL,
        category               VARCHAR(40)       NOT NULL DEFAULT 'General',
        priority               VARCHAR(20)       NOT NULL DEFAULT 'Normal',
        target_audience        VARCHAR(30)       NOT NULL DEFAULT 'All',
        target_province        NVARCHAR(100)     NULL,
        target_city            NVARCHAR(100)     NULL,
        target_location_id     INT               NULL,
        status                 VARCHAR(20)       NOT NULL DEFAULT 'Draft',
        scheduled_publish_utc  DATETIME2(3)      NULL,
        published_at_utc       DATETIME2(3)      NULL,
        expires_at_utc         DATETIME2(3)      NULL,
        created_at_utc         DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        updated_at_utc         DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_AdminAnnouncements PRIMARY KEY (announcement_id),
        CONSTRAINT FK_AdminAnnouncements_Creator  FOREIGN KEY (created_by_user_id) REFERENCES AspNetUsers (Id),
        CONSTRAINT FK_AdminAnnouncements_Location FOREIGN KEY (target_location_id) REFERENCES Locations (location_id),
        CONSTRAINT CK_AdminAnnouncements_category CHECK (category IN ('General', 'Maintenance', 'Safety', 'Policy', 'Promotion')),
        CONSTRAINT CK_AdminAnnouncements_priority CHECK (priority IN ('Low', 'Normal', 'High', 'Urgent')),
        CONSTRAINT CK_AdminAnnouncements_audience CHECK (target_audience IN ('All', 'Customers', 'Providers')),
        CONSTRAINT CK_AdminAnnouncements_status   CHECK (status IN ('Draft', 'Scheduled', 'Published', 'Deactivated', 'Cancelled'))
    );
END;
GO

IF OBJECT_ID(N'dbo.AdminAnnouncementDeliveries', N'U') IS NULL
BEGIN
    CREATE TABLE AdminAnnouncementDeliveries (
        delivery_id        BIGINT IDENTITY(1,1) NOT NULL,
        announcement_id    INT                  NOT NULL,
        recipient_user_id  INT                  NOT NULL,
        notification_id    INT                  NULL,
        delivered_at_utc   DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_AdminAnnouncementDeliveries PRIMARY KEY (delivery_id),
        CONSTRAINT UQ_AdminAnnouncementDeliveries_ann_user UNIQUE (announcement_id, recipient_user_id),
        CONSTRAINT FK_AdminAnnouncementDeliveries_Ann  FOREIGN KEY (announcement_id)   REFERENCES AdminAnnouncements (announcement_id) ON DELETE CASCADE,
        CONSTRAINT FK_AdminAnnouncementDeliveries_User FOREIGN KEY (recipient_user_id) REFERENCES AspNetUsers (Id),
        CONSTRAINT FK_AdminAnnouncementDeliveries_Notif FOREIGN KEY (notification_id)  REFERENCES Notifications (notification_id)
    );
END;
GO

IF OBJECT_ID(N'dbo.AdminAuditLogs', N'U') IS NULL
BEGIN
    CREATE TABLE AdminAuditLogs (
        audit_id       BIGINT IDENTITY(1,1) NOT NULL,
        admin_user_id  INT                  NOT NULL,
        action_type    VARCHAR(60)          NOT NULL,
        entity_type    VARCHAR(40)          NOT NULL,
        entity_id      INT                  NULL,
        summary        NVARCHAR(500)        NOT NULL,
        created_at_utc DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_AdminAuditLogs PRIMARY KEY (audit_id),
        CONSTRAINT FK_AdminAuditLogs_Admin FOREIGN KEY (admin_user_id) REFERENCES AspNetUsers (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AdminAuditLogs_created' AND object_id = OBJECT_ID('dbo.AdminAuditLogs'))
    CREATE INDEX IX_AdminAuditLogs_created ON AdminAuditLogs (created_at_utc DESC, audit_id DESC);
GO

IF NOT EXISTS (SELECT 1 FROM SchemaScripts WHERE ScriptName = '008_location_catalogue_snapshots_and_announcements.sql')
    INSERT INTO SchemaScripts (ScriptName) VALUES ('008_location_catalogue_snapshots_and_announcements.sql');
GO
