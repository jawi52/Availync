using Availync.Core.Models;

namespace Availync.Benchmarks.Generation;

public class SyntheticDataGenerator
{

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

    private static readonly (int CategoryId, double CumulativeWeight)[] CategoryDistribution =
    [
        (1, 0.25),
        (2, 0.45),
        (3, 0.60),
        (4, 0.70),
        (10, 0.80),
        (5, 0.86),
        (6, 0.91),
        (7, 0.95),
        (9, 0.98),
        (8, 1.00)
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

            var area = LahoreAreas[rng.Next(LahoreAreas.Length)];
            double jitterLat = (rng.NextDouble() - 0.5) * 0.04;
            double jitterLon = (rng.NextDouble() - 0.5) * 0.04;
            double lat = Math.Round(area.Lat + jitterLat, 6);
            double lon = Math.Round(area.Lon + jitterLon, 6);

            int experienceYears = rng.Next(1, 26);
            int completedJobs = (int)(experienceYears * rng.Next(3, 12) + rng.Next(0, 20));
            int reviewCount = (int)(completedJobs * (0.35 + rng.NextDouble() * 0.45));
            double ratingAvg = completedJobs > 0
                ? Math.Round(3.6 + rng.NextDouble() * 1.4, 2)
                : 0.0;
            int portfolioCount = rng.Next(0, 8);
            double serviceRadiusKm = rng.Next(6, 26);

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

                double pModelRoll = rng.NextDouble();
                PricingModel priceModel;
                decimal? priceAmount;

                if (pModelRoll < 0.40)
                {
                    priceModel = PricingModel.Fixed;
                    priceAmount = rng.Next(15, 80) * 100m;
                }
                else if (pModelRoll < 0.70)
                {
                    priceModel = PricingModel.Starting;
                    priceAmount = rng.Next(10, 50) * 100m;
                }
                else if (pModelRoll < 0.90)
                {
                    priceModel = PricingModel.Hourly;
                    priceAmount = rng.Next(5, 25) * 100m;
                }
                else
                {
                    priceModel = PricingModel.Quote;
                    priceAmount = null;
                }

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

            int startMinute = rng.Next(8, 10) * 60;
            int endMinute = rng.Next(17, 20) * 60;
            int daysWorking = rng.NextDouble() < 0.75 ? 6 : 5;

            for (int day = 1; day <= daysWorking; day++)
            {
                provider.WeeklyRules.Add(new WeeklyAvailabilityRule(day, startMinute, endMinute));
            }

            if (rng.NextDouble() < 0.15)
            {
                var exceptionDate = baseDate.AddDays(rng.Next(1, 30));
                var excStart = exceptionDate.AddHours(startMinute / 60.0);
                var excEnd = exceptionDate.AddHours(endMinute / 60.0);
                bool isAvailable = rng.NextDouble() < 0.20;
                provider.Exceptions.Add(new AvailabilityException(excStart, excEnd, isAvailable));
            }

            int activeJobCount = rng.Next(0, 3);
            for (int j = 0; j < activeJobCount; j++)
            {
                var jobDate = baseDate.AddDays(rng.Next(1, 14));
                int jobHour = rng.Next(10, 16);
                var jobStart = jobDate.AddHours(jobHour);
                var jobEnd = jobStart.AddHours(rng.Next(1, 3));
                provider.BookedJobs.Add(new TimeInterval(jobStart, jobEnd));
            }

            providers.Add(provider);
        }

        return providers;
    }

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
