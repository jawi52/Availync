-- 014_complete_schema005_and_tracking.sql
-- Forward-only repair for databases where 005 partially created marketplace tables
-- before Azure SQL rejected its filtered indexes due to session SET options.

SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.RequestOffers', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_pending' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
        CREATE UNIQUE INDEX UX_RequestOffers_one_pending ON dbo.RequestOffers (request_id) WHERE status = 'Pending';

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_accepted' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
        CREATE UNIQUE INDEX UX_RequestOffers_one_accepted ON dbo.RequestOffers (request_id) WHERE status = 'Accepted';

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_child' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
        CREATE UNIQUE INDEX UX_RequestOffers_one_child ON dbo.RequestOffers (parent_offer_id) WHERE parent_offer_id IS NOT NULL;
END;
GO

IF OBJECT_ID(N'dbo.Jobs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Jobs (
        job_id               INT IDENTITY(1,1) NOT NULL,
        request_id           INT               NOT NULL,
        accepted_offer_id    INT               NOT NULL,
        status               VARCHAR(20)       NOT NULL DEFAULT 'Accepted',
        created_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        updated_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        started_at_utc       DATETIME2(3)      NULL,
        completed_at_utc     DATETIME2(3)      NULL,
        cancelled_at_utc     DATETIME2(3)      NULL,
        cancelled_by_user_id INT               NULL,
        cancellation_reason  NVARCHAR(300)     NULL,
        CONSTRAINT PK_Jobs PRIMARY KEY (job_id),
        CONSTRAINT UQ_Jobs_request UNIQUE (request_id),
        CONSTRAINT UQ_Jobs_accepted_offer UNIQUE (accepted_offer_id),
        CONSTRAINT FK_Jobs_Request FOREIGN KEY (request_id) REFERENCES dbo.ServiceRequests (request_id),
        CONSTRAINT FK_Jobs_RequestOffer FOREIGN KEY (request_id, accepted_offer_id) REFERENCES dbo.RequestOffers (request_id, offer_id),
        CONSTRAINT FK_Jobs_CancelledBy FOREIGN KEY (cancelled_by_user_id) REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT CK_Jobs_status CHECK (status IN ('Accepted','InProgress','Completed','Cancelled')),
        CONSTRAINT CK_Jobs_completed CHECK ((status='Completed' AND completed_at_utc IS NOT NULL) OR (status<>'Completed' AND completed_at_utc IS NULL)),
        CONSTRAINT CK_Jobs_cancelled CHECK ((status='Cancelled' AND cancelled_at_utc IS NOT NULL AND cancelled_by_user_id IS NOT NULL) OR (status<> 'Cancelled' AND cancelled_at_utc IS NULL AND cancelled_by_user_id IS NULL AND cancellation_reason IS NULL))
    );
END;
GO

IF OBJECT_ID(N'dbo.JobStatusHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.JobStatusHistory (
        history_id          INT IDENTITY(1,1) NOT NULL,
        job_id              INT               NOT NULL,
        from_status         VARCHAR(20)       NULL,
        to_status           VARCHAR(20)       NOT NULL,
        changed_by_user_id  INT               NOT NULL,
        changed_at_utc      DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        note                NVARCHAR(300)     NULL,
        CONSTRAINT PK_JobStatusHistory PRIMARY KEY (history_id),
        CONSTRAINT FK_JobStatusHistory_Job FOREIGN KEY (job_id) REFERENCES dbo.Jobs (job_id),
        CONSTRAINT FK_JobStatusHistory_User FOREIGN KEY (changed_by_user_id) REFERENCES dbo.AspNetUsers (Id),
        CONSTRAINT CK_JobStatusHistory_to CHECK (to_status IN ('Accepted','InProgress','Completed','Cancelled')),
        CONSTRAINT CK_JobStatusHistory_from CHECK (from_status IS NULL OR from_status IN ('Accepted','InProgress','Completed','Cancelled')),
        CONSTRAINT CK_JobStatusHistory_diff CHECK (from_status IS NULL OR from_status <> to_status)
    );
END;
GO

