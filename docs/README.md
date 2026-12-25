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
交易：台灣期貨單式契約；單一 Trading Core 內可並行多帳號／多上手（ADR-007）；參考上手為富邦新一代 API（C#）。不含選擇權、價差單、改單。證券與選擇權下單見 Proposed REQ-013，核准前拒絕。
行情與本機 catalog：可列出並儲存富邦期貨、選擇權、證券的 Tick／1 分 K／日 K（ADR-008、REQ-012）。看盤不需要啟動 Live。
可交易商品由商品規格設定決定（REQ-000），程式不得寫死商品代號或規格值。

## 策略腳本撰寫

| 文件 | 用途 |
| --- | --- |
| [STRATEGY_AUTHORING_GUIDE.md](STRATEGY_AUTHORING_GUIDE.md) | Roslyn 熱載入策略 API、範例、最佳化參數 UI 規範、AI 生成 Prompt |

## 測試與決策文件

| 類型 | 路徑 |
| --- | --- |
| ADR 索引 | `docs/decisions/README.md` |
| 測試規格索引 | `docs/testing/README.md` |
| 狀態機矩陣 | `docs/requirements/REQ-008-order-state-test-matrix.md` |
| 不變量測試 | `docs/requirements/REQ-009-trading-invariants-tests.md` |
| Golden fixture | `docs/requirements/REQ-010-golden-tests-and-fixtures.md`、`tests/fixtures/golden/` |
| 券商 adapter 契約 | `docs/requirements/REQ-011-broker-adapters.md` |
| 商品目錄與本機行情 | `docs/requirements/REQ-012-instrument-directory-catalog.md` |
| 證券／選擇權委託（Proposed） | `docs/requirements/REQ-013-stock-option-orders.md` |
| 券商整合（vendor 對照） | `docs/integrations/README.md` |
| 執行設定範本 | `docs/config/templates/`（必填鍵；無程式預設值） |

## 治理核准紀錄

- **2026-12-12（Asia/Taipei）**：ADR-001～007 標為 Accepted；REQ-000～011 與架構規格（`ARCHITECTURE` 等）標為 Approved（REQ-011／integration 文件見上表）。`[TBD]` 未填寫前仍依本文件 §給 AI 的規則拒絕啟動。
- **2026-12-12（Asia/Taipei）**：`[TBD]` 決策建議見 [`docs/governance/TBD-RESOLUTION-PROPOSALS.md`](governance/TBD-RESOLUTION-PROPOSALS.md)；富邦 paper 實測見 [`docs/testing/fubon-paper-evidence.md`](testing/fubon-paper-evidence.md)。
- **2026-12-24（Asia/Taipei）**：ADR-008、REQ-012 核准全商品看盤與本機 parquet。REQ-013 證券／選擇權下單仍為 Proposed。

## 建議實作順序

REQ-000 → REQ-002 → REQ-003 → REQ-004 → REQ-001 → REQ-005 → REQ-006（REQ-007～011、integration 與 Execution／Backtest 並行補測試）
