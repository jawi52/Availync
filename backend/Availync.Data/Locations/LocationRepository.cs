using Dapper;
using Microsoft.Data.SqlClient;

namespace Availync.Data.Locations;

public sealed record LocationItemDto(
    int LocationId,
    int? ParentLocationId,
    string LocationType,
    string Name,
    string? ProvinceName,
    string? DistrictName,
    string? CityName,
    double Latitude,
    double Longitude,
    string? BoundaryGeoJson,
    string SourceName,
    string SourceVersion);

public sealed record LocationBatchMetadataDto(
    int? BatchId,
    string SourceName,
    string SourceVersion,
    DateTime? ImportedAtUtc,
    int RecordCount,
    int TotalLocations);

public interface ILocationRepository
{
    Task EnsureBaselineSeedAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LocationItemDto>> GetByTypeAsync(string locationType, string? province = null, string? district = null, string? city = null, int? parentId = null, CancellationToken ct = default);
    Task<IReadOnlyList<LocationItemDto>> SearchAsync(string query, string? locationType = null, int limit = 20, CancellationToken ct = default);
    Task<LocationItemDto?> GetByIdAsync(int locationId, CancellationToken ct = default);
    Task<LocationItemDto?> ReverseLookupAsync(double latitude, double longitude, CancellationToken ct = default);
    Task<LocationBatchMetadataDto> GetMetadataAsync(CancellationToken ct = default);
}

public sealed class LocationRepository : ILocationRepository
{
    private readonly ISqlConnectionFactory _connectionFactory;

