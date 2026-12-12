# ADR-006 狀態保存與復原
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
券商成交查詢僅涵蓋有限歷史（如 Fubon FilledHistory 約兩日）。需可稽核、可重播，並在重啟時與外部真相對齊。  
對照 Nautilus：**durability before external side effect**、append-only event store、重啟時 replay + reconciliation。

## 決定
下列均為架構約束（實作可拆 PR，不得縮減語意）：

1. **Append-only event journal**（預設引擎 SQLite；資料庫路徑、schema 版本由設定提供，程式不得硬編碼預設路徑）。
2. **送單前**持久化委託意圖與 `ClientOrderId`；journal 寫入失敗 → **不得**呼叫 broker API。
3. **重啟**：replay journal → **啟動對帳**（ADR-008）→ 通過才 `EnableTrading`／策略 `OnStart`。
4. **Kill switch** 狀態持久化並於 replay 還原。
5. **優雅停機**：`StopAsync` 排空 ingress、flush journal。**不可恢復之不變量違反**：記錄後終止程序，依 journal 與 ADR-010 政策恢復（MVP：終止 + 重啟走同一套 startup reconciliation）。

儲存引擎替換（非 SQLite）須經新 ADR，並維持上述語意。

## 未採用方案
只存最新狀態：無法稽核與重播。完全依賴券商查詢：範圍有限。先呼叫 API 再寫入：遺失意圖時無法冪等恢復。

## 代價與重新檢討條件
寫入延遲影響下單路徑時重新檢討批次寫入或硬體；RPO/RTO 目標見 ADR-010 與營運設定。

## 關聯
- 相關 ADR：[ADR-008](ADR-008-execution-reconciliation.md)、[ADR-010](ADR-010-data-integrity-crash-policy.md)
- 相關 REQ：[REQ-002](../requirements/REQ-002-order-management.md) §4
- 模組：`QuantTrading.Persistence`（見 `docs/ARCHITECTURE.md` §5；Accept 後實作）
- Nautilus 對照：[persistence / cache backing](https://github.com/nautechsystems/nautilus_trader/blob/develop/docs/concepts/architecture.md)、reconciliation 搭配 replay