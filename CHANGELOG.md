# Changelog

All notable changes to the platform host (Aspire orchestration + E2E) are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-10-25

Baseline — the functionally-complete, green orchestration at the start of continuous changelog tracking.

### Added

- **.NET Aspire AppHost** (local-only): one-command bring-up of the full stack — infra containers (PostgreSQL, Redis, RabbitMQ, MinIO, Seq) + 6 services + 2 BFFs — with pinned ports and dev credentials matching the services' `appsettings.json`.
- **docker-compose alternative** for infrastructure-only runs (per-service DBs/users via `docker/postgres/init.sql`).
- **Sibling repos referenced by relative `ProjectReference`** (`../tbgp-*`), not submodules (owner decision).
- **E2E regression suite** (`tests/Platform.E2E.Tests`) through the BFFs — chat, invite→accept→session, quick game, ban, login. External mode (default, targets a running stack) and managed mode (`E2E_MODE=managed`, starts/stops the AppHost via `Aspire.Hosting.Testing`); idempotent (unique emails). Not run in CI by default (needs a full stack + Docker).
