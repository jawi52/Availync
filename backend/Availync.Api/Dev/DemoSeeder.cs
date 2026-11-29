using System.Data;
using Availync.Data;
using Dapper;
using Microsoft.AspNetCore.Identity;

namespace Availync.Api.Dev;

/// <summary>
/// Development-only database seeder for populating realistic demo data.
/// Creates ~30 demo customers and active providers across Lahore with complete listings and schedules.
/// 
/// Safety:
/// - Strictly refuses to run when Environment is Production.
/// - Idempotent: checks for existing demo accounts before inserting.
/// </summary>
public static class DemoSeeder
{
    /// <summary>
    /// Checks for the --seed-demo CLI flag. If present, runs the demo seeder and signals completion.
    /// </summary>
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

        // Check if demo users already exist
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

        // 1. Seed 10 Demo Customers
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

        // 2. Seed 20 Demo Providers across 10 service categories
        var providerDefs = new[]
        {
            // Cat 1: Electrician
            ("Tariq Electrician", 1, 1, 31.4697, 74.2728, 15.0, 10, "Master Electrician Services", "Fixed", (decimal?)2500m, new[] { 1, 2 }),
            ("Rashid Wiring Expert", 1, 2, 31.5180, 74.3510, 12.0, 6, "Residential & Commercial Wiring", "Starting", (decimal?)2000m, new[] { 1, 3, 4 }),
            
            // Cat 2: Plumber
            ("Sajid Plumber", 2, 3, 31.4750, 74.4050, 14.0, 8, "Express Sanitary & Pipe Fixing", "Fixed", (decimal?)1800m, new[] { 6, 7, 8 }),
            ("Naveed Pipe Master", 2, 4, 31.4833, 74.3167, 10.0, 5, "Leak Detection & Tank Cleaning", "Hourly", (decimal?)800m, new[] { 7, 9, 10 }),
            
            // Cat 3: AC & Appliance Technician
            ("Kamran AC Solutions", 3, 1, 31.4650, 74.2700, 20.0, 12, "Inverter AC Repair & Gas Refill", "Fixed", (decimal?)3500m, new[] { 11, 12, 13 }),
            ("Asim Refrigerator Care", 3, 6, 31.4380, 74.2670, 15.0, 7, "Fridge, Deep Freezer & Washing Machine Repair", "Starting", (decimal?)1500m, new[] { 14, 15, 16 }),

            // Cat 4: Carpenter
            ("Bashir Woodworks", 4, 7, 31.5130, 74.2870, 12.0, 15, "Custom Furniture & Door Fitting", "Quote", (decimal?)null, new[] { 17, 18, 19 }),
            ("Imtiaz Polish & Craft", 4, 8, 31.5320, 74.2950, 8.0, 9, "Wood Polishing & Cabinet Making", "Starting", (decimal?)2500m, new[] { 19, 20 }),

            // Cat 5: Mechanic
            ("Javed Car Clinic", 5, 11, 31.5200, 74.3700, 18.0, 14, "Engine Tuning & Brake Inspection", "Fixed", (decimal?)4000m, new[] { 21, 22, 23 }),
            ("Shahid Auto Care", 5, 2, 31.5150, 74.3480, 10.0, 8, "Car AC & Oil Change Express", "Starting", (decimal?)1500m, new[] { 23, 24 }),

            // Cat 6: Computer Repair
            ("Waqas PC Tech", 6, 10, 31.4890, 74.3030, 15.0, 6, "Laptop Hardware Repair & Windows", "Fixed", (decimal?)2000m, new[] { 25, 27 }),
            ("Zahid Networking Hub", 6, 12, 31.5580, 74.3290, 25.0, 10, "Data Recovery & Network Configuration", "Hourly", (decimal?)1200m, new[] { 28, 29 }),

            // Cat 7: Tutor
            ("Sir Kashif Academics", 7, 14, 31.5400, 74.3300, 10.0, 8, "O/A Level Mathematics & Physics", "Hourly", (decimal?)1500m, new[] { 30, 31 }),
            ("Sir Noman Coding", 7, 1, 31.4720, 74.2750, 12.0, 5, "Computer Science & Programming Prep", "Hourly", (decimal?)1800m, new[] { 32, 33 }),

            // Cat 8: Designer
            ("Farhan Creative Studio", 8, 2, 31.5220, 74.3550, 30.0, 7, "Brand Identity & Logo Design", "Starting", (decimal?)8000m, new[] { 34, 35 }),
            ("Amina UI/UX Lab", 8, 3, 31.4780, 74.4080, 25.0, 4, "Mobile App & Web Interface Design", "Quote", (decimal?)null, new[] { 36 }),

            // Cat 9: Tiler
            ("Khurram Tile Works", 9, 15, 31.4500, 74.3050, 15.0, 11, "Floor & Bathroom Tile Fitting", "Starting", (decimal?)3000m, new[] { 37, 38 }),
            ("Yasin Tile Specialists", 9, 19, 31.4890, 74.2690, 12.0, 6, "Wall Grouting & Marble Tile Care", "Fixed", (decimal?)2500m, new[] { 38, 39 }),

            // Cat 10: Painter
            ("Akram Painting Service", 10, 20, 31.5400, 74.2900, 16.0, 13, "Interior & Exterior Wall Painting", "Starting", (decimal?)5000m, new[] { 40, 41 }),
            ("Sultan Wall Putty & Deco", 10, 9, 31.5030, 74.3220, 10.0, 8, "Putty Smoothing & Texture Painting", "Fixed", (decimal?)3500m, new[] { 41, 42 })
        };

        for (int i = 0; i < providerDefs.Length; i++)
        {
            var p = providerDefs[i];
            var username = $"demo_provider_{i + 1}";
            var email = $"{username}@availync.local";

            // 2a. User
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

            // 2b. ProviderProfiles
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

            // 2c. ProviderServices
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

            // 2d. ProviderServiceSkills
            foreach (var skillId in p.Item11)
            {
                await connection.ExecuteAsync(
                    "INSERT INTO ProviderServiceSkills (provider_service_id, skill_id) VALUES (@ServiceId, @SkillId)",
                    new { ServiceId = serviceId, SkillId = skillId });
            }

            // 2e. Weekly Availability Rules (Monday to Saturday, 9am to 6pm)
            for (int day = 1; day <= 6; day++)
            {
                await connection.ExecuteAsync(@"
                    INSERT INTO ProviderAvailabilityRules (provider_user_id, day_of_week, start_minute, end_minute)
                    VALUES (@UserId, @Day, 540, 1080)",
                    new { UserId = userId, Day = day });
            }

            // 2f. Portfolio Item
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
            Console.WriteLine($"[DemoSeeder] Found {pkCount} existing nationwide demo providers. Skipping.");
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
    }
}
