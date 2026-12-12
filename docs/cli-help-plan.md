# CLI help improvement plan

## Goal and scope

Make `monta --help` and every group/command's `--help` sufficient to discover commands, supply valid arguments, understand result scope, and use charging controls safely without first reading the README.

This is a plan only. Implementation should preserve command names, parsing, defaults, validation, authentication, output envelopes, exit codes, and control behavior. Do not add commands or build a custom documentation framework.

## Current state

- `src/Monta.Cli/CliApplication.cs` registers 12 commands across four groups. Commands have short summaries, but groups have no descriptions or registered examples.
- `src/Monta.Cli/Commands/Settings.cs` defines shared output/paging settings, charge filters, positional IDs, and consumption intervals. None has a help description.
- `src/Monta.Cli/Commands/ControlCommands.cs` defines confirmation and target options without descriptions.
- Important behavior is documented in `README.md` but is largely absent from command help.
- `tests/Monta.Tests/Cli/CliHarness.cs` supports isolated CLI invocations. Existing version tests in `CommandTests.cs` provide a useful model for testing informational commands without HTTP requests or local storage.

## 1. Establish the help structure and writing conventions

- Capture the existing root, four group, and 12 command help screens before editing.
- Use concise, verb-first summaries. Consistently distinguish a **charge point** (charger) from a **charge** (charging session).
- Keep root/group listings scannable; put constraints, prerequisites, and warnings in leaf help and option descriptions.
- Explain every user-defined option and positional argument, including inherited settings.
- State units, defaults, valid ranges, required targets, and incompatible options explicitly. Do not rely on type names or validation errors to explain them.
- Include at least one realistic example per command; add a second when it demonstrates pagination, filtering, automation, or recovery. Use clearly illustrative positive IDs, never real credentials.
- Verify the installed Spectre.Console.Cli APIs for descriptions, examples, and extended help. Prefer built-in registration and `System.ComponentModel.Description` attributes; introduce custom help rendering only if an essential requirement cannot otherwise be met.
- Describe existing behavior rather than changing defaults or adding parser metadata solely to improve display.

## 2. Improve root and group discovery

Add a short application introduction and descriptions for all groups:

| Help screen | Information to convey |
| --- | --- |
| `monta` | Read Monta chargers, charging sessions, energy intervals, and wallet transactions; explicitly request charging actions. Show how to get command-specific help and a short login/read quick start. |
| `monta auth` | Manage local authentication and inspect the current application/scopes. Distinguish local status from a live API check. |
| `monta charge-points` | Discover charge points and inspect one by ID. |
| `monta charges` | Inspect charging sessions and energy intervals; start/stop commands perform real charging actions. |
| `monta wallet` | Read paginated wallet transactions. |

Expose shared guidance at an appropriate help level: `--json` for automation, authentication environment variables, and a pointer to the README for the full JSON/exit-code and credential-storage contracts. Avoid repeating the entire README on every screen.

## 3. Rewrite all 12 command descriptions and add examples

The summaries below are proposed copy; supporting details belong in leaf help, option descriptions, or examples as supported by Spectre.

| Command | Proposed summary | Required supporting guidance |
| --- | --- | --- |
| `auth login` | Authenticate with client credentials and save encrypted tokens locally. | Hidden interactive inputs; `MONTA_CLIENT_ID`/`MONTA_CLIENT_SECRET` for automation; client credentials themselves are not saved. Explain native-vault/private-file fallback without implying equivalent protection. Unset `MONTA_ACCESS_TOKEN` before persistent login. Link to advanced key-provider guidance. |
| `auth status` | Show authentication state, token expiry, key provider, and the saved charge ID. | No Monta API request; not proof of current remote permissions or token validity. Account for environment-token mode; the saved ID is only a recovery hint. |
| `auth me` | Query the current application's details and granted scopes. | Uses the active authentication source and calls Monta; useful for checking the application and permissions. |
| `auth logout` | Clear local credentials and the saved charge ID without revoking remote tokens. | Removes the associated CLI-managed key; does not unset `MONTA_ACCESS_TOKEN` or delete an external key. Local cleanup is not secure erasure or remote revocation. |
| `charge-points list` | List charge points available to the authenticated application. | One page by default; `--all` fetches all pages, not an atomic snapshot. Show default and all-pages JSON examples. |
| `charge-points get` | Show details for a charge point by ID. | Required positive charge-point ID; suggest finding it with `charge-points list`. |
| `charges list` | List charging sessions, optionally filtered by charge point and creation time. | One page by default. Without a charger filter, history is scoped to the application's user; with one, it may include other users' sessions. Inclusive UTC date bounds filter creation time, not energy delivery. Show a filtered example and an all-pages JSON example. |
| `charges get` | Show a charging session's details and reported state by charge ID. | Required positive session ID, not charger ID. Useful for inspecting accepted/unknown action outcomes; reported state is not independent physical verification. |
| `charges consumption` | Show a charging session's energy consumption in time intervals. | Required session ID; supported Monta-connected OCPP integration required. Explain interval units, allowed values, default, and that unavailable values are not estimated. |
| `charges start` | Request charging on an explicitly selected charge point. | Real action; required charger ID. Confirmation rules, returned session ID, one follow-up state check, and recovery guidance below. |
| `charges stop` | Request stopping an explicitly selected charging session. | Real action; required session ID, not charger ID. Never implicitly uses the saved ID. Same confirmation and recovery guidance as start. |
| `wallet transactions` | List wallet transactions available to the authenticated application. | One page by default; show paging and all-pages JSON examples. Monetary values must be interpreted with their currencies. |

