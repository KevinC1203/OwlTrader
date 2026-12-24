# AGENTS.md

Handoff guide for AI coding agents working on **OwlTrader / QuantTrading**.
Read this first, then the spec and trading-rule documents under `docs/`.

## Source of truth (read before changing design or trading behavior)

| Document | Purpose |
| --- | --- |
| [docs/README.md](docs/README.md) | AI rules, MVP scope, recommended implementation order |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Layers, modes, queues, lifecycle, MVP boundary |
| [docs/DOMAIN_MODEL.md](docs/DOMAIN_MODEL.md) | Types, money/price rules, order statuses |
| [docs/INTERFACES.md](docs/INTERFACES.md) | Ports, clock, event loop, strategy context |
| [docs/EVENT_SPECIFICATION.md](docs/EVENT_SPECIFICATION.md) | Commands/events, ordering, state transitions, replay |
| [docs/TEST_PLAN.md](docs/TEST_PLAN.md) | Test pyramid, invariants, performance gates |
| [docs/requirements/REQ-*.md](docs/requirements/) | Acceptance criteria (especially REQ-002 orders) |
| [docs/decisions/README.md](docs/decisions/README.md) | ADR index, lifecycle, template (REQ-007) |
| [docs/decisions/ADR-*.md](docs/decisions/) | Architecture decisions (check **Status**: Accepted vs Proposed) |
| [docs/testing/README.md](docs/testing/README.md) | Order state matrix, invariants, golden tests (REQ-008–010) |
| [docs/config/instruments.taifex.json](docs/config/instruments.taifex.json) | Tradable instruments and limits (REQ-000) |
| [docs/requirements/REQ-011-broker-adapters.md](docs/requirements/REQ-011-broker-adapters.md) | Broker adapter ports, ingress, capabilities (REQ-011) |
| [docs/integrations/README.md](docs/integrations/README.md) | Vendor integration mapping and VALIDATION gates |

Do not invent behavior that these files do not define. If something is missing, stop and ask.

## Project skills (`.cursor/skills/`)

Apply the relevant skill(s) before implementing or reviewing code in that area:

| Skill | Use when |
| --- | --- |
| `quant-architecture` | Modules, dependencies, Backtest/Simulation/Live boundaries |
| `csharp-engineering` | C#/.NET style, async, decimal, analyzers, performance discipline |
| `event-driven-engine` | Channels, event loop, ordering, determinism, replay |
| `trading-execution` | Order lifecycle, fills, cancel races, adapter mapping |
| `quantitative-backtesting` | Look-ahead, fills, fees, rollover, continuous vs outright |
| `trading-system-testing` | Invariants, fault injection, replay tests, completion gate |
| `fubon-neo` | Fubon Neo / FubonSDK API usage, login, market data, orders (official toolkit skill; **supplements**, does not override `docs/integrations/*` or OwlTrader adapter boundaries) |

Skills summarize workflows; they do not override `docs/` or accepted ADRs. For Fubon vendor API details, prefer official `https://www.fbs.com.tw/TradeAPI/llms.txt` and integration docs when they conflict with the skill.

## Hard limits (AI agents)

These restrictions apply to all code, config, tests, and documentation changes unless a human explicitly approves a documented exception.

| Rule | Restriction |
| --- | --- |
| Architecture | Do not change module/project dependency direction or boundaries on your own (see `docs/ARCHITECTURE.md` §6). |
| Domain | Do not reference broker SDKs or vendor-specific types from `QuantTrading.Domain` (or any project that must stay broker-neutral). |
| Financial math | Do not use `double` for money, prices, fees, margin, or realized/unrealized PnL; use `decimal` or domain fixed-point types at accounting boundaries (`ADR-003`). |
| Events | Do not mutate authoritative core state (orders, fills, positions, account, strategy state) directly from broker or I/O callbacks; normalize and enqueue to the Trading Core ingress only (`ADR-002`, REQ-002 §4.1). |
| Packages | Do not upgrade, add, or swap NuGet packages arbitrarily; pin versions and get approval for dependency changes. |
| Database | Do not change persistence schema (tables, columns, event journal layout, migrations) on your own; follow `ADR-006` and agreed schema versions. |
| Tests | Do not delete tests, skip tests, or weaken assertions to make CI pass. |
| Specifications | Do not change existing trading rules, acceptance criteria, ADRs (Accepted), or REQ documents on your own. |

**Test expectations:** Do not change test expected values to match a wrong implementation. Fix the implementation, or if the spec truly must change, **state the reason**, propose the spec/test update, and **wait for human confirmation** before editing requirements, ADRs, or assertions.

## Non-negotiable rules (from `docs/README.md`)

1. Undefined trading behavior: **stop and ask** — do not assume defaults.
2. `[TBD]` items: **no placeholder values** in code or config; missing required settings → **refuse to start**.
3. **Do not weaken acceptance criteria or tests** to make CI green (see **Hard limits** above).
4. Test names include requirement AC ids, e.g. `REQ002_AC07_...`.
5. Do not violate **Accepted** ADRs; to change an accepted decision, add a new ADR. **Proposed** ADRs need human approval before treating them as binding.

REQ-002 is **Approved v0.2** (2026-12-12 Asia/Taipei). Its tables are the binding contract for Fubon futures orders. Unresolved `[TBD]` entries still block startup per `docs/README.md`.

## MVP scope (summary)

