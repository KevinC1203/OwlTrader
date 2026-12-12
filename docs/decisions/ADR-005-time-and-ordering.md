# ADR-005 時間與事件排序
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
回測需可重現，實盤事件可能亂序。Nautilus 區分 event time 與 processing order；實盤不以 exchange timestamp 重排以免額外延遲。

## 決定
核心只讀注入的 `IClock`。時間存 UTC，時段判斷用 `Asia/Taipei`。進入核心時賦予遞增 `SequenceNumber`，依序號處理與重播（`EVENT_SPECIFICATION.md` §2、INV-DET-1）。**不依交易所時間重排**實盤 ingress。

回測同一模擬時刻的 **tie-break**（固定順序，與 `BacktestEngine` 貼文一致）：
1. `AdvanceCoreTimeCommand`（推進核心時鐘）
2. `BacktestMatchBarIngress`（撮合／委託相關）
3. `BarClosed` 行情事件
4. 策略 handler（訂閱於前述事件之後執行）

## 未採用方案
直接用系統時間：無法重現。依交易所時間重排：需等待且增加延遲。

## 代價與重新檢討條件
接入第二個行情源時重新檢討多源合併與序號規則。

## 關聯
- 相關 ADR：[ADR-002](ADR-002-event-loop.md)、[ADR-009](ADR-009-trading-calendar.md)
- 相關 REQ：[REQ-005](../requirements/REQ-005-backtesting.md)、[REQ-001](../requirements/REQ-001-market-data.md)（`runtime.barTimestampConvention`）
- 規格：`docs/EVENT_SPECIFICATION.md`
- Nautilus 對照：clock injection、deterministic backtest ordering