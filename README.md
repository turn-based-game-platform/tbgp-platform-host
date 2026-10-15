# tbgp-platform-host

Local development orchestrator for the Turn-Based Game Platform. Uses **.NET Aspire** to bring up the full stack — infrastructure containers (PostgreSQL, Redis, RabbitMQ, MinIO, Seq) plus all backend services and BFFs — with a single command.

## What it runs

| Resource | Image / Project | Port(s) |
|---|---|---|
| PostgreSQL 16 | `postgres:16-alpine` | 5432 |
| Redis 7 | `redis:7-alpine` | 6379 |
| RabbitMQ (management) | `rabbitmq:3-management` | 5672 (AMQP), 15672 (UI) |
| MinIO | `minio/minio` | 9000 (API), 9001 (console) |
| Seq | `datalust/seq` | 5341 (ingest), 5342 (UI) |
| Identity Service | `IdentityService.Api` | 5100 |
| Chat Service | `ChatService.Api` | 5101 |
| Game Service | `GameService.Api` | 5102 |
| Notification Service | `NotificationService.Api` | 5103 |
| User BFF | `UserBffService.Api` | 5200 |
| Admin BFF | `AdminBffService.Api` | 5300 |

## Prerequisites

- .NET 10 SDK
- Docker (running)

## Run

```bash
dotnet run --project src/TurnBasedGame.AppHost
```

The Aspire dashboard opens automatically and shows every resource, its endpoint, logs, and traces.

## Alternative: docker-compose (infrastructure only)

To bring up just the infrastructure containers (and run services manually via `dotnet run`):

```bash
docker compose up -d
```

This creates the per-service PostgreSQL databases/users via `docker/postgres/init.sql`.

## Notes

- The AppHost references the sibling service repositories via relative `ProjectReference` paths (`../tbgp-*`). They must be checked out alongside this repo.
- Credentials are dev-only (`dev` / `guest` / `minioadmin`) and pinned to match the services' committed `appsettings.json`.
- Frontends (`tbgp-user-frontend`, `tbgp-admin-frontend`) are not yet wired in — they are added once the Vite projects exist.

## E2E regression tests

`tests/Platform.E2E.Tests` runs full cross-service scenarios through the BFFs (chat, invite→accept→session, quick game, ban, login). Two modes:

- **External (default):** targets an already-running stack (`dotnet run` on the AppHost). Base URLs come from `E2E_*` env vars, falling back to the fixed dev ports.
- **Managed:** `E2E_MODE=managed` makes the fixture start/stop the whole AppHost itself via `Aspire.Hosting.Testing`.

```bash
# external mode (stack already running)
dotnet test tests/Platform.E2E.Tests

# managed mode (fixture starts the stack)
$env:E2E_MODE="managed"; dotnet test tests/Platform.E2E.Tests
```

Tests are idempotent (unique emails per run) so they can be re-run against a persistent stack.