- Trading: Taiwan futures **single-leg**; **multiple `AccountId`s in one Trading Core** (ADR-007); reference live adapter **Fubon Neo API (C#)**.
- No options, spreads, or amend/replace orders in this version. Stock and option **orders** stay denied until REQ-013 is Approved.
- Market data / local catalog may list and store Fubon futures, options, and stocks (ADR-008, REQ-012). Quote sessions must not start Live trading.
- Instrument definitions come from **REQ-000 + `instruments.taifex.json`** plus the local `instruments.catalog.json` overlay — never hard-code symbols or tick sizes in code.

Suggested build order (`docs/README.md`):

`REQ-000 → REQ-002 → REQ-003 → REQ-004 → REQ-001 → REQ-005 → REQ-006` (ADR-001～007 Accepted as of 2026-12-12)

## Design principles (must follow)

### 1. Time and trading calendar

Taiwan futures time is **not** plain calendar dates. Before implementing session logic, rollover, or bar alignment, ensure the spec defines (or ask the user to define):

- **Trading day vs calendar day** (e.g. night session belongs to which trading date).
- **Day vs night session** membership and boundaries.
- **Exchange holidays and special trading days** (not only weekends).
- **DST** when overseas markets affect instruments or data feeds.
- **Bar timestamp convention** — open-stamped vs close-stamped; one convention system-wide (`DOMAIN_MODEL.md` §4.4).
- **Rollover offset** — how many **trading days** before expiry to roll (not calendar days alone; `REQ-006`, `DOMAIN_MODEL.md` §10).

Use a dedicated **`TradingCalendar`** component (see `docs/ARCHITECTURE.md` §4.15). **Do not** reimplement trading-day or session math inside Strategy, Risk, Execution, Backtest, or adapters.

### 2. Financial numeric precision

Use a **single** domain type system for prices, quantities, fees, and PnL. Example shapes (see `DOMAIN_MODEL.md` §2):

```csharp
public readonly record struct Price(decimal Value);
public readonly record struct Money(decimal Value);
public readonly record struct Quantity(decimal Value);
```

Modules must not choose `double` vs `decimal` ad hoc for accounting. Indicators may use `double` only at documented boundaries (`csharp-engineering` skill). See **Hard limits → Financial math**.

### 3. Market data quality

Bad backtests often reflect **bad data**, not a bad strategy. Validate historical data before trusting results. At minimum check for:

- Duplicate bars
- Missing bars
- Out-of-order timestamps
- Zero or absurd prices / spikes
- Abnormal volume
- Wrong contract expiry metadata
- Rollover / continuous-series misalignment

Use a dedicated **`DataValidation`** module (see `docs/ARCHITECTURE.md` §4.16); catalog import and backtest startup should surface validation reports, not silent fixes.

### 4. Live vs Backtest consistency (shared core, not identical fills)

This is a **primary** architectural rule:

```text
Backtest / Simulation / Live
        → Shared Trading Core (Strategy, Order, Risk, Portfolio, event processing)
        → Execution & data adapters (mode-specific)
```

**Share:** trading rules, order state machine, risk checks, portfolio accounting, event semantics, and deterministic core processing.

**Do not assume shared:** fill outcomes, latency, queue position, slippage, partial-fill behavior, or broker-specific microstructure. Those differ by **fill model** (backtest), **simulated venue**, or **live broker** — only the **adapters and execution models** change.

Simulation and Live still use the same core paths as Backtest; they must not fork duplicate order/position logic in adapters or UI.

## Architecture essentials

- **Single process**; **Trading Core thread** is the single writer for authoritative order, fill, position, account, and strategy state.
- Background workers normalize external input and post to **core ingress** (`System.Threading.Channels`). They must not mutate core state. Broker callbacks: convert and enqueue only (see REQ-002 §4.1).
- **Backtest, Simulation, Live** share the **Trading Core** (strategy, order/risk/portfolio rules, events); **adapters, clock, and fill/slippage models** differ — see **Design principles §4**.
- **Continuous** synthetic instruments are for research/signals only — orders map to **actual expiry contracts** at execution time (no back-adjust in MVP per ADR-004).
- **Desktop/UI** calls Application services; UI must not call broker SDKs or engine caches directly.
- **Decimal** / domain value types for financial accounting at domain boundaries (`ADR-003`); adapter may receive `double` but converts at the edge.

## Repository layout (target — see `ARCHITECTURE.md` §5)

Solution and projects are not all present yet; new code should follow the documented layout under `src/QuantTrading.*` and `tests/QuantTrading.*`, including `TradingCalendar` and `DataValidation` when those concerns arise.

## CI (GitHub Actions)

Workflow `.github/workflows/dotnet-ci.yml` on `main` and pull requests:

| Job | Purpose |
| --- | --- |
| **Build** | `dotnet restore` + `dotnet build` Release |
| **Test** | `dotnet test` Release (xUnit) |
| **Analyzer** | Release build with `-warnaserror`, `EnforceCodeStyleInBuild`, and .NET analyzers |

SDK version is pinned in `global.json`. Analyzer and package versions are centralized in `Directory.Packages.props` — do not bump packages without approval (see **Hard limits**).

## Before claiming work complete

1. Build affected projects.
2. Run tests required by the change; name new tests per `TEST_PLAN.md` and REQ AC ids.
3. For trading logic: verify invariants (quantities, deduplicated fills, replay determinism, no look-ahead in backtests).
4. State what was run, what was not run, and remaining risks — especially any `[TBD]` or unapproved REQ/ADR still blocking production behavior.

## Safety

Until live trading is explicitly in scope and gated: prefer paper/simulation paths in design and tests. Never commit credentials, certificates, or account identifiers.