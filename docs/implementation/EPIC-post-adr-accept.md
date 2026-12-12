# Epic：ADR-001～010 Accept 後的工程項

狀態：追蹤中（文件 Epic，非 ADR）

本 Epic 將 **Accepted** ADR 中的尚未落地模組排入實作順序。各項應以獨立 PR 交付，並附 REQ/ADR 對應測試。

## 建議順序

```mermaid
flowchart LR
  TCal[ADR009_TradingCalendar]
  Persist[ADR006_Persistence_SQLite]
  Rec[ADR008_StartupReconcile]
  AdpRev[ADR007_Adapter_audit]
  Gates[verified_gates]
  DV[ADR010_DataValidation]
  Golden[REQ010_Golden_expected]

  TCal --> Gates
  Persist --> Rec
  Rec --> Gates
  AdpRev --> Gates
  DV --> Golden
  TCal --> Golden
```

1. **ADR-009 — `QuantTrading.TradingCalendar`**
   - 版本化假日／session 設定載入；缺資料拒絕啟動。
   - 發布 `SessionEnded`；REQ-002 `Expired` 整合。
   - 單元測試：夜盤歸日、假日、特殊交易日。

2. **ADR-006 — `QuantTrading.Persistence`**
   - Append-only SQLite journal；schema 版本化。
   - 送單前寫入意圖；寫入失敗拒絕 outbound API。
   - Kill switch 持久化；replay 決定性測試。

3. **ADR-008 — Startup / runtime reconciliation**
   - `IReconciliationService`；Live 啟動鏈：replay → reconcile → enable trading。
   - 設定：`docs/config/templates/execution-reconciliation.json`。
   - Fail-closed 與 FillId 冪等測試（REQ-002、REQ-008）。

4. **ADR-007 — Adapter 邊界審查**
   - Fubon（及後續 vendor）路徑僅 `Post` ingress，不寫 cache。
   - 契約測試對齊 `docs/INTERFACES.md`。

5. **verified 閘門**
   - REQ-000 `instruments.*.verified`；integration `verified`（多券商 REQ 合併後）。
   - Live 啟動拒絕未 verified 商品／integration。

6. **ADR-010 — DataValidation + REQ-010 Golden**
   - Catalog 驗證 gate；錯誤拒跑回測。
   - 正式 Golden expected 產出。

## 完成定義（Epic）

- [x] TradingCalendar 模組進 solution（`QuantTrading.TradingCalendar` + `ITradingCalendar`）；Risk/Backtest 整合待後續 PR
- [ ] Persistence journal 與 ADR-006 送單前寫入測試通過
- [ ] Live 啟動 reconciliation fail-closed 測試通過
- [ ] DataValidation 阻擋損壞 fixture；REQ-010 正式 golden 入庫