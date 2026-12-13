# Availync Cloud AI, NLP Search & Conversational Assistant

The support chatbot never invokes NLP provider search or the DSA search engine.
Provider discovery is available only through `/api/ai/search` and normal marketplace search APIs.

## 1. Architecture Overview

Availync implements two strictly separated AI capabilities over a shared cloud LLM provider infrastructure:

1. **Availync AI Support Assistant (`IAvailyncAssistantService` / `AvailyncAssistantService`)**
   - Conversational guide exposed via the floating chatbot widget (`AvailyncAssistantWidget.jsx`).
   - Grounded in dynamic platform context (`AvailyncSystemContextProvider`: active categories/skills from `ICatalogueNameRepository`, live `EngineHost` metrics, capability registry, and minimum authorized user context).
   - Bounded, owner-isolated conversation sessions (`AssistantConversationStore`), strictly separate from customer–provider messaging (`MessagingRepository`).
   - Enforces `AiPurposePolicyGuard.EvaluateChatMessage` before calling any external AI provider.
   - Does not coordinate provider discovery and does not inject or invoke `INlpSearchService`; provider search is handled only by `/api/ai/search` and the existing marketplace search APIs.
   - Never autonomously performs consequential actions (accepting/rejecting offers, sending customer-provider messages, cancelling bookings, or updating accounts).

2. **Availync NLP Search Intelligence (`INlpSearchService` / `NlpSearchService`)**
   - Converts natural-language English, Roman Urdu, and mixed-language service queries into validated `SearchQuery` payloads for Availync's existing DSA `SearchPipeline`.
   - Enforces `AiPurposePolicyGuard.EvaluateSearchQuery` before calling any external AI provider.
   - **Deterministic rule-based pass first**: text normalization (including common English misspellings and Roman Urdu variants like `mujhy`→`mujhe`, `chahye`→`chahiye`, `krna`→`karna`), ambiguity detection (e.g., `"machine"` without appliance/vehicle context), regex extraction for PKR budget (`under 3000`, `3k`, `5000 se kam`), radius (`within 15 km`), PKT relative dates/times (`tomorrow`, `kal subah`, `aaj shaam`), rating, category/skill aliases, and Pakistan location lookup (`ILocationRepository`).
   - **Cloud LLM fallback**: invokes `LlmProviderResolver.ExtractStructuredAsync<LlmNlpExtractionDto>` with strict JSON schema only when rule-based confidence is low (`< 0.72` or missing category).
   - **Backend validation & DSA integration**: validates all LLM-extracted categories/skills/locations against real repositories, then runs `SearchPipeline.Search(_host.CurrentSnapshot, searchQuery)` (preserving `ProviderServiceIndex`, `UniformSpatialGrid`, `HaversineDistance`, `AvailabilityChecker`, `RankingEngine`, `TopKSelector`, `SearchDiagnoser`, and `RelaxationFinder`).

## 2. Shared Cloud LLM Provider Infrastructure & Fallback

- **Primary Provider (`GeminiLlmProvider`)**:
  - Uses official Google Gemini `generateContent` REST API (`https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`) with `x-goog-api-key` header.
  - Default model: `gemini-3.1-flash-lite` (configurable via `AI:Gemini:Model`).
  - Supports structured JSON output (`responseMimeType: "application/json"` + `responseSchema`).
- **Fallback Provider (`GroqLlmProvider`)**:
  - Uses Groq Cloud OpenAI-compatible Chat Completions API (`https://api.groq.com/openai/v1/chat/completions` with `Authorization: Bearer <key>`).
  - Default model: `openai/gpt-oss-120b` (configurable via `AI:Groq:Model`).
  - Supports structured JSON output (`response_format.type = "json_schema"`, with automatic fallback to `json_object` if a model rejects strict JSON schema).
- **Deterministic Single-Execution Resolver (`LlmProviderResolver`)**:
  - Never runs both providers in parallel for ordinary requests.
  - Uses Gemini by default; automatically falls back to Groq on missing key, timeout, rate limit (HTTP 429), unreachable endpoint, or 5xx/invalid-output errors when `AutoFallbackEnabled = true`.
  - Never falls back on user cancellation, purpose-policy rejection, or budget exhaustion.
  - Trips a configurable circuit breaker (`AI:CircuitBreakerSeconds`) so subsequent requests immediately route to the healthy fallback during cooldown.
  - Administrators can inspect health/usage and switch preferred provider (`Gemini` or `Groq`) or auto-fallback mode via `/admin/ai` (`/api/admin/ai/status` and `/api/admin/ai/config`).

