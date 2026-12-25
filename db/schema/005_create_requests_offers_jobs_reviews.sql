-- 005_create_requests_offers_jobs_reviews.sql
-- Service requests, negotiation offers, jobs, job status history, reviews, and the provider statistics view.
-- Run ONCE after 004. Never edit after it has been run.
--
-- Workflow rules that are enforced in the C# code (not in the database) are listed in SCHEMA_OVERVIEW.md.
-- The database keeps only structural guarantees: keys, CHECKs, and unique filtered indexes.

SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE TABLE ServiceRequests (
    request_id           INT IDENTITY(1,1) NOT NULL,
    customer_user_id     INT               NOT NULL,
    provider_service_id  INT               NOT NULL,
    description          NVARCHAR(2000)    NOT NULL,
    location_label       NVARCHAR(250)     NULL,
    address_text         NVARCHAR(500)     NULL,
    latitude             DECIMAL(9,6)      NOT NULL,   -- location snapshot at request time
    longitude            DECIMAL(9,6)      NOT NULL,
    location_source      VARCHAR(10)       NOT NULL,   -- 'GPS' or 'Area'
    scheduled_start_utc  DATETIME2(0)      NULL,       -- customer's preferred window: both or neither
    scheduled_end_utc    DATETIME2(0)      NULL,
    budget_min           DECIMAL(12,2)     NULL,
    budget_max           DECIMAL(12,2)     NULL,
    status               VARCHAR(20)       NOT NULL DEFAULT 'Open',
    created_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    updated_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_ServiceRequests PRIMARY KEY (request_id),
    CONSTRAINT FK_ServiceRequests_Customer FOREIGN KEY (customer_user_id)    REFERENCES AspNetUsers (Id),
    CONSTRAINT FK_ServiceRequests_Service  FOREIGN KEY (provider_service_id) REFERENCES ProviderServices (provider_service_id),
    CONSTRAINT CK_ServiceRequests_lat    CHECK (latitude  BETWEEN -90  AND 90),
    CONSTRAINT CK_ServiceRequests_lng    CHECK (longitude BETWEEN -180 AND 180),
    CONSTRAINT CK_ServiceRequests_source CHECK (location_source IN ('GPS','Area')),
    CONSTRAINT CK_ServiceRequests_status CHECK (status IN ('Open','Negotiating','Accepted','Cancelled')),
    CONSTRAINT CK_ServiceRequests_sched  CHECK (
        (scheduled_start_utc IS NULL AND scheduled_end_utc IS NULL)
        OR (scheduled_start_utc IS NOT NULL AND scheduled_end_utc IS NOT NULL AND scheduled_end_utc > scheduled_start_utc)
    ),
    CONSTRAINT CK_ServiceRequests_budget CHECK (
        (budget_min IS NULL OR budget_min >= 0)
        AND (budget_max IS NULL OR budget_max >= 0)
        AND (budget_min IS NULL OR budget_max IS NULL OR budget_max >= budget_min)
    )
);
GO

CREATE INDEX IX_ServiceRequests_customer_created ON ServiceRequests (customer_user_id, created_at);
CREATE INDEX IX_ServiceRequests_service_status   ON ServiceRequests (provider_service_id, status);
GO

-- Turn-based negotiation: one live (Pending) offer per request.
-- The other party accepts, rejects, or counters (parent becomes 'Countered', a new Pending child is created).
-- The sender may withdraw. Offer terms are never edited; the agreed price/schedule is the accepted offer's.
CREATE TABLE RequestOffers (
    offer_id             INT IDENTITY(1,1) NOT NULL,
    request_id           INT               NOT NULL,
    offered_by_user_id   INT               NOT NULL,
    parent_offer_id      INT               NULL,
    price_amount         DECIMAL(12,2)     NOT NULL,
    proposed_start_utc   DATETIME2(0)      NOT NULL,
    proposed_end_utc     DATETIME2(0)      NOT NULL,
    scope_description    NVARCHAR(1000)    NOT NULL,
    status               VARCHAR(20)       NOT NULL DEFAULT 'Pending',
    resolved_by_user_id  INT               NULL,       -- who answered it; NULL while Pending
    resolved_at_utc      DATETIME2(3)      NULL,
    created_at           DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_RequestOffers PRIMARY KEY (offer_id),
    CONSTRAINT UQ_RequestOffers_request_offer UNIQUE (request_id, offer_id),   -- target of composite FKs
    CONSTRAINT FK_RequestOffers_Request  FOREIGN KEY (request_id)          REFERENCES ServiceRequests (request_id),
    CONSTRAINT FK_RequestOffers_User     FOREIGN KEY (offered_by_user_id)  REFERENCES AspNetUsers (Id),
    CONSTRAINT FK_RequestOffers_Resolver FOREIGN KEY (resolved_by_user_id) REFERENCES AspNetUsers (Id),
    -- A parent must be an offer of the SAME request (skipped automatically when parent_offer_id is NULL)
    CONSTRAINT FK_RequestOffers_Parent   FOREIGN KEY (request_id, parent_offer_id) REFERENCES RequestOffers (request_id, offer_id),
    CONSTRAINT CK_RequestOffers_not_own_parent CHECK (parent_offer_id IS NULL OR parent_offer_id <> offer_id),
    CONSTRAINT CK_RequestOffers_price    CHECK (price_amount >= 0),
    CONSTRAINT CK_RequestOffers_interval CHECK (proposed_end_utc > proposed_start_utc),
    CONSTRAINT CK_RequestOffers_status   CHECK (status IN ('Pending','Accepted','Rejected','Countered','Withdrawn')),
    CONSTRAINT CK_RequestOffers_resolution CHECK (
           (status = 'Pending' AND resolved_at_utc IS NULL AND resolved_by_user_id IS NULL)
        OR (status IN ('Accepted','Rejected','Countered')
            AND resolved_at_utc IS NOT NULL AND resolved_by_user_id IS NOT NULL AND resolved_by_user_id <> offered_by_user_id)
        OR (status = 'Withdrawn'
            AND resolved_at_utc IS NOT NULL AND resolved_by_user_id IS NOT NULL AND resolved_by_user_id = offered_by_user_id)
    )
);
GO

