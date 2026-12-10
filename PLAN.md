# Monta .NET SDK and CLI implementation plan

## Goals and boundaries

- Publish `Monta.Core` as a standalone NuGet package for calling the Monta Public API from any .NET application, including Blazor applications with a server backend.
- Publish `Monta.Cli` as a .NET tool using Spectre.Console and Spectre.Console.Cli. All Monta HTTP requests go through Core.
- Support charger discovery, charging history, energy breakdown, optional wallet transactions, and explicit start/stop actions.
- Keep the implementation small: two production projects, one test project, no repository layer, mediator, generic service framework, or duplicated API models.
- Start with one local account/profile. Defer multiple profiles, background polling, local history caching, dashboards, and scheduling.
- Retain the existing .NET 10 target initially. Supporting older framework consumers is a separate compatibility decision, not a prerequisite for the first release.

## 1. Confirm the API contract

Use `monta-api-endpoints.md` as the endpoint inventory, then check the linked official documentation before implementing models.

Confirm:
- Token response names, expiry representation, refresh-token rotation, and authentication failure behavior.
- Response envelopes, pagination metadata, identifier types, nullable fields, timestamp formats, and error bodies.
- Start/stop response shapes, intermediate states, and whether the API offers documented idempotency support.
- Scope requirements and any documented rate limits.

Keep sanitized representative response fixtures for tests. Do not invent response properties from the endpoint summary or assume that a successful control request means energy delivery has already started/stopped.

## 2. Minimal project structure

```text
src/
  Monta.Core/
    MontaClient.cs
    MontaAuthClient.cs
    IMontaTokenProvider.cs
    MontaApiException.cs
    Models/                    # Small endpoint-specific records and pagination types
  Monta.Cli/
    Program.cs                 # Command registration and dependency wiring
    Commands/                  # Thin Spectre commands, grouped by resource
    Auth/                      # Token provider and platform secret protection
    Storage/                   # EF Core DbContext and migrations
    Output/                    # Shared human/JSON rendering and exit-code mapping
 tests/
  Monta.Tests/                 # Core and CLI test folders in one test project
```

Add files only when used; this is a guide, not a requirement to create empty abstractions. Keep shared MSBuild configuration minimal.

## 3. Standalone Core package

### API surface

Use typed clients built on an injected `HttpClient`, with `System.Text.Json`, async methods, and `CancellationToken` throughout.

- `MontaAuthClient`: obtain tokens, refresh tokens, inspect the current application/scopes.
- `MontaClient`: charger list/details; charge list/details; consumption intervals; wallet transaction list; start and stop charging.
- A small `IMontaTokenProvider` supplies a current access token. The host owns renewal and persistence; Core has no dependency on SQLite, Spectre, OS credential stores, or CLI configuration.
- Allow straightforward construction without a DI container. Avoid an interface per class; mock the HTTP transport in tests instead.

Authenticate each request individually rather than modifying shared default authorization headers. Use the documented HTTPS base address by default; configurable client construction supports tests.

Expose explicit paged methods with typed filters. Add an async page-enumeration helper only if it removes actual duplication. Preserve API order and pagination metadata.

### Data and errors

- Use the documented identifier types, `DateTimeOffset` for timestamps, and `decimal` for monetary/energy values where appropriate to the actual schema.
- Preserve missing cost as `null`, include currency when returned, and tolerate unknown state strings.
- Surface API failures through one useful exception type with HTTP status, safe API error details, and request/correlation ID when available. Never include authorization headers or credentials.
- Do not automatically retry start/stop requests. Initially avoid general retry middleware; expose rate-limit failures and retry guidance clearly.
- Keep models limited to supported endpoints, not a generated copy of the entire Monta API.

### Hosting and packaging

Core must work when referenced by a separate server-side app without CLI services. Document a minimal console/server usage example and a host-provided token provider. Client secrets do not belong in browser-delivered Blazor WebAssembly code; use a backend there.

Configure package ID, description, license metadata after confirming the repository license, repository URL, README, and versioning. Validate with `dotnet pack` and a small external-consumer smoke test.

## 4. CLI authentication and local state

Use EF Core with SQLite for one small local database. Access `DbContext` directly; no repositories or unit-of-work wrapper.

Persist only what is needed:
- One credential/token record: encrypted client ID/secret if retained, encrypted access/refresh tokens, and expiration timestamps.
- The most recently returned started-charge ID and its charger ID, for recovery/help after a control action. This is a convenience pointer, not a history cache or implicit stop target.

Use a per-user application data directory and restrictive directory/file permissions. Commit EF migrations and apply them on startup; do not combine `EnsureCreated` with migrations.

### Encryption boundary

SQLite itself is not encrypted by EF Core. Encrypt sensitive columns using authenticated encryption (for example AES-GCM with fresh nonces), and keep the encryption key in the OS credential store: Windows Credential Manager, macOS Keychain, or Linux Secret Service. Select the smallest maintained cross-platform library that genuinely supports the target platforms.

Do not put the unprotected encryption key next to the database or claim that this protects credentials. OS-store access is an integration checkpoint: for headless agents without a credential store, support an explicitly supplied external encryption key/secret-store mechanism, or use environment-only authentication without persistence. Never silently fall back to plaintext. Document that same-user compromise can still expose credentials.

### Token lifecycle

