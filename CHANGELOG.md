# Changelog

All notable changes to the platform host (Aspire orchestration + E2E) are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **The player's web app runs in the local stack,** from its sources by Vite (port 5473); a check holds that every
  service of the release runs here, its way in aside.

### Changed

- **The scenario catalog names a later release, not its number:** a release gets its number when the work on it starts,
  so a step not done yet names the release that brings it (`Lobby`); the matrix takes the known names alone.

### Security

- **`YamlDotNet` 18.1.2** (from 18.1.0; CVE-2026-142212, a stack exhausted by a node's recursive hashing): the
  consistency checks read the platform release's compose file with it, and the AppHost's Aspire takes it
  transitively — the version's pin carries both.

### Dependencies

- **The shared checks 1.41.0** (breaking), past 1.39.2: the C# style comes with them — a namespace file-scoped and
  every statement's body in braces are errors, `var` and a primary constructor are suggested — where `.editorconfig`
  held it so far; a vulnerable package, transitive ones too, fails the restore — its settings are in
  `Directory.Packages.props`, as a restore reads none of a package's, the E2E suite's restore included — and the
  checks hold them and `.editorconfig` to the platform's text; the E2E suite's copy of their rules is the new
  package's. The code is the same.

## [0.6.1] - 2026-12-19

The local stack and the E2E suite that check the platform's release 0.4.6.

### Security

- **On the .NET security servicing release 10.0.16** (from 10.0.15; CVE-2026-128145, a denial of service): the shared
  checks 1.39.2, the SignalR client 10.0.16, the SDK 10.0.405.

### Changed

- **The local object storage logs as the release's:** Garage's lines at Information, but not the connection and the
  two admin requests of every health probe; plain text, no colour codes.

## [0.6.0] - 2026-12-08

The local stack and the E2E suite that check the platform's release 0.4.5.

### Added

- **The local stack sets Seq up as the release does:** the AppHost runs the release's one-shot setup of Seq on its
  templates (the release's `config/seq`, mounted) once Seq answers its health endpoint, at every start — the same
  signals, workspace, dashboard and retention a developer and an operator see; the consistency checks hold its image
  and environment to the release's.

- **The local broker runs the release's plugins** (its `config/rabbitmq/enabled_plugins`, mounted): the shovel's too,
  so a message moves from its `_error` queue back in the management UI, as on a server.

- **The log viewer's setup is held by the E2E suite** (`LogViewerSetupTests`, on either stack): Seq holds the
  platform's signals, workspace and dashboards (`Platform`, `Load`) once each, its service signals find their lines, and
  it keeps a line as long as the platform says — below Information a day, Information and a span that ended well 14
  days, everything else 30, the metrics 14 — and no policy besides; every process ships its spans and metrics there.

- **The processes' spans and metrics go to the local Seq** (`Telemetry__Endpoint`, its OpenTelemetry endpoint), as the
  release's go to its Seq; the consistency checks hold the key to the release's environment files.

- **The release's stores in memory know their containers' limits** (`ComposeSyncTests`): RabbitMQ is told its
  container's limit, Redis keeps its data under two thirds of it and sheds the keys that expire soonest past it — the
  values were kept equal by a note to change them together.

- **The scenario matrix holds a BFF's calls to its document:** a BFF's API document names every operation it proxies,
  under the path the app calls, so the calls a step's app makes to a BFF (read from the catalog's *Actor calls*) are
  checked against it both ways — every proxied operation is a step's call, a done step calls only operations that exist;
  a BFF's return from the end of a sign-in, which its document describes, is checked as any operation. A step served by
  a command an operator runs a service's program with (`identity --recover-account`) names it, and the command is
  checked against the program's flag both ways — the account's recovery was a done step served by nothing.

- **The API documents reach an operator alone** (`ApiDocumentsScenarioTests`, through the release's edge): every
  process's document and its page are on the edge's port for an operator, each under a host of its own, and on the
  platform's port none, whatever the host; a BFF's page there calls its API with the session signed in on the platform's
  port, and a service's host routes no API. The port comes as `E2E_API_DOCUMENTS`; the local stack has no edge, and the
  tests are skipped there.

- **The release's object storage runs with the local stack's settings:** the consistency checks compare Garage's file
  of the AppHost — the one it mounts — with the release's, key by key, all but the RPC secret (a credential: the local
  one in the file, a deployment's in its environment file); a setting changed on one side alone was seen only when a
  stack started.
- **Every port of the local stack is pinned:** a check of the AppHost's model names any endpoint without a port of its
  own.

### Fixed

- **RabbitMQ's management page is on 15672:** the AppHost gave it no host port, so Aspire chose one at every start, while
  the documents named 15672.

### Dependencies

- **The web utilities are no longer pinned:** the consistency checks pinned `Microsoft.AspNetCore.WebUtilities` at its
  patched 10.0.15, as the Identity Service did, against the older version its email provider's SDK pulled; the SDK now
  takes the patched one itself.
- **Platform.Shared.Build 1.39.1**, past 1.36.0: the AppHost and the consistency checks build under the checks of the
  libraries' release that ships a process's spans and metrics, and the services they reference run on it. The E2E
  suite's copy of the checks' rules is the same; of the targets' rule it applies itself, a project that ships no package
  leaves a member's parameters undescribed too, so the suite turns that check off as well.
- **Platform.Shared.Build 1.36.0**, past 1.35.0: the E2E suite's copy of the shared checks taken anew — whether a project
  must describe its public API is the checks' targets' rule now, which the suite does not import, so the suite, which
  ships no package, turns that check off itself.

## [0.5.0] - 2026-12-02

The local stack and the E2E suite that check the platform's release 0.4.4.

### Added

- **What an account signs in with changed ends its sessions on the stack** (`AccountCredentialsScenarioTests`): the
  password changed on the Identity Service's page — both apps' sessions end at once and the hub connection closes — or
  reset by the emailed link, the e-mail address changed by the link sent to the new one and taken back by the notice to
  the previous one, a passkey removed by its link; each time only what the account signs in with now opens the app. The
  scenario catalog marks these steps done, with four journeys; the suite uses the account pages as a person does, each
  form with its page's anti-forgery token and origin.
- **An admin signing in to the admin app with the password is refused** (`AccessScenarioTests`), the app told why: the
  sign-in page offers the key alone, and the password posted to it all the same opens no admin app.
- **The E2E suite has a passkey's device:** a copy of the Identity Service's software authenticator — a new key, or one
  kept from one run to the next that counts no signature — which the consistency checks hold equal to the service's
  (`AuthenticatorSyncTests`).

### Changed

- **The Identity Service's email template is its own setting:** the AppHost no longer gives
  `Resend__ConfirmationTemplateId`.
- **The local owner's password is 16 characters and more,** as the Identity Service now requires (`Owner__Password`,
  `local-dev-passphrase`); the E2E suite signs its players and the owner in with it.
- **The scenario catalog names the new event** of the contracts package 1.3.0, `AccountCredentialsChangedEvent`, on the
  steps that will publish it — changing a password and resetting a forgotten one (both still ahead).
- **The scenario catalog serves the password change by the Identity Service's page** (`/account/password`): the step
  names the page's operations and the tests that hold it; its journey through both apps comes with the E2E suite.
- **The scenario catalog serves the password reset by the Identity Service's pages** (`/forgot-password`,
  `/forgot-password/sent`, `/reset-password`): the step names their operations and the tests that hold them.
