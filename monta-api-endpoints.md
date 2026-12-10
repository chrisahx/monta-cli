# Monta Public API: home charging

Base URL: `https://public-api.monta.com/api/v1`

Create a client ID and secret in [Monta Hub → Profile → Applications](https://hub.monta.app/profile/applications). Keep credentials and tokens out of source control.

## Authentication

| Method | Path | JSON body | Purpose |
| --- | --- | --- | --- |
| POST | `/auth/token` | `{"clientId":"...","clientSecret":"..."}` | Obtain access and refresh tokens |
| POST | `/auth/refresh` | `{"refreshToken":"..."}` | Renew tokens; securely save the returned tokens and expiration dates |
| GET | `/auth/me` | — | Inspect current application and scopes |

Send `Content-Type: application/json` with JSON bodies. For authenticated endpoints, send:

```http
Authorization: Bearer YOUR_ACCESS_TOKEN
Accept: application/json
```

## Read charger and charging data

| Method | Path | Required scope | Purpose |
| --- | --- | --- | --- |
| GET | `/charge-points?page=0&perPage=100` | `charge-points` | Find your home charger's Monta ID |
| GET | `/charge-points/{chargePointId}` | `charge-points` | Read charger details |
| GET | `/charges?chargePointId={chargePointId}&page=0&perPage=100` | `charge-transactions` | List sessions on your home charger |
| GET | `/charges/{chargeId}` | `charge-transactions` | Read one session's details |
| GET | `/charges/{chargeId}/kwh-consumption?consumptionPeriodSizeInSeconds=900` | `charge-transactions` | Read a session's energy breakdown in 15-minute buckets |
| GET | `/wallet-transactions?page=0&perPage=100` | `wallet-transactions` | Optional: inspect recorded financial transactions |

### Filters and interpretation

- Add `fromDate` and `toDate` to `/charges` using ISO 8601 UTC timestamps, e.g. `2026-12-01T00:00:00Z`. These filter `createdAt` inclusively, not actual energy-delivery time.
- Pages start at `0`; page sizes range from `1` to `100`. Fetch subsequent pages to retrieve the full history.
- Filtering by `chargePointId` can include other users' sessions on that charger. Without this filter, the API returns your user's charges.
- Energy-breakdown intervals supported: `300`, `600`, `900`, `1800`, or `3600` seconds. This endpoint requires a Monta-connected OCPP charge point; availability depends on the integration.
- Preserve returned session timestamps, energy, state, and any supplied cost/currency information. Monta documents a `cost` field, but check its meaning against the app for your setup. Missing cost is `null`, not zero; do not assume it equals your electricity bill cost.

## Start and stop charging

Both endpoints require the `control-charging` scope. They perform real actions.

| Method | Path | JSON body | Purpose |
| --- | --- | --- | --- |
| POST | `/charges` | `{"chargePointId":12345}` | Start a new charge on the specified charger |
| POST | `/charges/{chargeId}/stop` | None | Stop the specified charging session |

`chargePointId` identifies the charger. `chargeId` identifies a session. Save the charge ID returned by the start request and use it to inspect or stop that session.

### Start example

Replace `12345` with your home charger's Monta ID. Set `MONTA_ACCESS_TOKEN` securely before running:

```bash
curl --fail-with-body \
  --request POST 'https://public-api.monta.com/api/v1/charges' \
  --header "Authorization: Bearer $MONTA_ACCESS_TOKEN" \
  --header 'Content-Type: application/json' \
  --data '{"chargePointId":12345}'
```

### Stop example

Replace `67890` with the session's charge ID:

```bash
curl --fail-with-body \
  --request POST 'https://public-api.monta.com/api/v1/charges/67890/stop' \
  --header "Authorization: Bearer $MONTA_ACCESS_TOKEN"
```

After starting or stopping, query `GET /charges/{chargeId}` to inspect the resulting session state. If a control request times out, check existing sessions before retrying; do not assume the action failed.

## Official documentation

- [Setup](https://docs.public-api.monta.com/reference/home)
- [Authentication](https://docs.public-api.monta.com/reference/authentication)
- [Token](https://docs.public-api.monta.com/reference/get-access-token-with-client-credentials) · [Refresh](https://docs.public-api.monta.com/reference/get-access-token-with-refresh-token) · [Application](https://docs.public-api.monta.com/reference/get-auth-information)
- [Charger list](https://docs.public-api.monta.com/reference/get-charge-points) · [Charger details](https://docs.public-api.monta.com/reference/get-charge-point)
- [Session list](https://docs.public-api.monta.com/reference/get-charges) · [Session details](https://docs.public-api.monta.com/reference/get-charge) · [Energy breakdown](https://docs.public-api.monta.com/reference/get-charge-kwh-consumption)
- [Wallet transactions](https://docs.public-api.monta.com/reference/get-wallet-transactions)
- [Start](https://docs.public-api.monta.com/reference/start-charge) · [Stop](https://docs.public-api.monta.com/reference/stop-charge)
- [Public API changelog: cost field and session access](https://docs.public-api.monta.com/page/changelog)
