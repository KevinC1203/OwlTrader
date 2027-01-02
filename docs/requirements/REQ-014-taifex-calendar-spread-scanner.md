# REQ-014 多標的即時掃描策略與期交所跨月價差委託
狀態：Proposed（待核准；於 ADR-009 轉為 Accepted 且本文件轉為 Approved 前，實盤跨月價差委託必須維持預設關閉 `EnableLiveCalendarSpreadOrders = false`）
通用規則：依 docs/README.md

## 0. 給 AI 的規則

1. 本文件未定義的交易行為，停止實作並提問，不可自行假設。
2. 標示 `[TBD]` 的項目未解決前，不得寫入預設值；缺少必要設定則拒絕啟動。
3. 不得為了讓測試通過而刪除測試、跳過測試或放寬驗收標準／預期值。
4. 每個測試名稱必須包含對應之 AC 編號，例如 `REQ014_AC01_...`～`REQ014_AC10_...`。
5. 在 `ADR-009` 尚未核准為 `Accepted` 且本文件尚未核准為 `Approved` 前，實盤跨月價差下單必須受 `EnableLiveCalendarSpreadOrders == false` 閘門阻擋；不得繞過該旗標送出實盤價差單。

## 1. 範圍與邊界

### 1.1 本需求涵蓋
- 統一策略平台 `StrategyKind`（`ChartBar` 與 `MultiSymbolScanner`）及共用 Roslyn 熱重載與策略目錄。
- `ScannerStrategyBase` 多標的事件驅動策略介面（`OnQuote`、`OnTrade`、`OnOrderEvent`、`OnTimer`、策略自訂監控欄位）。
- Broker-neutral 網域擴充：`QuoteTick` 五檔深度（`OrderBookLevel`）、`OrderRequest`／`Order` 第二腳位（`OrderSpreadLeg`）與 `CalendarSpreadSymbol` 近遠月驗證。
- 富邦多 WebSocket 分片池（`FubonNeoWebSocketPool`）與期交所原生跨月價差委託編碼（`FubonNeoOrderCodec`）。
- 掃描策略執行服務（`ScannerStrategyLiveService`）、即時報價本地模擬撮合器（`ScannerSimulatedMatcher`）、單策略異常隔離、Kill Switch 與單策略全平（flatten）。
- 桌面「策略中心」工作區（標的池容量試算器、節流 SSE 投影、虛擬捲動 500+ 列即時總表與按需五檔詳情抽屜）。

### 1.2 不含項目
- 多標的歷史五檔盤口回測與參數最佳化。
- 合成雙腳（分別下近月與遠月單式）或跛腳追價引擎。
- 選擇權組合單與證券下單（證券／選擇權委託仍由 `REQ-013` 封鎖）。
- 重構或變更既有 `StrategyBase`、`ChartStrategyLiveService`、K 棒回測與「圖表」頁 MultiCharts 工作流程。

## 2. 網域模型與策略平台規格

1. **五檔盤口與跨月價差網域型別（`QuantTrading.Domain`）**：
   - `QuoteTick` 支援可選 `Bids`／`Asks`（最多五檔 `OrderBookLevel(Price, Quantity)`），既有建構方式與欄位維持相容。
   - `OrderRequest` 與 `Order` 支援可選 `SecondLeg`（`OrderSpreadLeg(InstrumentId, OrderSide)`）與 `IsSpreadOrder`。
   - `CalendarSpreadSymbol` 驗證近月合約到期嚴格早於遠月合約到期（`NearExpiry < FarExpiry`）；若順序顛倒或同月則拒絕。
   - `OrderRequestValidation` 於 `IsSpreadOrder == true` 時允許 `LimitPrice <= 0`（含負數與零價差）；單式委託之所有既有檢查（含正價格限制）維持不變。
   - 所有價格、數量、費用與損益嚴格使用 `decimal` 與網域值型別（`ADR-003`）。