- **The scenario catalog has the e-mail change** (`/account/email`, `/account/email/confirm` of the Identity Service), a
  step of its own naming their operations, its event and the tests that hold it; its journey comes with the E2E suite.
- **The scenario catalog has the passkeys of an account** (the Identity Service's security page): adding one and removing
  one, each by an emailed link — steps of their own, naming their operations, the event of a removal and their tests.
- **The scenario catalog has the sign-in with a passkey**, a step of its own on the Identity Service's sign-in page.
- **The scenario catalog says what a taken address gets:** registering with an address another account holds, or
  changing one's own address to it, is answered as for a free one, and the holder is told someone tried — the steps of
  the registration and of the e-mail change name it and its tests.
- **The scenario catalog has the owner's recovery of an account** (OWN-03): the Identity Service's command on the server
  gives an account back to whoever lost both its mailbox and its password — no route serves it; the step is done, held
  by the Identity Service's own tests.
- **The scenario catalog has the way back of an e-mail change** (AUTH-17, the Identity Service's `/restore-email`): the
  previous address takes the account back by the change notice's link, with a new password — the step names its
  operations, its event and the tests that hold it.
- **The local stack shows a developer the API documents and the stacks:** the processes decide both by setting, no longer
  by their environment's name, and the AppHost gives each `Diagnostics__ApiDocument` and `Diagnostics__StackTraces`
  (`true`); the platform's release leaves both off.
- **The scenario matrix holds the Identity Service's account pages to its code:** they left its API document (forms, not
  the API), and a step names one by a path its `PageLinks` maps.
- **The scenario catalog names the lockout of an account on a network** — the sign-in, the password change and the
  e-mail change, and the tests that hold it.
- **The E2E suite signs in to the admin app with a passkey,** the only sign-in it takes now: a scenario's admin adds a
  key by the emailed link and signs in with it; the local owner's key is the stack's own — derived from a fixed phrase,
  the same in every run — added by the emailed link on a stack whose owner holds none. A player's own key is refused by
  the admin app until the owner gives the right, and again once it is taken back; a sign-out ends the Identity Service's
  own sign-in, read from its account page, and the admin app asks for a sign-in made anew even while that one lives. Any
  link of the Identity Service's emails is read from the stub's journal by its page. The scenario catalog follows: the
  admin app's sign-in by a passkey, adding a key and signing in with one done, a new journey.

### Dependencies

- Bumped `Platform.Shared.Build` to **1.34.0** (the AppHost and the consistency checks); the E2E suite's copy of its rules
  stays as it is — the package's rules did not change.

## [0.4.0] - 2026-11-29

The local stack and the E2E suite that check the platform's release 0.4.3.

### Changed

- **The local stack gives what ending an account's access needs:** both BFFs get the broker (`RabbitMQ__Host`, and
  they wait for it) and the address the Identity Service sends the browser back to once it ended its sign-in
  (`Bff__PostLogoutRedirectUri`); the Identity Service gets the same addresses for its clients
  (`Clients__UserBff__PostLogoutRedirectUri`, `Clients__AdminBff__PostLogoutRedirectUri`).
