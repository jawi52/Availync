using Availync.Core.Models;

namespace Availync.Benchmarks.Generation;

/// <summary>
/// In-memory synthetic dataset generator for Availync matching benchmarks and stress testing.
/// 
/// DSA / Architectural Highlights:
/// - Deterministic Seeded Pseudo-Random Number Generator (PRNG):
///   Supplying the same seed produces identical datasets across test runs.
/// - Skewed Category Distribution (Pareto / Zipf Principle):
///   High-demand categories (Electrician, Plumber, AC Tech) represent ~60% of listings,
///   accurately mimicking real-world local service markets.
/// - Spatial Clustering:
///   Coordinates are clustered around 21 real Lahore reference areas with Gaussian jitter (~1-3 km).
/// - Correlated Domain Metrics:
///   Experience, completed job counts, ratings, and reviews reflect realistic correlations.
/// - Complexity:
///   Time Complexity: O(N) linear time to generate N providers.
///   Space Complexity: O(N) in-memory allocation.
/// </summary>
public class SyntheticDataGenerator
{
    // 21 real Lahore reference areas (from db/schema/006_seed_reference_data.sql)
    private static readonly (string Name, double Lat, double Lon)[] LahoreAreas =
    [
        ("Johar Town", 31.4697, 74.2728),
        ("Gulberg", 31.5180, 74.3510),
        ("DHA", 31.4750, 74.4050),
        ("Model Town", 31.4833, 74.3167),
        ("Bahria Town", 31.3660, 74.1880),
        ("Wapda Town", 31.4380, 74.2670),
        ("Iqbal Town", 31.5130, 74.2870),
        ("Samanabad", 31.5320, 74.2950),
        ("Garden Town", 31.5030, 74.3220),
        ("Faisal Town", 31.4890, 74.3030),
        ("Lahore Cantt", 31.5200, 74.3700),
        ("Mall Road", 31.5580, 74.3290),
        ("Anarkali", 31.5650, 74.3120),
        ("Shadman", 31.5400, 74.3300),
        ("Township", 31.4500, 74.3050),
        ("Valencia Town", 31.4400, 74.2440),
        ("Muslim Town", 31.5250, 74.3300),
        ("Cavalry Ground", 31.5060, 74.3660),
        ("Sabzazar", 31.4890, 74.2690),
        ("Gulshan-e-Ravi", 31.5400, 74.2900),
        ("UET Lahore", 31.5790, 74.3570)
    ];

    // Reference categories and their valid skills (from db/schema/006_seed_reference_data.sql)
    private static readonly Dictionary<int, (string Name, int[] Skills)> Catalogue = new()
    {
        { 1, ("Electrician", [1, 2, 3, 4, 5]) },
        { 2, ("Plumber", [6, 7, 8, 9, 10]) },
        { 3, ("AC & Appliance Technician", [11, 12, 13, 14, 15, 16]) },
        { 4, ("Carpenter", [17, 18, 19, 20]) },
        { 5, ("Mechanic", [21, 22, 23, 24]) },
        { 6, ("Computer Repair", [25, 26, 27, 28, 29]) },
        { 7, ("Tutor", [30, 31, 32, 33]) },
        { 8, ("Designer", [34, 35, 36]) },
        { 9, ("Tiler", [37, 38, 39]) },
        { 10, ("Painter", [40, 41, 42]) }
    };

    // Skewed probability weights for categories (top 3 represent ~60% of listings)
    private static readonly (int CategoryId, double CumulativeWeight)[] CategoryDistribution =
    [
        (1, 0.25), // Electrician: 25%
        (2, 0.45), // Plumber: 20% (cumulative 45%)
        (3, 0.60), // AC Tech: 15% (cumulative 60%)
        (4, 0.70), // Carpenter: 10%
        (10, 0.80),// Painter: 10%
        (5, 0.86), // Mechanic: 6%
        (6, 0.91), // Computer Repair: 5%
        (7, 0.95), // Tutor: 4%
        (9, 0.98), // Tiler: 3%
        (8, 1.00)  // Designer: 2%
    ];