2. **`StrategyKind` 與 Roslyn 熱重載（`QuantTrading.Strategy`）**：
   - `StrategyKind` 區分 `ChartBar`（`StrategyBase`）與 `MultiSymbolScanner`（`ScannerStrategyBase`）。
   - `RoslynStrategyLoader` 與 `StrategyCatalog` 同時掃描、編譯、熱重載兩類策略腳本，既有 `ChartBar` 建立與執行流程不受影響。
   - `ScannerStrategyBase` 透過 `IScannerStrategyContext` 存取標的池、最新報價／成交、部位、有效掛單、下單／刪單、自訂列狀態與日誌，且不參考任何券商 SDK。

## 3. 富邦行情分片池與原生跨月價差委託

1. **多 WebSocket 分片池（`FubonNeoWebSocketPool`）**：
   - 於單一登入會話下管理最多 `7` 條 WebSocket 連線。
   - 單一分片訂閱數以 `symbol × channel` 嚴格計數，上限 `300`（不得超限）。
   - 斷線時採用指數退避重連（1s→2s→4s→8s，上限 30s），並具備盤中存活看門狗（watchdog）。
   - 對外回報每條分片健康狀態（連線狀態、訂閱數、最後訊息時間、重連次數）。
   - 所有行情 callback 僅正規化並寫入核心 ingress channel，不直接異動核心狀態（`ADR-002`）。

2. **原生跨月價差委託編碼與實盤閘門（`FubonNeoOrderCodec`）**：
   - 對應富邦 `FutOptOrder` 時，強制 leg 1（主腳）＝近月合約、leg 2（`symbol2`／`buySell2`）＝遠月合約；違反 `NearExpiry < FarExpiry` 於送出前拒絕。
   - 限價編碼完整保留 `0` 與負數價差（例如 `"-12"`、`"0"`、`"5.5"`）。
   - 僅允許 `ROD` 與 `IOC` 有效期；其餘不支援之組合於送出前拒絕。
   - 當 `EnableLiveCalendarSpreadOrders == false` 時，任何實盤（`live`）跨月價差委託一律於送出前拒絕，不得呼叫券商下單 API。

## 4. 模擬撮合、核心執行與風險隔離

1. **即時報價模擬撮合（`ScannerSimulatedMatcher`）**：
   - 在 `sim` 模式下接收即時五檔／最優價報價，不送單至券商。
   - 支援 `IOC`（立即對對手盤最優價撮合，未成部分取消）與掛單 `ROD`（條件觸及對手盤最優價時成交）跨月價差限價單，正確處理負數與零價差。
   - 所有部位、成交均價、已實現／未實現損益計算一律使用 `decimal`。

2. **例外隔離與風控閘門**：
   - 任一 Roslyn 掃描策略於 `OnQuote`、`OnTrade`、`OnOrderEvent`、`OnTimer` 等回呼拋出未處理例外時，僅標記該策略實例異常並隔離停用，不得導致 Trading Core 或任何線圖策略崩潰。
   - 全域 Kill Switch 與單策略全平（flatten）動作必須取消該掃描策略所有有效掛單，並阻擋後續新單送出。
   - 實盤下單一律經由共享 `TradingKernel`、`RiskEngine`、多帳號 `AccountId` 路由與 `TradingCalendar`。

## 5. 標的池與策略中心 UI 規格

1. **標的池容量試算**：
   - 標的池選擇器（Universe Picker）在啟動前即精確計算 `symbols × channels` 總訂閱數與所需 WebSocket 分片數（依每分片上限 300、最多 7 條連線），超限時明確標示並阻擋啟動。
2. **節流 SSE 投影與虛擬捲動表格**：
   - 後端以節流間隔（預設 250ms–500ms）透過 SSE 推送聚合更新，五檔深度與單檔委託／日誌僅於使用者點選該列時按需查詢。
   - 前端「策略中心」表格採用虛擬捲動（僅渲染可視列＋緩衝列），在 500+ 列即時更新下維持固定 DOM 節點上限，不產生無界 DOM 成長。
