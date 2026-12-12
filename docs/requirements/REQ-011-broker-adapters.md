# REQ-011 券商整合（Broker Adapters）

狀態：**Approved v1.0**（可據以實作 adapter 與 Live/Simulation 組裝）  
通用規則：依 [`docs/README.md`](../README.md)  
架構：依 [`docs/ARCHITECTURE.md`](../ARCHITECTURE.md) §4、`docs/INTERFACES.md`

## 1. 目的

定義 **broker-neutral** 的 adapter 契約：行情與執行 I/O 在 adapter 專案內完成協定轉換，權威狀態僅能透過 `ICoreEventLoop.Post` 進入 Trading Core（對齊 Nautilus「adapter 在核心邊界外、以事件餵入引擎」模型）。

本版產品範圍為台灣期貨單式契約；**單一 process 內可並行多個 `AccountId`**（見 ADR-007），每帳綁定一組 `executionClientId`／`dataClientId`。**券商可替換**；第一個參考整合為富邦（見 [`docs/integrations/`](../integrations/README.md)）。

## 2. 專案與依賴

| 專案 | 角色 |
|---|---|
| `QuantTrading.Abstractions` | `IDataClient`、`IExecutionClient`、ingress 型別契約 |
| `QuantTrading.Adapters.*` | 各券商實作；**可選**引用 vendor SDK |
| `QuantTrading.Core` | `ExecutionIoWorker` 呼叫 outbound client；**不得**引用 `Adapters.*` |
| `QuantTrading.Live` / `Application` | 依設定註冊一組或多組 `clientId` → adapter 實例 |

新增券商時僅新增 `QuantTrading.Adapters.<Vendor>` 與對應 integration 文件，不得修改 Domain／狀態機語意。

## 3. 執行緒與 I/O 規則

1. Vendor callback、WebSocket、HTTP **不得**直接呼叫 `ExecutionEngine`、`PortfolioEngine`、或變更快取。
2. Callback 僅轉換為 `IExecutionIngressEvent`（或行情 `MarketDataEvent`）並 `Post` 至核心；或送入 outbound worker 使用的 channel。
3. `SubmitOrderAsync` / `CancelOrderAsync` 等 outbound 由 `ExecutionIoWorker` 在背景執行緒呼叫；逾時與未知結果依 REQ-002 §5 與 `docs/integrations/` 對帳政策處理。
4. `double` 僅允許在 adapter 邊界接收 vendor 數值，轉入 Domain 前須為 `decimal`（ADR-003）。

## 4. Ingress 對照（執行）

Adapter 必須將 vendor 回報對應至以下 ingress（見 `QuantTrading.Domain` / `EVENT_SPECIFICATION.md`）：

| Ingress | 用途 |
|---|---|
| `BrokerOrderAcceptedIngress` | 委託已受理 |
| `BrokerOrderRejectedIngress` | 委託被拒絕 |
| `BrokerCancelSucceededIngress` | 刪單成功 |
| `BrokerCancelFailedIngress` | 刪單失敗（可觸發進一步對帳） |
| `BrokerFillReceivedIngress` | 成交明細（唯一改變 `FilledQty`／部位的來源） |

狀態機轉換由 `ExecutionEngine` 在核心執行緒處理；adapter **不得**自行套用狀態表。

### 4.1 狀態與訊息映射義務

委託狀態與拒絕原因以券商 API 回應為準（REQ-002 §3.0）。Adapter 職責：

1. 將 callback、同步 API 回應、對帳查詢結果對照 **integration 文件**（`status` 表與 `errorMessage` 表）後 `Post` 對應 ingress。
2. **不得** `Post(BrokerOrderRejectedIngress)`，除非 integration 已文件化該 `status` 或 `errorMessage` 語意為「委託未受理／拒絕」。
3. 未映射之 `status`、未列於 integration §6 之 `errorMessage`、或 outbound 無有效回應 → 觸發 **Unknown** 路徑（對帳）；不得為求終態而猜測 Rejected。
4. 設定檔 `rejectMessages.confirmed[]`（若載入）僅得鏡射 integration 已核准條目，不得新增未在券商 API 實測出現過的字串。

## 5. Capability 矩陣

每個 `IExecutionClient` / `IDataClient` 實作須在啟動時提供 **capability 宣告**（設定或型別附屬 metadata），至少包含：

| 欄位 | 說明 |
|---|---|
| `clientId` | 執行環境內唯一識別，供多券商並存時路由 |
| `venue` | 邏輯交易所／上手標識 |
| `supportsMarginQuery` | 是否實作 `QueryAccountAsync` 保證金語意 |
| `supportsSequenceGapDetection` | 行情是否可偵測 serial 缺口並發系統事件 |
| `filledHistoryMaxDays` | 可查詢成交歷史天數上限（對帳窗口，見設定範本） |
| `reportedRateLimits` | vendor 公布之速率限制，供本地 token bucket（REQ-002 §5） |

若 `supportsMarginQuery=false` 且 `risk.marginCheck.enabled=true`，Live **必須拒絕啟動**（REQ-004）。

## 6. 路由

- 每個 `AccountId` 於 `accounts.json` 綁定一個 `executionClientId` 與一個 `dataClientId`（見 ADR-007、`docs/config/templates/`）。
- Live 下單須攜帶 `AccountId`；核心依 catalog 解析 `BrokerClientId` 後路由；未知帳號或路由 → `Denied`，不送券商。
- Simulation / Backtest 使用 `ISimulatedExecutionClient` 或 `BacktestMatchTradeIngress`，不載入 vendor SDK。

## 7. Integration 文件與上線閘

每個參考整合對應 `docs/integrations/<vendor>-*.md`，狀態 **Approved v1.0** 表示文件內 normative 對照表已核准。

**Live 實盤** 額外要求：

- 設定 `integration.<vendor>.verified=true` 僅在該 integration 文件內 **VALIDATION** 檢核表全部勾選後（人工）。
- 與 REQ-000 `verified` 商品規格對稱；任一為 false → 拒絕實盤送單。

## 8. 設定範本

必填鍵（無程式預設值）見：

- [`docs/config/templates/runtime.json`](../config/templates/runtime.json)
- [`docs/config/templates/risk.json`](../config/templates/risk.json)
- [`docs/config/templates/execution-reconciliation.json`](../config/templates/execution-reconciliation.json)

## 9. 驗收標準

| AC | 情境 | 預期 |
|---|---|---|
| 01 | Fixture adapter `Post` fill ingress | 核心執行緒處理；callback 執行緒非核心 |
| 02 | `supportsMarginQuery=false` + margin check enabled | Live 啟動失敗並說明原因 |
| 03 | 重播相同 `FillId` 兩次 | 部位不重複累加（REQ-002） |
| 04 | 新增 `Adapters.Example` 僅實作 ports | Core 專案參考圖不變 |