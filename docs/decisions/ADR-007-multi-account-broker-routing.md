# ADR-007 單核心多帳號與多上手路由
狀態：Accepted（已核准 2026-12-12 Asia/Taipei）

## 背景

REQ-011 定義 broker-neutral adapter 與 `clientId` capability；§6 描述多上手時 outbound 須路由。產品需在同一 **Trading Core** 內支援多個 `AccountId` 並行下單，並可註冊多組 `IExecutionClient` / `IDataClient`（例如富邦 Neo 與測試用 Example adapter）。桌面 UI 需能選帳下單與檢視帳務。

MVP 架構仍為單一 process、單一核心執行緒（ADR-001、ADR-002）；不引入多 process 或多 writer。

## 決定

1. **單一 `TradingKernel`** 持有所有帳號的訂單、部位與帳戶快照；`TradingCache` 以 `AccountId` 分鍵。
2. **帳號綁定**由設定檔 `accounts.json` 宣告：`AccountId` → `executionClientId` / `dataClientId`（見 `docs/config/templates/`）。
3. **Outbound 路由**：Live 模式下 `OrderRequest.AccountId` 必填；核心依 `IAccountBindingCatalog` 解析 `BrokerClientId` 後經 `RoutingExecutionClient` 轉發；未知帳號 → `Denied`，不送券商。刪單時依 `OrderId → BrokerClientId` 路由表（`IOrderExecutionRoutingBook`）轉發。
4. **Inbound**：adapter 產生的 `Fill` / 帳務查詢須帶正確 `AccountId`；核心不猜測上手。
5. **帳務與對帳**：`CompositeBrokerOrderQuery`、`CompositeBrokerPositionQuery`、`CompositeMarginRiskSnapshotProvider` 依 `AccountId` 轉發至對應 adapter 查詢實作。
6. **行情**：Application／Live bootstrap 依帳號綁定的 `dataClientId` 呼叫對應 `IDataClient.SubscribeAsync`；`DataEngine` 合流多來源事件。
7. **Example adapter**（`QuantTrading.Adapters.Example`）用於驗證 REQ-011 AC-04；Core／Domain 專案參考圖不變。
8. **Journal**：維持 ADR-006 現有 schema，不以 `accountId` 分割資料庫（後續若需另開 ADR）。

## 未採用方案

- **每帳號一個 TradingKernel**：增加複雜度與 UI 聚合成本，違背共享核心原則。
- **在 Core 直接引用 `Adapters.*`**：破壞邊界；改由 Live bootstrap 組裝 registry。
- **UI 直接呼叫券商 SDK**：違反桌面與 Application 分層。

## 代價與重新檢討條件

- 單核心多帳號下，任一帳號觸發 halt 可能影響全域策略（現行 kill switch 行為）；若需帳號級隔離，需另規劃 Risk／halt 粒度。
- 多 Fubon session 之資源與連線數需實測；若超出上手限制，改為 session 共用與 callback 多路分發。
- 當並行帳號數或延遲要求接近 HFT，應重新評估 ADR-001 單 process 假設。

## 關聯

- ADR-001、ADR-002、ADR-006
- REQ-011 §5–6、REQ-004（保證金查詢與啟動閘）
- [`docs/config/templates/brokers.json`](../config/templates/brokers.json)、[`accounts.json`](../config/templates/accounts.json)