# tbgp-platform-host

Local development orchestrator for the Turn-Based Game Platform. Uses **.NET Aspire** to bring up the full stack — infrastructure containers (PostgreSQL, Redis, RabbitMQ, MinIO, Seq) and the email provider's stub (WireMock.Net — nothing is ever sent) plus all backend services and BFFs — with a single command.

## What it runs

| Resource | Image / Project | Port(s) |
|---|---|---|
| PostgreSQL 18.3 | `postgres:18.3` (cluster: UTF-8, the built-in `C.UTF-8` collation) | 5432 |
| Redis 8.6 | `redis:8.6` | 6379 |
| RabbitMQ 4.3 (management) | `rabbitmq:4.3-management` | 5672 (AMQP), 15672 (UI) |
| MinIO | `alpine/minio:RELEASE.2025-10-15T17-29-55Z` | 9000 (API), 9001 (console) |
| Seq | `datalust/seq:2026.1.17526` | 5341 (ingest), 5342 (UI) |
| The email provider's stub (WireMock.Net) | `sheyenrath/wiremock.net-alpine:2.30.0` | 5400 (API and its journal, `/__admin`) |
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
- Credentials are dev-only (`dev` / `guest` / `minioadmin`) and pinned.
- The environment a deployment's environment file gives a service, the AppHost gives as environment variables under the same keys: chat, game and notification get their database and Redis as connection strings, and the broker (`RabbitMQ__Host`), the identity provider (`Auth__Authority`) and Seq (`Serilog__WriteTo__Seq__*`) from the stack's own resources. Both BFFs get Redis as a connection string, and the services behind them (`Bff__IdentityUrl`, `Bff__ChatUrl`, `Bff__GameUrl`, `Bff__NotificationUrl`; the user BFF's `Bff__MediaUrl`, the admin BFF's `Bff__UserBffUrl`), the identity provider (`Bff__Authority`), their own public address of the sign-in's return (`Bff__RedirectUri`, from their own endpoint — local and plain http, so their cookies are not `Secure`), the local client secret (`Bff__ClientSecret`) and Seq. The Identity Service gets its database and Redis as connection strings, the broker, the object storage, the email provider (`Resend__*`: the address of its stub — a WireMock.Net container on port 5400 answering by the mappings the Identity Service keeps for its own tests, mounted from `../tbgp-identity-service/stubs/resend/mappings` — and the one key the stub accepts), a neutral brand for its pages (`Branding__Name`), Seq, the local owner, the player app's address (`Auth__DefaultReturnUrl`) and its own public address (`Auth__PublicAddress` — the issuer of its tokens and the base of the confirmation link), the BFFs' clients (`Clients__UserBff__*`, `Clients__AdminBff__*`: the return address and the secret each BFF gets too), the keys of its tokens (`Auth__Keys__Signing`, `Auth__Keys__Encryption`) and the certificate its Data Protection keys are encrypted under in its database (`DataProtection__Certificate`, `DataProtection__CertificateKey`) — the local stack's throwaway RSA keys and self-signed certificate, committed in `src/TurnBasedGame.AppHost/LocalKeys/` like the other local credentials: the same at every start, so the codes, refresh tokens, sign-in cookies and emailed links it issued stay readable.
- Frontends (`tbgp-user-frontend`, `tbgp-admin-frontend`) are not yet wired in — they are added once the Vite projects exist.

## E2E regression tests

`tests/Platform.E2E.Tests` runs cross-service scenarios through the BFFs, as a player's or an admin's app would: a chat with a deleted message, a game from an invite played turn by turn, a ban and a deactivation, the owner making and unmaking an admin, who reaches what through each BFF, an admin's verdict and rollback, the systems overview, pushes through the hub and one trace across the broker. Players register through the Identity Service's pages; admins are made through the seeded dev owner over the API; no scenario touches a database. Two modes:

- **External (default):** targets an already-running stack (`dotnet run` on the AppHost). Base URLs come from `E2E_*` env vars, falling back to the fixed dev ports. A confirmation link comes from the request journal of the email provider's stub (`E2E_RESEND_STUB`, port 5400), as Resend would put it into the email.
- **Managed:** `E2E_MODE=managed` makes the fixture start/stop the whole AppHost itself via `Aspire.Hosting.Testing`.

```bash
# external mode (stack already running): build first, then test without a build —
# the running stack holds the services' files, which a build would try to replace
dotnet build tests/Platform.E2E.Tests
dotnet test tests/Platform.E2E.Tests --no-build

# managed mode (fixture starts the stack)
$env:E2E_MODE="managed"; dotnet test tests/Platform.E2E.Tests
```

Tests are idempotent (unique emails per run) so they can be re-run against a persistent stack.

## Scenario catalog

[`SCENARIOS.md`](SCENARIOS.md) lists what players, admins, the owner and the system do on the platform, step by step, with the endpoints, events and pushes behind each step and the tests that prove it; the journeys are the E2E tests above. `ScenarioMatrixTests` runs with the E2E suite and checks the catalog against the running platform both ways — every operation of the services' and the BFFs' OpenAPI documents is in a step, and a step names only operations, events and pushes that exist.
