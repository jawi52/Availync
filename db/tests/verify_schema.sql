-- verify_schema.sql
-- Run AFTER scripts 000 to 015 on a TEST database (never first on the shared Azure database).
-- Part A checks scripts 000–006 structure; Part A2 checks scripts 007–015 structure.
-- Part B proves 000–006 constraints really reject bad data; Part B2 proves 007–015 behaviour.
-- All test data is created inside transactions and ROLLED BACK at the end, so nothing is kept.
-- Result: the last two result sets. Every row must say PASS.
-- Part B assumes the standard Identity columns on AspNetUsers plus our custom ones.
SET NOCOUNT ON;
SET XACT_ABORT OFF;

DECLARE @results TABLE (id INT IDENTITY(1,1), test NVARCHAR(200), outcome VARCHAR(4), detail NVARCHAR(400));

-- ========== PART A: structure ==========
DECLARE @tables TABLE (name SYSNAME);
INSERT INTO @tables (name) VALUES
    (N'Areas'),
    (N'ProviderProfiles'),
    (N'ServiceCategories'),
    (N'Skills'),
    (N'CategorySkills'),
    (N'ProviderServices'),
    (N'ProviderServiceSkills'),
    (N'ProviderAvailabilityRules'),
    (N'ProviderAvailabilityExceptions'),
    (N'PortfolioItems'),
    (N'ServiceRequests'),
    (N'RequestOffers'),
    (N'Jobs'),
    (N'JobStatusHistory'),
    (N'Reviews');

INSERT INTO @results (test, outcome, detail)
SELECT N'Table exists: ' + t.name,
       CASE WHEN OBJECT_ID(N'dbo.' + t.name, N'U') IS NOT NULL THEN 'PASS' ELSE 'FAIL' END, NULL
FROM @tables t;

DECLARE @idx TABLE (name SYSNAME);
INSERT INTO @idx (name) VALUES
    (N'UX_ProviderAvailRules_unique'),
    (N'UX_ProviderAvailExc_unique'),
    (N'UX_RequestOffers_one_pending'),
    (N'UX_RequestOffers_one_accepted'),
    (N'UX_RequestOffers_one_child');
INSERT INTO @results (test, outcome, detail)
SELECT N'Unique index exists: ' + i.name,
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = i.name) THEN 'PASS' ELSE 'FAIL' END, NULL
FROM @idx i;

DECLARE @fk INT = (SELECT COUNT(*) FROM sys.foreign_keys f
                   JOIN sys.tables t ON t.object_id = f.parent_object_id
                   JOIN @tables x ON x.name = t.name);
INSERT INTO @results (test, outcome, detail) VALUES
    (N'Foreign key count (000-006 tables + 015 RequestOffers FK)', CASE WHEN @fk = 25 THEN 'PASS' ELSE 'FAIL' END,
     N'found ' + CAST(@fk AS NVARCHAR(10)) + N', expected 25');

DECLARE @ck INT = (SELECT COUNT(*) FROM sys.check_constraints c
                   JOIN sys.tables t ON t.object_id = c.parent_object_id
                   JOIN @tables x ON x.name = t.name);
INSERT INTO @results (test, outcome, detail) VALUES
    (N'Check constraint count (000-006 tables + 015 RequestOffers CK)', CASE WHEN @ck = 33 THEN 'PASS' ELSE 'FAIL' END,
     N'found ' + CAST(@ck AS NVARCHAR(10)) + N', expected 33');

DECLARE @fkUsers INT = (SELECT COUNT(*) FROM sys.foreign_keys f
                        JOIN sys.tables t ON t.object_id = f.parent_object_id
                        JOIN @tables x ON x.name = t.name
                        WHERE f.referenced_object_id = OBJECT_ID(N'dbo.AspNetUsers'));
INSERT INTO @results (test, outcome, detail) VALUES
    (N'Marketplace foreign keys pointing to AspNetUsers', CASE WHEN @fkUsers = 6 THEN 'PASS' ELSE 'FAIL' END,
     N'found ' + CAST(@fkUsers AS NVARCHAR(10)) + N', expected 6');

