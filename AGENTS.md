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
| [docs/decisions/ADR-*.md](docs/decisions/) | Architecture decisions (check **Status**: Accepted vs Proposed) |
| [docs/config/instruments.taifex.json](docs/config/instruments.taifex.json) | Tradable instruments and limits (REQ-000) |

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

Skills summarize workflows; they do not override `docs/` or accepted ADRs.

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

REQ-002 is marked **Draft v0.2 — not approved for implementation** until the user approves it. Treat its tables as the target contract for Fubon futures orders once approved.

## MVP scope (summary)

- Taiwan futures **single-leg**, **single account**, **Fubon Neo API (C#)**.
- No options, spreads, or amend/replace orders in this version.
- Instrument definitions come from **REQ-000 + `instruments.taifex.json`** — never hard-code symbols or tick sizes in code.

Suggested build order (`docs/README.md`):

`ADR approval → REQ-000 → REQ-002 → REQ-003 → REQ-004 → REQ-001 → REQ-005 → REQ-006`

## Architecture essentials

- **Single process**; **Trading Core thread** is the single writer for authoritative order, fill, position, account, and strategy state.
- Background workers normalize external input and post to **core ingress** (`System.Threading.Channels`). They must not mutate core state. Broker callbacks: convert and enqueue only (see REQ-002 §4.1).
- **Backtest, Simulation, Live** share the same domain rules, risk, portfolio accounting, and order state machine; only adapters and clock differ.
- **Continuous** synthetic instruments are for research/signals only — orders map to **actual expiry contracts** at execution time (no back-adjust in MVP per ADR-004).
- **Desktop/UI** calls Application services; UI must not call broker SDKs or engine caches directly.
- **Decimal** for financial accounting at domain boundaries (`ADR-003`); adapter may receive `double` but converts at the edge.

## Repository layout (target — see `ARCHITECTURE.md` §5)

Solution and projects are not all present yet; new code should follow the documented layout under `src/QuantTrading.*` and `tests/QuantTrading.*`.

## Before claiming work complete

1. Build affected projects (when they exist).
2. Run tests required by the change; name new tests per `TEST_PLAN.md` and REQ AC ids.
3. For trading logic: verify invariants (quantities, deduplicated fills, replay determinism, no look-ahead in backtests).
4. State what was run, what was not run, and remaining risks — especially any `[TBD]` or unapproved REQ/ADR still blocking production behavior.

## Safety

Until live trading is explicitly in scope and gated: prefer paper/simulation paths in design and tests. Never commit credentials, certificates, or account identifiers.