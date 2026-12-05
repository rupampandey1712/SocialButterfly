# Ask your feed: Chroma RAG and Redis caching

Open **Explore → Ask your feed** (`/explore?tab=ask`) after signing in. Ask a question about recent posts and comments, select Everyone or People I follow, and open the source cards to check the original conversations. Ctrl/Cmd+Enter submits; Cancel aborts the browser request.

## How it works

1. SQL provides the recent visible text corpus and a monotonically increasing content revision.
2. NVIDIA NIM embeds the question and post/comment excerpts. Chroma performs cosine similarity search over those embeddings.
3. Retrieved IDs are resolved against SQL again, with current account visibility and the chosen following scope.
4. A Microsoft Agent Framework `ChatClientAgent` answers using only those excerpts and returns exact source IDs. The API validates citations and creates post links itself.
5. Redis caches embeddings, retrieval results and answers. SQL remains authoritative on every answer, including cache hits.

The default corpus includes the newest 1,000 posts and up to 3,000 comments on those posts. Text is capped at 10,000 characters per item and split into overlapping 1,000-character excerpts. Captionless media has no searchable text. There is no image analysis, speech transcription, DM indexing, story indexing or external web search. Deleted accounts and accounts awaiting mandatory email confirmation are excluded.

## Local setup

The existing `.env` chat settings (`GENAI_API_KEY`, `GENAI_MODEL`, `GENAI_BASE_URL`) also configure the answer agent. Embeddings reuse the chat API key unless an override is provided:

```dotenv
EMBEDDING_BASE_URL=https://integrate.api.nvidia.com/v1
EMBEDDING_MODEL=nvidia/nemotron-3.5-embed-1b
EMBEDDING_DIMENSIONS=2048
# Optional override; keep real keys in .env, never in source control.
EMBEDDING_API_KEY=
CHROMA_PORT=8001
REDIS_PORT=6380
```

```powershell
docker compose up -d chroma redis
docker compose build nginx app chat-functions
docker compose up -d --no-deps app nginx chat-functions
```

The API applies the `AddRagCorpusVersion` migration on startup when automatic migrations are enabled. Chroma 1.3.5 stores data in the `chroma-data` volume. Redis 7.4 is an expendable cache with a 256 MB limit and `allkeys-lru`; it has no disk persistence. Host ports bind to IPv4 loopback only. Container clients use `http://chroma:8000` and `redis:6379`.

For a backend running directly on the host, defaults are `Chroma:BaseUrl=http://localhost:8001` and `Redis:ConnectionString=127.0.0.1:6380,abortConnect=false,connectTimeout=1500,syncTimeout=1500,asyncTimeout=1500`. `.env` is consumed by Compose; direct .NET runs need environment variables, user secrets or development configuration.

Changing the embedding model or dimensions produces a separate collection identity. The default model's live embedding response was checked to contain 2,048 floats. NVIDIA's older `nvidia/nv-embedqa-e5-v5` returned HTTP 410 and is not used.

## Cache and invalidation

| Cache | Default TTL | Isolation |
| --- | --- | --- |
| Text embeddings | 24 hours | Model/base URL/dimensions, input type, text hash; queries also include viewer ID |
| Retrieved document IDs | 5 minutes | Viewer, SQL content revision, scope/following IDs, model/settings, question |
| Grounded answer | 3 minutes | Same isolation as retrieval; sources rechecked in SQL |
| No relevant sources | 30 seconds | Same answer key |

Relevant post, comment and user visibility/name saves increment the revision in the same SQL transaction. Old answer keys stop matching immediately after commit. Following changes alter the scope fingerprint. Indexes are built on demand for each revision; unchanged passage embeddings are reused. Cleanup retains the current and two previous collections for the same configuration. Redis uses a token-owned expiring lock to avoid duplicate generation of the same answer. Redis failure bypasses caching and the lock; it does not prevent retrieval.

