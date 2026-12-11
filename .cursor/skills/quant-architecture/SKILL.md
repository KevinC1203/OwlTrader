---
description: Enforce the QuantTrading solution architecture, module
  boundaries, and shared Backtest/Simulation/Live design. Use when
  adding modules, changing dependencies, designing interfaces, or
  reviewing architecture.
name: quant-architecture
---

# QuantTrading Architecture Skill

## Mission

Keep QuantTrading a broker-neutral, single-process desktop trading
system with one shared trading core for Backtest, Simulation, and Live.
Treat the repository's architecture documents as the source of truth.

## Required context

Before making architectural changes, read: - `docs/ARCHITECTURE.md` -
`docs/DOMAIN_MODEL.md` - `docs/INTERFACES.md` -
`docs/EVENT_SPECIFICATION.md` - `docs/TEST_PLAN.md` - `AGENTS.md` (if
present)

If a document is missing, do not invent its contents. State what is
missing and proceed only with clearly identified assumptions.

## Architectural rules

1.  Keep `QuantTrading.Domain` free of infrastructure, UI, broker SDKs,
    database libraries, and network dependencies.
2.  Keep `QuantTrading.Abstractions` limited to stable contracts and
    ports. Do not place business workflows or vendor-specific code here.
3.  Keep `QuantTrading.Core` responsible for shared trading behavior and
    authoritative state transitions.
4.  Keep broker-specific code inside `QuantTrading.Adapters.*`. Fubon
    naming and SDK types must not leak into Domain, Core, Backtest, or
    Application contracts.
5.  Keep WPF and presentation concerns inside `QuantTrading.Desktop` and
    presentation/application layers.
6.  Preserve the dependency direction described in
    `docs/ARCHITECTURE.md`. Avoid circular references and
    project-to-project references introduced only for convenience.
7.  Backtest, Simulation, and Live must reuse the same domain rules,
    order lifecycle, risk checks, portfolio accounting, and
    strategy-facing abstractions wherever the specification requires.
8.  The MVP is C#-only. Do not introduce Python runtime, distributed
    services, microservices, or multi-process infrastructure unless the
    user explicitly changes scope.
9.  Keep the execution architecture single-process. Background I/O may
    be asynchronous, but authoritative trading state must have a clear
    serialized owner.
10. Do not rename solution, project, or core namespaces to include a
    broker brand.

## Change workflow

1.  Identify the affected projects and the dependency direction.
2.  Explain the proposed design and why existing abstractions are
    insufficient.
3.  Prefer the smallest change that preserves the architecture.
4.  Update relevant architecture/interface/event docs when behavior or
    contracts change.
5.  Add or update tests at the layer where the rule belongs.
6.  Build the affected projects and run relevant tests.
7.  Report changed files, architectural impact, commands run, and
    unresolved risks.

## Review checklist

-   Does the change introduce a forbidden dependency?
-   Is vendor-specific logic isolated in an adapter?
-   Is shared behavior still shared across Backtest/Simulation/Live?
-   Is authoritative state mutated from more than one execution context?
-   Are public contracts stable and appropriately small?
-   Are docs and tests updated with the implementation?
-   Is this necessary for the MVP, or is it premature abstraction?

## Avoid

-   Generic frameworks created before a concrete use case exists.
-   Service locator patterns and hidden global mutable state.
-   Duplicated order/position logic across runtime modes.
-   UI references from domain or engine projects.
-   Broker SDK references outside adapters.
-   Broad refactors unrelated to the requested change.