CREATE INDEX IX_RequestOffers_request_created ON RequestOffers (request_id, created_at);
CREATE INDEX IX_RequestOffers_offered_by      ON RequestOffers (offered_by_user_id);
CREATE INDEX IX_RequestOffers_resolved_by     ON RequestOffers (resolved_by_user_id);
GO

-- At most one live offer per request, at most one accepted offer per request,
-- and a counteroffer answers a given parent only once.
CREATE UNIQUE INDEX UX_RequestOffers_one_pending  ON RequestOffers (request_id)      WHERE status = 'Pending';
CREATE UNIQUE INDEX UX_RequestOffers_one_accepted ON RequestOffers (request_id)      WHERE status = 'Accepted';
CREATE UNIQUE INDEX UX_RequestOffers_one_child    ON RequestOffers (parent_offer_id) WHERE parent_offer_id IS NOT NULL;
GO

-- Lifecycle seen by the user: request Pending (Open/Negotiating) -> job Accepted -> InProgress -> Completed,
-- with Cancelled possible from Pending, Accepted and InProgress.
-- Price, scope and schedule are NOT copied here: they are read from the accepted offer.
CREATE TABLE Jobs (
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
    CONSTRAINT FK_Jobs_Request FOREIGN KEY (request_id) REFERENCES ServiceRequests (request_id),
    -- The accepted offer MUST belong to this job's request
    CONSTRAINT FK_Jobs_RequestOffer FOREIGN KEY (request_id, accepted_offer_id) REFERENCES RequestOffers (request_id, offer_id),
    CONSTRAINT FK_Jobs_CancelledBy FOREIGN KEY (cancelled_by_user_id) REFERENCES AspNetUsers (Id),
    CONSTRAINT CK_Jobs_status CHECK (status IN ('Accepted','InProgress','Completed','Cancelled')),
    CONSTRAINT CK_Jobs_completed CHECK (
        (status = 'Completed' AND completed_at_utc IS NOT NULL)
        OR (status <> 'Completed' AND completed_at_utc IS NULL)
    ),
    CONSTRAINT CK_Jobs_cancelled CHECK (
        (status = 'Cancelled' AND cancelled_at_utc IS NOT NULL AND cancelled_by_user_id IS NOT NULL)
        OR (status <> 'Cancelled' AND cancelled_at_utc IS NULL AND cancelled_by_user_id IS NULL AND cancellation_reason IS NULL)
    )
);
GO

CREATE INDEX IX_Jobs_status       ON Jobs (status);
CREATE INDEX IX_Jobs_cancelled_by ON Jobs (cancelled_by_user_id);
GO

-- Append-only log of every job status change (who changed it, from what, to what, when).
-- Rows are only ever INSERTED, in the same transaction as the status change. Never update or delete them.
CREATE TABLE JobStatusHistory (
    history_id          INT IDENTITY(1,1) NOT NULL,
    job_id              INT               NOT NULL,
    from_status         VARCHAR(20)       NULL,       -- NULL for the first row (job creation)
    to_status           VARCHAR(20)       NOT NULL,
    changed_by_user_id  INT               NOT NULL,
    changed_at_utc      DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    note                NVARCHAR(300)     NULL,
    CONSTRAINT PK_JobStatusHistory PRIMARY KEY (history_id),
    CONSTRAINT FK_JobStatusHistory_Job  FOREIGN KEY (job_id)             REFERENCES Jobs (job_id),
    CONSTRAINT FK_JobStatusHistory_User FOREIGN KEY (changed_by_user_id) REFERENCES AspNetUsers (Id),
    CONSTRAINT CK_JobStatusHistory_to   CHECK (to_status IN ('Accepted','InProgress','Completed','Cancelled')),
    CONSTRAINT CK_JobStatusHistory_from CHECK (from_status IS NULL OR from_status IN ('Accepted','InProgress','Completed','Cancelled')),
    CONSTRAINT CK_JobStatusHistory_diff CHECK (from_status IS NULL OR from_status <> to_status)
);
GO

