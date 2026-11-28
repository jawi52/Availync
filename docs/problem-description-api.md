# Describe a Problem API

## `POST /api/search/describe`

Allows a customer to describe a service problem in ordinary text and receive catalogue category suggestions before selecting a provider listing.

This is a deterministic catalogue keyword matcher, not an AI diagnosis or semantic language model. It compares words in the description with active service category and skill names. It returns up to five suggestions, ordered by matched catalogue terms. The customer should confirm a category before proceeding to normal provider search and request creation.

### Request

```json
{
  "description": "There is a pipe leak under my kitchen sink"
}
```

`description` is required and must contain 5–1,000 characters.

### Response

```json
{
  "description": "There is a pipe leak under my kitchen sink",
  "suggestions": [
    {
      "categoryId": 2,
      "categoryName": "Plumbing",
      "matchScore": 2,
      "matchedTerms": ["leak", "pipe"],
      "matchingSkills": ["Pipe leak repair"]
    }
  ],
  "nextStep": "Choose the most relevant category, then use the normal provider search and request flow.",
  "matchingNote": "Suggestions use exact catalogue keyword overlap. They are not an AI diagnosis and may not identify every suitable service."
}
```

If no catalogue terms match, `suggestions` is an empty array. The endpoint does not create a service request or broadcast it to providers. The current database schema requires each `ServiceRequests` row to reference one `ProviderServices` listing, so request creation still occurs after the customer chooses a specific listing.

### Errors

- `400 Bad Request`: missing/blank description or length outside 5–1,000 characters.
- `200 OK` with an empty suggestions array: no active catalogue category/skill matched the description.
