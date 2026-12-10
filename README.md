# Monta for .NET

**Monta.Core** is a .NET 10 client for the [Monta Public API](https://docs.public-api.monta.com/reference/home). **Monta.Cli** is the `monta` .NET tool. It reads charge points, sessions, energy intervals and wallet transactions, and can explicitly request a charging start or stop.

## Install from a local build

```sh
dotnet pack src/Monta.Core -c Release -o artifacts
dotnet pack src/Monta.Cli -c Release -o artifacts
dotnet tool install Monta.Cli --tool-path ./tools --source ./artifacts --version 0.1.0
./tools/monta --help
```

The packages can be used independently; the tool bundles Core. The repository has no declared license yet. Confirm license metadata and authorize publication before pushing either package.

## Authentication

Create an application in [Monta Hub](https://hub.monta.app/profile/applications). Grant only the scopes you need: `charge-points`, `charge-transactions`, `wallet-transactions`, and optionally `control-charging`. Reading and confirming an action are distinct: a control token may lack permission for the follow-up read.

- **Interactive:** Run `monta auth login`; the CLI hides both credential inputs. Client ID and secret are exchanged for tokens but not saved.
- **Automated login:** Inject `MONTA_CLIENT_ID` and `MONTA_CLIENT_SECRET` from your secret manager, then run `monta auth login --json`. Remove those environment variables when done.
- **Stateless:** Inject `MONTA_ACCESS_TOKEN` to use an existing token. Read/control commands do not persist or refresh it and skip the local recovery pointer. Supply a new token when it expires. `auth logout` still clears local state, not the environment variable.
- **Headless persistent login:** If no native store is available, inject `MONTA_ENCRYPTION_KEY`, a base64-encoded random 32-byte key, from an external secret store. Keep the same key available for subsequent commands. Do not store it next to the database. Log out before switching key providers. The CLI cannot delete your externally managed key.

The per-user `monta-cli` application data directory contains a SQLite database with user-restricted permissions. SQLite itself is **not** encrypted. The token set and its expiry timestamps are encrypted with AES-GCM. By default Latchkey stores the key in Windows Credential Manager, macOS Keychain, or Linux Secret Service (requires libsecret and a working user session/keyring). There is no plaintext fallback. Unlock the native store ahead of unattended runs: the CLI does not prompt in JSON mode, but the OS may present its own keyring-unlock dialog. Same-user compromise can still expose credentials; consider full-disk encryption as well.

`auth status` reports local expiry/state and the latest saved start ID, without calling Monta. Use `auth me` to check the current application and scopes. Local tokens refresh within one minute of access expiry. If a refresh was interrupted or rejected, log in again; a potentially consumed refresh token is not replayed. `auth logout` does not revoke tokens remotely.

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

Reference `Monta.Core` from your .NET 10 app. The host owns the HTTP client, access-token lifetime and persistence. As a minimal server/console example, use a caller-managed token:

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
bash scripts/smoke-pack.sh
```

Unit/integration tests use fake HTTP and temporary migrated SQLite databases. To opt in to a **read-only** live check, inject `MONTA_SMOKE_ACCESS_TOKEN` and run `dotnet test --filter Category=Live`. Real start/stop verification is manual and requires explicit authorization.

See [the API inventory](monta-api-endpoints.md) and [contract notes](docs/api-contract.md).