CREATE INDEX IX_JobStatusHistory_job  ON JobStatusHistory (job_id, changed_at_utc);
CREATE INDEX IX_JobStatusHistory_user ON JobStatusHistory (changed_by_user_id);
GO

-- Database-level guarantee that history is append-only, whichever login the application uses.
-- (The one deliberate trigger in this schema. The owner can still DROP the table or the trigger,
--  which is why the app login must never be the owner: see "Before the app goes public".)
CREATE TRIGGER TR_JobStatusHistory_AppendOnly
ON JobStatusHistory
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    RAISERROR(N'JobStatusHistory is append-only: updates and deletes are not allowed.', 16, 1);
END;
GO

-- Customer -> provider review, one per job. The reviewer is the request's customer, so it is not stored.
-- Reviews are hidden by an admin, never deleted.
CREATE TABLE Reviews (
    review_id   INT IDENTITY(1,1) NOT NULL,
    job_id      INT               NOT NULL,
    rating      TINYINT           NOT NULL,
    comment     NVARCHAR(1000)    NULL,
    visibility  VARCHAR(10)       NOT NULL DEFAULT 'Visible',
    created_at  DATETIME2(3)      NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_Reviews PRIMARY KEY (review_id),
    CONSTRAINT UQ_Reviews_job UNIQUE (job_id),
    CONSTRAINT FK_Reviews_Job FOREIGN KEY (job_id) REFERENCES Jobs (job_id),
    CONSTRAINT CK_Reviews_rating CHECK (rating BETWEEN 1 AND 5),
    CONSTRAINT CK_Reviews_visibility CHECK (visibility IN ('Visible','Hidden'))
);
GO

-- Ranking inputs per provider, computed from real data: average rating (visible reviews only),
-- review count, and jobs completed through Availync.
CREATE VIEW vw_ProviderStats AS
SELECT
    pp.user_id                      AS provider_user_id,
    rv.rating_avg                   AS rating_avg,
    ISNULL(rv.review_count, 0)      AS review_count,
    ISNULL(cj.completed_jobs, 0)    AS completed_jobs
FROM ProviderProfiles pp
LEFT JOIN (
    SELECT ps.provider_user_id,
           CAST(AVG(CAST(rev.rating AS DECIMAL(5,2))) AS DECIMAL(3,2)) AS rating_avg,
           COUNT(*) AS review_count
    FROM Reviews rev
    JOIN Jobs j             ON j.job_id = rev.job_id
    JOIN ServiceRequests r  ON r.request_id = j.request_id
    JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
    WHERE rev.visibility = 'Visible'
    GROUP BY ps.provider_user_id
) rv ON rv.provider_user_id = pp.user_id
LEFT JOIN (
    SELECT ps.provider_user_id, COUNT(*) AS completed_jobs
    FROM Jobs j
    JOIN ServiceRequests r  ON r.request_id = j.request_id
    JOIN ProviderServices ps ON ps.provider_service_id = r.provider_service_id
    WHERE j.status = 'Completed'
    GROUP BY ps.provider_user_id
) cj ON cj.provider_user_id = pp.user_id;
GO

-- Record this script ONLY if everything it creates exists. SSMS keeps running after an error,
-- so an unconditional INSERT here could record a script that only half ran.
IF OBJECT_ID(N'dbo.ServiceRequests', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.RequestOffers', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Jobs', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.JobStatusHistory', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Reviews', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceRequests_customer_created' AND object_id = OBJECT_ID(N'dbo.ServiceRequests'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ServiceRequests_service_status' AND object_id = OBJECT_ID(N'dbo.ServiceRequests'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RequestOffers_request_created' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RequestOffers_offered_by' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RequestOffers_resolved_by' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_pending' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_accepted' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RequestOffers_one_child' AND object_id = OBJECT_ID(N'dbo.RequestOffers'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_status' AND object_id = OBJECT_ID(N'dbo.Jobs'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_cancelled_by' AND object_id = OBJECT_ID(N'dbo.Jobs'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobStatusHistory_job' AND object_id = OBJECT_ID(N'dbo.JobStatusHistory'))
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobStatusHistory_user' AND object_id = OBJECT_ID(N'dbo.JobStatusHistory'))
   AND OBJECT_ID(N'dbo.vw_ProviderStats', N'V') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_JobStatusHistory_AppendOnly')
    INSERT INTO SchemaScripts (ScriptName) VALUES ('005_create_requests_offers_jobs_reviews.sql');
ELSE
    RAISERROR(N'005_create_requests_offers_jobs_reviews.sql did NOT complete. It was NOT recorded in SchemaScripts. Read the red errors above, clean up the partly created objects, and run it again.', 16, 1);
GO
