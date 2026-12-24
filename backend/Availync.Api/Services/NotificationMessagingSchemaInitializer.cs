using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Api.Services;

public static class NotificationMessagingSchemaInitializer
{
    public static async Task EnsureCreatedAsync(SqlConnection connection, CancellationToken ct = default)
    {
        const string checkSql = """
            SELECT CASE
                WHEN OBJECT_ID(N'dbo.Notifications', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.NotificationPreferences', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.NotificationOutbox', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.Conversations', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.Messages', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.ConversationReports', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.Locations', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.JobDestinationSnapshots', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.AdminAnnouncements', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.AdminAuditLogs', N'U') IS NOT NULL
                 AND OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NOT NULL
                THEN 1 ELSE 0 END;
            """;

        int exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(checkSql, cancellationToken: ct));
        if (exists == 1)
        {
            return;
        }

        string[] batches =
        [
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.Notifications', N'U') IS NULL
            BEGIN
                CREATE TABLE Notifications (
                    notification_id      INT IDENTITY(1,1) NOT NULL,
                    recipient_user_id    INT               NOT NULL,
                    event_type           VARCHAR(64)       NOT NULL,
                    title                NVARCHAR(200)     NOT NULL,
                    description          NVARCHAR(600)     NOT NULL,
                    related_entity_type  VARCHAR(40)       NULL,
                    related_entity_id    INT               NULL,
                    dedupe_key           NVARCHAR(150)     NULL,
                    is_read              BIT               NOT NULL DEFAULT 0,
                    created_at_utc       DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
                    read_at_utc          DATETIME2(3)      NULL,
                    expires_at_utc       DATETIME2(3)      NULL,
                    CONSTRAINT PK_Notifications PRIMARY KEY (notification_id),
                    CONSTRAINT FK_Notifications_Recipient FOREIGN KEY (recipient_user_id) REFERENCES AspNetUsers (Id),
                    CONSTRAINT CK_Notifications_read CHECK (
                        (is_read = 0 AND read_at_utc IS NULL)
                        OR (is_read = 1 AND read_at_utc IS NOT NULL)
                    ),
                    CONSTRAINT CK_Notifications_entity CHECK (
                        related_entity_type IS NULL
                        OR related_entity_type IN ('ServiceRequest', 'RequestOffer', 'Job', 'Conversation', 'Review', 'User')
                    )
                );
            END;
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_recipient_unread_created' AND object_id = OBJECT_ID('dbo.Notifications'))
                CREATE INDEX IX_Notifications_recipient_unread_created ON Notifications (recipient_user_id, is_read, created_at_utc DESC, notification_id DESC);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_recipient_type_created' AND object_id = OBJECT_ID('dbo.Notifications'))
                CREATE INDEX IX_Notifications_recipient_type_created ON Notifications (recipient_user_id, event_type, created_at_utc DESC);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_entity' AND object_id = OBJECT_ID('dbo.Notifications'))
                CREATE INDEX IX_Notifications_entity ON Notifications (related_entity_type, related_entity_id) WHERE related_entity_type IS NOT NULL AND related_entity_id IS NOT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Notifications_recipient_dedupe' AND object_id = OBJECT_ID('dbo.Notifications'))
                CREATE UNIQUE INDEX UX_Notifications_recipient_dedupe ON Notifications (recipient_user_id, dedupe_key) WHERE dedupe_key IS NOT NULL;
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.NotificationPreferences', N'U') IS NULL
            BEGIN
                CREATE TABLE NotificationPreferences (
                    preference_id            INT IDENTITY(1,1) NOT NULL,
                    user_id                  INT               NOT NULL,
                    in_app_enabled           BIT               NOT NULL DEFAULT 1,
                    request_updates_enabled  BIT               NOT NULL DEFAULT 1,
                    offer_updates_enabled    BIT               NOT NULL DEFAULT 1,
                    job_updates_enabled      BIT               NOT NULL DEFAULT 1,
                    message_alerts_enabled   BIT               NOT NULL DEFAULT 1,
                    review_alerts_enabled    BIT               NOT NULL DEFAULT 1,
                    updated_at_utc           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT PK_NotificationPreferences PRIMARY KEY (preference_id),
                    CONSTRAINT UQ_NotificationPreferences_user UNIQUE (user_id),
                    CONSTRAINT FK_NotificationPreferences_User FOREIGN KEY (user_id) REFERENCES AspNetUsers (Id)
                );
            END;
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.NotificationOutbox', N'U') IS NULL
            BEGIN
                CREATE TABLE NotificationOutbox (
                    outbox_id          BIGINT IDENTITY(1,1) NOT NULL,
                    notification_id    INT                  NOT NULL,
                    recipient_user_id  INT                  NOT NULL,
                    event_type         VARCHAR(64)          NOT NULL,
                    status             VARCHAR(20)          NOT NULL DEFAULT 'Pending',
                    retry_count        INT                  NOT NULL DEFAULT 0,
                    max_retries        INT                  NOT NULL DEFAULT 5,
                    next_attempt_utc   DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
                    last_error         NVARCHAR(500)        NULL,
                    created_at_utc     DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
                    processed_at_utc   DATETIME2(3)         NULL,
                    CONSTRAINT PK_NotificationOutbox PRIMARY KEY (outbox_id),
                    CONSTRAINT UQ_NotificationOutbox_notification UNIQUE (notification_id),
                    CONSTRAINT FK_NotificationOutbox_Notification FOREIGN KEY (notification_id) REFERENCES Notifications (notification_id) ON DELETE CASCADE,
                    CONSTRAINT FK_NotificationOutbox_Recipient    FOREIGN KEY (recipient_user_id) REFERENCES AspNetUsers (Id),
                    CONSTRAINT CK_NotificationOutbox_status CHECK (status IN ('Pending', 'Processing', 'Delivered', 'Failed', 'Suppressed')),
                    CONSTRAINT CK_NotificationOutbox_retries CHECK (retry_count >= 0 AND max_retries >= 1)
                );
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_NotificationOutbox_pending' AND object_id = OBJECT_ID('dbo.NotificationOutbox'))
                CREATE INDEX IX_NotificationOutbox_pending ON NotificationOutbox (status, next_attempt_utc, outbox_id) WHERE status = 'Pending';
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.Conversations', N'U') IS NULL
            BEGIN
                CREATE TABLE Conversations (
                    conversation_id              INT IDENTITY(1,1) NOT NULL,
                    request_id                   INT               NOT NULL,
                    job_id                       INT               NULL,
                    customer_user_id             INT               NOT NULL,
                    provider_user_id             INT               NOT NULL,
                    status                       VARCHAR(20)       NOT NULL DEFAULT 'Active',
                    created_at_utc               DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
                    updated_at_utc               DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
                    cleared_at_utc               DATETIME2(3)      NULL,
                    cleared_reason               VARCHAR(60)       NULL,
                    customer_last_read_msg_id    BIGINT            NULL,
                    provider_last_read_msg_id    BIGINT            NULL,
                    customer_last_read_at_utc    DATETIME2(3)      NULL,
                    provider_last_read_at_utc    DATETIME2(3)      NULL,
                    CONSTRAINT PK_Conversations PRIMARY KEY (conversation_id),
                    CONSTRAINT UQ_Conversations_request_participants UNIQUE (request_id, customer_user_id, provider_user_id),
                    CONSTRAINT FK_Conversations_Request  FOREIGN KEY (request_id)       REFERENCES ServiceRequests (request_id),
                    CONSTRAINT FK_Conversations_Job      FOREIGN KEY (job_id)           REFERENCES Jobs (job_id),
                    CONSTRAINT FK_Conversations_Customer FOREIGN KEY (customer_user_id) REFERENCES AspNetUsers (Id),
                    CONSTRAINT FK_Conversations_Provider FOREIGN KEY (provider_user_id) REFERENCES AspNetUsers (Id),
                    CONSTRAINT CK_Conversations_distinct_users CHECK (customer_user_id <> provider_user_id),
                    CONSTRAINT CK_Conversations_status CHECK (status IN ('Active', 'Cleared')),
                    CONSTRAINT CK_Conversations_cleared CHECK (
                        (status = 'Cleared' AND cleared_at_utc IS NOT NULL)
                        OR (status = 'Active' AND cleared_at_utc IS NULL AND cleared_reason IS NULL)
                    )
                );
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_Conversations_job' AND object_id = OBJECT_ID('dbo.Conversations'))
                CREATE UNIQUE INDEX UX_Conversations_job ON Conversations (job_id) WHERE job_id IS NOT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Conversations_customer_updated' AND object_id = OBJECT_ID('dbo.Conversations'))
                CREATE INDEX IX_Conversations_customer_updated ON Conversations (customer_user_id, status, updated_at_utc DESC);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Conversations_provider_updated' AND object_id = OBJECT_ID('dbo.Conversations'))
                CREATE INDEX IX_Conversations_provider_updated ON Conversations (provider_user_id, status, updated_at_utc DESC);
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.Messages', N'U') IS NULL
            BEGIN
                CREATE TABLE Messages (
                    message_id        BIGINT IDENTITY(1,1) NOT NULL,
                    conversation_id   INT                  NOT NULL,
                    sender_user_id    INT                  NOT NULL,
                    message_content   NVARCHAR(2000)       NOT NULL,
                    created_at_utc    DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
                    delivered_at_utc  DATETIME2(3)         NULL,
                    read_at_utc       DATETIME2(3)         NULL,
                    CONSTRAINT PK_Messages PRIMARY KEY (message_id),
                    CONSTRAINT FK_Messages_Conversation FOREIGN KEY (conversation_id) REFERENCES Conversations (conversation_id) ON DELETE CASCADE,
                    CONSTRAINT FK_Messages_Sender       FOREIGN KEY (sender_user_id)  REFERENCES AspNetUsers (Id),
                    CONSTRAINT CK_Messages_non_empty    CHECK (LEN(LTRIM(RTRIM(message_content))) > 0)
                );
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Messages_conversation_created' AND object_id = OBJECT_ID('dbo.Messages'))
                CREATE INDEX IX_Messages_conversation_created ON Messages (conversation_id, created_at_utc DESC, message_id DESC);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Messages_sender' AND object_id = OBJECT_ID('dbo.Messages'))
                CREATE INDEX IX_Messages_sender ON Messages (sender_user_id, created_at_utc DESC);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Messages_unread' AND object_id = OBJECT_ID('dbo.Messages'))
                CREATE INDEX IX_Messages_unread ON Messages (conversation_id, sender_user_id, read_at_utc) WHERE read_at_utc IS NULL;
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            IF OBJECT_ID(N'dbo.ConversationReports', N'U') IS NULL
            BEGIN
                CREATE TABLE ConversationReports (
                    report_id            INT IDENTITY(1,1) NOT NULL,
                    conversation_id      INT               NOT NULL,
                    reported_by_user_id  INT               NOT NULL,
                    reason               NVARCHAR(500)     NOT NULL,
                    status               VARCHAR(20)       NOT NULL DEFAULT 'Open',
                    created_at_utc       DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT PK_ConversationReports PRIMARY KEY (report_id),
                    CONSTRAINT FK_ConversationReports_Conversation FOREIGN KEY (conversation_id)     REFERENCES Conversations (conversation_id),
                    CONSTRAINT FK_ConversationReports_Reporter     FOREIGN KEY (reported_by_user_id) REFERENCES AspNetUsers (Id),
                    CONSTRAINT CK_ConversationReports_status CHECK (status IN ('Open', 'Reviewed', 'Resolved'))
                );
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ConversationReports_status_created' AND object_id = OBJECT_ID('dbo.ConversationReports'))
                CREATE INDEX IX_ConversationReports_status_created ON ConversationReports (status, created_at_utc DESC);
            IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM SchemaScripts WHERE ScriptName = '007_create_notifications_and_messaging.sql')
                INSERT INTO SchemaScripts (ScriptName) VALUES ('007_create_notifications_and_messaging.sql');
            """,
            """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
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
                    CONSTRAINT CK_Locations_lat CHECK (latitude BETWEEN -90 AND 90),
                    CONSTRAINT CK_Locations_lng CHECK (longitude BETWEEN -180 AND 180)
                );
            END;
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
                    CONSTRAINT FK_JobDestinationSnapshots_Location FOREIGN KEY (location_id) REFERENCES Locations (location_id)
                );
            END;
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
                    CONSTRAINT FK_AdminAnnouncements_Location FOREIGN KEY (target_location_id) REFERENCES Locations (location_id)
                );
            END;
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
            IF OBJECT_ID(N'dbo.UserConsentLogs', N'U') IS NULL
            BEGIN
                CREATE TABLE UserConsentLogs (
                    consent_id      BIGINT IDENTITY(1,1) NOT NULL,
                    user_id         INT                  NOT NULL,
                    terms_version   VARCHAR(32)          NOT NULL,
                    consent_source  VARCHAR(40)          NOT NULL,
                    accepted_at_utc DATETIME2(3)         NOT NULL DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT PK_UserConsentLogs PRIMARY KEY (consent_id),
                    CONSTRAINT FK_UserConsentLogs_User FOREIGN KEY (user_id) REFERENCES AspNetUsers (Id)
                );
                CREATE INDEX IX_UserConsentLogs_user_accepted ON UserConsentLogs (user_id, accepted_at_utc DESC, consent_id DESC);
            END;
            """
        ];

        foreach (string batch in batches)
        {
            await connection.ExecuteAsync(new CommandDefinition(batch, cancellationToken: ct));
        }
    }
}
