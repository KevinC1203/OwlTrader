# Golden fixtures

Versioned inputs for **REQ-010** (data validation, deterministic backtest, golden regression).

- Do not commit live credentials, real account data, or unlicensed third-party historical feeds.
- Initial `bars/*.csv` files are **synthetic** samples for schema and CI wiring only.
- Update `manifest.json` `fixtureVersion` and file hashes when changing any fixture.

See [docs/requirements/REQ-010-golden-tests-and-fixtures.md](../../../docs/requirements/REQ-010-golden-tests-and-fixtures.md).