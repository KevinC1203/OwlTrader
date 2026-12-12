# ADR-002 單一 Trading Core Thread 與 Channel
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
SDK callback 來自其他執行緒，委託與部位狀態不可競爭。  
對照 Nautilus：async producers → channel → **單一核心執行緒** 上的 MessageBus 分派。

## 決定
核心狀態僅由單一消費者修改。外部事件寫入 `System.Threading.Channels`，經 `TradingCoreEventLoop.Post` 進入核心。

核心內**禁止阻塞 I/O**；券商 API 由外部工作者（如 `ExecutionIoWorker`）執行，結果以 ingress 事件送回。Outbound 委託經 `IOutboundExecutionSink`，不得在核心執行緒上等待網路。

Handler 處理期間若再 `Post`（巢狀 ingress），必須能被 `FlushAsync` 與優雅停機排空；以 in-flight 計數（非僅佇列深度）判定是否仍有待處理訊息。

回報不得丟棄；監控佇列深度與延遲，超過 `runtime.coreQueueLatencyWarnMs`（啟動必填，見 `docs/config/templates/runtime.json`）時告警。

`TradingCache`／`MarketDataCache` 由核心執行緒上的 handler **獨占寫入**；adapter 不得直接 mutate cache（細節見 ADR-007）。

## 未採用方案
多執行緒加鎖：順序不可重現。直接在 callback 處理：重入與阻塞風險。Adapter 直接改 cache：違反 Nautilus 式「核心擁有權」。

## 代價與重新檢討條件
策略運算過久會延遲回報。佇列延遲超過設定閾值時告警並重新檢討架構。

## 關聯
- 相關 ADR：[ADR-001](ADR-001-single-process.md)、[ADR-005](ADR-005-time-and-ordering.md)、[ADR-007](ADR-007-broker-adapter-boundary.md)
- 相關 REQ：[REQ-002](../requirements/REQ-002-order-management.md) §4.1
- 實作：`TradingCoreEventLoop`、`TradingKernel`
- Nautilus 對照：[architecture — event-driven core](https://github.com/nautechsystems/nautilus_trader/blob/develop/docs/concepts/architecture.md)