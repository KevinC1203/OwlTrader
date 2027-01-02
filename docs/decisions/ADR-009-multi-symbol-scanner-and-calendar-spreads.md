# ADR-009 多標的即時掃描策略與期交所跨月價差委託
狀態：Proposed（待核准）

## 背景

OwlTrader 既有策略架構（`StrategyBase`、`ChartStrategyLiveService` 與桌面「圖表」頁側欄）採 MultiCharts 單商品線圖模型，以單一主圖標的（`Data1`）搭配選用參考 K 棒序列（`Data2`/`Data3`）與單一虛擬淨部位為中心，適用於 K 棒回測、參數最佳化與單標的即時執行。

然而，台灣期貨交易所（TAIFEX）掛牌之跨月價差合約數量達數百檔，使用者需要同時監控數百檔跨月價差之即時五檔盤口（`books`）與逐筆成交（`trades`），並在條件符合時自動送出期交所原生跨月價差委託。此需求面臨三項限制：

1. **不得破壞既有單商品線圖策略工作流**：`StrategyBase`、`ChartStrategyLiveService`、K 棒回測與「圖表」頁須維持 100% 不變。
2. **富邦新一代 API 連線與下單限制**：單一 WebSocket 連線訂閱上限為 300 頻道（`symbol × channel`），且原生跨月價差委託（`FutOptOrder` 雙腳）強制要求近月在前、遠月在後（否則回報錯誤 `[8481722]`）並可能出現 `0` 或負數價差限價。
3. **治理與規格閘門**：現行 `REQ-002` v0.2 明確排除價差／組合單；在人工核准本 ADR 與 `REQ-014` 之前，不得開啟實盤原生跨月價差下單，但應允許先以即時報價搭配本地模擬撮合（`sim`）驗證策略。

## 決定

1. **統一策略平台與並行 `StrategyKind` 路由**：
   - 於 `QuantTrading.Strategy` 引入 `StrategyKind` 列舉（`ChartBar = 0`、`MultiSymbolScanner = 1`，保留未來擴充其他非線圖策略型態之空間）。
   - 既有 `StrategyBase`（`ChartBar`）、`ChartStrategyLiveService` 與「圖表」頁保持不動。
   - 新增並行基類 `ScannerStrategyBase`（`MultiSymbolScanner`），提供 `OnQuote`、`OnTrade`、`OnOrderEvent`、`OnTimer` 事件回呼與策略自訂欄位宣告（`DeclareColumns`／`ScannerColumnDefinition`），並共用 `RoslynStrategyLoader` 與 `StrategyCatalog` 進行熱重載與目錄管理。
   - 新增並行執行服務 `ScannerStrategyLiveService` 與獨立桌面分頁「策略中心」，支援模擬（`sim`）與實盤（`live`）模式切換。

2. **Broker-Neutral 網域模型擴充（`QuantTrading.Domain`）**：
   - `QuoteTick` 新增可選五檔深度屬性（`Bids`、`Asks`，型別 `IReadOnlyList<OrderBookLevel>?`），維持既有呼叫端完全相容。
   - `OrderRequest` 與 `Order` 新增可選第二腳位 `SecondLeg`（`OrderSpreadLeg`）及 `IsSpreadOrder` 屬性，並以 `CalendarSpreadSymbol` 驗證近月到期嚴格早於遠月到期（`NearExpiry < FarExpiry`）。
   - `OrderRequestValidation` 僅在 `IsSpreadOrder == true` 時允許 `LimitPrice <= 0`；單式委託之所有既有驗證規則不變。所有價格、數量、費用與損益一律使用 `decimal` 與網域值型別（ADR-003）。
   - `QuantTrading.Domain` 與 `QuantTrading.Strategy` 維持零券商 SDK 參考。

3. **多 WebSocket 分片池（`FubonNeoWebSocketPool`）**：
   - 於 `QuantTrading.Adapters.Fubon` 實作內部 WebSocket 分片池，於單一登入會話下管理最多 `7` 條連線，每條分片嚴格限制 `symbol × channel ≤ 300`（例如 150 檔標的同時訂閱五檔與逐筆即為 300 頻道）。
   - 具備指數退避重連（1s、2s、4s、8s，上限 30s，避免短時間頻繁重連遭券商封鎖）、盤中存活看門狗（watchdog）與分片健康狀態回報（`GetPoolHealth`）。
   - 所有 WebSocket callback 僅做資料正規化並投遞至 Trading Core ingress channel，禁止直接修改核心狀態（ADR-002）。

