# Parquet catalog import — design

**Status:** Implementation reference (does not amend Approved REQ/ADR text)  
**Aligns with:** `ARCHITECTURE.md` §4.13/§4.16, `INTERFACES.md` §10, `TEST_PLAN.md` MVP gates 1–2

## Catalog layout

```text
{rootDirectory}/
  catalog.manifest.json
  ticks/{instrumentId}/data.parquet
  bars/{instrumentId}/{barType}/data.parquet
```

## Import profile JSON

| Field | Required | Notes |
| --- | --- | --- |
| `profileId` | yes | Stable id for UI and manifest |
| `targetKind` | yes | `tick` or `bar` |
| `barType` | when bar | `1m` or `1d` |
| `delimiter` | yes | e.g. `,` or tab |
| `hasHeader` | yes | |
| `encoding` | optional | Default `utf-8` only when key present in sample profiles |
| `timestampConvention` | when bar | `start` (REQ-001 minute start-stamped) |
| `timestamp.column` | yes | Source column name |
| `timestamp.kind` | yes | `unix_ns`, `unix_ms`, `iso8601` |
| `columns` | yes | OHLCV or tick `price`/`quantity` names |

Missing required keys → import refused (no code defaults for vendor columns).

## Parquet columns

- **Tick:** `instrument_id` (string), `event_time_ns`, `receive_time_ns`, `price`, `quantity`, `source` (strings for decimals)
- **Bar:** `instrument_id`, `bar_type`, `start_ns`, `end_ns`, `open`, `high`, `low`, `close`, `volume`, `source`

Decimals serialized as invariant string in Parquet; parsed to domain types at read boundary.

## Pipeline

Parse delimited file → row-level errors in import report → series validator → write Parquet → update manifest.