INSERT INTO @results (test, outcome, detail)
SELECT N'No legacy Users table', CASE WHEN OBJECT_ID(N'dbo.Users', N'U') IS NULL THEN 'PASS' ELSE 'FAIL' END, NULL;
INSERT INTO @results (test, outcome, detail)
SELECT N'View vw_ProviderStats exists', CASE WHEN OBJECT_ID(N'dbo.vw_ProviderStats', N'V') IS NOT NULL THEN 'PASS' ELSE 'FAIL' END, NULL;
INSERT INTO @results (test, outcome, detail)
SELECT N'Append-only trigger exists', CASE WHEN EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'TR_JobStatusHistory_AppendOnly') THEN 'PASS' ELSE 'FAIL' END, NULL;
INSERT INTO @results (test, outcome, detail)
SELECT N'AspNetUsers.Id is an int identity', CASE WHEN EXISTS (SELECT 1 FROM sys.columns c JOIN sys.types ty ON ty.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(N'dbo.AspNetUsers') AND c.name = N'Id' AND ty.name = N'int' AND c.is_identity = 1) THEN 'PASS' ELSE 'FAIL' END, NULL;
INSERT INTO @results (test, outcome, detail)
SELECT N'AspNetUsers has the custom columns', CASE WHEN (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.AspNetUsers') AND name IN (N'DisplayName', N'AvatarUrl', N'IsActive', N'CreatedAtUtc', N'TermsAcceptedAtUtc')) = 5 THEN 'PASS' ELSE 'FAIL' END, NULL;
INSERT INTO @results (test, outcome, detail)
SELECT N'EF migration history has InitialIdentity', CASE WHEN OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId LIKE N'%InitialIdentity') THEN 'PASS' ELSE 'FAIL' END, NULL;

DECLARE @tracked INT = (SELECT COUNT(*) FROM SchemaScripts WHERE ScriptName LIKE N'00[0-6]%');
INSERT INTO @results (test, outcome, detail) VALUES
    (N'SchemaScripts has records for scripts 000 to 006', CASE WHEN @tracked = 7 THEN 'PASS' ELSE 'FAIL' END,
     N'found ' + CAST(@tracked AS NVARCHAR(10)) + N', expected 7');

-- ========== PART A2: structure for scripts 007 to 015 ==========
DECLARE @tablesExt TABLE (name SYSNAME);
INSERT INTO @tablesExt (name) VALUES
    (N'Notifications'),
    (N'NotificationPreferences'),
    (N'NotificationOutbox'),
    (N'Conversations'),
    (N'Messages'),
    (N'ConversationReports'),
    (N'LocationImportBatches'),
    (N'Locations'),
    (N'LocationAlternateNames'),
    (N'JobDestinationSnapshots'),
    (N'AdminAnnouncements'),
    (N'AdminAnnouncementDeliveries'),
    (N'AdminAuditLogs'),
    (N'UserConsentLogs'),
    (N'AiUsageLedger'),
    (N'AuthOtpCodes'),
    (N'AdminAiRuntimeSettings'),
    (N'ServiceInspections'),
    (N'InspectionStatusHistory');

INSERT INTO @results (test, outcome, detail)
SELECT N'Table exists (007-015): ' + t.name,
       CASE WHEN OBJECT_ID(N'dbo.' + t.name, N'U') IS NOT NULL THEN 'PASS' ELSE 'FAIL' END, NULL
FROM @tablesExt t;

DECLARE @idxExt TABLE (name SYSNAME);
INSERT INTO @idxExt (name) VALUES
    (N'UX_Notifications_recipient_dedupe'),
    (N'UX_Conversations_job'),
    (N'UX_Locations_osm'),
    (N'UX_Locations_parent_type_name'),
    (N'UX_ServiceInspections_one_active_per_request'),
    (N'UX_ServiceInspections_one_completed_per_request'),
    (N'UX_RequestOffers_one_live_final_offer_per_inspection');

INSERT INTO @results (test, outcome, detail)
SELECT N'Unique index exists (007-015): ' + i.name,
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = i.name) THEN 'PASS' ELSE 'FAIL' END, NULL
FROM @idxExt i;

INSERT INTO @results (test, outcome, detail)
SELECT N'FK_RequestOffers_SourceInspection exists',
       CASE WHEN EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_RequestOffers_SourceInspection') THEN 'PASS' ELSE 'FAIL' END, NULL;

INSERT INTO @results (test, outcome, detail)
SELECT N'CK_RequestOffers_inspection_credit exists',
       CASE WHEN EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_RequestOffers_inspection_credit') THEN 'PASS' ELSE 'FAIL' END, NULL;

INSERT INTO @results (test, outcome, detail)
SELECT N'CK_Notifications_entity allows Inspection',
       CASE WHEN EXISTS (
           SELECT 1 FROM sys.check_constraints
           WHERE name = N'CK_Notifications_entity'
             AND parent_object_id = OBJECT_ID(N'dbo.Notifications')
             AND definition LIKE N'%Inspection%'
       ) THEN 'PASS' ELSE 'FAIL' END, NULL;

