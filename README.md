# Phoenix

Production-grade backend-first social platform built from this `twitter-clone` repo. The UI is intentionally light; the real focus is on the engineering depth recruiters and backend interviewers care about most: authentication, distributed systems tradeoffs, feed architecture, caching, asynchronous processing, testing, observability, and scaling awareness.

## Features

- Designed a backend-heavy social platform in .NET 8 with JWT auth, rotating refresh tokens, cursor-paginated feeds, Redis-ready caching, and durable background jobs.
- Modeled the home timeline as a fanout-on-write system, which is a real social-feed architecture tradeoff and much stronger than a CRUD-style "Twitter clone."
- Added production-minded concerns end to end: rate limiting, health checks, structured JSON logging, Docker Compose, CI, seed data, and integration tests.
- Documented what breaks first at scale and included a benchmark path for authenticated home-feed traffic instead of stopping at "it works locally."

## Why This Repo Stands Out

Most portfolio "social app" repos stop at basic auth plus posts. This one is deliberately framed like a systems project:

- It treats the feed as a data-distribution problem, not just a UI list.
- It treats sessions as a security problem, not just a login form.
- It treats caching and async jobs as consistency tradeoffs, not buzzwords.
- It treats scaling notes as part of the deliverable, not an afterthought.

That gives recruiters a much clearer signal that this project was built with production instincts rather than tutorial momentum.

## System Design At A Glance

| Area | What is implemented |
| --- | --- |
| Authentication | JWT access tokens, rotating refresh tokens, hashed token storage, revoke flow |
| Feed design | Public timeline plus precomputed home feed with fanout-on-write |
| Async processing | Persisted background jobs for timeline fanout and follow backfill |
| Caching | Redis-ready distributed cache for hot feed/profile reads with safe memory fallback |
| API quality | Cursor pagination, ownership checks, Swagger docs, clear resource boundaries |
| Reliability | Rate limiting, health endpoint, structured request logging, retry-ready DB setup |
| Delivery | Docker Compose, seed data, CI pipeline, HTTP-level integration tests |
| Scale thinking | Explicit bottleneck analysis and benchmark path for the home-feed read path |

## Engineering Signals

This repo is meant to communicate the following quickly:

- Backend depth: auth, data modeling, async work distribution, feed generation, and caching.
- System design maturity: clear tradeoffs between write amplification and read latency.
- Production mindset: operational hooks, docs, tests, and containerized local setup.
- Communication quality: the architecture and limitations are explained, not hidden.

## Project Highlights

- Rebuilt the API around JWT access tokens plus rotating refresh tokens stored hashed in the database.
- Added cursor pagination for public feed, home feed, user timelines, and notifications.
- Added fanout-on-write home timelines backed by persisted background jobs.
- Added Redis-ready first-page caching with safe in-memory fallback for local tests.
- Added rate limiting, health checks, structured logging, and seed data.
- Added Docker Compose for app plus database plus cache.
- Replaced tutorial-style tests with HTTP-level integration tests.
- Added a benchmark path for authenticated home-feed reads.

## Architecture Diagram

```mermaid
flowchart LR
    A["Client / Frontend"] --> B["ASP.NET Core API"]
    B --> C["JWT + Refresh Token Auth"]
    B --> D["Tweet / Follow Write Path"]
    D --> E["BackgroundJobs table"]
    E --> F["BackgroundJobProcessor"]
    F --> G["TimelineEntries fanout"]
    B --> H["Home Feed Query"]
    H --> I["Redis / Distributed Cache"]
    H --> J["PostgreSQL or SQLite"]
```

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
