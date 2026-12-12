# Import profiles

Each JSON file describes how to parse a vendor TXT/CSV file into catalog Parquet (`tick`, `1m`, or `1d` bars).

Required keys:

- `profileId`, `targetKind` (`tick` | `bar`), `delimiter`, `hasHeader`
- `timestamp.column`, `timestamp.kind` (`unix_ns` | `unix_ms` | `iso8601`)
- Bar: `barType` (`1m` | `1d`), `timestampConvention` (`start`), `columns` OHLCV names
- Tick: `columns.price`, `columns.quantity`

Missing required keys → import is refused (no implicit column mapping).