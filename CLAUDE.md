# tbgp-platform-host — AI Agent Instructions

## Project Type
**.NET Aspire AppHost** — local development orchestrator for the Turn-Based Game Platform. Not a deployable service; Aspire is local-only (blueprint §17.1).

## Purpose
Brings up the full platform locally with one command: infrastructure containers (PostgreSQL, Redis, RabbitMQ, MinIO, Seq) + all backend services + both BFFs. Also provides a `docker-compose.yml` alternative for infrastructure-only runs.

## Technology Stack
- .NET 10, C# 14
- .NET Aspire 13.6 (`Aspire.Hosting.AppHost`, `Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.RabbitMQ`, `Aspire.Hosting.Redis`)
- Docker (containers via Aspire / docker-compose)

## Structure
```
src/TurnBasedGame.AppHost/   # AppHost project (Program.cs = service graph)
tests/Platform.E2E.Tests/    # E2E regression suite (through the BFFs)
docker/postgres/init.sql     # per-service DB/user creation (docker-compose path)
docker-compose.yml           # infrastructure-only alternative
```

## Conventions
- **ProjectReference by relative path** (`../tbgp-*`) — NOT git submodules (owner decision). Sibling repos must be checked out alongside.
- **Pinned ports + credentials** match the services' committed `appsettings.json` (identity 5100, chat 5101, game 5102, notification 5103, user-bff 5200, admin-bff 5300).
- **Images:** every piece of infrastructure runs a pinned tag — PostgreSQL 18.3, Redis 8.6, RabbitMQ 4.3 are the tests' versions (`TestImages` in `Platform.Shared.Testing`) and move with them, here and in `docker-compose.yml` together.
- **The database cluster** is created as the services require (`POSTGRES_INITDB_ARGS`: UTF-8, the built-in `C.UTF-8`); a volume created otherwise is recreated, the services refuse it.
- **RabbitMQ = guest/guest** (the services take the broker from `RabbitMQ:Host`, with no credentials of their own) — pin via `AddParameter`, never let Aspire generate a random password.
- **PostgreSQL password = `dev`** — pinned via `AddParameter` so the data volume survives restarts.
- **MinIO** is a plain `AddContainer` (no first-party Aspire integration). `MINIO_DEFAULT_BUCKETS=identity-service` auto-creates the bucket (identity only calls `PutObjectAsync`).
- **Seq** ingest on 5341 (matches `Serilog.Sinks.Seq` `serverUrl`), UI on 5342.
- Frontends are wired in once the Vite projects exist (frontend phase).
- Commits: `type(scope): description`, single line, no body, no co-author; scope = `apphost`, `e2e`, `compose`, `deps`.

## E2E tests
- `tests/Platform.E2E.Tests` runs cross-service scenarios through the BFFs (chat and soft-delete, a game from an invite, ban and deactivation, the owner and admins, access, an admin's game actions and the systems overview, pushes and one trace across the broker). Admins are made through the seeded dev owner over the API; no scenario touches a database.
- **External mode (default):** targets a running stack; base URLs from `E2E_*` env vars (fallback: fixed dev ports). **Managed mode:** `E2E_MODE=managed` starts/stops the AppHost via `Aspire.Hosting.Testing`.
- Tests are idempotent (unique emails per run). Do NOT run them in CI by default — they need a full stack + Docker.

## Forbidden
- Do NOT switch RabbitMQ → Kafka, or upgrade MassTransit to v9 (license — see HANDOFF).
- Do NOT use git submodules (owner chose ProjectReference).
- Do NOT hardcode secrets; dev-only creds are fine here but must stay out of production paths.

## Build
```bash
dotnet build src/TurnBasedGame.AppHost
```