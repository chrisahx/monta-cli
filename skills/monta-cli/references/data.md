# Monta CLI resource and field reference

These are the modeled fields emitted by the CLI in camelCase, not every field available in Monta's wider API. List and get commands use the same resource models. Fields may be null or unavailable depending on integration, permissions and session state. Preserve nulls as unknown. State strings are open-ended; do not assume an exhaustive enum.

## Relationships and units

- Charge point `id` → session `chargePointId` (may be absent).
- Session `id` → consumption `chargeId`; also the explicit target of `charges stop`.
- `auth status.latestChargeId` / `latestChargePointId` → latest locally remembered start, not necessarily an active session.
- Wallet records expose wallet IDs, but no modeled charge/session ID.
- IDs are signed 64-bit integers. Preserve them exactly; avoid tooling that rounds large JSON integers (for example ordinary JavaScript numbers above 2^53−1).
- `*Kwh` and consumption `value` are energy in kWh; `maxKw` is power in kW. Do not mix them.
- Timestamps are ISO 8601 date-times. Normalize to the intended timezone before grouping by local day/month/year.
- Currency objects have `identifier`, `name`, `decimals`. Keep amounts paired with the corresponding currency; do not assume all data uses one currency or infer an amount scale from `decimals` alone.

## Charge points

Commands: `charge-points list`, `charge-points get ID`.

| Fields | Available information |
| --- | --- |
| `id`, `name`, `serialNumber` | Monta identity, label and device identity. |
| `createdAt`, `updatedAt` | Resource timestamps. |
| `visibility`, `state`, `type`, `note` | Visibility/type/state and free-text note. |
| `maxKw`, `lastMeterReadingKwh`, `cablePluggedIn` | Maximum rated power, reported meter reading, and cable observation. A meter reading is not a period total. |
| `brandName`, `modelName`, `firmwareVersion` | Hardware/software metadata. |
| `location.coordinates.latitude`, `location.coordinates.longitude` | Reported coordinates. |
| `location.address.address1`, `address2`, `address3`, `zip`, `city`, `country` | Address fields under `location.address`. |
| `connectors[]` → `identifier`, `name` | Connector descriptions. |

## Charging sessions

Commands: `charges list`, `charges get ID`. The action POST internally returns this resource, but the CLI's start/stop output is an action summary instead (see below).

| Fields | Available information |
| --- | --- |
| `id`, `chargePointId`, `humanReadableId` | Session ID, related charger and human-readable reference. |
| `state`, `createdAt`, `updatedAt` | Reported state and resource timestamps. List date filters use `createdAt`. |
| `cablePluggedInAt`, `startedAt`, `stoppedAt`, `fullyChargedAt`, `failedAt`, `timeoutAt` | Optional event timestamps; absent events are not evidence of zero duration. |
| `consumedKwh`, `kwhLimit`, `startMeterKwh`, `endMeterKwh` | Reported energy, session energy limit, and meter readings. Limits are read-only metadata here. |
| `cost`, `currency` | Reported session cost and currency object. Cost can be null. |
| `price`, `priceLimit`, `averagePricePerKwh` | Separate price-related fields; not aliases for cost. |
| `averageCo2PerKwh`, `averageRenewablePerKwh` | Optional reported environmental metrics. Do not invent units/scale not established by the data contract. |
| `failureReason`, `stopReason`, `note` | Diagnostics and free text. |
| `soc.percentage`, `soc.source`, `socLimit` | Optional state-of-charge information/source and reported limit; not guaranteed for every car/integration. |

## Energy consumption breakdown

Command: `charges consumption ID [--interval SECONDS]`.

| Field | Meaning |
| --- | --- |
| `chargeId` | Session ID. |
| `consumptionPeriodSizeInSeconds` | Returned bucket size; compare with requested interval. |
| `kwhConsumption` | Nullable array of interval observations. Null indicates no breakdown. |
| `kwhConsumption[].time` | Bucket timestamp. |
| `kwhConsumption[].value` | Nullable energy value in kWh, not instantaneous kW. |

There is no paging or date filtering for this command. Retrieve the session breakdown and filter locally if necessary. Integration support and missing intervals can prevent a complete period analysis.

## Wallet transactions

Command: `wallet transactions`.

| Fields | Available information |
| --- | --- |
| `id`, `state`, `note`, `summary` | Transaction identity, state and descriptions. |
| `fromAmount`, `fromCurrency`, `fromWalletId` | Sending side, with a currency object and optional wallet ID. |
| `toAmount`, `toCurrency`, `toWalletId` | Receiving side, with a currency object and optional wallet ID. |
| `exchangeRate` | Reported exchange rate; do not assume both sides have the same currency. |
| `createdAt`, `updatedAt`, `completedAt` | Lifecycle timestamps. |

No CLI date, state or wallet-ID filter exists. Fetch the necessary pages (or `--all`) and filter locally. The CLI does not expose wallet balance or wallet management.

## Application and local status

`auth me` returns `id`, `userId`, `name`, `scopes[]`, `createdAt`, `updatedAt`. These identify the current application/user and reported scopes, not credentials.

`auth status` returns `state`, `accessExpiresAt`, `refreshExpiresAt`, `latestChargeId`, `latestChargePointId`, `keyProvider`, `warnings`. Some fields can be null; an environment-token status does not expose local pointer/expiry information. This is local status, not a remote access test. No auth setup or credential inspection is needed for normal use.

## Start/stop action summary

| Field | Meaning |
| --- | --- |
| `accepted` | The action POST succeeded with a validated receipt. |
| `chargeId`, `chargePointId` | Session and charger identity when available. Preserve the session ID. |
| `returnedState` | State in the POST receipt. |
| `observedState` | State from one follow-up GET, or null if unavailable. |
| `stateConfirmed` | Follow-up observed `charging` for start, or `stopped`/`completed` for stop. |
| `recoveryPointerSaved` | True/false for local start-pointer persistence; null when not applicable (stop or stateless mode). |
| `warnings[]` | Structured errors such as `pointer_not_saved` or `state_check_failed`, with `code`, `message` and optional API diagnostic fields. Accepted actions still exit 0. |

Neither this summary nor a session state independently verifies physical energy delivery. Never automatically repeat a POST because confirmation was unavailable.