INSERT INTO @results (test, outcome, detail)
SELECT N'Trigger TR_InspectionStatusHistory_AppendOnly exists and is enabled',
       CASE WHEN EXISTS (
           SELECT 1 FROM sys.triggers
           WHERE name = N'TR_InspectionStatusHistory_AppendOnly' AND is_disabled = 0
       ) THEN 'PASS' ELSE 'FAIL' END, NULL;

INSERT INTO @results (test, outcome, detail)
SELECT N'Trigger TR_JobStatusHistory_AppendOnly is enabled',
       CASE WHEN EXISTS (
           SELECT 1 FROM sys.triggers
           WHERE name = N'TR_JobStatusHistory_AppendOnly' AND is_disabled = 0
       ) THEN 'PASS' ELSE 'FAIL' END, NULL;

INSERT INTO @results (test, outcome, detail)
SELECT N'SchemaScripts tracks 015_create_service_inspections.sql',
       CASE WHEN EXISTS (SELECT 1 FROM SchemaScripts WHERE ScriptName = N'015_create_service_inspections.sql') THEN 'PASS' ELSE 'FAIL' END, NULL;

-- ========== PART B: behaviour (rolled back at the end) ==========
BEGIN TRANSACTION;

INSERT INTO AspNetUsers (UserName, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                         AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
VALUES (N'verify-customer', 1, 0, 0, 1, 0, N'Verify Customer', 1, SYSUTCDATETIME()),
       (N'verify-provider', 1, 0, 0, 1, 0, N'Verify Provider', 1, SYSUTCDATETIME());
DECLARE @cust INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-customer');
DECLARE @prov INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-provider');

INSERT INTO ServiceCategories (name, slug) VALUES (N'Verify Category 1', 'verify-category-1');
DECLARE @cat1 INT = SCOPE_IDENTITY();
INSERT INTO ServiceCategories (name, slug) VALUES (N'Verify Category 2', 'verify-category-2');
DECLARE @cat2 INT = SCOPE_IDENTITY();

INSERT INTO ProviderProfiles (user_id, latitude, longitude, service_radius_km, profile_status)
VALUES (@prov, 31.5, 74.3, 10, 'Active');

INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount)
VALUES (@prov, @cat1, N'Verify listing', 'Fixed', 1000);
DECLARE @svc INT = SCOPE_IDENTITY();

INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source)
VALUES (@cust, @svc, N'verify request 1', 31.5, 74.3, 'GPS');
DECLARE @r1 INT = SCOPE_IDENTITY();
INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source)
VALUES (@cust, @svc, N'verify request 2', 31.5, 74.3, 'GPS');
DECLARE @r2 INT = SCOPE_IDENTITY();

INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description)
VALUES (@r1, @prov, 1000, '2030-01-01T10:00:00', '2030-01-01T11:00:00', N'verify offer 1');
DECLARE @o1 INT = SCOPE_IDENTITY();
INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description)
VALUES (@r2, @prov, 1000, '2030-01-01T10:00:00', '2030-01-01T11:00:00', N'verify offer 2');
DECLARE @o2 INT = SCOPE_IDENTITY();
DECLARE @job INT;