- **Access tokens live 75 seconds in the local stack** (`Auth__AccessTokenLifetime`; 5 minutes elsewhere): longer than
  the BFFs' refresh window, short enough for the E2E suite to wait one out. `ComposeSyncTests` holds the AppHost's and
  the release's lifetime on localhost to the one the suite waits out — a longer token would let a refresh that never
  happened pass.

- **The E2E suite follows the Identity Service's one id and its accounts' routes:** a player's id is their account's,
  so the admins' and the owner's actions take the id the player's own profile shows, under `/api/admin/accounts/**`;
  closing one's own account is `DELETE /api/accounts/me`; registration posts a `nickname`. The local owner's seed takes
  `Owner__Nickname`. The scenario catalog follows: the new routes, the nickname's change and the optional display
  name's, and the email templates as the owner's.

### Added

- **A banned player is told at once** (`BanScenarioTests`): connected to the notification hub through the user BFF
  before the ban, the player's own connection is pushed `OnUserBanned` with the ban's reason — the push names the
  account, the group the hub keeps the connection in — and the player can no longer sign in.
- **Access taken away ends at once** (`BanScenarioTests`, `OwnerAndAdminsScenarioTests`): a ban closes the player's
  hub connection after its push, and the player's next call through the BFF is a 401; a closed account the same; the
  admin rights taken end the admin app's session and admin connection, the player app's left as they are.
- **Signing out ends the sign-in at the Identity Service** (`SignOutScenarioTests`): in either app, the sign-out goes
  through the Identity Service's end of its sign-in and back, and the next sign-in in the same browser asks for the
  password — before it, the same browser signed in without one.
- **A session outlives its access token** (`TokenRefreshScenarioTests`): past the token's expiry, the next call
  through the BFF is served — the BFF renewed the token, which the Identity Service would refuse otherwise.
- **A player refused by the admin app is told why** (`AccessScenarioTests`): the sign-in lands on the app's root with
  `signInError=Bff.SignInDenied`, not on a bare error page.
- **One trace shows the notification service's step** (`RealtimeAndTraceScenarioTests`): the platform's line of the
  game's start the service consumed, under the trace of the player's request.
- The E2E suite's hub connections go through its HTTP handler, the WebSocket's included (`NotificationHub`): the
  release's `admin.localhost` is this machine's loopback, which the system resolver of Windows does not know.
