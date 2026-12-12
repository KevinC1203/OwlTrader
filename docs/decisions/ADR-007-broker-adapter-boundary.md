# ADR-007 Broker adapter 與核心邊界
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
券商／行情 SDK 在 I/O 執行緒回呼，協定與核心領域模型不同。Nautilus 將 **DataClient / ExecutionClient** 置於核心外，僅以事件進入 kernel；**Cache** 由核心擁有，adapter 不直接改動權威狀態。

## 決定
- Adapter **僅**負責協定轉換、能力宣告，並將正規化消息 `Post` 至 Trading Core ingress（ADR-002）。**不得**直接 mutate `TradingCache` 或 `MarketDataCache`。
- Adapter 可讀核心提供的**唯讀快照**（未來 `IReadOnlyTradingView` 等）；快照與 callback 時序**不保證**一致（callback 執行緒可能看到較新或較舊快照）。策略與 adapter 皆不得假設跨執行緒與核心 cache 即時一致。
- 多 `clientId`／多連線路由由設定與 `IDataClient`／`IExecutionClient` 實作負責；契約見 `docs/INTERFACES.md`。
- 實盤啟動前：商品與契約須 `verified = true`（REQ-000）；各 vendor integration 須完成文件化對照與核對閘門（`docs/integrations/`、`integration.<vendor>.verified` 設定，隨多券商 REQ 落地）。
- 不支援之委託語意（如 `reduce_only` 於台灣期貨 MVP）：**Reject** 並附理由，不得靜默丟棄或改寫為其他單（對照 Nautilus execution contract）。

## 未採用方案
在 SDK callback 內直接呼叫 `ExecutionEngine` 或改訂單狀態。Adapter 寫入共享 cache 後再 publish（無單一核心寫入者）。

## 代價與重新檢討條件
唯讀快照增加 API 表面；新增第二券商時須重跑契約測試。高頻多源合併時重新檢討快照頻率與一致性模型。

## 關聯
- 相關 ADR：[ADR-002](ADR-002-event-loop.md)、[ADR-008](ADR-008-execution-reconciliation.md)
- 相關 REQ：[REQ-000](../requirements/REQ-000-instrument-spec.md)、[REQ-002](../requirements/REQ-002-order-management.md) §4
- 規格：`docs/INTERFACES.md`
- Nautilus 對照：[adapters](https://github.com/nautechsystems/nautilus_trader/blob/develop/docs/concepts/adapters.md)