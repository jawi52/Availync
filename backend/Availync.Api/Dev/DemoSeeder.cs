using System.Data;
using Availync.Data;
using Dapper;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Dev;

public static class DemoSeeder
{

    public static async Task<bool> UseDemoSeederAsync(this WebApplication app, string[] args)
    {
        if (!args.Contains("--seed-demo", StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (app.Environment.IsProduction())
        {
            throw new InvalidOperationException("CRITICAL: DemoSeeder cannot be executed in a Production environment.");
        }

        var demoPassword = app.Configuration["DemoSeed:Password"];
        if (string.IsNullOrWhiteSpace(demoPassword) || demoPassword.Length < 12)
            throw new InvalidOperationException("Set DemoSeed__Password to a strong development-only password (at least 12 characters) before using --seed-demo.");

        using var scope = app.Services.CreateScope();
        var connectionFactory = scope.ServiceProvider.GetRequiredService<SqlConnectionFactory>();

        Console.WriteLine("[DemoSeeder] Initializing demo data seeding...");
        await SeedDemoDataAsync(connectionFactory, demoPassword);
        Console.WriteLine("[DemoSeeder] Demo data successfully seeded. Exiting.");

        return true;
    }

    public static async Task SeedDemoDataAsync(SqlConnectionFactory connectionFactory, string demoPassword)
    {
        await using var connection = connectionFactory.Create();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        var existingCount = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM AspNetUsers WHERE UserName LIKE 'demo_%'");

        if (existingCount > 0)
        {
            Console.WriteLine($"[DemoSeeder] Found {existingCount} existing demo users. Checking nationwide demo providers...");
            await SeedNationwideDemoProvidersAsync(connection, demoPassword);
            return;
        }

        if (string.IsNullOrWhiteSpace(demoPassword))
            throw new ArgumentException("Demo password is required.", nameof(demoPassword));
        if (demoPassword.Length < 12)
            throw new ArgumentException("Demo password must contain at least 12 characters.", nameof(demoPassword));

        var hasher = new PasswordHasher<object>();
        var hashedPassword = hasher.HashPassword(new object(), demoPassword);

        var customerNames = new[]
        {
            ("Ahmad Hassan", "Johar Town"), ("Zainab Bibi", "Gulberg"),
            ("Usman Tariq", "DHA"), ("Fatima Noor", "Model Town"),
            ("Bilal Khan", "Bahria Town"), ("Ayesha Siddiqa", "Wapda Town"),
            ("Hamza Ali", "Iqbal Town"), ("Mariam Asif", "Samanabad"),
            ("Omer Farooq", "Garden Town"), ("Sana Malik", "Faisal Town")
        };

        for (int i = 0; i < customerNames.Length; i++)
        {
            var (name, area) = customerNames[i];
            var username = $"demo_customer_{i + 1}";
            var email = $"{username}@availync.local";

            const string insertCustomerSql = @"
                INSERT INTO AspNetUsers (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                         PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                         TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
                VALUES (@UserName, UPPER(@UserName), @Email, UPPER(@Email), 1,
                        @PasswordHash, NEWID(), NEWID(), 0, 0, 0, 0, @DisplayName, 1, SYSUTCDATETIME());
            ";

            await connection.ExecuteAsync(insertCustomerSql, new
            {
                UserName = username,
                Email = email,
                PasswordHash = hashedPassword,
                DisplayName = $"{name} ({area})"
            });
        }

        var providerDefs = new[]
        {

            ("Tariq Electrician", 1, 1, 31.4697, 74.2728, 15.0, 10, "Master Electrician Services", "Fixed", (decimal?)2500m, new[] { 1, 2 }),
            ("Rashid Wiring Expert", 1, 2, 31.5180, 74.3510, 12.0, 6, "Residential & Commercial Wiring", "Starting", (decimal?)2000m, new[] { 1, 3, 4 }),

            ("Sajid Plumber", 2, 3, 31.4750, 74.4050, 14.0, 8, "Express Sanitary & Pipe Fixing", "Fixed", (decimal?)1800m, new[] { 6, 7, 8 }),
            ("Naveed Pipe Master", 2, 4, 31.4833, 74.3167, 10.0, 5, "Leak Detection & Tank Cleaning", "Hourly", (decimal?)800m, new[] { 7, 9, 10 }),

            ("Kamran AC Solutions", 3, 1, 31.4650, 74.2700, 20.0, 12, "Inverter AC Repair & Gas Refill", "Fixed", (decimal?)3500m, new[] { 11, 12, 13 }),
            ("Asim Refrigerator Care", 3, 6, 31.4380, 74.2670, 15.0, 7, "Fridge, Deep Freezer & Washing Machine Repair", "Starting", (decimal?)1500m, new[] { 14, 15, 16 }),

            ("Bashir Woodworks", 4, 7, 31.5130, 74.2870, 12.0, 15, "Custom Furniture & Door Fitting", "Quote", (decimal?)null, new[] { 17, 18, 19 }),
            ("Imtiaz Polish & Craft", 4, 8, 31.5320, 74.2950, 8.0, 9, "Wood Polishing & Cabinet Making", "Starting", (decimal?)2500m, new[] { 19, 20 }),

            ("Javed Car Clinic", 5, 11, 31.5200, 74.3700, 18.0, 14, "Engine Tuning & Brake Inspection", "Fixed", (decimal?)4000m, new[] { 21, 22, 23 }),
            ("Shahid Auto Care", 5, 2, 31.5150, 74.3480, 10.0, 8, "Car AC & Oil Change Express", "Starting", (decimal?)1500m, new[] { 23, 24 }),

            ("Waqas PC Tech", 6, 10, 31.4890, 74.3030, 15.0, 6, "Laptop Hardware Repair & Windows", "Fixed", (decimal?)2000m, new[] { 25, 27 }),
            ("Zahid Networking Hub", 6, 12, 31.5580, 74.3290, 25.0, 10, "Data Recovery & Network Configuration", "Hourly", (decimal?)1200m, new[] { 28, 29 }),

            ("Sir Kashif Academics", 7, 14, 31.5400, 74.3300, 10.0, 8, "O/A Level Mathematics & Physics", "Hourly", (decimal?)1500m, new[] { 30, 31 }),
            ("Sir Noman Coding", 7, 1, 31.4720, 74.2750, 12.0, 5, "Computer Science & Programming Prep", "Hourly", (decimal?)1800m, new[] { 32, 33 }),

            ("Farhan Creative Studio", 8, 2, 31.5220, 74.3550, 30.0, 7, "Brand Identity & Logo Design", "Starting", (decimal?)8000m, new[] { 34, 35 }),
            ("Amina UI/UX Lab", 8, 3, 31.4780, 74.4080, 25.0, 4, "Mobile App & Web Interface Design", "Quote", (decimal?)null, new[] { 36 }),

            ("Khurram Tile Works", 9, 15, 31.4500, 74.3050, 15.0, 11, "Floor & Bathroom Tile Fitting", "Starting", (decimal?)3000m, new[] { 37, 38 }),
            ("Yasin Tile Specialists", 9, 19, 31.4890, 74.2690, 12.0, 6, "Wall Grouting & Marble Tile Care", "Fixed", (decimal?)2500m, new[] { 38, 39 }),

            ("Akram Painting Service", 10, 20, 31.5400, 74.2900, 16.0, 13, "Interior & Exterior Wall Painting", "Starting", (decimal?)5000m, new[] { 40, 41 }),
            ("Sultan Wall Putty & Deco", 10, 9, 31.5030, 74.3220, 10.0, 8, "Putty Smoothing & Texture Painting", "Fixed", (decimal?)3500m, new[] { 41, 42 })
        };

        for (int i = 0; i < providerDefs.Length; i++)
        {
            var p = providerDefs[i];
            var username = $"demo_provider_{i + 1}";
            var email = $"{username}@availync.local";

            const string insertUserSql = @"
                INSERT INTO AspNetUsers (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                         PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                         TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
                VALUES (@UserName, UPPER(@UserName), @Email, UPPER(@Email), 1,
                        @PasswordHash, NEWID(), NEWID(), 0, 0, 0, 0, @DisplayName, 1, SYSUTCDATETIME());
                SELECT SCOPE_IDENTITY();
            ";

            var userId = await connection.ExecuteScalarAsync<int>(insertUserSql, new
            {
                UserName = username,
                Email = email,
                PasswordHash = hashedPassword,
                DisplayName = p.Item1
            });

            const string insertProfileSql = @"
                INSERT INTO ProviderProfiles (user_id, bio, claimed_experience_years, area_id, address_text, latitude, longitude, service_radius_km, profile_status)
                VALUES (@UserId, @Bio, @Exp, @AreaId, @Address, @Lat, @Lon, @Radius, 'Active');
            ";

            await connection.ExecuteAsync(insertProfileSql, new
            {
                UserId = userId,
                Bio = $"Verified professional provider with {p.Item7} years of experience.",
                Exp = p.Item7,
                AreaId = p.Item3,
                Address = $"Area #{p.Item3}, Lahore",
                Lat = p.Item4,
                Lon = p.Item5,
                Radius = p.Item6
            });

            const string insertServiceSql = @"
                INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount, is_active)
                VALUES (@UserId, @CategoryId, @Title, @PriceModel, @PriceAmount, 1);
                SELECT SCOPE_IDENTITY();
            ";

            var serviceId = await connection.ExecuteScalarAsync<int>(insertServiceSql, new
            {
                UserId = userId,
                CategoryId = p.Item2,
                Title = p.Item8,
                PriceModel = p.Item9,
                PriceAmount = (object?)p.Item10 ?? DBNull.Value
            });

            foreach (var skillId in p.Item11)
            {
                await connection.ExecuteAsync(
                    "INSERT INTO ProviderServiceSkills (provider_service_id, skill_id) VALUES (@ServiceId, @SkillId)",
                    new { ServiceId = serviceId, SkillId = skillId });
            }

            for (int day = 1; day <= 6; day++)
            {
                await connection.ExecuteAsync(@"
                    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                    VALUES (@UserId, @Day, 540, 1080)",
                    new { UserId = userId, Day = day });
            }

            await connection.ExecuteAsync(@"
                INSERT INTO PortfolioItems (provider_user_id, title, description, media_url)
                VALUES (@UserId, 'Recent Completed Project', 'Sample verified work done for Lahore clients', 'https://availync.local/portfolio/sample.jpg')",
                new { UserId = userId });
        }

        Console.WriteLine($"[DemoSeeder] Created 10 demo customers and {providerDefs.Length} demo providers.");
        await SeedNationwideDemoProvidersAsync(connection, demoPassword);
    }

    private static async Task SeedNationwideDemoProvidersAsync(IDbConnection connection, string demoPassword)
    {
        var pkCount = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM AspNetUsers WHERE UserName LIKE 'demo_pk_%'");
        if (pkCount > 0)
        {
            Console.WriteLine($"[DemoSeeder] Found {pkCount} existing nationwide demo providers. Checking bulk/ratings seed...");
            await SeedRichRatingsAndBulkProvidersAsync(connection, demoPassword);
            return;
        }

        var hasher = new PasswordHasher<object>();
        var hashedPassword = hasher.HashPassword(new object(), demoPassword);

        var cities = new (string City, string Area, double Lat, double Lng)[]
        {
            ("Karachi", "Clifton", 24.8138, 67.0299),
            ("Karachi", "Gulshan-e-Iqbal", 24.9204, 67.0922),
            ("Karachi", "DHA", 24.8065, 67.0580),
            ("Islamabad", "F-7", 33.7215, 73.0561),
            ("Islamabad", "F-10", 33.6956, 73.0123),
            ("Rawalpindi", "Saddar", 33.5973, 73.0525),
            ("Faisalabad", "D Ground", 31.4114, 73.1072),
            ("Multan", "Cantt", 30.1930, 71.4480),
            ("Peshawar", "Hayatabad", 33.9721, 71.4488),
            ("Quetta", "Jinnah Town", 30.1943, 66.9822),
            ("Gujranwala", "Model Town", 32.1670, 74.1950),
            ("Sialkot", "Sialkot Cantt", 32.5112, 74.5446),
            ("Hyderabad", "Latifabad", 25.3665, 68.3536),
            ("Lahore", "Anarkali", 31.5650, 74.3120),
            ("Lahore", "Gulberg", 31.5180, 74.3510),
        };

        var categoryTemplates = new (int CatId, string RoleLabel, string Title, string PriceModel, decimal Price, int[] Skills)[]
        {
            (1, "Electrician", "Home Wiring & Inverter Setup", "Fixed", 2500m, new[] { 1, 2, 3 }),
            (2, "Plumber", "Pipe Repair & Leak Detection", "Fixed", 2000m, new[] { 6, 7, 8 }),
            (3, "AC & Appliance Tech", "AC Servicing & Gas Refill", "Fixed", 3200m, new[] { 11, 12, 13 }),
            (4, "Carpenter", "Custom Furniture & Door Repair", "Starting", 2800m, new[] { 17, 18, 19 }),
            (5, "Mechanic", "Engine Tune-Up & Brake Service", "Fixed", 3500m, new[] { 21, 22, 23 }),
            (6, "Computer Repair", "Laptop Repair & OS Setup", "Fixed", 1800m, new[] { 25, 27, 29 }),
            (7, "Tutor", "Math, Physics & Coding Coaching", "Hourly", 1500m, new[] { 30, 31, 32 }),
            (8, "Designer", "Brand Logo & UI/UX Design", "Starting", 6000m, new[] { 34, 35, 36 }),
            (9, "Tiler", "Floor & Wall Tile Installation", "Starting", 3000m, new[] { 37, 38, 39 }),
            (10, "Painter", "Interior & Exterior Wall Painting", "Starting", 4500m, new[] { 40, 41, 42 }),
        };

        var firstNames = new[] { "Ali", "Bilal", "Usman", "Hamza", "Saad", "Faisal", "Kamran", "Imran", "Zain", "Tariq", "Noman", "Hassan", "Danish", "Salman", "Yasir" };

        int idx = 0;
        foreach (var loc in cities)
        {
            foreach (var cat in categoryTemplates)
            {
                idx++;
                var username = $"demo_pk_{idx}";
                var email = $"{username}@availync.local";
                var name = $"{firstNames[(idx - 1) % firstNames.Length]} {cat.RoleLabel} ({loc.City})";
                var exp = 3 + (idx % 12);

                var userId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO AspNetUsers (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                                             PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                                             TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
                    VALUES (@UserName, UPPER(@UserName), @Email, UPPER(@Email), 1,
                            @PasswordHash, NEWID(), NEWID(), 0, 0, 0, 0, @DisplayName, 1, SYSUTCDATETIME());
                    SELECT SCOPE_IDENTITY();",
                    new { UserName = username, Email = email, PasswordHash = hashedPassword, DisplayName = name });

                await connection.ExecuteAsync(@"
                    INSERT INTO ProviderProfiles (user_id, bio, claimed_experience_years, area_id, address_text, latitude, longitude, service_radius_km, profile_status)
                    VALUES (@UserId, @Bio, @Exp, NULL, @Address, @Lat, @Lon, 25.0, 'Active');",
                    new
                    {
                        UserId = userId,
                        Bio = $"Experienced {cat.RoleLabel} serving {loc.Area}, {loc.City} and nearby areas.",
                        Exp = exp,
                        Address = $"{loc.Area}, {loc.City}",
                        Lat = loc.Lat,
                        Lon = loc.Lng,
                    });

                var serviceId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount, is_active)
                    VALUES (@UserId, @CategoryId, @Title, @PriceModel, @PriceAmount, 1);
                    SELECT SCOPE_IDENTITY();",
                    new
                    {
                        UserId = userId,
                        CategoryId = cat.CatId,
                        Title = $"{cat.Title} — {loc.Area}",
                        PriceModel = cat.PriceModel,
                        PriceAmount = cat.Price + ((idx % 4) * 250m),
                    });

                foreach (var skillId in cat.Skills)
                {
                    await connection.ExecuteAsync(
                        "INSERT INTO ProviderServiceSkills (provider_service_id, skill_id) VALUES (@ServiceId, @SkillId)",
                        new { ServiceId = serviceId, SkillId = skillId });
                }

                for (int day = 1; day <= 6; day++)
                {
                    await connection.ExecuteAsync(@"
                        INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                        VALUES (@UserId, @Day, 540, 1200)",
                        new { UserId = userId, Day = day });
                }
            }
        }

        Console.WriteLine($"[DemoSeeder] Created {idx} nationwide demo providers across {cities.Length} city areas.");
        await SeedRichRatingsAndBulkProvidersAsync(connection, demoPassword);
    }

    private static async Task SeedRichRatingsAndBulkProvidersAsync(IDbConnection connection, string demoPassword)
    {
        var bulkCount = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM AspNetUsers WHERE UserName LIKE 'demo_bulk_%'");

        if (bulkCount == 0)
        {
            var hasher = new PasswordHasher<object>();
            var hashedPassword = hasher.HashPassword(new object(), demoPassword);

            var hubs = new (string City, string Area, double Lat, double Lng)[]
            {
                ("Lahore", "Johar Town", 31.4697, 74.2728),
                ("Lahore", "DHA", 31.4750, 74.4050),
                ("Lahore", "Bahria Town", 31.3660, 74.1880),
                ("Lahore", "Model Town", 31.4833, 74.3167),
                ("Lahore", "Iqbal Town", 31.5130, 74.2870),
                ("Karachi", "PECHS", 24.8719, 67.0598),
                ("Karachi", "North Nazimabad", 24.9372, 67.0422),
                ("Karachi", "Gulistan-e-Johar", 24.9180, 67.1310),
                ("Karachi", "Bahadurabad", 24.8820, 67.0680),
                ("Karachi", "Saddar", 24.8607, 67.0258),
                ("Islamabad", "F-6", 33.7294, 73.0757),
                ("Islamabad", "F-8", 33.7113, 73.0389),
                ("Islamabad", "F-11", 33.6844, 72.9885),
                ("Islamabad", "G-9", 33.6938, 73.0338),
                ("Islamabad", "Blue Area", 33.7077, 73.0501),
                ("Rawalpindi", "Bahria Town Rawalpindi", 33.5236, 73.0950),
                ("Rawalpindi", "Satellite Town", 33.6391, 73.0706),
                ("Rawalpindi", "Chaklala Scheme III", 33.5882, 73.0846),
                ("Faisalabad", "Peoples Colony", 31.4071, 73.1052),
                ("Faisalabad", "Madina Town", 31.4230, 73.1157),
                ("Multan", "Gulgasht Colony", 30.2289, 71.4812),
                ("Multan", "Model Town", 30.2145, 71.4892),
                ("Peshawar", "University Town", 33.9983, 71.4968),
                ("Peshawar", "Saddar", 34.0014, 71.5452),
                ("Quetta", "Satellite Town", 30.1652, 67.0165),
                ("Quetta", "Model Town", 30.1892, 67.0156),
                ("Gujranwala", "Satellite Town", 32.1592, 74.1778),
                ("Sialkot", "Model Town", 32.4841, 74.5248),
                ("Hyderabad", "Qasimabad", 25.3912, 68.3344),
                ("Bahawalpur", "Model Town A", 29.3879, 71.6744),
                ("Sargodha", "Satellite Town", 32.0744, 72.6928),
                ("Abbottabad", "Jinnahabad", 34.1973, 73.2371),
                ("Sukkur", "Military Road", 27.7131, 68.8482),
            };

            var categories = new (int CatId, string RoleLabel, string Title, string PriceModel, decimal BasePrice, int[] Skills)[]
            {
                (1, "Electrician", "Electrical & Inverter Service", "Fixed", 1200m, new[] { 1, 2, 3, 4 }),
                (2, "Plumber", "Plumbing & Leak Repair", "Fixed", 1000m, new[] { 6, 7, 8 }),
                (3, "AC & Appliance Tech", "AC & Appliance Care", "Fixed", 1800m, new[] { 11, 12, 13, 14 }),
                (4, "Carpenter", "Carpentry & Woodwork", "Starting", 1500m, new[] { 17, 18, 19 }),
                (5, "Mechanic", "Auto Mechanic & Tune-up", "Fixed", 2000m, new[] { 21, 22, 23 }),
                (6, "Computer Repair", "PC & Laptop Repair", "Fixed", 1000m, new[] { 25, 26, 27 }),
                (7, "Tutor", "Home & Online Tutoring", "Hourly", 900m, new[] { 30, 31, 32 }),
                (8, "Designer", "Graphic & UI/UX Design", "Starting", 3500m, new[] { 34, 35, 36 }),
                (9, "Tiler", "Tile & Marble Fitting", "Starting", 2200m, new[] { 37, 38, 39 }),
                (10, "Painter", "Home & Office Painting", "Starting", 2500m, new[] { 40, 41, 42 }),
            };

            var firstNames = new[] { "Adeel", "Babar", "Danish", "Fawad", "Gohar", "Haris", "Irfan", "Junaid", "Kashif", "Luqman", "Muneeb", "Nabeel", "Owais", "Qasim", "Raza", "Shoaib", "Taimoor", "Umair", "Waleed", "Zeeshan" };

            var batchSql = new System.Text.StringBuilder();
            var parameters = new DynamicParameters();
            parameters.Add("PasswordHash", hashedPassword);

            int idx = 0;
            int batchItems = 0;

            async Task FlushBatchAsync()
            {
                if (batchItems == 0) return;
                await connection.ExecuteAsync(batchSql.ToString(), parameters, commandTimeout: 120);
                batchSql.Clear();
                parameters = new DynamicParameters();
                parameters.Add("PasswordHash", hashedPassword);
                batchItems = 0;
            }

            foreach (var hub in hubs)
            {
                foreach (var cat in categories)
                {
                    idx++;
                    var p = $"p{batchItems}";
                    var username = $"demo_bulk_{idx}";
                    var email = $"{username}@availync.local";
                    var name = $"{firstNames[(idx - 1) % firstNames.Length]} {cat.RoleLabel} · {hub.Area}";
                    var price = cat.BasePrice + ((idx % 6) * 500m);
                    var exp = 1 + (idx % 15);

                    parameters.Add($"{p}_un", username);
                    parameters.Add($"{p}_em", email);
                    parameters.Add($"{p}_dn", name);
                    parameters.Add($"{p}_bio", $"Trusted {cat.RoleLabel} in {hub.Area}, {hub.City} with {exp} yrs experience.");
                    parameters.Add($"{p}_exp", exp);
                    parameters.Add($"{p}_addr", $"{hub.Area}, {hub.City}");
                    parameters.Add($"{p}_lat", hub.Lat + (((idx % 5) - 2) * 0.0025));
                    parameters.Add($"{p}_lng", hub.Lng + (((idx % 5) - 2) * 0.0025));
                    parameters.Add($"{p}_cat", cat.CatId);
                    parameters.Add($"{p}_title", $"{cat.Title} ({hub.Area})");
                    parameters.Add($"{p}_pm", cat.PriceModel);
                    parameters.Add($"{p}_price", price);

                    batchSql.Append($@"
                        DECLARE @{p}_uid INT, @{p}_sid INT;
                        INSERT INTO AspNetUsers (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, DisplayName, IsActive, CreatedAtUtc)
                        VALUES (@{p}_un, UPPER(@{p}_un), @{p}_em, UPPER(@{p}_em), 1, @PasswordHash, NEWID(), NEWID(), 0, 0, 0, 0, @{p}_dn, 1, SYSUTCDATETIME());
                        SET @{p}_uid = SCOPE_IDENTITY();
                        INSERT INTO ProviderProfiles (user_id, bio, claimed_experience_years, area_id, address_text, latitude, longitude, service_radius_km, profile_status)
                        VALUES (@{p}_uid, @{p}_bio, @{p}_exp, NULL, @{p}_addr, @{p}_lat, @{p}_lng, 30.0, 'Active');
                        INSERT INTO ProviderServices (provider_user_id, category_id, title, price_model, price_amount, is_active)
                        VALUES (@{p}_uid, @{p}_cat, @{p}_title, @{p}_pm, @{p}_price, 1);
                        SET @{p}_sid = SCOPE_IDENTITY();
                    ");
                    foreach (var sk in cat.Skills)
                    {
                        batchSql.Append($"INSERT INTO ProviderServiceSkills (provider_service_id, skill_id) VALUES (@{p}_sid, {sk});");
                    }
                    batchSql.Append($@"
                        INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                        VALUES (@{p}_uid,0,540,1260),(@{p}_uid,1,540,1260),(@{p}_uid,2,540,1260),(@{p}_uid,3,540,1260),(@{p}_uid,4,540,1260),(@{p}_uid,5,540,1260),(@{p}_uid,6,540,1260);
                    ");

                    batchItems++;
                    if (batchItems >= 25)
                    {
                        await FlushBatchAsync();
                    }
                }
            }

            await FlushBatchAsync();
            Console.WriteLine($"[DemoSeeder] Created {idx} bulk nationwide demo providers across {hubs.Length} areas.");
        }

        // Seed completed jobs & 1-5 star visible reviews for every demo provider that currently has 0 reviews
        var unreviewedServices = (await connection.QueryAsync<(int ServiceId, int ProviderUserId, decimal Price, double Lat, double Lng, string Addr)>(@"
            SELECT ps.provider_service_id AS ServiceId,
                   ps.provider_user_id AS ProviderUserId,
                   ISNULL(ps.price_amount, 2000) AS Price,
                   pp.latitude AS Lat,
                   pp.longitude AS Lng,
                   ISNULL(pp.address_text, 'Pakistan') AS Addr
            FROM ProviderServices ps
            JOIN ProviderProfiles pp ON pp.user_id = ps.provider_user_id
            JOIN AspNetUsers u ON u.Id = ps.provider_user_id
            WHERE u.UserName LIKE 'demo_%'
              AND NOT EXISTS (
                  SELECT 1 FROM ServiceRequests sr
                  JOIN Jobs j ON j.request_id = sr.request_id
                  JOIN Reviews r ON r.job_id = j.job_id
                  WHERE sr.provider_service_id = ps.provider_service_id
              );")).ToList();

        if (unreviewedServices.Count > 0)
        {
            var customerIds = (await connection.QueryAsync<int>(
                "SELECT TOP 10 Id FROM AspNetUsers WHERE UserName LIKE 'demo_customer_%' ORDER BY Id")).ToList();

            if (customerIds.Count > 0)
            {
                var ratingPool = new[] { 5, 4, 5, 3, 4, 2, 5, 4, 1, 5 };
                var comments = new Dictionary<int, string>
                {
                    [5] = "Excellent work, arrived on time and completed everything cleanly.",
                    [4] = "Very good service and reasonable pricing.",
                    [3] = "Decent job overall, got the issue fixed.",
                    [2] = "Took longer than expected, average experience.",
                    [1] = "Needs improvement in punctuality and communication."
                };

                var revSql = new System.Text.StringBuilder();
                var revParams = new DynamicParameters();
                int rBatch = 0;

                async Task FlushReviewsAsync()
                {
                    if (rBatch == 0) return;
                    await connection.ExecuteAsync(revSql.ToString(), revParams, commandTimeout: 120);
                    revSql.Clear();
                    revParams = new DynamicParameters();
                    rBatch = 0;
                }

                for (int i = 0; i < unreviewedServices.Count; i++)
                {
                    var svc = unreviewedServices[i];
                    var custId = customerIds[i % customerIds.Count];
                    var rating = ratingPool[i % ratingPool.Length];
                    var p = $"r{rBatch}";

                    revParams.Add($"{p}_cid", custId);
                    revParams.Add($"{p}_sid", svc.ServiceId);
                    revParams.Add($"{p}_pid", svc.ProviderUserId);
                    revParams.Add($"{p}_addr", svc.Addr);
                    revParams.Add($"{p}_lat", svc.Lat);
                    revParams.Add($"{p}_lng", svc.Lng);
                    revParams.Add($"{p}_price", svc.Price);
                    revParams.Add($"{p}_rat", rating);
                    revParams.Add($"{p}_cmt", comments[rating]);

                    revSql.Append($@"
                        DECLARE @{p}_rid INT, @{p}_oid INT, @{p}_jid INT;
                        INSERT INTO ServiceRequests (customer_user_id, provider_service_id, description, location_label, address_text, latitude, longitude, location_source, status)
                        VALUES (@{p}_cid, @{p}_sid, 'Completed demo service request', @{p}_addr, @{p}_addr, @{p}_lat, @{p}_lng, 'Area', 'Accepted');
                        SET @{p}_rid = SCOPE_IDENTITY();
                        INSERT INTO RequestOffers (request_id, offered_by_user_id, price_amount, proposed_start_utc, proposed_end_utc, scope_description, status, resolved_by_user_id, resolved_at_utc)
                        VALUES (@{p}_rid, @{p}_pid, @{p}_price, DATEADD(DAY, -3, SYSUTCDATETIME()), DATEADD(HOUR, 2, DATEADD(DAY, -3, SYSUTCDATETIME())), 'Standard service scope', 'Accepted', @{p}_cid, DATEADD(DAY, -3, SYSUTCDATETIME()));
                        SET @{p}_oid = SCOPE_IDENTITY();
                        INSERT INTO Jobs (request_id, accepted_offer_id, status, started_at_utc, completed_at_utc)
                        VALUES (@{p}_rid, @{p}_oid, 'Completed', DATEADD(DAY, -2, SYSUTCDATETIME()), DATEADD(DAY, -1, SYSUTCDATETIME()));
                        SET @{p}_jid = SCOPE_IDENTITY();
                        INSERT INTO Reviews (job_id, rating, comment, visibility)
                        VALUES (@{p}_jid, @{p}_rat, @{p}_cmt, 'Visible');
                    ");

                    rBatch++;
                    if (rBatch >= 25)
                    {
                        await FlushReviewsAsync();
                    }
                }

                await FlushReviewsAsync();
                Console.WriteLine($"[DemoSeeder] Seeded completed jobs and 1-5 star reviews for {unreviewedServices.Count} providers.");
            }
        }
    }
}