    public LocationRepository(ISqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task EnsureBaselineSeedAsync(CancellationToken ct = default)
    {
        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);

        int existing = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(*) FROM Locations;", cancellationToken: ct));
        if (existing > 0) return;

        await using var trans = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            int countryId = await UpsertAsync(conn, trans, null, "Country", "Pakistan", null, null, null, 30.3753, 69.3451, ct);

            var seed = new (string Province, double PLat, double PLng, (string City, string District, double Lat, double Lng, string[] Alts)[] Cities)[]
            {
                ("Punjab", 31.1704, 72.7097, new[]
                {
                    ("Lahore", "Lahore", 31.5204, 74.3587, new[] { "Lahaur" }),
                    ("Rawalpindi", "Rawalpindi", 33.5651, 73.0169, new[] { "Pindi" }),
                    ("Faisalabad", "Faisalabad", 31.4504, 73.1350, new[] { "Lyallpur" }),
                    ("Multan", "Multan", 30.1575, 71.5249, Array.Empty<string>()),
                    ("Gujranwala", "Gujranwala", 32.1877, 74.1945, Array.Empty<string>()),
                    ("Sialkot", "Sialkot", 32.4945, 74.5229, Array.Empty<string>()),
                    ("Bahawalpur", "Bahawalpur", 29.3544, 71.6911, Array.Empty<string>()),
                }),
                ("Sindh", 25.8943, 68.5247, new[]
                {
                    ("Karachi", "Karachi", 24.8607, 67.0011, new[] { "KHI" }),
                    ("Hyderabad", "Hyderabad", 25.3960, 68.3578, Array.Empty<string>()),
                    ("Sukkur", "Sukkur", 27.7052, 68.8574, Array.Empty<string>()),
                }),
                ("Islamabad Capital Territory", 33.6844, 73.0479, new[]
                {
                    ("Islamabad", "Islamabad", 33.6844, 73.0479, new[] { "ISB" }),
                }),
                ("Khyber Pakhtunkhwa", 34.0151, 71.5249, new[]
                {
                    ("Peshawar", "Peshawar", 34.0151, 71.5249, new[] { "Pekhawar" }),
                    ("Abbottabad", "Abbottabad", 34.1688, 73.2215, Array.Empty<string>()),
                    ("Mardan", "Mardan", 34.1986, 72.0404, Array.Empty<string>()),
                }),
                ("Balochistan", 30.1798, 66.9750, new[]
                {
                    ("Quetta", "Quetta", 30.1798, 66.9750, Array.Empty<string>()),
                    ("Gwadar", "Gwadar", 25.1264, 62.3225, Array.Empty<string>()),
                }),
                ("Gilgit-Baltistan", 35.9208, 74.3080, new[]
                {
                    ("Gilgit", "Gilgit", 35.9208, 74.3080, Array.Empty<string>()),
                    ("Skardu", "Skardu", 35.2971, 75.6333, Array.Empty<string>()),
                }),
                ("Azad Jammu and Kashmir", 34.3700, 73.4711, new[]
                {
                    ("Muzaffarabad", "Muzaffarabad", 34.3700, 73.4711, Array.Empty<string>()),
                    ("Mirpur", "Mirpur", 33.1484, 73.7518, Array.Empty<string>()),
                }),
            };

            int count = 1;
            foreach (var prov in seed)
            {
                int provId = await UpsertAsync(conn, trans, countryId, "Province", prov.Province, prov.Province, null, null, prov.PLat, prov.PLng, ct);
                count++;
                foreach (var c in prov.Cities)
                {
                    int cityId = await UpsertAsync(conn, trans, provId, "City", c.City, prov.Province, c.District, c.City, c.Lat, c.Lng, ct);
                    count++;
                    foreach (string alt in c.Alts)
                    {
                        await conn.ExecuteAsync(new CommandDefinition("""
                            IF NOT EXISTS (SELECT 1 FROM LocationAlternateNames WHERE location_id = @LocationId AND normalized_name = @Norm)
                                INSERT INTO LocationAlternateNames (location_id, alternate_name, normalized_name, language_code)
                                VALUES (@LocationId, @Alt, @Norm, 'en');
                            """, new { LocationId = cityId, Alt = alt, Norm = alt.Trim().ToLowerInvariant() }, trans, cancellationToken: ct));
                    }
                }
            }

            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO LocationImportBatches (source_name, source_version, record_count) VALUES ('Availync-OSM-Pakistan-Baseline', '2026.12', @Count);",
                new { Count = count }, trans, cancellationToken: ct));

            await trans.CommitAsync(ct);
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<IReadOnlyList<LocationItemDto>> GetByTypeAsync(
        string locationType,
        string? province = null,
        string? district = null,
        string? city = null,
        int? parentId = null,
        CancellationToken ct = default)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL
                RETURN;

            SELECT
                location_id AS LocationId,
                parent_location_id AS ParentLocationId,
                location_type AS LocationType,
                name AS Name,
                province_name AS ProvinceName,
                district_name AS DistrictName,
                city_name AS CityName,
                CAST(latitude AS FLOAT) AS Latitude,
                CAST(longitude AS FLOAT) AS Longitude,
                CAST(NULL AS NVARCHAR(MAX)) AS BoundaryGeoJson,
                source_name AS SourceName,
                source_version AS SourceVersion
            FROM Locations
            WHERE is_active = 1
              AND location_type = @LocationType
              AND (@Province IS NULL OR province_name = @Province)
              AND (@District IS NULL OR district_name = @District)
              AND (@City IS NULL OR city_name = @City)
              AND (@ParentId IS NULL OR parent_location_id = @ParentId)
            ORDER BY name ASC;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        var rows = await conn.QueryAsync<LocationItemDto>(new CommandDefinition(sql, new
        {
            LocationType = locationType,
            Province = string.IsNullOrWhiteSpace(province) ? null : province.Trim(),
            District = string.IsNullOrWhiteSpace(district) ? null : district.Trim(),
            City = string.IsNullOrWhiteSpace(city) ? null : city.Trim(),
            ParentId = parentId
        }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<LocationItemDto>> SearchAsync(
        string query,
        string? locationType = null,
        int limit = 20,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 50);
        string norm = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(norm)) return Array.Empty<LocationItemDto>();

        const string sql = """
            IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL
                RETURN;

            SELECT TOP (@Limit)
                l.location_id AS LocationId,
                l.parent_location_id AS ParentLocationId,
                l.location_type AS LocationType,
                l.name AS Name,
                l.province_name AS ProvinceName,
                l.district_name AS DistrictName,
                l.city_name AS CityName,
                CAST(l.latitude AS FLOAT) AS Latitude,
                CAST(l.longitude AS FLOAT) AS Longitude,
                CAST(NULL AS NVARCHAR(MAX)) AS BoundaryGeoJson,
                l.source_name AS SourceName,
                l.source_version AS SourceVersion
            FROM Locations l
            WHERE l.is_active = 1
              AND (@LocationType IS NULL OR l.location_type = @LocationType)
              AND (
                  l.normalized_name LIKE @LikePattern
                  OR (
                      OBJECT_ID(N'dbo.LocationAlternateNames', N'U') IS NOT NULL
                      AND EXISTS (
                          SELECT 1 FROM LocationAlternateNames a
                          WHERE a.location_id = l.location_id
                            AND a.normalized_name LIKE @LikePattern
                      )
                  )
              )
            ORDER BY CASE WHEN l.normalized_name LIKE @PrefixPattern THEN 0 ELSE 1 END, l.name ASC;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        var rows = await conn.QueryAsync<LocationItemDto>(new CommandDefinition(sql, new
        {
            Limit = limit,
            LocationType = string.IsNullOrWhiteSpace(locationType) ? null : locationType.Trim(),
            LikePattern = $"%{norm}%",
            PrefixPattern = $"{norm}%"
        }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<LocationItemDto?> GetByIdAsync(int locationId, CancellationToken ct = default)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL
                RETURN;

            SELECT
                location_id AS LocationId,
                parent_location_id AS ParentLocationId,
                location_type AS LocationType,
                name AS Name,
                province_name AS ProvinceName,
                district_name AS DistrictName,
                city_name AS CityName,
                CAST(latitude AS FLOAT) AS Latitude,
                CAST(longitude AS FLOAT) AS Longitude,
                boundary_geojson AS BoundaryGeoJson,
                source_name AS SourceName,
                source_version AS SourceVersion
            FROM Locations
            WHERE location_id = @LocationId AND is_active = 1;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<LocationItemDto>(
            new CommandDefinition(sql, new { LocationId = locationId }, cancellationToken: ct));
    }

    public async Task<LocationItemDto?> ReverseLookupAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
            throw new ArgumentException("Invalid coordinates.");

        const string sql = """
            IF OBJECT_ID(N'dbo.Locations', N'U') IS NULL
                RETURN;

            SELECT TOP 1
                location_id AS LocationId,
                parent_location_id AS ParentLocationId,
                location_type AS LocationType,
                name AS Name,
                province_name AS ProvinceName,
                district_name AS DistrictName,
                city_name AS CityName,
                CAST(latitude AS FLOAT) AS Latitude,
                CAST(longitude AS FLOAT) AS Longitude,
                CAST(NULL AS NVARCHAR(MAX)) AS BoundaryGeoJson,
                source_name AS SourceName,
                source_version AS SourceVersion
            FROM Locations
            WHERE is_active = 1 AND location_type <> 'Country'
            ORDER BY POWER(CAST(latitude AS FLOAT) - @Latitude, 2) + POWER(CAST(longitude AS FLOAT) - @Longitude, 2) ASC;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<LocationItemDto>(
            new CommandDefinition(sql, new { Latitude = latitude, Longitude = longitude }, cancellationToken: ct));
    }

    public async Task<LocationBatchMetadataDto> GetMetadataAsync(CancellationToken ct = default)
    {
        const string existsSql = """
            SELECT
                CASE WHEN OBJECT_ID(N'dbo.Locations', N'U') IS NOT NULL THEN 1 ELSE 0 END AS HasLocations,
                CASE WHEN OBJECT_ID(N'dbo.LocationImportBatches', N'U') IS NOT NULL THEN 1 ELSE 0 END AS HasBatches;
            """;

        await using var conn = _connectionFactory.Create();
        await conn.OpenAsync(ct);
        var flags = await conn.QuerySingleAsync<(int HasLocations, int HasBatches)>(
            new CommandDefinition(existsSql, cancellationToken: ct));

        if (flags.HasLocations == 0)
            return new LocationBatchMetadataDto(null, "SchemaPending-008", "unapplied", null, 0, 0);

        if (flags.HasBatches == 1)
        {
            const string sql = """
                SELECT TOP 1
                    batch_id AS BatchId,
                    source_name AS SourceName,
                    source_version AS SourceVersion,
                    imported_at_utc AS ImportedAtUtc,
                    record_count AS RecordCount,
                    (SELECT COUNT(*) FROM Locations WHERE is_active = 1) AS TotalLocations
                FROM LocationImportBatches
                ORDER BY imported_at_utc DESC, batch_id DESC;
                """;
            var row = await conn.QuerySingleOrDefaultAsync<LocationBatchMetadataDto>(
                new CommandDefinition(sql, cancellationToken: ct));
            if (row != null) return row;
        }

        int total = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(*) FROM Locations WHERE is_active = 1;", cancellationToken: ct));
        return new LocationBatchMetadataDto(null, "Availync-Catalogue", "1.0", null, total, total);
    }

    private static async Task<int> UpsertAsync(
        SqlConnection conn,
        SqlTransaction trans,
        int? parentId,
        string type,
        string name,
        string? province,
        string? district,
        string? city,
        double lat,
        double lng,
        CancellationToken ct)
    {
        string norm = name.Trim().ToLowerInvariant();
        var existing = await conn.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT location_id FROM Locations
            WHERE ((parent_location_id IS NULL AND @ParentId IS NULL) OR parent_location_id = @ParentId)
              AND location_type = @Type AND normalized_name = @Norm;
            """, new { ParentId = parentId, Type = type, Norm = norm }, trans, cancellationToken: ct));
        if (existing.HasValue) return existing.Value;

        return await conn.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT INTO Locations (
                parent_location_id, location_type, name, normalized_name,
                province_name, district_name, city_name, latitude, longitude,
                source_name, source_version, imported_at_utc, is_active
            )
            VALUES (@ParentId, @Type, @Name, @Norm, @Province, @District, @City, @Lat, @Lng, 'Availync-OSM-Pakistan-Baseline', '2026.12', SYSUTCDATETIME(), 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new
        {
            ParentId = parentId,
            Type = type,
            Name = name.Trim(),
            Norm = norm,
            Province = province,
            District = district,
            City = city,
            Lat = lat,
            Lng = lng
        }, trans, cancellationToken: ct));
    }
}
