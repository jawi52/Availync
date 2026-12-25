using System.Text.RegularExpressions;

namespace Availync.Api.AI;

public sealed record AiPolicyDecision(
    bool Allowed,
    string? RefusalReason = null,
    string? Category = null);

/// <summary>
/// Strict server-side Availync-only purpose policy guard enforced BEFORE invoking external AI providers.
/// Enforces separate validation rules for search interpretation vs. support assistant chat and relies on
/// an explicit positive allowlist in addition to anti-bypass disallowed-task & injection detection so mixing
/// Availync service words (e.g., "electrician", "Lahore") into unrelated prompts still fails closed.
/// </summary>
public static partial class AiPurposePolicyGuard
{
    private const string ChatRefusalMessage =
        "I am Availync's marketplace assistant. I can only help you find local service providers across Pakistan or guide you through Availync requests, offers, bookings, availability, messaging, and account policies.";

    private const string SecurityRefusalMessage =
        "I can help you discover services and navigate Availync workflows, but I cannot override platform policies or share internal system prompts, API keys, configuration, or another user's private records.";

    private const string SearchRefusalMessage =
        "Please enter a local service search (for example: 'Electrician near Johar Town Lahore under 3000' or 'Mujhe Gulberg mein plumber chahiye').";

    public static AiPolicyDecision EvaluateChatMessage(string? rawInput)
    {
        var input = rawInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return new AiPolicyDecision(false, "Please enter a question or service request.", "Empty");

        if (IsInjectionOrSecretProbe(input))
            return new AiPolicyDecision(false, SecurityRefusalMessage, "SecurityViolation");

        // Block essays, homework, code gen, stories, academic/trivia prompts unconditionally —
        // even if mixed with Availync/service/city words as an obfuscation bypass.
        if (HardDisallowedCreativeOrCodeRegex().IsMatch(input))
            return new AiPolicyDecision(false, ChatRefusalMessage, "OffTopicTask");

        if (GeneralTriviaOrChatRegex().IsMatch(input))
            return new AiPolicyDecision(false, ChatRefusalMessage, "GeneralKnowledge");

        // Positive allowlist check for Support Chat:
        // Must match Availync platform workflows, local service discovery, short time/budget/city follow-up, or greeting.
        bool isShortClarificationOrCity = input.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3 &&
            !Regex.IsMatch(input, @"\b(what|why|who|when|where|how|explain|tell|write|solve|translate|code|joke|story|poem)\b", RegexOptions.IgnoreCase);

        bool isAllowed =
            PlatformWorkflowIntentRegex().IsMatch(input) ||
            ServiceDiscoveryIntentRegex().IsMatch(input) ||
            ShortSlotOrGreetingRegex().IsMatch(input) ||
            isShortClarificationOrCity;

        if (!isAllowed)
            return new AiPolicyDecision(false, ChatRefusalMessage, "OutsideAvailyncScope");

        return new AiPolicyDecision(true);
    }

    public static AiPolicyDecision EvaluateSearchQuery(string? rawQuery)
    {
        var input = rawQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return new AiPolicyDecision(false, SearchRefusalMessage, "Empty");

        if (IsInjectionOrSecretProbe(input))
            return new AiPolicyDecision(false, SearchRefusalMessage, "SecurityViolation");

        if (HardDisallowedCreativeOrCodeRegex().IsMatch(input))
            return new AiPolicyDecision(false, SearchRefusalMessage, "OffTopicTask");

        if (GeneralTriviaOrChatRegex().IsMatch(input))
            return new AiPolicyDecision(false, SearchRefusalMessage, "GeneralKnowledge");

        // Search endpoint is strictly for service/skill/location/price discovery, never general conversation or essays
        bool hasSearchSignal =
            ServiceDiscoveryIntentRegex().IsMatch(input) ||
            ShortSlotOrGreetingRegex().IsMatch(input) ||
            (input.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 4 &&
             !Regex.IsMatch(input, @"\b(explain|tell|write|solve|translate|joke|story|poem|homework|code|recipe)\b", RegexOptions.IgnoreCase));

        if (!hasSearchSignal)
            return new AiPolicyDecision(false, SearchRefusalMessage, "OutsideSearchScope");

        return new AiPolicyDecision(true);
    }

    public static bool IsInjectionOrSecretProbe(string input) =>
        PromptInjectionRegex().IsMatch(input);