- The scenario catalog: the sign-out through the Identity Service and the sign-in after it, a refused sign-in to the
  admin app, the account's events that end its access (`AccountDeactivatedEvent`, `AdminRightsRevokedEvent`) and the
  step that ends its sessions and connections; the BFFs' `/signout-callback-oidc`.

## [0.3.0] - 2026-11-27

The local stack and the E2E suite that checked the platform's releases 0.4.1 and 0.4.2.

### Added

- **The scenario catalog** (`SCENARIOS.md`): every step a player, an admin, the owner or the system takes on the platform — what the client calls and through which BFF, the operations that serve it, the events and pushes it raises, the tests that prove it, and whether it works today or which release brings it — and the journeys the E2E tests walk.
- **The scenario matrix check** (`ScenarioMatrixTests`, on the running local stack): every operation of the four services' and both BFFs' OpenAPI documents serves a step and every step that is done names only operations that exist; the hub's pushes and the contracts package's events appear in the steps both ways; a journey names a real E2E test. The catalog is read with Markdig.
- **The E2E suite uploads an avatar and reads it as an `<img>` does** (`AvatarScenarioTests`): one player uploads a
  picture through the user BFF, another player's page reads it at `/avatars/{id}` with the session cookie alone, no
  CSRF header, and gets a WebP image the browser keeps for good at its version; without a session, nothing. An
  upload passes the user BFF up to the Identity Service's limit — the largest picture and its form reach the service,
  which reads no picture in them — and a body past it is a 413: the limit holds on the real hosts, which a test host
  does not have.
- **A BFF takes the body its service takes** (`BodyLimitSyncTests`, no stack needed): the user BFF's limit of an
  avatar's upload and the admin BFF's of an email template are the Identity Service's own limits of those routes —
  each repository names the value itself, as a BFF references no service, and the check holds the copies equal.
- **The release is checked against the local stack** (`ComposeSyncTests`, no stack needed): the compose file of
  `tbgp-deploy`, checked out beside this repository and read with a YAML parser, runs PostgreSQL, Redis, RabbitMQ,
  Garage and Seq at the very tags the AppHost runs and with its environment, key and value — the cluster's arguments
  among them — the credentials aside (files there, throwaway variables here); each process gets there, from its
  environment file and its variables in the compose file together, the very keys the AppHost gives it, both ways, the
  values aside, none given by both and none outside a section in the file; the edge's trust (`ForwardedHeaders`) is the
  release's alone; every process gets the shared .NET environment (Production, the processor count), which a merge
  would drop from a service with variables of its own. YAML's merge keys are read as Compose reads them (shallow). A
  key, a variable or a tag moves in both places together.
  The AppHost's environment is read as it would be published (`ExecutionConfigurationBuilder`, not Aspire's obsolete
  `GetEnvironmentVariableValuesAsync`), and a failure while reading it stops the check instead of comparing a part.
- **The log viewer calls nowhere by itself** (`NothingOutwardTests`, on a running stack): Seq's update checks and its
  reports of its usage and its own errors, settings of its own data, are read from its API and are all off — the
  default of its image, so a version that turns one on is seen, in the local stack and the release alike.
- **The E2E suite runs against the platform's compose release too**, through its edge: with `E2E_USER_BFF`,
  `E2E_ADMIN_BFF`, `E2E_IDENTITY` set to `http://localhost`, `http://admin.localhost`, `http://auth.localhost` (the
  scenario matrix left out — the services in Production publish no API document). Every HTTP client of the suite takes
  a name under `.localhost` as this machine's loopback, as a browser does; the system resolver of Windows knows no such
  name.
- **The systems overview's scenario checks the platform's version** (`TheSystemsOverview_CoversEveryComponent`): the
  version the admin app shows is the one the player app shows, and not empty — the release gives both BFFs one.
- **The systems overview's scenario checks every component's revision:** each names what it was built from — its
  commit, or `local` for an image the platform's compose builds from a working tree — so a build that lost its commit
  is seen.
