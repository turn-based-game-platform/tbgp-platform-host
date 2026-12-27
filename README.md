<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/assets/mark-dark.svg">
    <img alt="" src=".github/assets/mark-light.svg" width="96" height="96">
  </picture>
</p>

# Platform Host

Local development orchestrator for the Turn-Based Game Platform. Uses **.NET Aspire** to bring up the full stack — infrastructure containers (PostgreSQL, Redis, RabbitMQ, Garage — the object storage, Seq) and the email provider's stub (WireMock.Net — nothing is ever sent) plus all backend services and BFFs — with a single command.

## What it runs

| Resource | Image / Project | Port(s) |
|---|---|---|
| PostgreSQL 18.3 | `postgres:18.3` (cluster: UTF-8, the built-in `C.UTF-8` collation) | 5432 |
| Redis 8.6 | `redis:8.6` | 6379 |
| RabbitMQ 4.3 (management) | `rabbitmq:4.3-management` | 5672 (AMQP), 15672 (UI) |
| Garage (object storage, S3 API) | `dxflrs/garage:v2.5.0` (one node, set up at start from `garage.toml`) | 9000 (S3) |
| Seq | `datalust/seq:2026.1.17526` | 5341 (ingest), 5342 (UI) |
| Seq's setup (one-shot, the release's `config/seq`: signals, workspace, dashboard, retention) | `datalust/seqcli:2026.2.02708` | — |
| The email provider's stub (WireMock.Net) | `sheyenrath/wiremock.net-alpine:2.30.0` | 5400 (API and its journal, `/__admin`) |
| Identity Service | `IdentityService.Api` | 5100 |
| Chat Service | `ChatService.Api` | 5101 |
| Game Service | `GameService.Api` | 5102 |
| Notification Service | `NotificationService.Api` | 5103 |
| User BFF | `UserBffService.Api` | 5200 |
| Admin BFF | `AdminBffService.Api` | 5300 |
| The player's web app | `tbgp-frontend`, `apps/user` (Vite) | 5473 |

## Prerequisites

