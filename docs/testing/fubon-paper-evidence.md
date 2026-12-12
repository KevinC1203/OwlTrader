# Fubon paper test evidence

**Status:** Pending empirical runs  
**Blocks:** Live trading only (backtest/research may proceed with documented assumptions)

Record results here before setting `verified: true` on production instrument config. See also [TBD-RESOLUTION-PROPOSALS.md](../governance/TBD-RESOLUTION-PROPOSALS.md).

## Environment

| Field | Value |
| --- | --- |
| SDK version | |
| Account / branch | (redact in commits) |
| Date range tested | |
| Operator | |

## Checklist

| ID | Topic | REQ | Done | Result summary |
| --- | --- | --- | --- | --- |
| P-01 | Trade `serial` monotonicity per subscription | REQ-001 | [ ] | |
| P-02 | `serial` reset on WebSocket reconnect | REQ-001 | [ ] | |
| P-03 | Market order `price=0` accepted | REQ-002 | [ ] | |
| P-04 | MarketWithProtection `price=0` | REQ-002 | [ ] | |
| P-05 | Partial fill: `afterLot` vs remaining lots | REQ-002 | [ ] | |
| P-06 | Fill dedup: `date`, `filledNo`, night session `date` | REQ-002 §4.4 | [ ] | |
| P-07 | `orderNo` reuse across day/night | REQ-002 §4.4 | [ ] | |
| P-08 | Cancel failure status **90** → query path | REQ-002 | [ ] | |
| P-09 | FOK zero-fill broker status | REQ-002 §8 | [ ] | |
| P-10 | IOC zero-fill broker status | REQ-002 §8 | [ ] | |
| P-11 | Reconnect: callback re-registration | REQ-002 §8 | [ ] | |
| P-12 | `GetOrderResults` returns `userDef` | REQ-002 §8 | [ ] | |
| P-13 | ConvertSymbol: order vs report vs quote | REQ-002 §8 | [ ] | |
| P-14 | Rate limit: CancelOrder bucket | REQ-002 §5.1 | [ ] | |
| P-15 | Rate limit: GetOrderResults bucket | REQ-002 §5.1 | [ ] | |
| P-16 | `isSuccess=false` message samples for whitelist | REQ-002 §5 | [ ] | |

## Appendix templates

### P-03 / P-04 request log

```text
(price type, price sent, isSuccess, status, errorMessage)
```

### P-05 afterLot observation

```text
(orderNo, quantity, filledLot, afterLot, interpretation)
```