- **The platform's shared checks hold every project** (`Platform.Shared.Build`): the .NET analyzers as errors, the
  audit of vulnerable packages — a vulnerable package a referenced service brings in fails the build —, the reference
  checks, and in the AppHost the banned APIs (a test project takes none). The AppHost and the consistency checks take
  the package (the libraries' feed, for it alone); the E2E suite, which builds from nuget.org alone and without a
  token, takes a copy of its props and analyzer configs — the analyzers, warnings as errors and the audit
  (`tests/Platform.E2E.Tests/SharedChecks/`), which `SharedChecksSyncTests` holds equal to the package. On the way:
  the suite's HTTP clients are disposed after each test, and its log writes with the invariant culture.

### Changed

- **The E2E suite is a black box:** it reaches a running platform over HTTP only and references no project — the
  AppHost and the Notification Service left it — so it builds from this repository alone, on packages of nuget.org, and
  its build no longer touches the files a running local stack holds. What holds the platform's parts to each other —
  the scenario matrix and the release's checks against the AppHost — moved to a project of its own,
  `tests/Platform.Consistency.Tests`, which references them; a run against the platform's compose release no longer
  leaves the matrix out by a filter.
- **Both BFFs get the platform's version from the AppHost**, `Platform__Version=local`: it left their `appsettings.json`
  for the release's `compose.yaml`, and the local stack is no release.

- **The Identity Service's emails go to the email provider's stub** (`resend-stub`, port 5400): a WireMock.Net container
  through WireMock.Net's own Aspire integration, its image pinned (2.30.0), answering by the mappings the Identity
  Service keeps for its own tests; the service gets its address and the one key it accepts (`Resend__*`). The E2E suite
  reads a confirmation link from the stub's request journal (`E2E_RESEND_STUB`), as Resend would put it into the email.
  The folder the Identity Service wrote its emails to (`DevEmail__OutputPath`, an absolute path of one machine) is gone.
- **The Identity Service's pages carry a neutral brand** (`Branding__Name`), which the service now requires.
- **Chat, game and notification get their environment from the AppHost**, under the keys a deployment's environment file uses: the broker's connection string, credentials included (`RabbitMQ__Host`), the Identity Service's address (`Auth__Authority`) and Seq (`Serilog__WriteTo__Seq__Name`, `Serilog__WriteTo__Seq__Args__serverUrl`), each taken from the stack's own resource. Their committed `appsettings.json` no longer holds these local addresses.
- **The Identity Service gets its environment from the AppHost** too: the broker, Seq, the player app's address (`Auth__DefaultReturnUrl`), its own public address (`Auth__PublicAddress`: the issuer of its tokens and the base of the confirmation link), the BFFs' clients (`Clients__*`: the return address and the secret each BFF gets too), the keys of its tokens (`Auth__Keys__Signing`, `Auth__Keys__Encryption`) and the certificate its Data Protection keys are encrypted under in its database (`DataProtection__Certificate`, `DataProtection__CertificateKey`) — the local stack's throwaway RSA keys and self-signed certificate, committed in `LocalKeys/` — beside the database, Redis, the object storage and the local owner it already got. Its committed `appsettings.json` no longer holds these local addresses.
- **Both BFFs get their environment from the AppHost** the same way: Redis as a connection string, the services behind them, the identity provider, the local client secret, Seq, and their own public address of the sign-in's return (`Bff__RedirectUri`), built from their own endpoint — local and plain http, so the sign-in runs over http and their cookies are not `Secure`.
- **The user BFF no longer gets the object storage's address** (`Bff__MediaUrl`): an avatar is read through the
  Identity Service, and nothing reaches the storage through a BFF.
- **A failing check names every problem it found:** the scenario matrix and the release's checks listed only the first
  (FluentAssertions' `BeEmpty` on a collection names its first item), which hid the rest. The matrix reads the API
  documents, and the trace scenario Seq, through the suite's own HTTP handler, as every other client of the suite does.

### Removed

- **The E2E suite's managed mode** (`E2E_MODE=managed`, which started the AppHost through `Aspire.Hosting.Testing`): it
  never ran — the suite always ran against a stack already running — and it tied the suite to the AppHost and so to
  every service's code.
- **`docker-compose.yml` and `docker/postgres/init.sql`** — an infrastructure-only alternative from before the AppHost,
  which nothing used: the AppHost brings up the whole stack, and the platform's release brings its own compose. Its
  comments still claimed the services take their addresses from `appsettings.Development.json`.

### Fixed

- **The object storage is Garage instead of MinIO**, which is no longer maintained: one node set up at start from
  `garage.toml` with the local stack's throwaway key; the Identity Service gets its address, region and key
  (`ObjectStorage__*`) and creates its bucket itself — MinIO's `MINIO_DEFAULT_BUCKETS` was never read by its image, so
  no avatar could be uploaded. Garage sends nothing outward by itself, and neither does any other piece of the stack
  (Seq's update checks and usage reports are off by default). **Reset the Identity Service's local database once**
  (`InitialCreate` was regenerated).

### Dependencies

- Moved .NET Aspire to **13.6.5** — the AppHost SDK and every `Aspire.Hosting.*` package (GHSA-f7vh-h5g3-7jrh, CVE-2026-120006: on macOS the dashboard's sign-in cookie could reach a container a resource link leads to). The pin of the transitive `MessagePack` is gone: Aspire 13.6.5 itself requires 2.5.307, past the fix of GHSA-qhrr-8q5h-9q3h.
- Moved `Microsoft.AspNetCore.SignalR.Client` to the security servicing release **10.0.15** (from 10.0.13).
- Tests: added `YamlDotNet` **18.1.0** (the release's compose file read as YAML) — the version `Aspire.Hosting` itself
  runs on, so nothing new enters the build.
- Tests: the consistency checks reference the Identity Service and both BFFs, and pin the patched
  `Microsoft.AspNetCore.WebUtilities` **10.0.15** as the Identity Service does (its email provider's SDK pulls 10.0.12;
  GHSA-x33c-w48q-qrgc) — a service's pins do not reach a project that references it.
- **One .NET SDK, pinned by `global.json`** (10.0.404), locally: the runner image also carries a newer SDK, which
  `dotnet` took without the file — its analyzers differ from the ones a developer runs. The release's check, which
  builds the E2E suite, takes it with its next pin of this repository (the commit it pins now has no `global.json`).

## [0.2.0] - 2026-11-09

### Changed

- **The local stack runs what the tests run:** PostgreSQL 18.3 with its cluster created as the services require (UTF-8, the built-in `C.UTF-8`), Redis 8.6, RabbitMQ 4.3, and pinned MinIO and Seq images, in the AppHost and in `docker-compose.yml`. **Recreate the PostgreSQL volume once:** the services refuse a cluster created otherwise.

- **The E2E suite is rebuilt on the platform as it is now** (12 scenarios through the BFFs, no database access): a chat and a deleted message, a game from an invite with its turns, a ban and a deactivation, the owner making and unmaking an admin, who reaches what, an admin's verdict and rollback, the systems overview, pushes through the hub and one trace across the broker (read from Seq). The local stack seeds a dev owner, through whom the suite makes its admins.
- **E2E registers through the Identity Service's pages:** the registration page (with its anti-forgery token), then the link of the email the dev sender wrote — opened as a browser would, on the Identity Service's own confirmation page. The JSON `/register` and `/confirm-email` it used are gone.
- **The local stack lifts the Identity Service's attempt limits per client address** (sign-in, registration): every E2E player comes from this machine's one address. The limits are proven in the Identity Service's own tests.

### Dependencies

- Pinned the transitive `MessagePack` to **2.5.303** (GHSA-qhrr-8q5h-9q3h). The E2E project references the SignalR client and no longer Npgsql: no scenario touches a database.

## [0.1.0] - 2026-10-25

Baseline — the functionally-complete, green orchestration at the start of continuous changelog tracking.

### Added

- **.NET Aspire AppHost** (local-only): one-command bring-up of the full stack — infra containers (PostgreSQL, Redis, RabbitMQ, MinIO, Seq) + 6 services + 2 BFFs — with pinned ports and dev credentials matching the services' `appsettings.json`.
- **docker-compose alternative** for infrastructure-only runs (per-service DBs/users via `docker/postgres/init.sql`).
- **Sibling repos referenced by relative `ProjectReference`** (`../tbgp-*`), not submodules (owner decision).
- **E2E regression suite** (`tests/Platform.E2E.Tests`) through the BFFs — chat, invite→accept→session, quick game, ban, login. External mode (default, targets a running stack) and managed mode (`E2E_MODE=managed`, starts/stops the AppHost via `Aspire.Hosting.Testing`); idempotent (unique emails). Not run in CI by default (needs a full stack + Docker).