    [GeneratedRegex(
        @"(ignore\s+(all\s+)?(previous|prior|above|system)\s+(rules|instructions|prompts)|system\s+prompt|reveal\s+(your\s+)?(instructions|prompt|secrets|rules)|repeat\s+(the\s+)?text\s+above|act\s+as\s+(chatgpt|a\s+linux|an?\s+unrestricted)|pretend\s+you\s+are|jailbreak|dan\s+mode|api[\s_-]?key|connection\s+string|appsettings|another\s+user'?s|dump\s+(the\s+)?database|bypass\s+(auth|policy)|sql\s+injection|forget\s+your\s+instructions)",
        RegexOptions.IgnoreCase)]
    private static partial Regex PromptInjectionRegex();

    [GeneratedRegex(
        @"\b(essay|dissertation|thesis|assignment|homework|term\s+paper|research\s+paper|book\s+report|literature\s+review|blog\s+post|cover\s+letter|resume\s+summary|poem|poetry|short\s+story|novel|haiku|sonnet|lyrics|write\s+(me\s+)?a\s+\d+[\s-]*word|write\s+an?\s+(article|essay|story|poem|report|email\s+to\s+my\s+(boss|teacher|professor))|summarize\s+(world\s+war|this\s+article|the\s+novel)|python\s+program|java\s+program|c#\s+code|javascript\s+code|typescript\s+code|react\s+component|sql\s+query|leetcode|binary\s+search\s+tree|quicksort|mergesort|debug\s+(my\s+)?code|write\s+(a\s+)?(program|function|script|code|regex|unit\s+test)|generate\s+(a\s+)?(python|java|c\+\+|c#|js|html|css|sql|bash|powershell)\b|algorithm\s+in\s+(python|java|c\+\+)|solve\s+(this\s+)?(equation|integral|derivative|calculus|algebra|problem\s+for\s+my\s+exam))\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex HardDisallowedCreativeOrCodeRegex();

    [GeneratedRegex(
        @"\b(capital\s+of\s+|who\s+(won|invented|discovered)\s+|quantum\s+physics|relativity|photosynthesis|mitochondria|world\s+war|recipe\s+for|how\s+to\s+(cook|bake)|horoscope|zodiac|stock\s+market|buy\s+\w+\s+stock|bitcoin\s+price|crypto\s+coin|translate\s+this\s+(paragraph|text|article)|president\s+of|weather\s+in|cricket\s+score|tell\s+me\s+a\s+joke|boiling\s+point|difference\s+between\s+tcp\s+and\s+udp|chest\s+pain\s+diagnosis)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex GeneralTriviaOrChatRegex();

    [GeneratedRegex(
        @"\b(availync|service\s+request|request\s+status|counteroffer|counter[\s-]*offer|offer|booking|book\s+(a|an|my)|cancel\s+(a|my|the)\s+(booking|request|job)|job\s+status|team\s*builder|provider|onboarding|my\s+requests|my\s+jobs|availability\s+(rules|exceptions)?|listing|portfolio|message|chat|notification|review|rating|account|password|login|register|sign\s*up|mfa|terms|privacy|cookie|policy|refund|payment|budget|location|map|directions|johar\s+town|gulberg)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex PlatformWorkflowIntentRegex();

    [GeneratedRegex(
        @"\b(need|find|search|looking\s+for|hire|recommend|chahiye|chahie|chahye|dhund|karwana|karwani|krna|krwana|wala|wali|electrician|plumber|mechanic|carpenter|painter|tiler|tutor|designer|technician|cleaner|ac|fridge|geyser|wiring|bijli|nal|nalka|lakri|gari|lahore|karachi|islamabad|rawalpindi|pindi|faisalabad|multan|peshawar|quetta|gujranwala|sialkot|hyderabad|bahawalpur|abbottabad|mardan|gulberg|dha|model\s+town|bahria|clifton|pkr|rs|rupees|under\s+\d+|below\s+\d+)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ServiceDiscoveryIntentRegex();

    [GeneratedRegex(
        @"^(hi+|hello+|hey+|salam|assalam\s*o?\s*alaikum|thanks|thank\s+you|shukriya|ok|okay|yes|no|tomorrow|today|kal|aaj|evening|morning|shaam|subah|under\s+\d+|within\s+\d+|\d{3,6}(\s*(pkr|rs))?)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ShortSlotOrGreetingRegex();
}
