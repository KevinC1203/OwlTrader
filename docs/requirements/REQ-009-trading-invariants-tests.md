# REQ-009 交易不變量測試

狀態：Approved v0.1（已核准 2026-12-12 Asia/Taipei；得據以實作）

## 1. 範圍

定義跨模組必須在**任意時刻**與**事件重播後**成立的**交易不變量**，並規定對應測試命名與驗收標準。涵蓋委託（REQ-002）、之後的部位（REQ-003）、事件核心（TEST_PLAN）。

## 2. 不變量清單

| InvariantId | 敘述 | 來源 | 檢查時機 |
| --- | --- | --- | --- |
| INV-ORD-1 | `PendingSubmit` 之後：`Quantity = FilledQty + LeavesQty + ClosedQty` | REQ-002 §6 | 每筆委託事件後 |
| INV-ORD-2 | `FilledQty`、`LeavesQty`、`ClosedQty` ≥ 0 | REQ-002 §6 | 每筆委託事件後 |
| INV-POS-1 | 部位變動 = Σ買進成交口數 − Σ賣出成交口數 -Σ到期結算部位 ；僅成交事件與 REQ-003 到期結算可改部位 | REQ-002 §6 | 每筆成交後 |
| INV-DET-1 | 相同事件序列重播，委託／成交／部位／風控決策結果完全一致 | REQ-002 §6、TEST_PLAN §6 | 重播測試結束 |
| INV-FILL-1 | 同一 `FillId`／券商去重鍵僅套用一次 | REQ-002 §4.4、EVENT_SPEC §7 | 每筆成交後 |
| INV-CORE-1 | 核心權威狀態僅在 Trading Core 執行緒上變更 | ADR-002 | 架構／整合測試 |
| INV-RISK-1 | 策略下單必須經風控；拒絕則不得呼叫 `IExecutionClient` | ARCHITECTURE、REQ-004 | 整合測試 |
| INV-MD-1 | 已關閉 K 線：High ≥ max(O,C,L)、Low ≤ min(O,C,H)、Volume ≥ 0 | DOMAIN_MODEL §4.4 | 資料驗證／聚合後 |
| INV-SEQ-1 | Core `SequenceNumber` 嚴格遞增 | EVENT_SPEC §2、ADR-005 | 事件處理後 |

## 3. 測試命名

- 單元／整合：`REQ009_INV_<InvariantId>_<情境簡述>`
- 若與 REQ-002 AC 重疊：`REQ002_ACxx_...` 可同時滿足 INV（須在測試註解標 `// Satisfies INV-ORD-1`）。

## 4. 測試類型

| 類型 | 說明 |
| --- | --- |
| 斷言鉤子 | 在測試用 `FakeExecutionEngine`／事件重播 harness 於每事件後呼叫 `AssertInvariants()` |
| 屬性測試 | 對隨機合法事件序列（受限狀態機）跑 INV-ORD-*、INV-FILL-1 |
| 重播測試 | 固定 transcript 檔兩次重播，比對 INV-DET-1 |
| 架構測試 | INV-CORE-1 以執行緒 ID／核心守門檢查 |

## 5. 驗收標準

| AC | 情境 | 預期 |
| --- | --- | --- |
| 01 | §2 每個 InvariantId | 至少一個 `REQ009_INV_...` 測試 |
| 02 | INV-ORD-1、INV-ORD-2 | 覆蓋 STM 矩陣中所有「成交／刪單／取消」列之後的狀態 |
| 03 | INV-FILL-1 | 含 REQ-002 AC-04、AC-23 之重複成交 |
| 04 | INV-DET-1 | 與 Golden 重播（REQ-010）同一 fixture 兩次結果 bitwise／語意相等 |
| 05 | 不變量失敗 | 測試必須失敗；不得放寬斷言通過 CI |

## 6. 核准後仍待確認（實作邊界）

- REQ-003 到期結算事件對 INV-POS-1 的例外細節。
- 多帳號、多商品是否擴充不變量（MVP 單帳號）。
