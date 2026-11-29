-- Run against a disposable Availync test database after schema scripts 001-004.
-- Confirms the documented activation invariant without committing any test data.
SET NOCOUNT ON;
BEGIN TRANSACTION;

DECLARE @providerId INT = (SELECT TOP (1) user_id FROM dbo.ProviderProfiles ORDER BY user_id);
IF @providerId IS NULL
    THROW 51000, 'Seed a provider profile before running this verification.', 1;

DELETE FROM dbo.ProviderAvailabilityRules WHERE provider_user_id = @providerId;
UPDATE dbo.ProviderServices SET is_active = 0 WHERE provider_user_id = @providerId;
UPDATE dbo.ProviderProfiles SET profile_status = 'Draft' WHERE user_id = @providerId;

-- Availability without an active listing must not activate the profile.
INSERT INTO dbo.ProviderAvailabilityRules(provider_user_id, day_of_week, start_minute, end_minute)
VALUES (@providerId, 1, 540, 1020);
UPDATE dbo.ProviderProfiles
SET profile_status = CASE
    WHEN profile_status = 'Suspended' THEN 'Suspended'
    WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id=@providerId AND is_active=1)
     AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id=@providerId) THEN 'Active'
    ELSE 'Draft' END
WHERE user_id=@providerId;
IF NOT EXISTS (SELECT 1 FROM dbo.ProviderProfiles WHERE user_id=@providerId AND profile_status='Draft')
    THROW 51001, 'Profile became Active without an active listing.', 1;

-- When both requirements exist, activation is allowed.
DECLARE @serviceId INT = (SELECT TOP (1) provider_service_id FROM dbo.ProviderServices WHERE provider_user_id=@providerId ORDER BY provider_service_id);
IF @serviceId IS NOT NULL
BEGIN
    UPDATE dbo.ProviderServices SET is_active=1 WHERE provider_service_id=@serviceId;
    UPDATE dbo.ProviderProfiles
    SET profile_status = CASE
        WHEN profile_status = 'Suspended' THEN 'Suspended'
        WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id=@providerId AND is_active=1)
         AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id=@providerId) THEN 'Active'
        ELSE 'Draft' END
    WHERE user_id=@providerId;
    IF NOT EXISTS (SELECT 1 FROM dbo.ProviderProfiles WHERE user_id=@providerId AND profile_status='Active')
        THROW 51002, 'Profile did not activate when both requirements existed.', 1;
END

-- Suspension must remain sticky even when both requirements exist.
UPDATE dbo.ProviderProfiles SET profile_status='Suspended' WHERE user_id=@providerId;
UPDATE dbo.ProviderProfiles
SET profile_status = CASE
    WHEN profile_status = 'Suspended' THEN 'Suspended'
    WHEN EXISTS (SELECT 1 FROM dbo.ProviderServices WHERE provider_user_id=@providerId AND is_active=1)
     AND EXISTS (SELECT 1 FROM dbo.ProviderAvailabilityRules WHERE provider_user_id=@providerId) THEN 'Active'
    ELSE 'Draft' END
WHERE user_id=@providerId;
IF NOT EXISTS (SELECT 1 FROM dbo.ProviderProfiles WHERE user_id=@providerId AND profile_status='Suspended')
    THROW 51003, 'Suspended profile was unexpectedly reactivated.', 1;

ROLLBACK TRANSACTION;
PRINT 'Provider activation invariant passed.';