4. **原生跨月價差委託與實盤核准閘門**：
   - 僅支援期交所掛牌之原生跨月價差委託，不實作合成雙腳逐腳追價。
   - `FubonNeoOrderCodec` 編碼跨月價差單時強制檢查 leg 1＝近月、leg 2＝遠月，保留 `0` 與負數價差限價字串，並僅允許 `ROD`／`IOC`。
   - 實盤跨月價差下單受明確組態旗標 `EnableLiveCalendarSpreadOrders`（預設 `false`）控管；在本 ADR 轉為 `Accepted` 且 `REQ-014` 轉為 `Approved` 並由人工明確開啟前，所有 Live 跨月價差委託一律在送出前拒絕（`Denied`），不呼叫券商下單 API。
   - 模擬模式（`sim`）透過即時行情與本地 `ScannerSimulatedMatcher`（以 `decimal` 處理 `IOC` 與掛單 `ROD`、含 `<= 0` 價格撮合）運作，不送單至券商。

5. **共享 Trading Core、風險隔離與 UI 節流投影**：
   - 掃描策略之實盤下單一律經由共享單一執行緒 `TradingKernel`（`RiskEngine`、`ExecutionEngine`、`Portfolio`、`TradingCalendar`、多帳號 `AccountId` 路由與全域 Kill Switch），另提供單策略全平（flatten）與單策略例外隔離，避免異常 Roslyn 腳本影響核心或既有線圖策略。
   - 掃描策略組態儲存於既有桌面設定目錄下之獨立 JSON 檔（`scanner-strategies.json`），不異動 SQLite 事件日誌 schema（ADR-006），亦不新增或升級 NuGet／npm 套件。
   - UI 透過節流 SSE 投影（預設 250ms–500ms）搭配虛擬捲動表格渲染 500+ 列標的，五檔盤口與明細採點選單一標的時按需查詢，避免高頻 DOM 膨脹與序列化瓶頸。

## 未採用方案

- **方案 B（價差專用獨立模組與分頁）**：建立專用 `SpreadScannerService`、`/api/spread/*` 與寫死欄位的跨月價差 UI 表格。雖然初期實作略快，但未來加入配對交易、選擇權掃描或跨資產輪動等其他多標的策略時，將被迫重複開發執行服務、API 與 UI 介面。
- **方案 C（直接擴充 `StrategyBase` 與圖表側欄支援 N 個標的）**：強行將以 `Data1` 為核心的 `StrategyBase` 與 `ChartLiveStrategyRunner` 改造成管理 500 檔標的並於側欄彈窗顯示。此做法對既有 K 棒回測、最佳化與虛擬部位邏輯造成極高回歸風險，且在線圖頁面管理數百檔合約之操作體驗不佳。
- **合成雙腳下單（自行拆分近月與遠月單式委託）**：會引入嚴重的跛腳風險（legging risk）與追價補單狀態機複雜度，不符合原生期交所跨月價差撮合需求。

## 代價與重新檢討條件

- **架構抽象成本**：引入 `StrategyKind`、並行執行服務與策略宣告式自訂欄位，前期程式碼與介面設計較單一專用模組略多。
- **無歷史多標的盤口回測**：本設計僅支援多標的即時報價模擬（`sim`）與實盤（`live`），不包含歷史多標的五檔盤口回測與參數最佳化；若未來有歷史盤口回測需求，需另案設計盤口儲存格式與回放引擎。
- **WebSocket 訂閱容量上限**：單一富邦會話受限於 `7 條連線 × 300 訂閱 = 2,100 頻道`（同時訂閱五檔＋逐筆約 1,050 檔標的）；若未來標的池超過此上限，應重新檢討多會話分流或低頻快照輪詢混合機制。
- **範圍擴張觸發條件**：若未來需開放選擇權組合單、證券掃描實盤下單（受 `REQ-013` 控管）、合成雙腳交易或異動 SQLite persistence schema（ADR-006），須另立 ADR 重新評估。
- **效能瓶頸觸發條件**：若未來數百至數千檔高頻 tick 導致單執行緒 Trading Core 處理延遲超出門檻，應重新檢討 ADR-001／ADR-002 單核心吞吐邊界或策略計算卸載策略。

## 關聯
- 相關 ADR：[ADR-001](ADR-001-single-process.md)、[ADR-002](ADR-002-event-loop.md)、[ADR-003](ADR-003-decimal-arithmetic.md)、[ADR-006](ADR-006-persistence-recovery.md)、[ADR-007](ADR-007-multi-account-broker-routing.md)、[ADR-008](ADR-008-fubon-all-product-market-data.md)
- 相關 REQ / 規格：[REQ-014](../requirements/REQ-014-taifex-calendar-spread-scanner.md)、[REQ-002](../requirements/REQ-002-order-management.md)、[REQ-004](../requirements/REQ-004-risk-management.md)、[REQ-007](../requirements/REQ-007-adr-process.md)、[REQ-011](../requirements/REQ-011-broker-adapters.md)、[REQ-012](../requirements/REQ-012-instrument-directory-catalog.md)、[REQ-013](../requirements/REQ-013-stock-option-orders.md)、[設計規格](../superpowers/specs/2027-01-01-multi-symbol-scanner-spread-design.md)