- the .NET SDK `global.json` names (10.0.405, or a later patch of its band)
- Docker (running)
- Node.js and pnpm of the versions `../tbgp-frontend` names, for the web app alone: without them the rest of the stack runs
- the service repositories checked out beside this one (`../tbgp-*`)
- a classic GitHub token with `read:packages`: the platform's packages come from GitHub Packages, which asks for one
  even for a public package — [how to give it](https://github.com/turn-based-game-platform/tbgp-deploy#build-a-service-from-source)
  (the E2E suite alone needs none: its packages come from nuget.org)

## Run

```bash
dotnet run --project src/TurnBasedGame.AppHost
```

The Aspire dashboard opens automatically and shows every resource, its endpoint, logs, and traces.

## Notes

- The AppHost references the sibling service repositories via relative `ProjectReference` paths (`../tbgp-*`). They must be checked out alongside this repo.
- Credentials are dev-only (PostgreSQL `dev`, RabbitMQ `guest`, Garage's local access key) and pinned.
- The environment a deployment's environment file gives a service, the AppHost gives as environment variables under the same keys: chat and game get their database and Redis, notification its database, as connection strings, and the broker (`RabbitMQ__Host`), the identity provider (`Auth__Authority`) and Seq (`Serilog__WriteTo__Seq__*`) from the stack's own resources. Both BFFs get Redis as a connection string, and the services behind them (`Bff__IdentityUrl`, `Bff__ChatUrl`, `Bff__GameUrl`, `Bff__NotificationUrl`; the admin BFF's `Bff__UserBffUrl`), the identity provider (`Bff__Authority`), their own public addresses of the sign-in's return and of the return once the Identity Service ended its sign-in (`Bff__RedirectUri`, `Bff__PostLogoutRedirectUri`, from their own endpoint — local and plain http, so their cookies are not `Secure`), the local client secret (`Bff__ClientSecret`), the broker (`RabbitMQ__Host`: the Identity Service's events that end an account's sessions; they wait for it), Seq and the platform's version, `Platform__Version=local` (the release's compose file gives its own). The Identity Service gets its database and Redis as connection strings, the broker, the object storage (`ObjectStorage__*`: Garage's address, its region and the local key; the service creates its bucket itself), the email provider (`Resend__*`: the address of its stub — a WireMock.Net container on port 5400 answering by the mappings the Identity Service keeps for its own tests, mounted from `../tbgp-identity-service/stubs/resend/mappings` — and the one key the stub accepts), a neutral brand for its pages (`Branding__Name`), Seq, the local owner, the player app's address (`Auth__DefaultReturnUrl`) and its own public address (`Auth__PublicAddress` — the issuer of its tokens and the base of the confirmation link), the BFFs' clients (`Clients__UserBff__*`, `Clients__AdminBff__*`: the return addresses and the secret each BFF gets too), the keys of its tokens (`Auth__Keys__Signing`, `Auth__Keys__Encryption`) and the certificate its Data Protection keys are encrypted under in its database (`DataProtection__Certificate`, `DataProtection__CertificateKey`) — the local stack's throwaway RSA keys and self-signed certificate, committed in `src/TurnBasedGame.AppHost/LocalKeys/` like the other local credentials: the same at every start, so the codes, refresh tokens, sign-in cookies and emailed links it issued stay readable.
- Two settings of the Identity Service's behaviour differ here, given under their keys too: its attempt limits per address are lifted (`Auth__SignInLimit__PermitLimit`, `Auth__RegistrationLimit__PermitLimit` — every local player comes from one address), and its access tokens live 75 seconds (`Auth__AccessTokenLifetime`, 5 minutes elsewhere — long enough for the BFFs' refresh window, short enough for the E2E suite to wait one out). The release's environment on localhost says the same.
- The player's web app runs from its sources by Vite, a change of them shown at once; the release runs its image. The admin's web app comes with its first page.

## E2E regression tests

`tests/Platform.E2E.Tests` runs cross-service scenarios through the BFFs, as a player's or an admin's app would: a chat with a deleted message, a game from an invite played turn by turn, a ban — pushed at once to the banned player's own hub connection, which then closes, the session ending with it — and a deactivation the same, the owner making and unmaking an admin — the player's own passkey opening the admin app once the right is given, the admin app's session and connection ending at once when it is taken back, the player app's left —, a sign-out of either app after which the next sign-in is asked for, a session outliving its access token, a player's passkey and an admin's password refused by the admin app and told why, what an account signs in with changed on the Identity Service's pages — the password changed or reset by an emailed link, the e-mail address changed and taken back, a passkey removed — ending its sessions in both apps and its hub connection at once, who reaches what through each BFF, an admin's verdict and rollback, the systems overview, pushes through the hub and one trace across the broker into the game and the notification services, an avatar uploaded and shown as an `<img>` shows it, an upload passing the user BFF up to the Identity Service's limit and no further. Players register through the Identity Service's pages; admins are made through the seeded dev owner over the API and sign in to the admin app with a passkey alone — a key added by the emailed link, made and used by the suite's software authenticator; the local owner's key is the stack's own, the same in every run, so the owner's first key on a stack is the suite's. No scenario touches a database. `NothingOutwardTests` reads the log viewer's own outward settings — update checks, usage and error reports — from its API: all off.

The suite is a black box: it reaches a running platform over HTTP only, starts nothing and references no project, so it builds from this repository alone, on packages of nuget.org. Its addresses come from `E2E_*` env vars:

- **The local stack** (`dotnet run` on the AppHost) — the default: the fixed dev ports. A confirmation link comes from the request journal of the email provider's stub (`E2E_RESEND_STUB`, port 5400), as Resend would put it into the email.
- **The platform's compose release** (`tbgp-deploy`), through its edge: `E2E_USER_BFF=http://localhost`, `E2E_ADMIN_BFF=http://admin.localhost`, `E2E_IDENTITY=http://auth.localhost`, and its port of the API documents, `E2E_API_DOCUMENTS=http://localhost:5343` — the local stack has no such port, and the suite's checks of it are skipped there.

```bash
dotnet test tests/Platform.E2E.Tests     # the stack already running
```

Tests are idempotent (unique emails per run) so they can be re-run against a persistent stack.

The platform's release (`tbgp-deploy`) runs this suite in its release check, on every pull request there, against the
released images — at the commit of this repository the release pins, so a new test reaches the check by a commit there.

## Consistency checks

`tests/Platform.Consistency.Tests` checks the platform's parts against each other instead of walking through it, and so references them: the AppHost, the Notification Service (its hub's pushes and, through it, the contracts package's events), the Identity Service and both BFFs (`BodyLimitSyncTests`, no stack needed: a BFF lets through the body its service takes — the limits of an avatar's upload and of an email template, which each repository names, are held equal), the platform's shared checks (`SharedChecksSyncTests`, no stack needed: the E2E suite builds under a copy of their rules, since it reads nuget.org alone, and the copy is held equal to their package) and the E2E suite.

### Scenario catalog

[`SCENARIOS.md`](SCENARIOS.md) lists what players, admins, the owner and the system do on the platform, step by step, with the endpoints, events and pushes behind each step and the tests that prove it; the journeys are the E2E tests above. `ScenarioMatrixTests` checks the catalog against the running local stack both ways — every operation of the services' and the BFFs' OpenAPI documents is in a step — a BFF's own and every one it proxies, which a step's app calls name — and a step names only operations, operator's commands, events and pushes that exist; a journey names a test of the E2E suite. It needs the local stack: it reads each process's document on the process's own port, which only the local stack publishes.

### The release against this stack

`ComposeSyncTests` needs no stack: it builds the AppHost's model without starting it and holds the platform's compose release (`../tbgp-deploy`, checked out beside this repository) to it — the infrastructure's images at the same tags and with the same environment (the credentials aside: files there, throwaway variables here), and each process with the very keys the AppHost gives it, from its environment file and its variables in the compose file together, both ways (the values aside; none given by both; only the edge's trust, `ForwardedHeaders`, is the release's alone), every process with the shared .NET environment (Production, the processor count) — YAML's merge keys read as Compose reads them. It holds the access tokens' local lifetime, in the AppHost and in the release's environment on localhost, to the one the E2E suite waits out, and Garage's file — the one the AppHost mounts — to the release's, key by key (the RPC secret aside). `LocalStackPortsTests`, no stack needed either, holds every port of the local stack pinned.

```bash
dotnet test tests/Platform.Consistency.Tests --filter "FullyQualifiedName!~ScenarioMatrixTests"   # all but the matrix: no stack
# the scenario matrix: build before the local stack starts — it builds the services, whose files the running stack holds
dotnet build tests/Platform.Consistency.Tests
dotnet test tests/Platform.Consistency.Tests --no-build
```

## License

AGPLv3