Do not write content directly to SQL without updating `RagCorpusStates.Version` in the same transaction. Do not share a Chroma database and Redis keyspace between unrelated application databases; use separate instances/databases for each environment. Index building has a 120-second deadline and the whole request a 210-second deadline. A large cold corpus may require a retry or adjusted operational limits; this implementation is bounded on-demand indexing, not a background indexing pipeline.

## API contract

Both routes require authentication and the normal confirmed-account access checks. Cookie-authenticated POSTs require the existing CSRF token. Responses use `Cache-Control: no-store, private`.

`GET /api/Rag/status` returns `{ "configured": true, "available": true, "cacheAvailable": true }`. Availability checks configuration and Chroma connectivity; it does not make a paid provider request or prove that provider credentials are valid.

`POST /api/Rag/ask` accepts:

```json
{ "question": "What resources have people shared for learning .NET?", "scope": "all" }
```

Question length is 3–1,000 characters; scope is `all` or `following`. Successful responses contain `answer`, `found`, `sources`, `generatedAt`, `corpusVersion`, `cached` and `retrievalCached`. Each source contains `id`, `postId`, optional `commentId`, `author`, `excerpt`, and a local `url` such as `/p/42`. A successful search without enough evidence returns `found:false` and an empty source list.

Errors: 400 invalid input; 401 unauthenticated/unconfirmed session; 403 CSRF; 409 content changed during generation; 429 shared AI rate limit or duplicate work; 503 dependency unavailable or unusable model output; 504 deadline exceeded. The AI rate limiter is shared with the writing assistants (six requests per minute per authenticated user).

Excerpts are treated as untrusted data. The assistant has no publishing, messaging or account mutation tools. Invalid JSON, invented citations and incomplete model responses do not become successful answers. Citation validation verifies referenced source identity, not the truth of every model sentence; users should review the original posts.

## Reproducible checks

```powershell
# Terminal 1: deterministic provider stand-in (no real credentials).
postman simulation run postman/simulations/agents.sim.yaml --port 4512 --no-history --output ndjson

# Terminal 2: real Redis, Chroma, HTTP middleware and Agent Framework SDK.
$env:RUN_RAG_INTEGRATION='1'
$env:GENAI_SIMULATION_URL='http://127.0.0.1:4512/nim/v1'
dotnet test Backend/tests/SocialMediaWeb.Tests/SocialMediaWeb.Tests.csproj

# Frontend
cd Frontend
npm test -- src/pages/explore/AskFeed.test.jsx
```

The integration suite exercises real Redis TTL/lock ownership, Chroma ranking/author filters/cleanup, and authenticated API answer/cache/edit invalidation through the real agent SDK. Unit tests cover isolation, deleted and unconfirmed accounts, changing follow lists, unsupported citations, dependency failures, input contracts and embedding validation. The Postman provider stand-in checks the embedding and chat request contracts; it does not establish live model quality or provider uptime.

Validated locally on 2026-11-05: 213 backend tests passed with the Postman simulation and real Redis/Chroma (one unrelated live writing-workflow test skipped); four AskFeed UI tests passed; production Docker builds and the SQL migration succeeded. Separate opt-in tests passed for real SQL query translation and revision rollback, and for a live NVIDIA answer with an isolated synthetic garden-opening post followed by a Redis cache hit. Existing user posts were not sent to the provider during validation. Browser rendering was not visually inspected in this environment.

`RagSqlIntegrationTests` runs when `RAG_SQL_CONNECTION` is set; its synthetic writes use a rolled-back transaction. `RagLiveTests` runs when `RUN_RAG_LIVE=1` with `GENAI_BASE_URL`, `GENAI_API_KEY` and `GENAI_MODEL`; it uses only an isolated in-memory fixture, real local Chroma/Redis and the selected live provider. These checks are opt-in and skipped in ordinary test runs.

Provider references: [NVIDIA embedding model](https://docs.api.nvidia.com/nim/reference/nvidia-nemotron-3_5-embed-1b), [Redis .NET client](https://redis.io/docs/latest/develop/clients/dotnet/). The pinned Chroma server's OpenAPI is available at `http://localhost:8001/openapi.json`; its DELETE collection route resolves names despite the documented parameter name `collection_id`.