-- ----- negotiation -----
BEGIN TRY
    INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description) VALUES (@r1, @cust, 900, '2030-01-01T10:00:00', '2030-01-01T11:00:00', N'duplicate pending');
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second Pending offer on one request is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second Pending offer on one request is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UX_RequestOffers_one_pending%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO RequestOffers (request_id, offered_by_user_id, parent_offer_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description, status, resolved_by_user_id, resolved_at_utc) VALUES (@r2, @cust, @o1, 900, '2030-01-01T10:00:00', '2030-01-01T11:00:00', N'cross-request parent', 'Rejected', @prov, SYSUTCDATETIME());
    INSERT INTO @results (test, outcome, detail) VALUES (N'Counteroffer whose parent belongs to another request is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Counteroffer whose parent belongs to another request is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%FK_RequestOffers_Parent%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO Jobs (request_id, accepted_offer_id) VALUES (@r1, @o2);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Job using an offer from another request is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Job using an offer from another request is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%FK_Jobs_RequestOffer%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
-- ----- accepting an offer and creating a job -----
BEGIN TRY
    UPDATE RequestOffers SET status = 'Accepted', resolved_by_user_id = @cust, resolved_at_utc = SYSUTCDATETIME() WHERE offer_id = @o1;
    INSERT INTO Jobs (request_id, accepted_offer_id) VALUES (@r1, @o1);
    SET @job = SCOPE_IDENTITY();
    INSERT INTO @results (test, outcome, detail) VALUES (N'Accept offer, create job (valid path succeeds)', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Accept offer, create job (valid path succeeds)', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id) VALUES (@job, NULL, 'Accepted', @cust);
    INSERT INTO @results (test, outcome, detail) VALUES (N'First history row (NULL to Accepted) succeeds', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'First history row (NULL to Accepted) succeeds', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO Jobs (request_id, accepted_offer_id) VALUES (@r1, @o1);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second job for the same request is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second job for the same request is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UQ_Jobs_%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    UPDATE Jobs SET status = 'Completed' WHERE job_id = @job;
    INSERT INTO @results (test, outcome, detail) VALUES (N'Completed job without a completion time is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Completed job without a completion time is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%CK_Jobs_completed%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
-- ----- listings and pricing -----
BEGIN TRY
    INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount) VALUES (@prov, @cat1, N'duplicate listing', 'Fixed', 500);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second listing in the same category is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second listing in the same category is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UQ_ProviderServices_provider_category%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount) VALUES (@prov, @cat2, N'no price', 'Fixed', NULL);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Fixed price listing without a price is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Fixed price listing without a price is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%CK_ProviderServices_price%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
-- ----- reviews -----
BEGIN TRY
    INSERT INTO Reviews (job_id, rating) VALUES (@job, 6);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Rating of 6 is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Rating of 6 is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%CK_Reviews_rating%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO Reviews (job_id, rating) VALUES (@job, 5);
    INSERT INTO @results (test, outcome, detail) VALUES (N'First review for a job succeeds', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'First review for a job succeeds', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO Reviews (job_id, rating) VALUES (@job, 4);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second review for the same job is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second review for the same job is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UQ_Reviews_job%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
-- ----- availability -----
BEGIN TRY
    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute) VALUES (@prov, 1, 480, 720);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Weekly rule 08:00-12:00 succeeds', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Weekly rule 08:00-12:00 succeeds', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute) VALUES (@prov, 1, 480, 720);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exact duplicate weekly rule is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exact duplicate weekly rule is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UX_ProviderAvailRules_unique%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute) VALUES (@prov, 1, 600, 900);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Overlapping weekly rule 10:00-15:00 is allowed by design (union semantics)', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Overlapping weekly rule 10:00-15:00 is allowed by design (union semantics)', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute) VALUES (@prov, 2, 600, 1500);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Weekly rule ending after 24:00 is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Weekly rule ending after 24:00 is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%CK_ProviderAvailRules_time%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderAvailabilityExceptions (provider_user_id, starts_at_utc, ends_at_utc, is_available) VALUES (@prov, '2030-01-02T00:00:00', '2030-01-03T00:00:00', 0);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exception succeeds', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exception succeeds', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;
BEGIN TRY
    INSERT INTO ProviderAvailabilityExceptions (provider_user_id, starts_at_utc, ends_at_utc, is_available) VALUES (@prov, '2030-01-02T00:00:00', '2030-01-03T00:00:00', 0);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exact duplicate exception is rejected', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Exact duplicate exception is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UX_ProviderAvailExc_unique%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;
-- ----- append-only history (last, because trigger errors are the most disruptive) -----
BEGIN TRY
    UPDATE JobStatusHistory SET note = N'tampered' WHERE job_id = @job;
    INSERT INTO @results (test, outcome, detail) VALUES (N'UPDATE on JobStatusHistory is blocked', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'UPDATE on JobStatusHistory is blocked',
        CASE WHEN ERROR_MESSAGE() LIKE N'%append-only%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

-- Trigger THROW dooms the active transaction (XACT_STATE = -1). Roll it back to reset state.
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;

-- Fresh transaction to test DELETE
BEGIN TRANSACTION;
INSERT INTO AspNetUsers (UserName, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                         AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
VALUES (N'verify-cust-del', 1, 0, 0, 1, 0, N'Verify Customer Del', 1, SYSUTCDATETIME()),
       (N'verify-prov-del', 1, 0, 0, 1, 0, N'Verify Provider Del', 1, SYSUTCDATETIME());
DECLARE @cDel INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-cust-del');
DECLARE @pDel INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-prov-del');

INSERT INTO ServiceCategories (name, slug) VALUES (N'Verify Cat Del', 'verify-cat-del');
DECLARE @catDel INT = SCOPE_IDENTITY();

INSERT INTO ProviderProfiles (user_id, latitude, longitude, service_radius_km, profile_status)
VALUES (@pDel, 31.5, 74.3, 10, 'Active');

INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount)
VALUES (@pDel, @catDel, N'Verify listing del', 'Fixed', 1000);
DECLARE @svcDel INT = SCOPE_IDENTITY();

INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source)
VALUES (@cDel, @svcDel, N'verify req del', 31.5, 74.3, 'GPS');
DECLARE @rDel INT = SCOPE_IDENTITY();

INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description, status, resolved_by_user_id, resolved_at_utc)
VALUES (@rDel, @pDel, 1000, '2030-01-01T10:00:00', '2030-01-01T11:00:00', N'verify offer del', 'Accepted', @cDel, SYSUTCDATETIME());
DECLARE @oDel INT = SCOPE_IDENTITY();

INSERT INTO Jobs (request_id, accepted_offer_id) VALUES (@rDel, @oDel);
DECLARE @jobDel INT = SCOPE_IDENTITY();

INSERT INTO JobStatusHistory (job_id, from_status, to_status, changed_by_user_id) VALUES (@jobDel, NULL, 'Accepted', @cDel);

BEGIN TRY
    DELETE FROM JobStatusHistory WHERE job_id = @jobDel;
    INSERT INTO @results (test, outcome, detail) VALUES (N'DELETE on JobStatusHistory is blocked', 'FAIL', N'No error was raised, but one was expected');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'DELETE on JobStatusHistory is blocked',
        CASE WHEN ERROR_MESSAGE() LIKE N'%append-only%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

-- ========== PART B2: behaviour for 007-015 (inspections, notifications, credits) ==========
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;

BEGIN TRANSACTION;
INSERT INTO AspNetUsers (UserName, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                         AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
VALUES (N'verify-insp-cust', 1, 0, 0, 1, 0, N'Verify Insp Customer', 1, SYSUTCDATETIME()),
       (N'verify-insp-prov', 1, 0, 0, 1, 0, N'Verify Insp Provider', 1, SYSUTCDATETIME());
DECLARE @ic INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-insp-cust');
DECLARE @ip INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-insp-prov');

INSERT INTO ServiceCategories (name, slug) VALUES (N'Verify Insp Cat', 'verify-insp-cat');
DECLARE @icat INT = SCOPE_IDENTITY();
INSERT INTO ProviderProfiles (user_id, latitude, longitude, service_radius_km, profile_status)
VALUES (@ip, 31.5, 74.3, 10, 'Active');
INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount)
VALUES (@ip, @icat, N'Verify insp listing', 'Fixed', 1000);
DECLARE @isvc INT = SCOPE_IDENTITY();
INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source)
VALUES (@ic, @isvc, N'verify insp req', 31.5, 74.3, 'GPS');
DECLARE @ireq INT = SCOPE_IDENTITY();

DECLARE @insp INT;
BEGIN TRY
    INSERT INTO ServiceInspections (request_id, provider_user_id, customer_user_id, fee_amount, proposed_start_utc, proposed_end_utc, scope_description, status)
    VALUES (@ireq, @ip, @ic, 1000, '2030-02-01T10:00:00', '2030-02-01T11:00:00', N'Inspect AC', 'Pending');
    SET @insp = SCOPE_IDENTITY();
    INSERT INTO InspectionStatusHistory (inspection_id, from_status, to_status, changed_by_user_id)
    VALUES (@insp, NULL, 'Pending', @ip);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Valid ServiceInspections and history insert succeeds', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Valid ServiceInspections and history insert succeeds', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;

BEGIN TRY
    INSERT INTO ServiceInspections (request_id, provider_user_id, customer_user_id, fee_amount, proposed_start_utc, proposed_end_utc, scope_description, status)
    VALUES (@ireq, @ip, @ic, 1200, '2030-02-02T10:00:00', '2030-02-02T11:00:00', N'Duplicate active', 'Pending');
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second active inspection on same request is rejected', 'FAIL', N'No error was raised');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Second active inspection on same request is rejected',
        CASE WHEN ERROR_MESSAGE() LIKE N'%UX_ServiceInspections_one_active_per_request%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

