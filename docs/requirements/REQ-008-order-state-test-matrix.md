# REQ-008 委託狀態機測試矩陣

狀態：Approved v0.1（已核准 2026-12-12 Asia/Taipei；得據以實作狀態機測試與補齊，以 REQ-002 為準）

## 1. 範圍

為 **REQ-002** §3／§3.0 委託狀態與 §4.2 券商 `status` 對照，建立可追蹤的**狀態轉換測試矩陣**，供 `QuantTrading.Execution.Tests` 與整合測試命名、覆蓋率審查使用。

權威狀態名稱以 **REQ-002** 為準（例如 `PendingSubmit`，非 `EVENT_SPECIFICATION.md` 之 `Submitted`）。兩份文件不一致時，停止並提問或新增 ADR 釐清。

## 2. 規則

- 表中**未列**之轉換：狀態不變，記錄錯誤並告警（REQ-002 §3）。
- 每個矩陣列至少對應一個自動化測試名稱：`REQ002_STM_<MatrixId>_<簡述>`。
- 若矩陣列對應 REQ-002 §7 驗收情境，測試名稱另可加上 `REQ002_ACxx` 前綴（同一情境可 STM + AC 雙向引用）。
- 改價改量（本版不支援）相關事件僅測「不出現／告警」，不測成功轉換。
- **券商為準**：轉 **Rejected** 之刺激須代表已文件化之券商拒絕（`BrokerOrderRejectedIngress` 或 integration 映射之 `status 90` 等），**不得**用本地推論模擬拒絕。無可對照回應 → **Unknown**（REQ-002 §3.0）。

## 3. 核心狀態轉換矩陣（本系統事件）

| MatrixId | 目前狀態 | 刺激（事件／指令） | 下一狀態 | 備註 | 對應 AC |
| --- | --- | --- | --- | --- | --- |
| STM-001 | Initialized | 送出前檢查失敗 | Denied | 不呼叫券商 | 15、24、25 |
| STM-002 | Initialized | 送出（檢查通過） | PendingSubmit | | |
| STM-003 | PendingSubmit | 券商接受（filledLot=0） | Accepted | | 01 |
| STM-004 | PendingSubmit | 券商拒絕（已映射 `BrokerOrderRejectedIngress`） | Rejected | 非本地 Denied | 16 |
| STM-005 | PendingSubmit | 部分成交（累計 &lt; Quantity） | PartiallyFilled | | 02 |
| STM-006 | PendingSubmit | 累計成交 = Quantity | Filled | | 03 |
| STM-007 | Accepted | 部分成交 | PartiallyFilled | | 02 |
| STM-008 | Accepted | 累計成交 = Quantity | Filled | | 03 |
| STM-009 | PartiallyFilled | 部分成交 | PartiallyFilled | | |
| STM-010 | PartiallyFilled | 累計成交 = Quantity | Filled | | 03 |
| STM-011 | Accepted | 要求刪單 | PendingCancel | | |
| STM-012 | PartiallyFilled | 要求刪單 | PendingCancel | | |
| STM-013 | PendingCancel | 部分成交 | PendingCancel | 狀態不變 | 06 |
| STM-014 | PendingCancel | 刪單成功 | Canceled | | 05、06 |
| STM-015 | PendingCancel | 刪單失敗、無成交 | Accepted | | 08 |
| STM-016 | PendingCancel | 刪單失敗、有部分成交 | PartiallyFilled | | 07 |
| STM-017 | PendingCancel | 刪單失敗、已全成 | Filled | | 07 |
| STM-018 | PendingSubmit | 逾時／斷線 | Unknown | | 10、26 |
| STM-019 | PendingCancel | 逾時／斷線 | Unknown | | |
| STM-020 | Accepted | 斷線 | Unknown | | 26 |
| STM-021 | PartiallyFilled | 斷線 | Unknown | | |
| STM-022 | Unknown | 對帳查詢 | 依查詢結果 | 參數化列舉 | 11 |
| STM-023 | 進行中（非終態） | IOC／FOK 未成交部分取消 | Canceled | | 13、14 |
| STM-024 | 進行中（ROD） | `TradingCalendar` 盤末 `SessionExpired` | Expired | Leaves→Closed；不依券商 status | 17 |

## 4. 券商 status 對照矩陣（Adapter 輸入）

在 **PendingSubmit / Accepted / PartiallyFilled / PendingCancel** 下，依 REQ-002 §4.2 映射；**未列 status** → Unknown + 告警。測試應餵入**正規化前**券商語意或**正規化後**內部事件（二擇一須在測試專案文件鎖定，預設為正規化後內部事件 + 獨立 Adapter 合約測試）。

| MatrixId | 目前狀態 | 券商 status | filledLot 條件 | 下一狀態 | 對應 AC |
| --- | --- | --- | --- | --- | --- |
| STM-F01 | * | 0 預約單 | | 不變 + 告警 | |
| STM-F02 | PendingSubmit | 8 中間狀態 | | 不變 | 20 |
| STM-F03 | PendingSubmit | 9 逾時 | | Unknown | 19 |
| STM-F04 | * | 10 成功 | 0 | Accepted（PendingCancel 不回退） | |
| STM-F05 | * | 10 成功 | &gt;0 | PartiallyFilled | |
| STM-F06 | PendingCancel | 30 刪單成功 | | Canceled | 05 |
| STM-F07 | PendingCancel | 39 刪單失敗 | | Accepted / PartiallyFilled / Filled | 07、08 |
| STM-F08 | * | 40 部分成交剩餘取消 | | Canceled（待對帳） | 21、22 |
| STM-F09 | * | 50 完全成交 | | 待明細齊全 → Filled | |
| STM-F10 | PendingSubmit | 90 失敗（新單語境，文件化拒絕） | | Rejected | 16 |
| STM-F12 | PendingCancel | 90 失敗 | | Unknown → 查詢 | |
| STM-F11 | * | 19／29 改單失敗 | | 告警、不變 | |

## 5. 禁止轉換（抽樣，未盡列）

以下須測試為**不轉換**（狀態不變 + 錯誤／告警）：

| MatrixId | 目前狀態 | 非法刺激 | 預期 |
| --- | --- | --- | --- |
| STM-X01 | Denied | 任何送單後事件 | 不變 |
| STM-X02 | Rejected | 成交／刪單成功 | 不變 |
| STM-X03 | Filled | 刪單請求 | 不變 |
| STM-X04 | Canceled | 刪單請求 | 不變 |
| STM-X05 | Initialized | 成交事件（未 PendingSubmit） | 不變 |

## 6. 驗收標準

| AC | 情境 | 預期 |
| --- | --- | --- |
| 01 | 矩陣 §3 每一列 | 存在 `REQ002_STM_<MatrixId>_...` 測試或明確標記 `Deferred` 與原因 |
| 02 | 矩陣 §4 每一列 | Adapter 合約測試或 Execution 整合測試覆蓋 |
| 03 | §5 禁止轉換列 | 測試斷言不變狀態 |
| 04 | REQ-002 §7 AC-01～26 | 至少一條測試或 STM 列引用對應 AC |
| 05 | CI 執行 Execution 測試專案 | 全部通過且無被 skip 的 STM 列（除非 AC 標 Deferred 且已核准） |

## 7. 核准後仍待確認（實作邊界）

- 與 `EVENT_SPECIFICATION.md` §6 狀態名稱對齊策略（單一 enum 或明確映射表）。