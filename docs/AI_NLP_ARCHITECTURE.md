# Availync Hybrid AI, NLP Search & Conversational Assistant

## 1. Architecture Overview

Availync implements two strictly separated AI capabilities over a shared LLM provider infrastructure:

1. **Availync AI Assistant (`IAvailyncAssistantService` / `AvailyncAssistantService`)**
   - Conversational guide exposed via the floating chatbot widget (`AvailyncAssistantWidget.jsx`).
   - Grounded in dynamic platform context (`AvailyncSystemContextProvider`: active categories/skills from `ICatalogueNameRepository`, live `EngineHost` metrics, capability registry, and minimum authorized user context).
   - Bounded, owner-isolated conversation sessions (`AssistantConversationStore`), strictly separate from customer–provider messaging (`MessagingRepository`).
   - Coordinates provider discovery through `INlpSearchService` only when the user asks to find/compare providers or continues a multi-turn search slot-fill.
   - Never autonomously performs consequential actions (accepting/rejecting offers, sending customer-provider messages, cancelling bookings, or updating accounts).

2. **Availync NLP Search Intelligence (`INlpSearchService` / `NlpSearchService`)**
   - Converts natural-language English, Roman Urdu, and mixed-language service queries into validated `SearchQuery` payloads for Availync's existing DSA `SearchPipeline`.
   - **Deterministic rule-based pass first**: text normalization, spelling variation handling, ambiguity detection (e.g., `"machine"` without appliance/vehicle context), regex extraction for PKR budget (`under 3000`, `3k`, `5000 se kam`), radius (`within 15 km`), PKT relative dates/times (`tomorrow`, `kal subah`, `aaj shaam`), rating, category/skill aliases, and Pakistan location lookup (`ILocationRepository`).
   - **Hybrid LLM fallback**: invokes `LlmProviderResolver.ExtractStructuredAsync<LlmNlpExtractionDto>` with strict JSON schema only when rule-based confidence is low (`< 0.72` or missing category).
   - **Backend validation & DSA integration**: validates all LLM-extracted categories/skills/locations against real repositories, then runs `SearchPipeline.Search(_host.CurrentSnapshot, searchQuery)` (preserving `ProviderServiceIndex`, `UniformSpatialGrid`, `HaversineDistance`, `AvailabilityChecker`, `RankingEngine`, `TopKSelector`, `SearchDiagnoser`, and `RelaxationFinder`).

## 2. Shared LLM Provider Infrastructure & Fallback

- **Primary Provider (`GeminiLlmProvider`)**:
  - Uses official Gemini `generateContent` REST API (`https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`) with `x-goog-api-key` header.
  - Default model: `gemini-2.5-flash` (configurable via `AI:Gemini:Model`).
  - Supports structured JSON output (`responseMimeType: "application/json"` + `responseSchema`).
- **Local Fallback (`OllamaLlmProvider`)**:
  - Uses local Ollama REST API (`http://localhost:11434/api/chat` and `/api/tags`).
  - Selected model: `qwen2.5:1.5b` (fits comfortably in 8 GB system RAM while supporting instruction following, JSON mode, and English/Roman Urdu).
- **Deterministic Single-Execution Resolver (`LlmProviderResolver`)**:
  - Never runs both providers in parallel for ordinary requests.
  - Uses Gemini when configured and healthy; automatically falls back to Ollama on missing/invalid key, timeout, rate limit (HTTP 429), unreachable endpoint, or 5xx errors.
  - Trips a 60-second circuit breaker on Gemini failures so subsequent requests immediately route to Ollama without waiting for repeated timeouts, then automatically recovers to Gemini after cooldown.
  - Enforces `requestId` in-flight guard to prevent duplicate execution.

## 3. Configuration (Secrets & Local Model)

### Gemini API Key (User Secrets — never commit to Git)
```powershell
dotnet user-secrets set "AI:Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>" --project backend/Availync.Api
```
For Azure production deployments, configure `AI__Gemini__ApiKey` in Azure App Service Application Settings or Azure Key Vault.

### Ollama Management (Windows PowerShell)
```powershell
# Start local Ollama service
ollama serve

# Pull or update the configured model
ollama pull qwen2.5:1.5b

# List installed models
ollama list

# Switch model in appsettings.json (AI:Ollama:Model) and pull the new model
ollama pull qwen2.5:3b

# Stop Ollama on Windows
Stop-Process -Name "ollama*" -Force
```

## 4. API Endpoints

| Endpoint | Method | Purpose | Auth / Rate Limit |
|---|---|---|---|
| `/api/ai/search` | `POST` | NLP query parsing + validated DSA `SearchPipeline` execution | Public, `AiEndpoints` (30 req/min) |
| `/api/ai/assistant/chat` | `POST` | Conversational AI assistant turn | Public/Auth (owner-isolated), `AiEndpoints` |
| `/api/ai/assistant/history/{conversationId}` | `GET` | Retrieve bounded conversation history for owner | Owner-isolated |
| `/api/ai/assistant/{conversationId}` | `DELETE` | Clear conversation session | Owner-isolated |
| `/api/ai/health` | `GET` | Safe provider diagnostics (never exposes API key) | Public |

## 5. Run & Test Commands

```powershell
# Backend API (port 5002)
dotnet run --project backend/Availync.Api --launch-profile http

# Frontend dev server (port 5173)
npm --prefix frontend run dev

# Backend AI/NLP/DSA tests
dotnet test backend/Availync.Tests --filter "FullyQualifiedName~AiAndNlpTests" --logger "console;verbosity=normal"

# Frontend AI widget tests
npm --prefix frontend test -- src/tests/aiAssistantAndSearch.test.jsx
```