BEGIN TRY
    INSERT INTO Notifications (recipient_user_id, event_type, title, description, related_entity_type, related_entity_id)
    VALUES (@ic, N'InspectionProposed', N'Inspection proposed', N'Provider proposed inspection', N'Inspection', @insp);
    INSERT INTO @results (test, outcome, detail) VALUES (N'Notifications accepts related_entity_type = Inspection', 'PASS', NULL);
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'Notifications accepts related_entity_type = Inspection', 'FAIL', LEFT(ERROR_MESSAGE(), 300));
END CATCH;

BEGIN TRY
    INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description, source_inspection_id, credit_inspection_fee, inspection_credit_amount)
    VALUES (@ireq, @ip, 4000, '2030-02-03T10:00:00', '2030-02-03T12:00:00', N'Bad credit flag', @insp, 0, 500);
    INSERT INTO @results (test, outcome, detail) VALUES (N'RequestOffers rejects nonzero credit when flag is 0', 'FAIL', N'No error was raised');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'RequestOffers rejects nonzero credit when flag is 0',
        CASE WHEN ERROR_MESSAGE() LIKE N'%CK_RequestOffers_inspection_credit%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

BEGIN TRY
    UPDATE InspectionStatusHistory SET note = N'tampered' WHERE inspection_id = @insp;
    INSERT INTO @results (test, outcome, detail) VALUES (N'UPDATE on InspectionStatusHistory is blocked', 'FAIL', N'No error was raised');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'UPDATE on InspectionStatusHistory is blocked',
        CASE WHEN ERROR_MESSAGE() LIKE N'%append-only%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;

BEGIN TRANSACTION;
INSERT INTO AspNetUsers (UserName, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                         AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
VALUES (N'verify-insp-cust-d', 1, 0, 0, 1, 0, N'Verify Insp Customer Del', 1, SYSUTCDATETIME()),
       (N'verify-insp-prov-d', 1, 0, 0, 1, 0, N'Verify Insp Provider Del', 1, SYSUTCDATETIME());
DECLARE @icd INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-insp-cust-d');
DECLARE @ipd INT = (SELECT Id FROM AspNetUsers WHERE UserName = N'verify-insp-prov-d');

INSERT INTO ServiceCategories (name, slug) VALUES (N'Verify Insp Cat Del', 'verify-insp-cat-del');
DECLARE @icatd INT = SCOPE_IDENTITY();
INSERT INTO ProviderProfiles (user_id, latitude, longitude, service_radius_km, profile_status)
VALUES (@ipd, 31.5, 74.3, 10, 'Active');
INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount)
VALUES (@ipd, @icatd, N'Verify insp listing del', 'Fixed', 1000);
DECLARE @isvcd INT = SCOPE_IDENTITY();
INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, latitude, longitude, location_source)
VALUES (@icd, @isvcd, N'verify insp req del', 31.5, 74.3, 'GPS');
DECLARE @ireqd INT = SCOPE_IDENTITY();
INSERT INTO ServiceInspections (request_id, provider_user_id, customer_user_id, fee_amount, proposed_start_utc, proposed_end_utc, scope_description, status)
VALUES (@ireqd, @ipd, @icd, 1000, '2030-02-01T10:00:00', '2030-02-01T11:00:00', N'Inspect AC del', 'Pending');
DECLARE @inspd INT = SCOPE_IDENTITY();
INSERT INTO InspectionStatusHistory (inspection_id, from_status, to_status, changed_by_user_id)
VALUES (@inspd, NULL, 'Pending', @ipd);

BEGIN TRY
    DELETE FROM InspectionStatusHistory WHERE inspection_id = @inspd;
    INSERT INTO @results (test, outcome, detail) VALUES (N'DELETE on InspectionStatusHistory is blocked', 'FAIL', N'No error was raised');
END TRY
BEGIN CATCH
    INSERT INTO @results (test, outcome, detail) VALUES (N'DELETE on InspectionStatusHistory is blocked',
        CASE WHEN ERROR_MESSAGE() LIKE N'%append-only%' THEN 'PASS' ELSE 'FAIL' END, LEFT(ERROR_MESSAGE(), 300));
END CATCH;

-- ========== Clean up and report ==========
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;   -- removes every test row

SELECT id, test, outcome, detail FROM @results ORDER BY id;
SELECT CASE WHEN EXISTS (SELECT 1 FROM @results WHERE outcome <> 'PASS')
            THEN 'SOME TESTS FAILED - read the FAIL rows above'
            ELSE 'ALL TESTS PASSED' END AS overall;