IF OBJECT_ID(N'dbo.Reviews', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Reviews (
        review_id   INT IDENTITY(1,1) NOT NULL,
        job_id      INT               NOT NULL,
        rating      TINYINT           NOT NULL,
        comment     NVARCHAR(1000)    NULL,
        visibility  VARCHAR(10)       NOT NULL DEFAULT 'Visible',
        created_at  DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_Reviews PRIMARY KEY (review_id),
        CONSTRAINT UQ_Reviews_job UNIQUE (job_id),
        CONSTRAINT FK_Reviews_Job FOREIGN KEY (job_id) REFERENCES dbo.Jobs (job_id),
        CONSTRAINT CK_Reviews_rating CHECK (rating BETWEEN 1 AND 5),
        CONSTRAINT CK_Reviews_visibility CHECK (visibility IN ('Visible','Hidden'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_status' AND object_id = OBJECT_ID(N'dbo.Jobs'))
    CREATE INDEX IX_Jobs_status ON dbo.Jobs (status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_cancelled_by' AND object_id = OBJECT_ID(N'dbo.Jobs'))
    CREATE INDEX IX_Jobs_cancelled_by ON dbo.Jobs (cancelled_by_user_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobStatusHistory_job' AND object_id = OBJECT_ID(N'dbo.JobStatusHistory'))
    CREATE INDEX IX_JobStatusHistory_job ON dbo.JobStatusHistory (job_id, changed_at_utc);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobStatusHistory_user' AND object_id = OBJECT_ID(N'dbo.JobStatusHistory'))
    CREATE INDEX IX_JobStatusHistory_user ON dbo.JobStatusHistory (changed_by_user_id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_JobStatusHistory_AppendOnly')
    EXEC(N'
    CREATE TRIGGER dbo.TR_JobStatusHistory_AppendOnly
    ON dbo.JobStatusHistory
    INSTEAD OF UPDATE, DELETE
    AS
    BEGIN
        SET NOCOUNT ON;
        RAISERROR(N''JobStatusHistory is append-only: updates and deletes are not allowed.'', 16, 1);
    END;');
GO

IF OBJECT_ID(N'dbo.vw_ProviderStats', N'V') IS NULL
    EXEC(N'
    CREATE VIEW dbo.vw_ProviderStats AS
    SELECT pp.user_id AS provider_user_id, rv.rating_avg AS rating_avg,
           ISNULL(rv.review_count, 0) AS review_count,
           ISNULL(cj.completed_jobs, 0) AS completed_jobs
    FROM dbo.ProviderProfiles pp
    LEFT JOIN (
        SELECT ps.provider_user_id, CAST(AVG(CAST(rev.rating AS DECIMAL(5,2))) AS DECIMAL(3,2)) AS rating_avg, COUNT(*) AS review_count
        FROM dbo.Reviews rev
        JOIN dbo.Jobs j ON j.job_id = rev.job_id
        JOIN dbo.ServiceRequests r ON r.request_id = j.request_id
        JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
        WHERE rev.visibility = ''Visible''
        GROUP BY ps.provider_user_id
    ) rv ON rv.provider_user_id = pp.user_id
    LEFT JOIN (
        SELECT ps.provider_user_id, COUNT(*) AS completed_jobs
        FROM dbo.Jobs j
        JOIN dbo.ServiceRequests r ON r.request_id = j.request_id
        JOIN dbo.ProviderServices ps ON ps.provider_service_id = r.provider_service_id
        WHERE j.status = ''Completed''
        GROUP BY ps.provider_user_id
    ) cj ON cj.provider_user_id = pp.user_id;');
GO

IF OBJECT_ID(N'dbo.SchemaScripts', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'005_create_requests_offers_jobs_reviews.sql')
        INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'005_create_requests_offers_jobs_reviews.sql');
    IF NOT EXISTS (SELECT 1 FROM dbo.SchemaScripts WHERE ScriptName = N'014_complete_schema005_and_tracking.sql')
        INSERT INTO dbo.SchemaScripts (ScriptName) VALUES (N'014_complete_schema005_and_tracking.sql');
END;
GO
