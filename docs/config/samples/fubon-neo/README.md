# Fubon Neo live sample (OwlTrader)

Copy this folder outside the repo for production credentials. Point `TradingApplicationService.StartFubonNeoLiveAsync` at your copy, or call `StartMultiBrokerAsync` with:

- `BrokersJsonPath` / `AccountsJsonPath` → this sample (or your copy)
- `LoadFubonNeoCredentialsFromEnvironment: true`
- `RequireBrokerReconciliation: true` for live
- `MarginCheckEnabled: true` when using margin risk

## Environment variables (per `fubon-neo-futopt` client id)

Prefix: `FUBON_NEO_FUBON_NEO_FUTOPT_`

| Variable | Required |
| --- | --- |
| `BRANCH_NO` | yes |
| `ACCOUNT_NUMBER` | yes |
| `ACCOUNT_NAME` | yes |
| `ACCOUNT_TYPE` | yes |
| `LOGIN_MODE` | `password` or `apiKey` (recommended; omit only for legacy inference) |
| Password login (`LOGIN_MODE=password`): `USER_ID`, `PASSWORD`, `CERT_PATH`, `CERT_PASSWORD` | one login path |
| API Key login (`LOGIN_MODE=apiKey`): `USER_ID`, `API_KEY`, `CERT_PATH`, `CERT_PASSWORD` | one login path |
| Optional: `REALTIME_WEBSOCKET_BASE_URL` | custom `wss://` market-data endpoint |

Do not commit certificates or passwords. Use a local `.env` consumed by your shell or IDE, not this repository.

## Instrument config

Live startup validates `docs/config/instruments.taifex.json` (`verified: true` and full `brokerSymbols`). Use a **private copy** with verified products after REQ-000 sign-off.

## SDK

Install `FubonNeo` 2.5.0 per `packages/nuget/README.md` before `dotnet build`.