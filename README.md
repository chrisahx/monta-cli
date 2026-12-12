# Monta for .NET

**Monta.Core** is a .NET 10 client for the [Monta Public API](https://docs.public-api.monta.com/reference/home). **monta** is a standalone CLI: no .NET installation is needed to run it. It reads charge points, sessions, energy intervals and wallet transactions, and can explicitly request a charging start or stop.

## Install or update (Linux and macOS)

Copy and paste:

```sh
curl -fsSL https://raw.githubusercontent.com/chrisahx/monta-cli/main/install.sh -o install-monta.sh && bash install-monta.sh
```

Or download and inspect the script before running it:

```sh
curl -fsSL https://raw.githubusercontent.com/chrisahx/monta-cli/main/install.sh -o install-monta.sh
less install-monta.sh
bash install-monta.sh
```

This installs the latest **stable CLI** release at `~/.local/bin/monta`. Add `~/.local/bin` to your PATH if needed. No sudo or .NET SDK/runtime is required. Rerun to update, or pin a release and choose another directory:

```sh
bash install-monta.sh --version v0.1.0
bash install-monta.sh --install-dir "$HOME/bin"
monta --version
monta auth login
monta charge-points list
```

Linux (glibc) and macOS on x64 and ARM64 are supported; Alpine/musl is not included. The installer requires Bash, curl, tar and `sha256sum` or `shasum`. It verifies `SHA256SUMS`, validates the archive, checks the executable, then atomically switches the command to a private versioned bundle under `~/.local/bin/.monta-bundles/`. Failed updates preserve your existing command and never modify saved authentication. Older bundles are retained for running processes; remove unused ones manually, never the active symlink target.

A published stable CLI release must exist before the default installer can succeed; prereleases require `--version`. Checksums detect corruption, not a compromised release server. Releases are initially unsigned/not notarized, so OS trust policies may require review or block execution. Do not disable system security globally.

### Windows

Download the `monta-v<VERSION>-win-x64.zip` or `win-arm64.zip` from [GitHub Releases](https://github.com/chrisahx/monta-cli/releases), verify it against the release's `SHA256SUMS` (PowerShell: `Get-FileHash <archive> -Algorithm SHA256`), and extract it to a user-writable directory. Run `monta.exe --help` and add that directory to PATH if desired. No .NET installation is required; the Bash installer is for Linux/macOS only.

The CLI bundles its .NET runtime and SQLite. It still needs normal OS libraries. Persistent login automatically uses a private file key when the OS credential store is unavailable; Linux does not require libsecret or a Secret Service session. Single-file native components are extracted by .NET to its per-user extraction cache; `DOTNET_BUNDLE_EXTRACT_BASE_DIR` can select a secure, writable location if your environment restricts that cache.

The repository does not yet declare a license. Public release workflows are gated on adding `LICENSE` and confirming distribution obligations; the commands above become usable once the first release is published. See [release procedures](docs/releases.md). The CLI is no longer distributed as a NuGet tool; Core remains a separate SDK package. If migrating an old global .NET tool installation, remove it with `dotnet tool uninstall --global Monta.Cli` and ensure your PATH resolves the new `monta` command.

## Command help

Discover commands and get descriptions, argument constraints, and examples without logging in:

```sh
monta --help
monta charges --help
monta charges list --help
monta charges start --help  # help only; does not start charging
```

Every command supports `--help`; add `--json` to receive help text in `data.text`. Start/stop examples describe real actions: do not run them unless you intend to act on the specified target.

## Authentication

Create an application in [Monta Hub](https://hub.monta.app/profile/applications). Grant only the scopes you need: `charge-points`, `charge-transactions`, `wallet-transactions`, and optionally `control-charging`. Reading and confirming an action are distinct: a control token may lack permission for the follow-up read.

- **Interactive:** Run `monta auth login`; the CLI hides both credential inputs. Client ID and secret are exchanged for tokens but not saved.
- **Automated login:** Inject `MONTA_CLIENT_ID` and `MONTA_CLIENT_SECRET` from your secret manager, then run `monta auth login --json`. Remove those environment variables when done.
- **Stateless:** Inject `MONTA_ACCESS_TOKEN` to use an existing token. Read/control commands do not persist or refresh it and skip the local recovery pointer. Supply a new token when it expires. `auth logout` still clears local state, not the environment variable.
- **Headless persistent login:** Run `monta auth login` normally, with no encryption-key setup. A new login prefers the OS vault, falling back automatically to a cryptographically random private file key when the vault cannot persist a usable key. The first file-backed login warns about its weaker protection (a structured `file_key_storage` warning in JSON success data).
- **Advanced override:** `MONTA_ENCRYPTION_KEY` supplies a base64-encoded random 32-byte key from an external secret manager for a new login. Invalid overrides fail instead of falling back. Keep the original key available for subsequent commands; the CLI never deletes it. Existing logins always use their recorded provider, regardless of available overrides. Log out before switching providers.

The per-user `monta-cli` application data directory (or an explicit `MONTA_DATA_DIR` directory) contains a SQLite database with user-restricted permissions. SQLite itself is **not** encrypted. The token set and its expiry timestamps are encrypted with AES-GCM. Latchkey uses Windows Credential Manager, macOS Keychain, or Linux Secret Service when available. File-backed encryption is weaker: its key is protected by user permissions, not an OS vault; obtaining both the key and database allows decryption. A separate directory is not a strong security boundary. Same-user compromise can expose credentials with either provider; consider full-disk encryption. The CLI does not prompt in JSON mode, but the OS may present a keyring-unlock dialog.

On Linux, the default database is `~/.local/share/monta-cli/monta.db` and file keys are `~/.config/monta-cli/keys/<store-id>.key` (`XDG_CONFIG_HOME` is respected only when absolute). macOS/Windows use their private application configuration directory. The non-secret store ID derives from the canonical database path, isolating separate data stores. Key directories are `0700` and files `0600` on Unix; Windows uses current-user-only ACLs. Linked paths, unsafe permissions, non-regular files and invalid key lengths are rejected.

Backups/restores must account for both paths (or the original native/external key). Backing up the database and file key together removes protection against database-only leakage. Moving the database to another path changes its key filename; restore the original key under the new store ID. Never generate a replacement for an existing login: missing, corrupt or locked keys fail without fallback. Restore/unlock the original key, or log out and log in again. Losing the key requires logout/login. Interrupted first logins reuse valid orphan file keys; invalid orphan keys need explicit manual cleanup in the configuration keys directory.

`auth status` reports local expiry/state, `keyProvider` (`native`, `external`, or `file`) and the latest saved start ID, without calling Monta. Use `auth me` to check the current application and scopes. Local tokens refresh within one minute of access expiry. If a refresh was interrupted or rejected, log in again; a potentially consumed refresh token is not replayed. `auth logout` removes local credentials and the recovery pointer before deleting the associated CLI-managed key; it neither securely erases data nor revokes tokens remotely. If key cleanup fails, local credentials are still removed: correct the reported storage/vault issue and retry `auth logout` to finish cleanup before logging in again.

## Examples

```sh
monta auth status
monta auth me --json
monta charge-points list --all --json
monta charge-points get 12345
monta charges list --charge-point-id 12345 --from 2026-01-01T00:00:00Z --page 0 --per-page 10
monta charges get 67890 --json
monta charges consumption 67890 --interval 900
monta wallet transactions --page 0
```

Pages are zero-based, with 1–100 items per page (10 by default). A single page is not the full history. Use `--all` instead of supplying paging options; it fetches 100 items per request, in API order. Data can change between requests. Charge date bounds are inclusive and filter session creation, not energy delivery. Without a charger filter, history is scoped to the application's user; with one, it may include other users' sessions. Missing cost is not zero, currencies cannot be summed together, and API cost is not necessarily the household's cost. Consumption requires a supported Monta-connected OCPP integration. The CLI does not estimate unavailable interval values.

### Yearly energy totals with jq

Use an explicit `--charge-point-id` to include the charger's sessions across users, and `--all` to fetch every page. The CLI requires ISO 8601 UTC dates (`Z` or `+00:00`); nonzero offsets are rejected. Convert local calendar boundaries to UTC: for Denmark, the start of 2026 is `2025-12-31T23:00:00Z`. Check the timezone offset at each boundary; summer dates may use a different offset.

```sh
set -o pipefail  # Bash/zsh: preserve CLI failures in pipelines
monta charges list \
  --charge-point-id YOUR_CHARGER_ID \
  --from '2025-12-31T23:00:00Z' \
  --to '2026-12-31T22:59:59Z' \
  --all --json |
jq -e 'if .error then error(.error | tostring) else {
  count: (.data | length),
  totalKwh: (([.data[].consumedKwh | numbers] | add // 0) * 100 | round / 100),
  sessionsMissingEnergy: ([.data[] | select(.consumedKwh == null)] | length)
} end'
```

For a count only, use `jq 'if .error then error(.error | tostring) else (.data | length) end'`. Inspect pagination with `jq '{count: (.data | length), pages, error}'`. From source, replace `monta` with `dotnet run --project src/Monta.Cli/ --`.

These totals describe **sessions created in the date range**, not energy delivered strictly within it; sessions spanning year boundaries need consumption-interval analysis. The example's inclusive end is the last whole second of the local year, not an exclusive next-year boundary.

When checked against a Monta Hub export, using local-year UTC boundaries recovered the same **188 sessions**. The CSV totaled **5,236.764 kWh**, while API session values summed to **5,236.85 kWh**: the API output had two-decimal energy values versus three decimals in the CSV. Small differences from per-session rounding are therefore expected; rounding the final jq result only removes floating-point display noise, not that precision difference. Missing energy is excluded from the sum and counted separately, not assumed to be zero.

### Charging actions

These commands perform real actions:

```sh
monta charges start --charge-point-id 12345 --yes --json
monta charges stop --charge-id 67890 --yes --json
```

Without `--yes`, an interactive terminal asks you to confirm the exact target. JSON or noninteractive mode requires `--yes`. Stop always requires a charge ID; it never uses the saved pointer implicitly.

An accepted action returns its `chargeId`, the state in the POST response, and the result of one follow-up GET. `stateConfirmed` means the follow-up observed `charging` for start or `stopped`/`completed` for stop. It does not independently verify physical energy delivery. For a saved login, start also attempts to persist the returned ID. A failed follow-up or local write is reported in `data.warnings` with exit 0 if the action itself was accepted. Do not replay an accepted action. For `outcome_unknown` (exit 4), inspect the session or the charger's charge list before taking further action. Neither Core nor the CLI retries action POSTs.

## JSON contract

`--json` writes one JSON object to stdout on success or failure, without ANSI or CLI prompts. Fields use camelCase. Success formats:

- Object: `{"data":{...}}`
- Single page: `{"data":[...],"meta":{"currentPage":0,"perPage":10,"itemCount":1,"totalPageCount":1,"totalItemCount":1}}`
- All pages: `{"data":[...],"pages":[...]}` where each entry is original page metadata.

A failure has `{"error":{"code":"invalid_arguments","message":"..."}}`. Depending on the failure, it may include `httpStatus`, `apiCode`, `requestId`, `retryAfterSeconds`, `chargeId`, or `chargePointId`. API bodies and credentials are not printed as diagnostics.

| Exit | Meaning |
| --- | --- |
| 0 | Success (inspect warnings on accepted actions) |
| 1 | API, transport, local state, unexpected failure, or cancellation |
| 2 | Invalid arguments or action not confirmed |
| 3 | Authentication or permission failure |
| 4 | Control action outcome unknown; inspect before taking further action |

## Use Core in your app

Download the `.nupkg` from a `core-v<VERSION>` [GitHub Release](https://github.com/chrisahx/monta-cli/releases), then reference `Monta.Core` from your .NET 10 app. For example, put the package in `./packages` and run `dotnet add package Monta.Core --version <VERSION> --source ./packages`. Core releases do not change the CLI installer's latest version; packages are not automatically pushed to NuGet.org. The host owns the HTTP client, access-token lifetime and persistence. As a minimal server/console example, use a caller-managed token:

```csharp
using Monta.Core;

var token = Environment.GetEnvironmentVariable("MONTA_ACCESS_TOKEN")
    ?? throw new InvalidOperationException("Set MONTA_ACCESS_TOKEN.");

using var http = new HttpClient(new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
});
var client = new MontaClient(http, new FixedToken(token));
var page = await client.ListChargePointsAsync();
foreach (var point in page.Data)
    Console.WriteLine($"{point.Id}: {point.Name}");

sealed class FixedToken(string token) : IMontaTokenProvider
{
    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(token);
    }
}
```

For a long-running backend, implement a provider that renews and atomically stores the returned token pair using `MontaAuthClient`. Use a reusable `HttpClient` without retry/redirect middleware for actions or token rotation. If setting `BaseAddress` for tests, supply the endpoint root with a trailing slash (production default: `https://public-api.monta.com/api/v1/`). Do not embed client credentials or privileged tokens in Blazor WebAssembly/browser code; call a server backend instead.

## Development

```sh
dotnet tool restore
dotnet test
python3 -B -m unittest discover -s tests -p 'test_*.py' -v
bash scripts/smoke-pack.sh
```

Development/building requires the .NET SDK pinned in `global.json`, Python 3.11+ for release tooling, and Bash for the Unix installer tests. `smoke-pack.sh` builds and tests a native standalone CLI archive plus independent Core package consumption. To build just the executable locally:

```sh
dotnet publish src/Monta.Cli -c Release -r linux-x64 -p:PublishProfile=Standalone -o artifacts/standalone
./artifacts/standalone/monta --help
```

Use the matching RID for your OS/architecture. Unit/integration tests use fake HTTP and temporary migrated SQLite databases. To opt in to a **read-only** live check, inject `MONTA_SMOKE_ACCESS_TOKEN` and run `dotnet test --filter Category=Live`. Real start/stop verification is manual and requires explicit authorization.

See [the API inventory](monta-api-endpoints.md) and [contract notes](docs/api-contract.md).
