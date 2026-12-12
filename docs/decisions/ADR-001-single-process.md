# ADR-001 單一 Process
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
單一使用者、單一帳號，優先求正確與可除錯。  
對照 [Nautilus Trader 架構](https://github.com/nautechsystems/nautilus_trader/blob/develop/docs/concepts/architecture.md) 之 **LiveNode／單一核心行程** 模式（非分散式 HFT）。

## 決定
行情、策略、風控、委託、Adapter 在同一 Process，以介面分層。

## 未採用方案
多 Process／訊息佇列：增加序列化、部分故障與順序問題。

## 代價與重新檢討條件
一處崩潰全部停止，依 ADR-006 復原。需隔離多策略或多帳號時重新檢討。

## 關聯
- 相關 ADR：[ADR-002](ADR-002-event-loop.md)、[ADR-006](ADR-006-persistence-recovery.md)、[ADR-007](ADR-007-broker-adapter-boundary.md)
- 相關 REQ：`docs/ARCHITECTURE.md` §3（模組邊界）
- 實作：`TradingKernel`（`QuantTrading.Core`）
- Nautilus 對照：單一 `NautilusKernel` 行程；adapter I/O 可另執行緒但仍屬同一 process（見 ADR-007）