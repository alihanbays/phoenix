# Phoenix

Backend-heavy social platform portfolio project built with .NET, Blazor, EF Core, PostgreSQL, Redis, and Docker Compose. The UI stays intentionally thin so the repo can showcase the parts that usually matter more in production interviews: auth hardening, pagination, feed architecture, job processing, caching, observability, CI, and scaling tradeoffs.

## What changed on last commit

- Rebuilt the API around JWT access tokens plus rotating refresh tokens stored hashed in the database.
- Added cursor pagination for public feed, home feed, user timelines, and notifications.
- Added fanout-on-write home timelines backed by persisted background jobs.
- Added Redis-ready first-page caching with safe in-memory fallback for local tests.
- Added rate limiting, health checks, structured JSON logging, and seed data.
- Added Docker Compose for app plus database plus cache.
- Replaced tutorial-style tests with HTTP-level integration tests.
- Added a small benchmark path for authenticated home-feed reads.

## Architecture

### Core flows

- `POST /api/auth/register` and `POST /api/auth/login` mint a short-lived JWT plus a rotating refresh token.
- `POST /api/tweets` persists the tweet immediately, then enqueues a `TimelineFanout` job.
- `BackgroundJobProcessor` polls durable jobs from the database and fans tweets out into `TimelineEntries`.
- `GET /api/feed/home` reads from the precomputed timeline table and can cache the first page.
- `POST /api/users/{username}/follow` writes the relationship, creates a notification, and enqueues a `TimelineBackfill` job.

### Main data model

- `User`: identity user plus profile fields.
- `Tweet`: post content and author relationship.
- `Follow`: follower graph.
- `TimelineEntry`: precomputed home feed rows.
- `RefreshToken`: hashed, rotating refresh tokens with family tracking.
- `Notification`: follow notifications.
- `BackgroundJob`: persisted async work for fanout and backfill.

### Why fanout-on-write

The repo optimizes for low-latency home-feed reads once a user follows enough people. That shifts cost to writes, which is a realistic tradeoff for a timeline-heavy product and makes the scaling discussion much stronger than a single `SELECT` over tweets.

## Local development

### Prerequisites

- .NET SDK 8.0+
- Docker Desktop or compatible Docker Engine if you want the full container stack

### Run with .NET

```bash
dotnet restore twitter-clone.sln
dotnet run --project Backend/TwitterClone.csproj
dotnet run --project Frontend/Frontend.csproj
```

Backend defaults to `https://localhost:5131`. Frontend defaults to the same backend base URL through `Frontend/appsettings.Development.json`.

### Run with Docker Compose

```bash
docker compose up --build
```

Services:

- API: [http://localhost:8080/swagger](http://localhost:8080/swagger)
- Frontend: [http://localhost:8081](http://localhost:8081)
- PostgreSQL: `localhost:5432`
- Redis: `localhost:6379`

## Seed data

Seeding is enabled by default for local development and Compose.

- Username: `ada`
- Password: `Pass123$`

Other seeded accounts include `grace`, `linus`, `margaret`, and `ken`, each with a prewired follow graph and sample posts.

## API highlights

### Auth

- `POST /api/auth/register`
- `POST /api/auth/login`
- `POST /api/auth/refresh`
- `POST /api/auth/revoke`
- `GET /api/auth/me`

### Social graph and content

- `GET /api/users/discover`
- `GET /api/users/{username}`
- `PUT /api/users/me`
- `POST /api/users/{username}/follow`
- `DELETE /api/users/{username}/follow`
- `POST /api/tweets`
- `PUT /api/tweets/{id}`
- `DELETE /api/tweets/{id}`

### Feeds and notifications

- `GET /api/tweets/public`
- `GET /api/feed/home`
- `GET /api/feed/users/{username}`
- `GET /api/notifications`
- `POST /api/notifications/{id}/read`

Swagger is enabled so you can exercise the full flow quickly.

## Testing

Integration tests run against the real ASP.NET Core pipeline with a throwaway SQLite database and in-memory cache.

```bash
dotnet test Tests/Tests.csproj
```

Covered behaviors:

- registration, refresh rotation, and refresh-token revocation
- follow flow plus async home-feed fanout
- notifications
- cursor pagination
- auth endpoint rate limiting

## Benchmark path

Small authenticated home-feed load probe:

```bash
dotnet run --project Benchmarks/FeedLoadTester/FeedLoadTester.csproj -- \
  --base-url https://localhost:5131 \
  --username ada \
  --password Pass123$ \
  --requests 100 \
  --concurrency 10
```

The tool logs in, hits `GET /api/feed/home?limit=20`, and prints approximate RPS plus p50/p95/max latency.

## Structured logging and ops

- JSON console logging for machine-readable request telemetry
- request correlation header propagation via `X-Correlation-ID`
- database health endpoint at `/health`
- rate limiting via ASP.NET Core fixed-window and token-bucket policies
- Redis cache adapter that degrades safely when the cache is unavailable

## CI

GitHub Actions builds the solution, publishes backend and frontend artifacts, runs integration tests, builds the benchmark project, and validates the Compose file.