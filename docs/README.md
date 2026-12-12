# 開發文件

## 給 AI 的規則
1. 文件未定義的交易行為，停止並提問。
2. `[TBD]` 未解決前不得填入預設值；缺設定值時程式拒絕啟動。
3. 不得為通過測試而修改驗收標準。
4. 測試名稱含編號，例如 `REQ003_AC02_...`。
5. 不得違反 Accepted 的 ADR；要改就新增 ADR。Proposed 的 ADR 先請使用者核准。

## 設計原則（必須遵守）

### 1. 時間與交易日曆

台灣期貨不能只用自然日。實作前須有明確定義（缺則提問）：

- 交易日與自然日的差異。
- 日盤與夜盤歸屬哪一交易日。
- 交易所休市與特殊交易日。
- 海外市場涉及的夏令／冬令時間。
- K 線時間戳代表開盤或收盤（全系統一致）。
- 換月提前幾個**交易日**（不可用日曆日推算）。

建立獨立的 **TradingCalendar**（見 `ARCHITECTURE.md` §4.15）；各模組不得自行計算交易日。

### 2. 金融數值精度

價格、數量、費用、損益須用統一的領域型別（`DOMAIN_MODEL.md` §2），例如 `Price` / `Money` / `Quantity`（底層 `decimal`）。各模組不得自行選用 `double` 做帳務。

### 3. 行情資料品質

回測表現差可能是資料問題。至少檢查：重複 K 線、缺漏、時間順序錯誤、零價或異常跳動、成交量異常、契約到期錯誤、換月錯置。使用獨立的 **DataValidation**（見 `ARCHITECTURE.md` §4.16）；匯入與回測啟動應產出可讀報告。

### 4. Live 與 Backtest 一致性

Backtest / Simulation / Live 共用 **Trading Core**（策略、委託、風控、部位、事件處理）；**成交環境**（成交模型、延遲、滑價、排隊）由各模式的 adapter 與模型負責，不得假設回測與實盤成交相同。不得在 adapter 或 UI 複製一套委託／部位邏輯。

## 本版範圍
台灣期貨單式契約、單一帳號、富邦新一代 API（C#）。不含選擇權、價差單、改單。
可交易商品由商品規格設定決定（REQ-000），程式不得寫死商品代號或規格值。

## 測試與決策文件

| 類型 | 路徑 |
| --- | --- |
| ADR 索引（ADR-001～010 Accepted） | `docs/decisions/README.md` |
| Accept 後實作 Epic | `docs/implementation/EPIC-post-adr-accept.md` |
| 測試規格索引 | `docs/testing/README.md` |
| 狀態機矩陣 | `docs/requirements/REQ-008-order-state-test-matrix.md` |
| 不變量測試 | `docs/requirements/REQ-009-trading-invariants-tests.md` |
| Golden fixture | `docs/requirements/REQ-010-golden-tests-and-fixtures.md`、`tests/fixtures/golden/` |

## 需求核准狀態（摘要）
| 編號 | 狀態 |
| --- | --- |
| REQ-001 行情 | **Approved v1.0**（2026-12-11） |
| REQ-002 委託 | **Approved v1.0**（2026-12-11） |
| REQ-003 部位 | **Approved v1.0**（2026-12-11） |
| REQ-004 風控 | **Approved v1.0**（2026-12-11） |
| REQ-007 ADR 制度 | **Approved v1.0**（2025-12-12） |
| REQ-000、REQ-005、REQ-006 等 | 仍見各文件頁首狀態 |

設定範本：`docs/config/risk.defaults.json`、`market-data.defaults.json`、`fubon-reject-errors.json`、`config/templates/runtime.json`、`config/templates/execution-reconciliation.json`。

## 建議實作順序
ADR-001～010 Accepted → REQ-000 → REQ-002 → REQ-003 → REQ-004 → REQ-001 → REQ-005 → REQ-006（模組落地順序見 `implementation/EPIC-post-adr-accept.md`）

工程品質文件（REQ-007～010）可與 Execution／Backtest 實作並行；REQ-002 已核准，須依矩陣（REQ-008）與不變量（REQ-009）補齊自動化測試。
