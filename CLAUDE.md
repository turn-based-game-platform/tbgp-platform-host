# tbgp-platform-host — AI Agent Instructions

## Project Type
**.NET Aspire AppHost** — local development orchestrator for the Turn-Based Game Platform. Not a deployable service; Aspire is local-only — the platform's release is `tbgp-deploy`.

## Purpose
Brings up the full platform locally with one command: infrastructure containers (PostgreSQL, Redis, RabbitMQ, Garage — the object storage, Seq), the email provider's stub (WireMock.Net) + all backend services + both BFFs.

## Technology Stack
- .NET 10, C# 14
- .NET Aspire 13.6 (`Aspire.Hosting.AppHost`, `Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.RabbitMQ`, `Aspire.Hosting.Redis`)
- Docker (containers via Aspire)

## Structure
```
src/TurnBasedGame.AppHost/          # AppHost project (Program.cs = service graph)
tests/Platform.E2E.Tests/           # E2E regression suite through the BFFs — a black box, no project references
tests/Platform.Consistency.Tests/   # the scenario matrix and the release's checks against the AppHost
SCENARIOS.md                        # the scenario catalog: actions and journeys, checked against the running platform
```

## Conventions
- **ProjectReference by relative path** (`../tbgp-*`) — NOT git submodules (owner decision). Sibling repos must be checked out alongside.
- **Pinned ports + credentials** (identity 5100, chat 5101, game 5102, notification 5103, user-bff 5200, admin-bff 5300).
- **A service's environment** — what a deployment's environment file gives it — comes from the AppHost as environment variables under the same keys, never from the service's committed `appsettings.json`: chat, game and notification get the database and Redis by `WithReference` (connection strings) and the broker, the identity provider and Seq by `WithServiceEnvironment` (`RabbitMQ__Host` — the broker's connection string, `Auth__Authority`, `Serilog__WriteTo__Seq__Name` / `__Args__serverUrl`), from the resources themselves. Both BFFs get Redis by `WithReference` and the rest by `WithBffEnvironment` (`Bff__IdentityUrl`, `ChatUrl`, `GameUrl`, `NotificationUrl`, `Authority`, `ClientSecret` — the local throwaway one the Identity Service seeds, `RedirectUri` — built from the BFF's own endpoint, and Seq; the admin BFF's `UserBffUrl`) and the platform's version, `Platform__Version=local` — the release's `compose.yaml` gives its own, and the local stack is no release. The Identity Service gets the database and Redis by `WithReference`, the broker, the object storage, the email provider (`Resend__ApiUrl` — the stub below, `Resend__ApiKey` — the one key the stub accepts, the sender and the template), a neutral brand (`Branding__Name`), Seq and the local owner, and — after the player app is declared — `Auth__DefaultReturnUrl` (the user BFF's address) and `Auth__PublicAddress` (its own — the issuer of its tokens and the base of the confirmation link), and the BFFs' clients `Clients__UserBff__*` / `Clients__AdminBff__*` (`RedirectUri`, `ClientSecret` — the very values the BFFs get), the keys of its tokens `Auth__Keys__Signing` / `Auth__Keys__Encryption` and the certificate of its Data Protection key ring `DataProtection__Certificate` / `DataProtection__CertificateKey`, read from `src/TurnBasedGame.AppHost/LocalKeys/*.pem` (throwaway RSA keys and a self-signed certificate, committed like the other local credentials; a deployment's come from its own secrets).
- **Images:** every piece of infrastructure runs a pinned tag — PostgreSQL 18.3, Redis 8.6, RabbitMQ 4.3 are the tests' versions (`TestImages` in `Platform.Shared.Testing`) and move with them, here and in the platform release's compose together; `ComposeSyncTests` (no stack needed) fails when `../tbgp-deploy/compose.yaml` runs another tag than the AppHost.
- **The release runs the AppHost's environment:** `ComposeSyncTests` reads the environment from the model (`ExecutionConfigurationBuilder` with its environment gatherer, in a publish context — nothing runs; a failure while gathering, which the result carries rather than throws, stops the test) and `../tbgp-deploy/compose.yaml` with YamlDotNet. The infrastructure's: key and value both ways (the cluster's `POSTGRES_INITDB_ARGS` among them), the credentials aside by name (files there, throwaway variables here). Each process's: its file in `../tbgp-deploy/environment/` and its variables in `compose.yaml` together hold the very keys the AppHost gives, both ways, never the values; none is given by both (the file is the last configuration layer and would win silently), the file holds none outside a section, and every process gets the shared .NET environment (`x-dotnet-environment`: Production, the processor count) — a service with variables of its own must merge it in again. YAML's merge key (`<<: *anchor`) is read as Compose reads it: shallow, the mapping's own keys first. A setting is a section's key (`Section__Key`) — a process reads its settings by section — and Aspire's own variables are flat (the launch profile, OpenTelemetry's, a reference's connection properties); the one named exception is the release's alone, the edge's trust (`ForwardedHeaders`). A variable or a key added here is added there too, and the other way round.
- **The database cluster** is created as the services require (`POSTGRES_INITDB_ARGS`: UTF-8, the built-in `C.UTF-8`); a volume created otherwise is recreated, the services refuse it.
- **RabbitMQ = guest/guest** (every service gets the broker's connection string, credentials included, as `RabbitMQ__Host`) — pin via `AddParameter`, never let Aspire generate a random password.
- **The object storage is Garage** (`storage`, S3 on port 9000; MinIO is no longer maintained): one node set up at start from `garage.toml` (its region `garage`, the local throwaway RPC secret) with one access key from the environment — the local stack's throwaway one, which may create buckets: the Identity Service creates its own at start. Its data lives on the named volume `garage-data`. It sends nothing outward by itself.
- **PostgreSQL password = `dev`** — pinned via `AddParameter` so the data volume survives restarts.
- **The email provider's stub** (`resend-stub`, port 5400): WireMock.Net's own Aspire integration (`WireMock.Net.Aspire`), its image pinned to the version the Identity Service's tests run in process (2.30.0); it answers by the mappings the Identity Service keeps (`../tbgp-identity-service/stubs/resend/mappings`, mounted — one set for the tests and the stack). Nothing is sent: the E2E suite reads a confirmation link from the stub's request journal (`/__admin/requests`).
- **Seq** ingest on 5341 (its endpoint `ingest` is the Seq address the AppHost gives every process), UI on 5342.
- Frontends are wired in once the Vite projects exist (frontend phase).
- **The shared checks:** `Platform.Shared.Build` is a global package reference of the AppHost and the consistency checks (analyzers as errors, the banned APIs, the reference checks, the audit of vulnerable packages); `nuget.config` takes `Platform.Shared.*` from the libraries' feed and everything else from nuget.org. The E2E suite takes no package from that feed: it imports a copy of the checks' rules (`tests/Platform.E2E.Tests/SharedChecks/` — the props and both global configs of the package's version), and `SharedChecksSyncTests` fails when the copy differs from the package — a new version of the checks is copied there with its bump.
- Commits: `type(scope): description`, single line, no body, no co-author; scope = `apphost`, `e2e`, `compose`, `deps`.

## E2E tests
- `tests/Platform.E2E.Tests` runs cross-service scenarios through the BFFs (chat and soft-delete, a game from an invite, ban and deactivation, the owner and admins, access, an admin's game actions and the systems overview — every component naming the revision it was built from, the platform's version the one the player app shows —, pushes and one trace across the broker, an avatar uploaded and read as an `<img>` reads it — the session cookie alone, no CSRF header —, and an upload passing the user BFF up to the Identity Service's limit and no further, which only the real hosts enforce). Admins are made through the seeded dev owner over the API; no scenario touches a database. Beside them, `NothingOutwardTests` reads the log viewer's own outward settings (update checks, usage and error reports) from Seq's API: all off, in the local stack and the release alike (in the release Seq has no route out besides — the internal network alone).
- A check that collects what it finds asserts with `ShouldBeNone()` (`ProblemAssertions`), which names every problem: FluentAssertions' `BeEmpty` on a collection names only its first item.
- **A black box:** the suite reaches a running stack over HTTP only and starts nothing; the project references no project, only packages of nuget.org, so it builds from this repository alone — a pipeline needs neither the services' code nor their package feeds. Keep it so: a helper that needs a service's or the AppHost's code belongs to the consistency checks. Base URLs from `E2E_*` env vars (fallback: the local stack's fixed dev ports; the email provider's stub — `E2E_RESEND_STUB`, 5400). The platform's compose release through its edge: `E2E_USER_BFF=http://localhost`, `E2E_ADMIN_BFF=http://admin.localhost`, `E2E_IDENTITY=http://auth.localhost`. Every HTTP client comes from `TestHttp.Handler()`, which takes a name under `.localhost` as the loopback (Windows does not resolve such names) and uses no proxy.
- Tests are idempotent (unique emails per run). They need a running stack + Docker.
- The release check of `tbgp-deploy` runs the suite on every pull request there, against the released images, at the
  commit of this repository the release pins (`E2E_REVISION`): a new test reaches the check only by a commit there.

## Consistency checks
- `tests/Platform.Consistency.Tests` holds what checks the parts against each other and so references them: the AppHost (`ComposeSyncTests`), the notification service (the matrix's pushes and, through it, the contracts package's events), the Identity Service and both BFFs (`BodyLimitSyncTests`: a BFF's route that takes a body past the platform's default carries the very limit the service declares for it — each repository names it, and this holds the copies equal), the platform's shared checks (`SharedChecksSyncTests`: the E2E suite's copy of their rules is the package's) and the E2E suite (a journey names one of its tests; its addresses, HTTP handler and `ShouldBeNone` are shared). `ComposeSyncTests` needs no stack; the matrix needs the local stack (API documents only in Development). Its build builds the services: build it before the local stack starts, then `dotnet test --no-build`.

## Scenario catalog
- `SCENARIOS.md` lists every step a player, an admin, the owner or the system takes (actions) and the chains the E2E tests walk (journeys); its format is described in the file. **An endpoint, a push or an event that changes changes the catalog in the same commit, and the other way round.**
- `ScenarioMatrixTests` (in the consistency checks, on the running local stack) reads it with Markdig and checks it both ways: every operation of the six processes' `/openapi/v1.json` serves a step, a `done` step names only operations that exist; the pushes match `INotificationsClient` and the events the contracts package (the project references the notification service for both); a journey names a real test of the E2E suite and real steps. What a BFF forwards is not checked by it — the journeys prove the forwarding.

## Forbidden
- Do NOT switch RabbitMQ → Kafka, or upgrade MassTransit to v9 (its license: 8.3.4 is the last open-source release).
- Do NOT use git submodules (owner chose ProjectReference).
- Do NOT hardcode secrets; dev-only creds are fine here but must stay out of production paths.

## Build
```bash
dotnet build src/TurnBasedGame.AppHost
```