- `auth login` prompts for secrets with input hidden; automation can provide credentials through environment variables rather than command-line arguments.
- Allow an environment access token for stateless runs; do not persist or pretend to refresh a caller-supplied access token.
- The CLI token provider refreshes shortly before expiry, then atomically saves the complete rotated token set.
- Coordinate persisted refreshes across CLI processes with a short-lived cross-process lock; reload tokens after acquiring it. A refresh timeout can be ambiguous: do not blindly replay a potentially consumed refresh token.
- Expired/revoked credentials produce an actionable login error, not an infinite refresh loop. Do not transparently replay control requests after a 401.
- `auth status` shows expiry and authentication state, never secrets. `auth me` queries application/scopes through Core. `auth logout` removes local credentials and associated encryption-key material where appropriate; it does not claim to revoke remote tokens.
- Do not log request/response bodies for authentication or echo secrets in errors.

## 5. CLI commands and agent contract

Proposed initial commands:

```text
monta auth login
monta auth status
monta auth me
monta auth logout
monta charge-points list [--page N --per-page N | --all]
monta charge-points get <charge-point-id>
monta charges list [--charge-point-id ID] [--from UTC] [--to UTC]
                   [--page N --per-page N | --all]
monta charges get <charge-id>
monta charges consumption <charge-id> [--interval 900]
monta charges start --charge-point-id ID --yes
monta charges stop --charge-id ID --yes
monta wallet transactions [--page N --per-page N | --all]
```

All commands support `--json` where meaningful; authentication commands return only non-secret status information. Use Spectre tables/status output for humans, and one documented JSON envelope for agents (`data` plus pagination metadata on success; `error` on failure). No ANSI, spinners, banners, or prompts in JSON mode; diagnostics go to stderr. Keep JSON failures on stdout so automation can parse the same contract.

Define stable exit codes: `0` success, `1` API/unexpected failure, `2` invalid arguments, `3` authentication/permission failure, `4` action outcome unknown. Handle cancellation consistently and pass it to Core.

Validate page size `1–100`, nonnegative pages, date ordering, documented IDs, and consumption intervals `300/600/900/1800/3600`. Reject contradictory `--all` and explicit paging options.

### Physical-action safety

- Start requires an explicit charger ID; stop requires an explicit session ID. Never infer a target from the latest session.
- Humans confirm the exact action/ID unless `--yes` is supplied. JSON/noninteractive mode must fail before making the request unless `--yes` is present.
- `--yes` acknowledges only the requested action; do not bypass API permissions or other validation.
- After start, return and persist the charge ID. Query session state after successful start/stop, without indefinite polling, and distinguish accepted action from confirmed charging state.
- If a request may have been sent but times out or loses its response, return `outcome_unknown` with charger/session identifiers and instructions to inspect sessions. Never automatically retry.
- If the action succeeded but local persistence or the follow-up read fails, report the known action result and charge ID separately from that secondary failure. Do not describe the action as failed or encourage replay.

## 6. Usage interpretation

Start with API-backed history and consumption data rather than a local analytics engine.

- Date filters apply inclusively to charge creation time, not necessarily energy-delivery time.
- Charger-filtered results may include other users' sessions; unfiltered history has different ownership semantics.
- Missing monetary values are not zero, currencies cannot be blindly combined, and API cost is not necessarily the household electricity cost.
- Consumption breakdown can be unavailable for unsupported integrations; show a useful API error rather than synthesizing data.
- Document pagination so agents cannot mistake one page for the full history.

Defer aggregate usage/cost commands until their time-window, currency, and ownership semantics are agreed. Reading all underlying data is supported in the initial release.

## 7. Small, effective test suite

Use xUnit and a fake `HttpMessageHandler`; no mocking framework or live credentials required.

- Core: HTTP method/path/query/body, bearer headers, token response parsing, response envelopes, nullable cost, unknown states, pagination, cancellation, and safe API error mapping.
- Safety: start/stop produce exactly one HTTP attempt; timeouts have unknown outcomes; follow-up failures do not erase a successful action result.
- Auth/storage: encryption round-trip and wrong-key/tamper rejection, rotated-token atomic persistence, expiry decisions using `TimeProvider`, and refresh locking. Use a temporary real SQLite database to exercise migrations and persistence; do not substitute EF's InMemory provider.
- CLI: representative parsing/validation, JSON success/error envelopes, exit codes, secret redaction, and refusal to perform unconfirmed noninteractive actions.
- One opt-in, read-only smoke test against a real Monta account. Real start/stop verification is manual and explicitly authorized, never part of routine CI.

Focus on these boundaries rather than exhaustive tests of DTO properties or Spectre formatting. Run formatting and CodeHealth review for changed C# code using the repository skill.

## 8. Delivery sequence and acceptance checks

1. **Contract and skeleton:** confirm response fixtures; configure the two packages, test project, and command wiring. Both projects build.
2. **Read-only vertical slice:** Core auth + chargers; CLI login/status/me/list/get with secure local storage and JSON output. Prove an external app can consume Core independently.
3. **History and usage data:** charges, filters, pagination, consumption, then wallet transactions. Fixtures/tests cover the documented data caveats.
4. **Control:** explicit start/stop, confirmations, returned-ID persistence, safe outcome reporting, and no-retry tests.
5. **Release:** complete tests; run CSharpier/CodeHealth on changed C#; build/pack in CI; install the packed CLI locally and exercise help/JSON; document auth setup, security limits, command examples, JSON schema, and exit codes.

Publish `Monta.Core` and `Monta.Cli` separately. Set `PackAsTool` and command name `monta` for the CLI; retain its project reference to Core while developing. Verify the packed tool includes its runtime dependencies and the Core package can be restored independently. Keep publishing credentials out of the repository and publish only through an explicitly authorized release process.

## Deferred unless a concrete need appears

Multiple accounts, local charging-history databases, hosted services, generic caching/retries, generated SDKs, plugin architectures, interactive dashboards, and automatic charging schedules. None is needed for a reliable first version.