    private static readonly string[] FirstNames =
    [
        "Muhammad", "Ali", "Ahmed", "Usman", "Bilal", "Hamza", "Tariq", "Zubair",
        "Imran", "Kamran", "Farhan", "Rashid", "Sajid", "Waqas", "Kashif", "Noman"
    ];

    private static readonly string[] LastNames =
    [
        "Khan", "Malik", "Bhatti", "Chaudhry", "Butt", "Sheikh", "Qureshi", "Ansari",
        "Raza", "Mirza", "Shah", "Gondal", "Awan", "Jutt", "Siddiqui"
    ];

    /// <summary>
    /// Generates N providers entirely in memory with deterministic properties.
    /// </summary>
    /// <param name="count">Number of providers to generate (e.g. 1000, 10000, 50000, 100000).</param>
    /// <param name="seed">Random seed for deterministic reproducibility.</param>
    /// <param name="baseDateUtc">Optional anchor date for generated bookings and exceptions.</param>
    public static List<Provider> Generate(int count, int seed = 42, DateTime? baseDateUtc = null)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Provider count must be greater than zero.");
        }

        var rng = new Random(seed);
        var baseDate = baseDateUtc ?? new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc);
        var providers = new List<Provider>(count);

        int nextServiceId = 1;

        for (int i = 1; i <= count; i++)
        {
            // 1. Pick a base area and apply random spatial jitter (approx +/- 0.02 deg ~ 2 km)
            var area = LahoreAreas[rng.Next(LahoreAreas.Length)];
            double jitterLat = (rng.NextDouble() - 0.5) * 0.04;
            double jitterLon = (rng.NextDouble() - 0.5) * 0.04;
            double lat = Math.Round(area.Lat + jitterLat, 6);
            double lon = Math.Round(area.Lon + jitterLon, 6);

            // 2. Experience & performance stats (loosely correlated)
            int experienceYears = rng.Next(1, 26);
            int completedJobs = (int)(experienceYears * rng.Next(3, 12) + rng.Next(0, 20));
            int reviewCount = (int)(completedJobs * (0.35 + rng.NextDouble() * 0.45));
            double ratingAvg = completedJobs > 0
                ? Math.Round(3.6 + rng.NextDouble() * 1.4, 2) // 3.6 to 5.0
                : 0.0;
            int portfolioCount = rng.Next(0, 8);
            double serviceRadiusKm = rng.Next(6, 26); // 6 to 25 km

            string name = $"{FirstNames[rng.Next(FirstNames.Length)]} {LastNames[rng.Next(LastNames.Length)]}";

            var provider = new Provider
            {
                Id = i,
                Name = $"{name} ({area.Name})",
                Latitude = lat,
                Longitude = lon,
                ServiceRadiusKm = serviceRadiusKm,
                ClaimedExperienceYears = experienceYears,
                CompletedJobs = completedJobs,
                RatingAvg = ratingAvg,
                ReviewCount = reviewCount,
                PortfolioCount = portfolioCount,
                Services = new Dictionary<int, ProviderServiceListing>(),
                WeeklyRules = new List<WeeklyAvailabilityRule>(),
                Exceptions = new List<AvailabilityException>(),
                BookedJobs = new List<TimeInterval>()
            };

            // 3. Generate Service Listings (most have 1 category, some multi-skilled have 2)
            int categoryCount = rng.NextDouble() < 0.85 ? 1 : 2;
            var assignedCategories = new HashSet<int>();

            for (int c = 0; c < categoryCount; c++)
            {
                int catId = SampleCategory(rng);
                if (!assignedCategories.Add(catId))
                {
                    continue;
                }

                var catInfo = Catalogue[catId];

                // Pick pricing model: Fixed (40%), Starting (30%), Hourly (20%), Quote (10%)
                double pModelRoll = rng.NextDouble();
                PricingModel priceModel;
                decimal? priceAmount;

                if (pModelRoll < 0.40)
                {
                    priceModel = PricingModel.Fixed;
                    priceAmount = rng.Next(15, 80) * 100m; // 1,500 to 8,000 PKR
                }
                else if (pModelRoll < 0.70)
                {
                    priceModel = PricingModel.Starting;
                    priceAmount = rng.Next(10, 50) * 100m; // 1,000 to 5,000 PKR
                }
                else if (pModelRoll < 0.90)
                {
                    priceModel = PricingModel.Hourly;
                    priceAmount = rng.Next(5, 25) * 100m; // 500 to 2,500 PKR/hr
                }
                else
                {
                    priceModel = PricingModel.Quote;
                    priceAmount = null;
                }

                // Sample skills for this category (at least 2, up to all available)
                var availableSkills = catInfo.Skills;
                int skillsToPick = rng.Next(2, availableSkills.Length + 1);
                var pickedSkills = new HashSet<int>();
                while (pickedSkills.Count < skillsToPick)
                {
                    pickedSkills.Add(availableSkills[rng.Next(availableSkills.Length)]);
                }

                var listing = new ProviderServiceListing(
                    ProviderServiceId: nextServiceId++,
                    CategoryId: catId,
                    Title: $"{catInfo.Name} Services",
                    PriceModel: priceModel,
                    PriceAmount: priceAmount,
                    SkillIds: pickedSkills
                );

                provider.Services[catId] = listing;
            }

            // 4. Generate Weekly Availability Rules
            // Standard working days: Monday (1) through Saturday (6)
            int startMinute = rng.Next(8, 10) * 60; // 8:00 AM (480) or 9:00 AM (540)
            int endMinute = rng.Next(17, 20) * 60;  // 5:00 PM (1020) to 7:00 PM (1140)
            int daysWorking = rng.NextDouble() < 0.75 ? 6 : 5; // 6 days vs 5 days

            for (int day = 1; day <= daysWorking; day++)
            {
                provider.WeeklyRules.Add(new WeeklyAvailabilityRule(day, startMinute, endMinute));
            }

            // 5. Generate occasional exceptions (15% chance of holiday or special window)
            if (rng.NextDouble() < 0.15)
            {
                var exceptionDate = baseDate.AddDays(rng.Next(1, 30));
                var excStart = exceptionDate.AddHours(startMinute / 60.0);
                var excEnd = exceptionDate.AddHours(endMinute / 60.0);
                bool isAvailable = rng.NextDouble() < 0.20; // 80% holiday (unavailable), 20% overtime (available)
                provider.Exceptions.Add(new AvailabilityException(excStart, excEnd, isAvailable));
            }

            // 6. Generate booked job intervals (active bookings)
            // Providers with active completed jobs have a chance to have pending/inprogress jobs
            int activeJobCount = rng.Next(0, 3);
            for (int j = 0; j < activeJobCount; j++)
            {
                var jobDate = baseDate.AddDays(rng.Next(1, 14));
                int jobHour = rng.Next(10, 16);
                var jobStart = jobDate.AddHours(jobHour);
                var jobEnd = jobStart.AddHours(rng.Next(1, 3)); // 1-2 hour duration
                provider.BookedJobs.Add(new TimeInterval(jobStart, jobEnd));
            }

            providers.Add(provider);
        }

        return providers;
    }

    /// <summary>
    /// Samples a category according to the realistic skewed cumulative distribution.
    /// </summary>
    private static int SampleCategory(Random rng)
    {
        double roll = rng.NextDouble();
        foreach (var (categoryId, cumulativeWeight) in CategoryDistribution)
        {
            if (roll <= cumulativeWeight)
            {
                return categoryId;
            }
        }
        return 1;
    }
}