3. **既有圖表流程零回歸**：
   - 既有 `ChartStrategyLiveService`、`StrategyBase` 與「圖表」頁行為維持 100% 不變。

## 6. 核准前實盤閘門與未決事項（`[TBD]`）

在以下項目經實測確認且 `ADR-009`（Accepted）與本文件（Approved）核准前，生產環境不得將 `EnableLiveCalendarSpreadOrders` 設為 `true`：

- `[TBD]` 富邦測試／實盤環境對 `FutOptOrder` 雙腳跨月價差委託之 `OnFutoptOrder`／`OnFutoptFilled` 回報欄位（`symbolLeg2`、`expiryDateLeg2`、`buySellLeg2`）與拒絕訊息碼（含 `[8481722]`）實測驗證清單。
- `[TBD]` 實盤跨月價差委託之預設策略風控上限（單策略最大有效掛單數、最大淨口數、每秒下單上限、單日最大虧損門檻）。
- `[TBD]` 實盤跨月價差於對帳（`GetOrderResults`／`FilledHistory`）中雙腳成交拆帳與未平倉部位對應規則。

## 7. 驗收標準（Acceptance Criteria）

| AC ID | 情境與條件 | 預期結果 |
| --- | --- | --- |
| `REQ014_AC01` | 建立原生跨月價差領域物件與委託驗證 | 原生跨月價差網域模型強制 `NearExpiry < FarExpiry`，並允許 `<= 0` 之價差限價；單式委託既有驗證行為維持不變。 |
| `REQ014_AC02` | `StrategyKind` 與 Roslyn 熱重載同時載入兩類策略 | `StrategyKind` 與 Roslyn 熱重載可同時載入 `ChartBar` 與 `MultiSymbolScanner` 腳本，且不破壞既有線圖策略。 |
| `REQ014_AC03` | 富邦 `FutOptOrder` 跨月價差編碼與實盤閘門檢查 | 編碼強制 leg 1 = 近月、leg 2 = 遠月，完整保留 `0` 與負數價格，僅允許 `ROD`/`IOC`；當 `EnableLiveCalendarSpreadOrders == false` 時拒絕實盤送單。 |
| `REQ014_AC04` | `FubonNeoWebSocketPool` 分片、重連與健康回報 | 依 `symbol × channel ≤ 300` 分配至最多 `7` 條連線，具備指數退避重連與分片健康狀態回報。 |
| `REQ014_AC05` | `ScannerSimulatedMatcher` 即時盤口模擬撮合 | 針對即時最優買賣盤（含負數與零價差）正確撮合 `IOC` 與掛單 `ROD` 價差委託，並全程以 `decimal` 進行帳務計算。 |
| `REQ014_AC06` | Roslyn 掃描策略回呼拋出例外 | 單策略例外隔離機制攔截並隔離異常掃描腳本，不導致 Trading Core 或任何線圖策略崩潰。 |
| `REQ014_AC07` | 觸發全域 Kill Switch 或單策略全平（flatten） | 取消所有有效掃描委託並阻擋後續新單送出。 |
| `REQ014_AC08` | 500+ 列即時更新之 SSE 投影與虛擬捲動 UI | 節流 SSE 投影與虛擬捲動表格順暢渲染 500+ 列，且不產生無界 DOM 成長。 |
| `REQ014_AC09` | 標的池選擇器（Universe Picker）啟動前容量計算 | 啟動前精確計算 `symbols × channels` 總訂閱數與所需 WebSocket 分片數。 |
| `REQ014_AC10` | 既有線圖策略回歸驗證 | 既有 `ChartStrategyLiveService`、`StrategyBase` 與「圖表」頁行為維持 100% 完整不變。 |
