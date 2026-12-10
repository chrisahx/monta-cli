# API contract notes

Checked the OpenAPI schemas published on the [Monta endpoint reference pages](../monta-api-endpoints.md#official-documentation) and the [changelog](https://docs.public-api.monta.com/page/changelog). Fixtures in [Monta.Tests/Fixtures](../tests/Monta.Tests/Fixtures) are sanitized, schema-based examples, not live captures.

| Endpoints | Contract used by the SDK |
| --- | --- |
| `POST /auth/token`, `POST /auth/refresh` | Flat response containing `accessToken` and `refreshToken` plus separate `*ExpirationDate` RFC 3339 timestamps. Monta documents approximately one hour and 30 days respectively. Refresh returns a new complete pair; the docs do not promise the old refresh token remains usable. |
| `GET /auth/me` | Flat application object. Only non-credential fields are modeled: application/user IDs, name, scopes and timestamps. |
| List endpoints | `{data, meta}`. Metadata includes `currentPage`, `perPage`, `itemCount`, `totalPageCount`, and int64 `totalItemCount`. Default page is 0; default size is 10. |
| Charger/session/wallet models | Resource IDs are int64. Many fields are nullable or may be absent, including session cost, currency, and event timestamps. A currency object has `identifier`, `name`, and `decimals`. API response states remain strings. Use `maxKw`, not deprecated `maxKW`. |
| `GET /charges/{id}/kwh-consumption` | Flat object with `chargeId`, `consumptionPeriodSizeInSeconds` and nullable `kwhConsumption`, an array of `{time,value}`. Requires `charge-transactions` and a compatible OCPP integration. |
| `POST /charges`, `POST /charges/{id}/stop` | Both document HTTP 200 with a **Charge** object, not an empty response. Start takes a JSON `chargePointId`; stop has no body. Scope is `control-charging`. The session can have an intermediate state such as `starting` or `stopping`. No documented idempotency key was found. |
| Errors | Reference examples use HTTP status and JSON fields such as `status`, `errorCode`, `message`, and sometimes `readableMessage`/`context`. 401 indicates rejected authentication and 403 indicates denied access where documented. Core keeps HTTP status and allowlisted error codes, not arbitrary remote text. It surfaces a safe request/correlation ID when supplied and parses standard `Retry-After` on errors. No numerical rate limit was found in the linked reference. |

The history [changelog](https://docs.public-api.monta.com/page/changelog) explicitly distinguishes user-wide history without a charge-point filter from charger-wide history with the filter. API `cost` and `price` are separate fields; the CLI does not substitute one for the other.