## 3. Configuration (Secrets — Never Commit Keys)

### Local Development (`.env` / `.NET User Secrets`)
Copy `.env.example` to `.env` or set User Secrets:
```powershell
dotnet user-secrets set "AI:Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>" --project backend/Availync.Api
dotnet user-secrets set "AI:Groq:ApiKey" "<YOUR_GROQ_API_KEY>" --project backend/Availync.Api
```

### Azure Container Apps Production Environment Variables
- `AI__PreferredProvider=Gemini`
- `AI__AutoFallbackEnabled=true`
- `AI__UsageStore__Mode=SqlServer` (requires reviewed `db/schema/010_ai_usage_ledger.sql` to be applied first; omit or set `InMemory` for single-replica testing before `010` is applied)
- `AI__Gemini__ApiKey=<secretref:gemini-api-key>`
- `AI__Gemini__Model=gemini-3.1-flash-lite`
- `AI__Gemini__InputCostPer1MTokensUsd=0.30`
- `AI__Gemini__OutputCostPer1MTokensUsd=2.50`
- `AI__Groq__ApiKey=<secretref:groq-api-key>`
- `AI__Groq__Model=openai/gpt-oss-120b`
- `AI__Groq__BaseUrl=https://api.groq.com/openai/v1`
- `AI__Groq__InputCostPer1MTokensUsd=0.15`
- `AI__Groq__OutputCostPer1MTokensUsd=0.60`
- `AI__Budget__DailyTokenBudget=2000000`
- `AI__Budget__MonthlyTokenBudget=30000000`
- `AI__Budget__DailySpendLimitUsd=5.00`
- `AI__Budget__MonthlySpendLimitUsd=50.00`
- `AI__Budget__HardStopOnBudgetExceeded=true`

## 4. Rate Limiting, Token & Budget Controls

- `SlidingWindowAiRateLimiter`: per-user (authenticated), stricter per-IP (anonymous), global per-minute/day & concurrency caps, and temporary abuse cooldowns. Note: In-memory sliding window limiters enforce per-replica limits; deploy with single replica (`minReplicas=1, maxReplicas=1`) unless a distributed store is added.
- `AiTokenLimitOptions`: separate input/output token caps for Search (`SearchMaxInputTokens`, `SearchMaxOutputTokens`) and Support Chat (`ChatMaxInputTokens`, `ChatMaxOutputTokens`).
- `AiUsageTracker` & `IAiUsageStore`:
  - Atomically reserves BOTH estimated token counts AND conservative USD cost before calling any provider so concurrent requests cannot race past `DailySpendLimitUsd` / `MonthlySpendLimitUsd`.
  - `/api/ai/search` derives account attribution only from the authenticated server-side user or controlled anonymous/IP identity; `/api/ai/assistant` uses a separate support-chat ownership key.
  - When `AI:UsageStore:Mode=SqlServer`, `SqlAiUsageStore` reconstructs active UTC day/month totals and costs from `dbo.AiUsageLedger` on startup/first call and fails closed if persistence is unavailable while `HardStopOnBudgetExceeded=true`.

## 5. API Endpoints

| Endpoint | Method | Purpose | Auth / Rate Limit |
|---|---|---|---|
| `/api/ai/search` | `POST` | NLP query parsing + validated DSA `SearchPipeline` execution | Public, per-user/per-IP/global limits |
| `/api/ai/assistant/chat` | `POST` | Conversational AI support turn | Public/Auth (owner-isolated), per-user/per-IP/global limits |
| `/api/ai/assistant/history/{conversationId}` | `GET` | Retrieve bounded conversation history for owner | Owner-isolated |
| `/api/ai/assistant/{conversationId}` | `DELETE` | Clear conversation session | Owner-isolated |
| `/api/ai/health` | `GET` | Minimal safe AI availability status | Public |
| `/api/admin/ai/status` | `GET` | Full provider health, circuit-breaker, and usage snapshot | Admin + MFA |
| `/api/admin/ai/config` | `POST` | Manual provider selection and auto-fallback toggle | Admin + MFA (audited) |
