using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Availync.Api.Search;
using Availync.Core.Models;
using Availync.Data.Catalogue;
using Availync.Data.Locations;
using Availync.Engine.Search;

namespace Availync.Api.AI;

public interface INlpSearchService
{
    Task<NlpSearchResponse> ProcessAsync(NlpSearchRequest request, CancellationToken ct = default);
}

public sealed partial class NlpSearchService : INlpSearchService
{
    private static readonly TimeSpan PktOffset = TimeSpan.FromHours(5);

    private static readonly Dictionary<string, string[]> CategoryAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Electrician"] = new[]
        {
            "electrician", "electric", "electrical", "bijli", "bijlee", "wiring", "wire", "switch",
            "socket", "breaker", "ups", "inverter", "generator", "short circuit", "fan", "light", "bulb"
        },
        ["Plumber"] = new[]
        {
            "plumber", "plumbing", "nal", "nalka", "pipe", "leak", "leakage", "tap", "toilet",
            "washroom", "bathroom", "sink", "tank", "geyser", "motor", "sanitary", "drain"
        },
        ["AC & Appliances"] = new[]
        {
            "ac", "air conditioner", "aircon", "ac technician", "ac mechanic", "cooling", "gas refill",
            "fridge", "refrigerator", "freezer", "deep freezer", "washing machine", "washer", "dryer",
            "microwave", "dispenser", "appliance"
        },
        ["Carpenter"] = new[]
        {
            "carpenter", "carpentry", "wood", "woodwork", "lakri", "furniture", "door", "darwaza",
            "cabinet", "cupboard", "wardrobe", "bed", "table", "chair", "polish", "hinge", "lock"
        },
        ["Mechanic"] = new[]
        {
            "mechanic", "car", "auto", "vehicle", "gari", "gaari", "bike", "motorcycle", "engine",
            "brake", "oil change", "tuning", "car ac", "puncture", "battery"
        },
        ["Computer Repair"] = new[]
        {
            "computer", "laptop", "pc", "windows", "mac", "software", "hardware", "wifi", "network",
            "router", "internet", "data recovery", "printer", "it", "screen repair"
        },
        ["Tutor"] = new[]
        {
            "tutor", "tuition", "teacher", "parhai", "parhana", "math", "maths", "mathematics",
            "physics", "chemistry", "english", "coding", "programming", "o level", "a level", "homework"
        },
        ["Designer"] = new[]
        {
            "designer", "design", "logo", "branding", "graphic", "ui", "ux", "website design",
            "poster", "flyer", "banner", "figma"
        },
        ["Tiler"] = new[]
        {
            "tiler", "tile", "tiles", "marble", "floor", "grout", "grouting", "ceramic"
        },
        ["Painter"] = new[]
        {
            "painter", "paint", "painting", "rang", "wall", "putty", "distemper", "polish", "whitewash"
        }
    };

    private static readonly (string Name, string City, double Lat, double Lng, string[] Tokens)[] KnownPakistanLocations =
    {
        ("Johar Town", "Lahore", 31.4697, 74.2728, new[] { "johar town", "johar" }),
        ("Gulberg", "Lahore", 31.5180, 74.3510, new[] { "gulberg", "gulberg lahore" }),
        ("DHA Lahore", "Lahore", 31.4750, 74.4050, new[] { "dha lahore", "defence lahore" }),
        ("Model Town", "Lahore", 31.4833, 74.3167, new[] { "model town" }),
        ("Bahria Town", "Lahore", 31.3686, 74.1819, new[] { "bahria town", "bahria" }),
        ("Wapda Town", "Lahore", 31.4380, 74.2670, new[] { "wapda town" }),
        ("Iqbal Town", "Lahore", 31.5130, 74.2870, new[] { "iqbal town", "allama iqbal town" }),
        ("Samanabad", "Lahore", 31.5320, 74.2950, new[] { "samanabad" }),
        ("Garden Town", "Lahore", 31.5030, 74.3220, new[] { "garden town" }),
        ("Faisal Town", "Lahore", 31.4890, 74.3030, new[] { "faisal town" }),
        ("Lahore", "Lahore", 31.5204, 74.3587, new[] { "lahore", "lahaur", "lhr" }),
        ("Karachi", "Karachi", 24.8607, 67.0011, new[] { "karachi", "khi" }),
        ("Clifton", "Karachi", 24.8138, 67.0300, new[] { "clifton" }),
        ("Gulshan-e-Iqbal", "Karachi", 24.9200, 67.0900, new[] { "gulshan-e-iqbal", "gulshan e iqbal", "gulshan" }),
        ("Islamabad", "Islamabad", 33.6844, 73.0479, new[] { "islamabad", "isb" }),
        ("F-10", "Islamabad", 33.6938, 73.0124, new[] { "f-10", "f10" }),
        ("F-7", "Islamabad", 33.7215, 73.0561, new[] { "f-7", "f7" }),
        ("G-11", "Islamabad", 33.6686, 72.9960, new[] { "g-11", "g11" }),
        ("Rawalpindi", "Rawalpindi", 33.5651, 73.0169, new[] { "rawalpindi", "pindi", "rwp" }),
        ("Faisalabad", "Faisalabad", 31.4504, 73.1350, new[] { "faisalabad", "fsd" }),
        ("Multan", "Multan", 30.1575, 71.5249, new[] { "multan" }),
        ("Peshawar", "Peshawar", 34.0151, 71.5249, new[] { "peshawar" }),
        ("Quetta", "Quetta", 30.1798, 66.9750, new[] { "quetta" }),
        ("Gujranwala", "Gujranwala", 32.1877, 74.1945, new[] { "gujranwala" }),
        ("Sialkot", "Sialkot", 32.4945, 74.5229, new[] { "sialkot" }),
        ("Hyderabad", "Hyderabad", 25.3960, 68.3578, new[] { "hyderabad" })
    };

    private static readonly JsonElement NlpSchema = JsonDocument.Parse("""
        {
          "type": "object",
          "properties": {
            "intent": { "type": "string", "enum": ["FIND_PROVIDER", "FIND_SERVICE", "MODIFY_SEARCH", "CHECK_AVAILABILITY", "COMPARE_PROVIDERS", "VIEW_PROVIDER_DETAILS", "UNKNOWN"] },
            "category": { "type": "string", "nullable": true },
            "skills": { "type": "array", "items": { "type": "string" } },
            "location": { "type": "string", "nullable": true },
            "radiusKm": { "type": "number", "nullable": true },
            "maxBudgetPkr": { "type": "number", "nullable": true },
            "requestedDate": { "type": "string", "nullable": true },
            "requestedTime": { "type": "string", "nullable": true },
            "minRating": { "type": "number", "nullable": true },
            "confidence": { "type": "number" },
            "needsClarification": { "type": "boolean" },
            "clarificationQuestion": { "type": "string", "nullable": true }
          },
          "required": ["intent", "confidence", "needsClarification"]
        }
        """).RootElement.Clone();

    private readonly ICatalogueNameRepository _catalogue;
    private readonly ILocationRepository _locations;
    private readonly EngineHost _host;
    private readonly SearchPipeline _pipeline;
    private readonly ILlmProviderResolver _llm;
    private readonly ILogger<NlpSearchService> _logger;
    private readonly Microsoft.Extensions.Options.IOptionsMonitor<AiOptions>? _options;

    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private DateTimeOffset _cacheExpiresAt = DateTimeOffset.MinValue;
    private IReadOnlyList<CatalogueName> _cachedCategories = Array.Empty<CatalogueName>();
    private Dictionary<int, IReadOnlyList<CatalogueName>> _cachedSkills = new();

    public NlpSearchService(
        ICatalogueNameRepository catalogue,
        ILocationRepository locations,
        EngineHost host,
        SearchPipeline pipeline,
        ILlmProviderResolver llm,
        ILogger<NlpSearchService> logger,
        Microsoft.Extensions.Options.IOptionsMonitor<AiOptions>? options = null)
    {
        _catalogue = catalogue;
        _locations = locations;
        _host = host;
        _pipeline = pipeline;
        _llm = llm;
        _logger = logger;
        _options = options;
    }

    public async Task<NlpSearchResponse> ProcessAsync(NlpSearchRequest request, CancellationToken ct = default)
    {
        var maxInputChars = Math.Max(120, (_options?.CurrentValue.Limits.SearchMaxInputTokens ?? 400) * 4);
        var original = request.Query?.Trim() ?? string.Empty;
        if (original.Length > maxInputChars)
            original = original[..maxInputChars];

        var policy = AiPurposePolicyGuard.EvaluateSearchQuery(original);
        if (!policy.Allowed)
        {
            var blocked = new ExtractedSearchParamsDto(
                NlpSearchIntent.UNKNOWN, null, null, Array.Empty<int>(), Array.Empty<string>(),
                null, null, null, null, null, 10, null, null, null, null, null, null,
                0, true, policy.RefusalReason ?? "Please enter a valid local service search.",
                Array.Empty<string>());

            return new NlpSearchResponse(
                original, NormalizeQuery(original), blocked, "PolicyGuard",
                "PolicyGuard", "rule-based", false, null, false, null, null);
        }

        var normalized = NormalizeQuery(original);

        if (string.IsNullOrWhiteSpace(normalized))
        {
            var emptyExtracted = new ExtractedSearchParamsDto(
                NlpSearchIntent.UNKNOWN, null, null, Array.Empty<int>(), Array.Empty<string>(),
                null, null, null, null, null, 10, null, null, null, null, null, null,
                0, true, "Please describe the service you need (for example: 'Electrician in Johar Town Lahore under 3000').",
                Array.Empty<string>());

            return new NlpSearchResponse(
                original, normalized, emptyExtracted, "RuleBased",
                null, null, false, null, false, null, null);
        }

        var (categories, skillsByCategory) = await GetCatalogueAsync(ct);

        // 1. Deterministic rule-based pass
        var rule = ExtractRuleBased(normalized, request, categories, skillsByCategory);

        string resolutionMode = "RuleBased";
        string? providerUsed = null;
        string? modelUsed = null;
        bool fallbackUsed = false;
        string? fallbackReason = null;

        var finalParams = rule;

        // 2. Call LLM only when rule-based extraction is uncertain and the query isn't already flagged ambiguous
        var needsLlm = !rule.NeedsClarification &&
                       (rule.CategoryId is null || rule.Confidence < 0.72);

        if (needsLlm)
        {
            try
            {
                var catList = string.Join(", ", categories.Select(c => c.Name));
                var systemPrompt =
                    "You are Availync's NLP Search Query Parser for Pakistan local services. " +
                    "Convert the user's English or Roman Urdu search into structured JSON. " +
                    $"Valid Availync categories ONLY: [{catList}]. " +
                    "Never invent categories. If the request is ambiguous (e.g., 'someone for my machine' without saying washing machine, car, or laptop), set needsClarification=true and ask a short clarifying question. " +
                    $"Today in PKT (+05:00) is {DateTimeOffset.UtcNow.ToOffset(PktOffset):yyyy-MM-dd (dddd)}.";

                var maxOutputTokens = _options?.CurrentValue.Limits.SearchMaxOutputTokens ?? 384;
                var llmRes = await _llm.ExtractStructuredAsync<LlmNlpExtractionDto>(
                    new LlmStructuredRequest(systemPrompt, original, NlpSchema, MaxOutputTokens: maxOutputTokens, RequestId: request.RequestId, AccountKey: request.AccountKey),
                    ct);

                providerUsed = llmRes.ProviderUsed;
                modelUsed = llmRes.ModelUsed;
                fallbackUsed = llmRes.FallbackUsed;
                fallbackReason = llmRes.FallbackReason;
                resolutionMode = $"Hybrid+{llmRes.ProviderUsed}";

                finalParams = await MergeAndValidateLlmAsync(rule, llmRes.Data, request, categories, skillsByCategory, ct);
            }
            catch (Exception ex) when (ex is LlmCallException or OperationCanceledException)
            {
                _logger.LogWarning(ex, "LLM NLP fallback failed; continuing with deterministic extraction.");
                fallbackReason = ex.Message;
            }
        }

        // Resolve location against repository if we have text but no coordinates yet
        if (!finalParams.Latitude.HasValue && !string.IsNullOrWhiteSpace(finalParams.LocationText))
        {
            var resolved = await ResolveLocationFromRepoAsync(finalParams.LocationText, ct);
            if (resolved is not null)
            {
                finalParams = finalParams with
                {
                    CityName = resolved.CityName ?? resolved.Name,
                    AreaName = resolved.LocationType.Equals("City", StringComparison.OrdinalIgnoreCase) ? null : resolved.Name,
                    Latitude = resolved.Latitude,
                    Longitude = resolved.Longitude
                };
            }
            else
            {
                var unresolved = finalParams.UnresolvedEntities.ToList();
                if (!unresolved.Contains($"location:{finalParams.LocationText}"))
                    unresolved.Add($"location:{finalParams.LocationText}");
                finalParams = finalParams with { UnresolvedEntities = unresolved };
            }
        }

        // Execute DSA SearchPipeline only when validated & unambiguous & location+category present
        bool searchExecuted = false;
        SearchQuery? executedQuery = null;
        object? searchResponse = null;

        if (request.ExecuteSearch &&
            !finalParams.NeedsClarification &&
            finalParams.CategoryId is > 0 &&
            finalParams.Latitude.HasValue &&
            finalParams.Longitude.HasValue &&
            _host.IsReady)
        {
            executedQuery = new SearchQuery
            {
                CategoryId = finalParams.CategoryId.Value,
                RequiredSkillIds = finalParams.SkillIds.ToHashSet(),
                CustomerLatitude = finalParams.Latitude.Value,
                CustomerLongitude = finalParams.Longitude.Value,
                SearchRadiusKm = finalParams.SearchRadiusKm > 0 ? finalParams.SearchRadiusKm : 10,
                RequestedStartUtc = finalParams.RequestedStartUtc,
                RequestedEndUtc = finalParams.RequestedEndUtc,
                Budget = finalParams.Budget?.Maximum,
                MinRating = finalParams.MinRating,
                MinExperienceYears = finalParams.MinExperienceYears,
                TopK = 15
            };

            var snapshot = _host.CurrentSnapshot;
            var outcome = _pipeline.Search(snapshot, executedQuery);
            if (outcome.IsValid)
            {
                searchExecuted = true;
                searchResponse = BuildSearchResponse(snapshot, outcome);
            }
        }

        return new NlpSearchResponse(
            original,
            normalized,
            finalParams,
            resolutionMode,
            providerUsed,
            modelUsed,
            fallbackUsed,
            fallbackReason,
            searchExecuted,
            executedQuery,
            searchResponse);
    }

    private ExtractedSearchParamsDto ExtractRuleBased(
        string normalized,
        NlpSearchRequest request,
        IReadOnlyList<CatalogueName> categories,
        Dictionary<int, IReadOnlyList<CatalogueName>> skillsByCategory)
    {
        var unresolved = new List<string>();

        // Check explicit ambiguity (e.g. "someone for my machine" without type)
        if ((ContainsWholeOrPrefix(normalized, "machine") || ContainsWholeOrPrefix(normalized, "masheen")) &&
            !ContainsWholeOrPrefix(normalized, "washing") && !ContainsWholeOrPrefix(normalized, "sewing") &&
            !ContainsWholeOrPrefix(normalized, "fridge") && !ContainsWholeOrPrefix(normalized, "ac") &&
            !ContainsWholeOrPrefix(normalized, "car") && !ContainsWholeOrPrefix(normalized, "laptop"))
        {
            return new ExtractedSearchParamsDto(
                NlpSearchIntent.FIND_SERVICE,
                null, null, Array.Empty<int>(), Array.Empty<string>(),
                null, null, null, null, null, 10, null, null, null, null, null, null,
                0.35, true,
                "Do you need help repairing a washing machine, a sewing machine, or another type of appliance?",
                unresolved);
        }

        // Intent
        var intent = NlpSearchIntent.FIND_PROVIDER;
        if (normalized.Contains("instead") || normalized.Contains("change ") || normalized.Contains("make it ") || normalized.Contains("cheaper"))
            intent = NlpSearchIntent.MODIFY_SEARCH;
        else if (normalized.Contains("compare") || normalized.Contains("better"))
            intent = NlpSearchIntent.COMPARE_PROVIDERS;
        else if (normalized.Contains("available") || normalized.Contains("availability") || normalized.Contains("free"))
            intent = NlpSearchIntent.CHECK_AVAILABILITY;
        else if (normalized.Contains("repair") || normalized.Contains("fix") || normalized.Contains("karwani") || normalized.Contains("karwana") || normalized.Contains("kharab"))
            intent = NlpSearchIntent.FIND_SERVICE;

        // Category match: exact category name, then alias keywords
        CatalogueName? matchedCat = categories.FirstOrDefault(c =>
            normalized.Contains(c.Name.ToLowerInvariant()));

        if (matchedCat is null)
        {
            var bestScore = 0;
            foreach (var cat in categories)
            {
                if (!CategoryAliases.TryGetValue(cat.Name, out var aliases)) continue;
                var score = aliases.Count(alias => ContainsWholeOrPrefix(normalized, alias));
                if (score > bestScore)
                {
                    bestScore = score;
                    matchedCat = cat;
                }
            }
        }

        if (matchedCat is null && request.DefaultCategoryId is > 0)
        {
            matchedCat = categories.FirstOrDefault(c => c.Id == request.DefaultCategoryId.Value);
        }

        // Skills match inside matched category
        var matchedSkillIds = new List<int>();
        var matchedSkillNames = new List<string>();
        if (matchedCat is not null && skillsByCategory.TryGetValue(matchedCat.Id, out var catSkills))
        {
            foreach (var skill in catSkills)
            {
                var skillNorm = skill.Name.ToLowerInvariant();
                if (normalized.Contains(skillNorm))
                {
                    matchedSkillIds.Add(skill.Id);
                    matchedSkillNames.Add(skill.Name);
                }
            }
        }

        // Radius
        double radiusKm = 10;
        var radiusMatch = RadiusRegex().Match(normalized);
        if (radiusMatch.Success && double.TryParse(radiusMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRadius))
        {
            if (parsedRadius is >= 1 and <= 100) radiusKm = parsedRadius;
        }

        // Budget (avoid confusing km or rating numbers)
        decimal? maxBudget = null;
        var budgetMatch = BudgetRegex().Match(normalized);
        if (budgetMatch.Success)
        {
            var numStr = budgetMatch.Groups[1].Value.Replace(",", "");
            if (decimal.TryParse(numStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var rawBudget))
            {
                if (budgetMatch.Groups[2].Success && budgetMatch.Groups[2].Value.Equals("k", StringComparison.OrdinalIgnoreCase))
                    rawBudget *= 1000m;
                if (rawBudget >= 100m && rawBudget <= 1_000_000m)
                    maxBudget = rawBudget;
            }
        }
        else
        {
            var suffixBudget = BudgetSuffixRegex().Match(normalized);
            if (suffixBudget.Success)
            {
                var numStr = suffixBudget.Groups[1].Value.Replace(",", "");
                if (decimal.TryParse(numStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var rawBudget))
                {
                    if (suffixBudget.Groups[2].Success && suffixBudget.Groups[2].Value.Equals("k", StringComparison.OrdinalIgnoreCase))
                        rawBudget *= 1000m;
                    if (rawBudget >= 100m && rawBudget <= 1_000_000m)
                        maxBudget = rawBudget;
                }
            }
        }

        // Min rating
        double? minRating = null;
        var ratingMatch = RatingRegex().Match(normalized);
        if (ratingMatch.Success && double.TryParse(ratingMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rVal))
        {
            if (rVal is >= 1 and <= 5) minRating = rVal;
        }

        // Min experience years
        int? minExp = null;
        var expMatch = ExperienceRegex().Match(normalized);
        if (expMatch.Success && int.TryParse(expMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expVal))
        {
            if (expVal is >= 1 and <= 50) minExp = expVal;
        }

        // Date & Time (PKT)
        var (reqDate, reqTime, startUtc, endUtc, needsTimeClarification, timeClarification) = ExtractDateTimePkt(normalized);

        // Location from known Pakistan tokens or defaults
        string? locText = null;
        string? cityName = null;
        string? areaName = null;
        double? lat = null;
        double? lng = null;

        foreach (var loc in KnownPakistanLocations)
        {
            if (loc.Tokens.Any(t => ContainsWholeOrPrefix(normalized, t)))
            {
                locText = loc.Name;
                cityName = loc.City;
                areaName = loc.Name.Equals(loc.City, StringComparison.OrdinalIgnoreCase) ? null : loc.Name;
                lat = loc.Lat;
                lng = loc.Lng;
                break;
            }
        }

        if (lat is null)
        {
            // Check "in <place>" or "near <place>"
            var locPhrase = LocationPhraseRegex().Match(normalized);
            if (locPhrase.Success)
            {
                var candidate = locPhrase.Groups[1].Value.Trim();
                if (!candidate.Equals("me", StringComparison.OrdinalIgnoreCase) &&
                    !candidate.Equals("my area", StringComparison.OrdinalIgnoreCase) &&
                    candidate.Length >= 3)
                {
                    locText = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(candidate);
                }
            }
        }

        if (lat is null && request.CustomerLatitude.HasValue && request.CustomerLongitude.HasValue)
        {
            lat = request.CustomerLatitude;
            lng = request.CustomerLongitude;
            cityName ??= request.DefaultCity;
            areaName ??= request.DefaultArea;
            locText ??= areaName ?? cityName ?? "Current location";
        }
        else if (lat is null && !string.IsNullOrWhiteSpace(request.DefaultCity))
        {
            var fallbackLoc = KnownPakistanLocations.FirstOrDefault(l =>
                (!string.IsNullOrWhiteSpace(request.DefaultArea) && l.Name.Equals(request.DefaultArea, StringComparison.OrdinalIgnoreCase)) ||
                l.City.Equals(request.DefaultCity, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(fallbackLoc.Name))
            {
                cityName = fallbackLoc.City;
                areaName = fallbackLoc.Name.Equals(fallbackLoc.City, StringComparison.OrdinalIgnoreCase) ? null : fallbackLoc.Name;
                lat = fallbackLoc.Lat;
                lng = fallbackLoc.Lng;
                locText ??= areaName ?? cityName;
            }
        }

        var confidence = matchedCat is not null ? 0.85 : 0.30;
        if (matchedCat is not null && lat is not null) confidence = 0.92;

        return new ExtractedSearchParamsDto(
            intent,
            matchedCat?.Id,
            matchedCat?.Name,
            matchedSkillIds,
            matchedSkillNames,
            locText,
            cityName,
            areaName,
            lat,
            lng,
            radiusKm,
            maxBudget.HasValue ? new ExtractedBudgetDto(maxBudget.Value) : null,
            reqDate,
            reqTime,
            startUtc,
            endUtc,
            minRating,
            confidence,
            needsTimeClarification,
            timeClarification,
            unresolved,
            minExp);
    }

    private async Task<ExtractedSearchParamsDto> MergeAndValidateLlmAsync(
        ExtractedSearchParamsDto rule,
        LlmNlpExtractionDto llm,
        NlpSearchRequest request,
        IReadOnlyList<CatalogueName> categories,
        Dictionary<int, IReadOnlyList<CatalogueName>> skillsByCategory,
        CancellationToken ct)
    {
        var unresolved = rule.UnresolvedEntities.ToList();

        var intent = rule.Intent;
        if (!string.IsNullOrWhiteSpace(llm.Intent) && Enum.TryParse<NlpSearchIntent>(llm.Intent, true, out var parsedIntent))
        {
            intent = parsedIntent;
        }

        // Validate category against real catalogue ONLY
        int? catId = rule.CategoryId;
        string? catName = rule.CategoryName;
        if (catId is null && !string.IsNullOrWhiteSpace(llm.Category))
        {
            var match = categories.FirstOrDefault(c =>
                c.Name.Equals(llm.Category.Trim(), StringComparison.OrdinalIgnoreCase) ||
                c.Name.Contains(llm.Category.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                catId = match.Id;
                catName = match.Name;
            }
            else
            {
                unresolved.Add($"category:{llm.Category.Trim()}");
            }
        }

        // Validate skills against real catalogue
        var skillIds = rule.SkillIds.ToList();
        var skillNames = rule.SkillNames.ToList();
        if (catId.HasValue && llm.Skills is { Count: > 0 } && skillsByCategory.TryGetValue(catId.Value, out var validSkills))
        {
            foreach (var rawSkill in llm.Skills)
            {
                var sk = validSkills.FirstOrDefault(s =>
                    s.Name.Equals(rawSkill.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains(rawSkill.Trim(), StringComparison.OrdinalIgnoreCase));
                if (sk is not null && !skillIds.Contains(sk.Id))
                {
                    skillIds.Add(sk.Id);
                    skillNames.Add(sk.Name);
                }
            }
        }

        // Location validation
        var locText = rule.LocationText ?? llm.Location?.Trim();
        var cityName = rule.CityName;
        var areaName = rule.AreaName;
        var lat = rule.Latitude;
        var lng = rule.Longitude;
        if (lat is null && !string.IsNullOrWhiteSpace(locText))
        {
            var known = KnownPakistanLocations.FirstOrDefault(l =>
                l.Tokens.Any(t => locText.Contains(t, StringComparison.OrdinalIgnoreCase)));
            if (!string.IsNullOrEmpty(known.Name))
            {
                cityName = known.City;
                areaName = known.Name.Equals(known.City, StringComparison.OrdinalIgnoreCase) ? null : known.Name;
                lat = known.Lat;
                lng = known.Lng;
            }
            else
            {
                var repoLoc = await ResolveLocationFromRepoAsync(locText, ct);
                if (repoLoc is not null)
                {
                    cityName = repoLoc.CityName ?? repoLoc.Name;
                    areaName = repoLoc.LocationType.Equals("City", StringComparison.OrdinalIgnoreCase) ? null : repoLoc.Name;
                    lat = repoLoc.Latitude;
                    lng = repoLoc.Longitude;
                }
            }
        }

        var radiusKm = rule.SearchRadiusKm;
        if (llm.RadiusKm is >= 1 and <= 100) radiusKm = llm.RadiusKm.Value;

        var budget = rule.Budget;
        if (budget is null && llm.MaxBudgetPkr is >= 100m and <= 1_000_000m)
            budget = new ExtractedBudgetDto(llm.MaxBudgetPkr.Value);

        var minRating = rule.MinRating;
        if (minRating is null && llm.MinRating is >= 1 and <= 5)
            minRating = llm.MinRating.Value;

        var reqDate = rule.RequestedDate;
        var reqTime = rule.RequestedTime;
        var startUtc = rule.RequestedStartUtc;
        var endUtc = rule.RequestedEndUtc;
        if (startUtc is null && !string.IsNullOrWhiteSpace(llm.RequestedDate))
        {
            if (DateOnly.TryParseExact(llm.RequestedDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                reqDate = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var t = TimeOnly.TryParse(llm.RequestedTime?.Trim(), out var parsedTime) ? parsedTime : new TimeOnly(10, 0);
                reqTime ??= t.ToString("HH:mm", CultureInfo.InvariantCulture);
                var pktStart = new DateTimeOffset(d.Year, d.Month, d.Day, t.Hour, t.Minute, 0, PktOffset);
                startUtc = pktStart.UtcDateTime;
                endUtc = pktStart.AddHours(2).UtcDateTime;
            }
        }

        var needsClarification = llm.NeedsClarification == true || catId is null;
        var clarification = llm.ClarificationQuestion;
        if (needsClarification && string.IsNullOrWhiteSpace(clarification))
        {
            clarification = "Which type of service do you need (for example: Electrician, Plumber, AC & Appliances, Carpenter, Mechanic, or Computer Repair)?";
        }

        var conf = Math.Clamp(llm.Confidence ?? (catId.HasValue ? 0.8 : 0.4), 0, 1);

        return new ExtractedSearchParamsDto(
            intent, catId, catName, skillIds, skillNames,
            locText, cityName, areaName, lat, lng, radiusKm,
            budget, reqDate, reqTime, startUtc, endUtc, minRating,
            conf, needsClarification, clarification, unresolved);
    }

    private async Task<LocationItemDto?> ResolveLocationFromRepoAsync(string locationText, CancellationToken ct)
    {
        var matches = await _locations.SearchAsync(locationText, null, 5, ct);
        return matches.FirstOrDefault();
    }

    private async Task<(IReadOnlyList<CatalogueName> Categories, Dictionary<int, IReadOnlyList<CatalogueName>> Skills)> GetCatalogueAsync(CancellationToken ct)
    {
        if (DateTimeOffset.UtcNow < _cacheExpiresAt && _cachedCategories.Count > 0)
            return (_cachedCategories, _cachedSkills);

        await _cacheLock.WaitAsync(ct);
        try
        {
            if (DateTimeOffset.UtcNow < _cacheExpiresAt && _cachedCategories.Count > 0)
                return (_cachedCategories, _cachedSkills);

            var cats = await _catalogue.GetActiveCategoriesAsync(ct);
            var skillMap = new Dictionary<int, IReadOnlyList<CatalogueName>>();
            foreach (var c in cats)
            {
                skillMap[c.Id] = await _catalogue.GetActiveSkillsForCategoryAsync(c.Id, ct);
            }

            _cachedCategories = cats;
            _cachedSkills = skillMap;
            _cacheExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
            return (cats, skillMap);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private static (string? ReqDate, string? ReqTime, DateTime? StartUtc, DateTime? EndUtc, bool NeedsClarification, string? ClarificationQuestion) ExtractDateTimePkt(string normalized)
    {
        var nowPkt = DateTimeOffset.UtcNow.ToOffset(PktOffset);
        DateOnly? date = null;

        if (ContainsWholeOrPrefix(normalized, "today") || ContainsWholeOrPrefix(normalized, "aaj"))
            date = DateOnly.FromDateTime(nowPkt.DateTime);
        else if (ContainsWholeOrPrefix(normalized, "tomorrow") || ContainsWholeOrPrefix(normalized, "kal"))
            date = DateOnly.FromDateTime(nowPkt.DateTime.AddDays(1));
        else if (normalized.Contains("day after tomorrow") || ContainsWholeOrPrefix(normalized, "parso"))
            date = DateOnly.FromDateTime(nowPkt.DateTime.AddDays(2));

        // Detect explicit day-period qualifiers (English + Roman Urdu spellings)
        string? period = null;
        if (ContainsWholeOrPrefix(normalized, "morning") || ContainsWholeOrPrefix(normalized, "subah") || ContainsWholeOrPrefix(normalized, "fajr"))
            period = "morning";
        else if (ContainsWholeOrPrefix(normalized, "afternoon") || ContainsWholeOrPrefix(normalized, "dopehar") || ContainsWholeOrPrefix(normalized, "dopahar") || ContainsWholeOrPrefix(normalized, "dophar"))
            period = "afternoon";
        else if (ContainsWholeOrPrefix(normalized, "evening") || ContainsWholeOrPrefix(normalized, "shaam") || ContainsWholeOrPrefix(normalized, "sham"))
            period = "evening";
        else if (ContainsWholeOrPrefix(normalized, "night") || ContainsWholeOrPrefix(normalized, "raat") || ContainsWholeOrPrefix(normalized, "rat"))
            period = "night";

        TimeOnly? time = null;
        bool needsClarification = false;
        string? clarificationQuestion = null;

        var englishTimeMatch = ExplicitTimeRegex().Match(normalized);
        var romanUrduTimeMatch = !englishTimeMatch.Success ? RomanUrduTimeRegex().Match(normalized) : Match.Empty;

        if (englishTimeMatch.Success && int.TryParse(englishTimeMatch.Groups[1].Value, out var eHr))
        {
            var eMin = englishTimeMatch.Groups[2].Success && int.TryParse(englishTimeMatch.Groups[2].Value, out var em) ? em : 0;
            var ampm = englishTimeMatch.Groups[3].Value.ToLowerInvariant();
            if (eHr is < 1 or > 12 || eMin is < 0 or > 59)
            {
                needsClarification = true;
                clarificationQuestion = "That time does not look valid. Please enter a valid time such as 10:00 AM, 3:00 PM, subah 10 baje, or shaam 5 baje.";
            }
            else
            {
                if (ampm == "pm" && eHr < 12) eHr += 12;
                else if (ampm == "am" && eHr == 12) eHr = 0;
                time = new TimeOnly(eHr, eMin);
            }
        }
        else if (romanUrduTimeMatch.Success && int.TryParse(romanUrduTimeMatch.Groups[1].Value, out var rHr))
        {
            var rMin = romanUrduTimeMatch.Groups[2].Success && int.TryParse(romanUrduTimeMatch.Groups[2].Value, out var rm) ? rm : 0;
            var explicitAmPm = romanUrduTimeMatch.Groups[3].Success
                ? romanUrduTimeMatch.Groups[3].Value.ToLowerInvariant()
                : null;

            if (!string.IsNullOrEmpty(explicitAmPm))
            {
                if (rHr is < 1 or > 12 || rMin is < 0 or > 59)
                {
                    needsClarification = true;
                    clarificationQuestion = "That time does not look valid. Please enter a valid time such as 10:00 AM, 3:00 PM, subah 10 baje, or shaam 5 baje.";
                }
                else
                {
                    if (explicitAmPm == "pm" && rHr < 12) rHr += 12;
                    else if (explicitAmPm == "am" && rHr == 12) rHr = 0;
                    time = new TimeOnly(rHr, rMin);
                }
            }
            else if (rHr is < 0 or > 23 || rMin is < 0 or > 59)
            {
                needsClarification = true;
                clarificationQuestion = "That time does not look valid. Please enter a valid time such as 10:00 AM, 3:00 PM, subah 10 baje, or shaam 5 baje.";
            }
            else if (rHr == 0 || rHr >= 13)
            {
                // Unambiguous 24-hour clock value (e.g., 15 bje -> 15:00)
                time = new TimeOnly(rHr, rMin);
            }
            else if (period is not null)
            {
                var resolvedHr = period switch
                {
                    "morning" => rHr == 12 ? 0 : rHr,
                    "afternoon" => rHr == 12 ? 12 : rHr + 12,
                    "evening" => rHr == 12 ? 12 : rHr + 12,
                    "night" => rHr == 12 ? 0 : (rHr >= 6 ? rHr + 12 : rHr),
                    _ => rHr
                };
                time = new TimeOnly(resolvedHr, rMin);
            }
            else
            {
                // Ambiguous 1-12 hour without AM/PM or period qualifier (e.g., "3 bje chahiye")
                needsClarification = true;
                clarificationQuestion = $"Did you mean {rHr}:{rMin:D2} AM or {rHr}:{rMin:D2} PM?";
            }
        }
        else if (period is not null)
        {
            time = period switch
            {
                "morning" => new TimeOnly(9, 0),
                "afternoon" => new TimeOnly(13, 0),
                "evening" => new TimeOnly(17, 0),
                "night" => new TimeOnly(20, 0),
                _ => null
            };
        }

        if (needsClarification)
        {
            return (
                date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                null,
                null,
                null,
                true,
                clarificationQuestion);
        }

        if (date is null && time is null)
            return (null, null, null, null, false, null);

        var resolvedDate = date ?? DateOnly.FromDateTime(nowPkt.DateTime);
        var resolvedTime = time ?? new TimeOnly(10, 0);

        var startPkt = new DateTimeOffset(
            resolvedDate.Year, resolvedDate.Month, resolvedDate.Day,
            resolvedTime.Hour, resolvedTime.Minute, 0, PktOffset);

        return (
            resolvedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            resolvedTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            startPkt.UtcDateTime,
            startPkt.AddHours(2).UtcDateTime,
            false,
            null);
    }

    private static object BuildSearchResponse(SearchSnapshot snapshot, SearchOutcome outcome)
    {
        return new
        {
            results = outcome.Hits.Select(hit =>
            {
                snapshot.Providers.TryGetValue(hit.Match.ProviderId, out var provider);
                return new
                {
                    provider = provider is null ? null : new
                    {
                        id = provider.Id,
                        name = provider.Name,
                        rating = provider.RatingAvg,
                        reviewCount = provider.ReviewCount,
                        completedJobs = provider.CompletedJobs,
                        claimedExperienceYears = provider.ClaimedExperienceYears
                    },
                    score = hit.Match.RankingScore,
                    distanceKm = hit.Match.DistanceKm,
                    budgetStatus = hit.Match.BudgetStatus.ToString(),
                    quotedPrice = hit.Match.QuotedPrice,
                    reasons = hit.Match.ScoreExplanations,
                    relaxedRequirements = hit.RelaxedRequirements,
                    isRelaxed = hit.IsRelaxed
                };
            }),
            stageFunnel = outcome.Funnel,
            independentCounts = outcome.IndependentCounts,
            diagnosis = outcome.Diagnosis,
            relaxationSuggestions = outcome.Suggestions,
            appliedRelaxations = outcome.AppliedOverrides
        };
    }

    private static string NormalizeQuery(string raw)
    {
        var collapsed = Regex.Replace(raw.Trim().ToLowerInvariant(), @"\s+", " ");
        collapsed = Regex.Replace(collapsed, @"\bmujhy\b", "mujhe");
        collapsed = Regex.Replace(collapsed, @"\bchahye\b|\bchaheye\b|\bchahie\b", "chahiye");
        collapsed = Regex.Replace(collapsed, @"\bkrna\b", "karna");
        collapsed = Regex.Replace(collapsed, @"\bkrwana\b", "karwana");
        collapsed = Regex.Replace(collapsed, @"\bkrwani\b", "karwani");
        collapsed = Regex.Replace(collapsed, @"\baik\b", "ek");
        collapsed = collapsed
            .Replace("electrition", "electrician")
            .Replace("electrcian", "electrician")
            .Replace("electritian", "electrician")
            .Replace("electrishun", "electrician")
            .Replace("plumer", "plumber")
            .Replace("plambar", "plumber")
            .Replace("plumbur", "plumber")
            .Replace("mechanc", "mechanic")
            .Replace("macanic", "mechanic")
            .Replace("mackanic", "mechanic")
            .Replace("carpanter", "carpenter")
            .Replace("carpainter", "carpenter")
            .Replace("computor", "computer")
            .Replace("tution", "tuition")
            .Replace("tuitor", "tutor")
            .Replace("paintar", "painter")
            .Replace("desiner", "designer")
            .Replace("airconditioner", "air conditioner")
            .Replace("lahor ", "lahore ")
            .Replace("krachi", "karachi")
            .Replace("islambad", "islamabad")
            .Replace("rawalpandi", "rawalpindi")
            .Replace("faislabad", "faisalabad")
            .Replace("gulburg", "gulberg")
            .Replace("cliffton", "clifton");
        return collapsed;
    }

    private static bool ContainsWholeOrPrefix(string text, string token)
    {
        return Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(token)}(?![a-z0-9])", RegexOptions.IgnoreCase);
    }

    [GeneratedRegex(@"(?:within|around|radius|under)?\s*(\d+(?:\.\d+)?)\s*(?:km|kms|kilometers?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RadiusRegex();

    [GeneratedRegex(@"(?:under|below|less\s+than|max|maximum|budget|within|pkr|rs\.?)\s*(\d[\d,]*(?:\.\d+)?)\s*(k)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex BudgetRegex();

    [GeneratedRegex(@"\b(\d[\d,]*(?:\.\d+)?)\s*(k)?\s*(?:pkr|rs\.?|rupees|se\s+kam|tak)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BudgetSuffixRegex();

    [GeneratedRegex(@"\b([1-5](?:\.\d)?)\s*(?:\+)?\s*(?:star|stars|rating)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RatingRegex();

    [GeneratedRegex(@"\b(\d{1,2})\s*(?:\+)?\s*(?:years?|yrs?|saal)\s*(?:of\s+)?(?:experience|exp|tajurba)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExperienceRegex();

    [GeneratedRegex(@"\b(?:in|near|at|around|mein|main)\s+([a-z0-9][a-z0-9\s\-]{2,30}?)(?=\s+(?:under|below|less|within|for|who|with|tomorrow|today|kal|aaj|subah|shaam|at|on|budget|\d)|$)", RegexOptions.IgnoreCase)]
    private static partial Regex LocationPhraseRegex();

    [GeneratedRegex(@"\b(\d{1,2})(?::(\d{2}))?\s*(am|pm)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExplicitTimeRegex();

    [GeneratedRegex(@"\b(\d{1,2})(?::(\d{2}))?\s*(?:bje|baje|bajay|bajey|baja|bjy)\b(?:\s*(am|pm)\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex RomanUrduTimeRegex();
}