For both charging controls, make these facts discoverable in leaf help:

- Interactive use asks for confirmation unless `--yes` is supplied; JSON/noninteractive use requires `--yes`.
- An accepted request is not a guarantee of physical energy delivery or cessation. Inspect the returned session ID and state-check result.
- Accepted actions can return warnings with exit 0; do not replay them because a follow-up check failed.
- An unknown outcome uses exit 4. Inspect `charges get <charge-id>` or `charges list --charge-point-id <id>` as appropriate before further action; do not blindly retry.
- Examples with `--yes` must clearly be labeled as real actions, not harmless demonstrations. Validate these examples only for parsing/help metadata, never execute them against Monta.

## 4. Describe every option and argument

Apply shared descriptions once at their declaring settings property, then verify inheritance in rendered help.

| Setting | Required description content |
| --- | --- |
| `--json` | Emit one JSON success/error envelope without ANSI output or CLI prompts. Help remains informational text inside `data.text` when combined with `--json`. Control commands still require `--yes`. |
| `--page <N>` | Zero-based page number; default 0; incompatible with `--all`. |
| `--per-page <N>` | Items per page, 1–100; default 10; incompatible with `--all`. |
| `--all` | Fetch every page, using 100 items per request; cannot combine with explicit paging options. Results can change between requests. |
| `charges list --charge-point-id <ID>` | Optional positive charger ID; filtering can include sessions from other users. |
| `--from <UTC>` | Inclusive lower bound on session creation time; ISO 8601 UTC, e.g. `2026-01-01T00:00:00Z`; must not exceed `--to`. |
| `--to <UTC>` | Inclusive upper bound on session creation time; same UTC format; must not precede `--from`. |
| `<charge-point-id>` | Required positive 64-bit charge-point identifier; obtain it from `charge-points list`. |
| `<charge-id>` | Required positive 64-bit charging-session identifier; obtain it from `charges list` or a start response. |
| `--interval <SECONDS>` | Interval length in seconds: 300, 600, 900, 1800, or 3600; default 900. |
| `--yes` | Confirm this specific physical action without a CLI prompt; required in JSON/noninteractive mode, not a bypass of API permissions. |
| `charges start --charge-point-id <ID>` | Required positive charger ID on which to request charging. |
| `charges stop --charge-id <ID>` | Required positive session ID to stop; never inferred from saved state. |

Check date-format wording against the parser: it currently accepts `Z` and explicit `+00:00`, but rejects nonzero offsets. The README currently describes only `Z`; clarify this without broadening the parser's accepted input. Do not imply that date filters select energy delivered within a calendar period.

## 5. Add help coverage and verify readability

Create focused help tests, preferably in `tests/Monta.Tests/Cli/HelpTests.cs`, using the existing harness and fake HTTP handler.

- Exercise all 17 help screens (root, four groups, 12 commands), with and without `--json`.
- Assert successful exit, no HTTP attempts, no storage directory creation, no credential prompts, and no secret values in output. Help must work without authentication or required target arguments, including start/stop help.
- For JSON help, assert the existing `data.text` envelope, no ANSI escapes, and no unexpected stderr output.
- Verify each group exposes its child commands with meaningful summaries; each leaf exposes its arguments/options, descriptions, and examples, including inherited options.
- Add focused assertions for the important contracts: pagination defaults/exclusions, creation-time UTC semantics, interval values/default, ID distinctions, and action confirmation/recovery warnings.
- Consider a small metadata completeness test so new commands/settings cannot silently omit descriptions or examples. Keep it simple and avoid production abstractions just for tests.
- Prefer semantic assertions and normalized whitespace to brittle full-screen snapshots. Manually review narrow and normal terminal widths for wrapping, markup, and scannability.
- Do not use live authentication or real control requests for help verification.

## 6. Align documentation and finish implementation

- Update `README.md` with help-discovery examples (`monta --help`, group help, and command help). Keep detailed security and JSON contracts there rather than duplicating them everywhere.
- Reconcile date-format wording and ensure all displayed defaults/examples match implementation and tests.
- Follow `.agents/skills/codehealth/SKILL.md` when changing C#: format with CSharpier and review changed code with CodeHealth. Preserve declarative command wiring rather than refactoring it for metric scores.
- Run the full .NET test suite and manually inspect the rendered help matrix, including JSON help.

### Expected implementation files

- `src/Monta.Cli/CliApplication.cs`: application/group/command descriptions and examples.
- `src/Monta.Cli/Commands/Settings.cs`: shared options, filters, positional IDs, and interval descriptions.
- `src/Monta.Cli/Commands/ControlCommands.cs`: confirmation and action-target descriptions.
- `tests/Monta.Tests/Cli/HelpTests.cs` (new): help coverage and semantic regression tests.
- `README.md`: help discovery and any necessary accuracy corrections.

## Acceptance criteria

- All 12 commands, four groups, and the root have clear, useful help.
- Every user-defined option and positional argument has a description; applicable defaults, units, ranges, and exclusions are visible.
- Every command has at least one example, with real-action examples explicitly identified.
- Users can distinguish charger IDs from session IDs, one page from all results, and creation-time filtering from energy-delivery time.
- Control help explains confirmation, accepted versus verified state, and unknown-outcome recovery without encouraging retries.
- Human and JSON help work without credentials, network calls, local-state writes, or action execution.
- Existing command behavior and output contracts remain unchanged; automated tests, formatting, and review pass.
