# ADR-009 權威交易日曆與 SessionEnded
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
台灣期貨日／夜盤歸屬、假日與節次邊界若分散在各模組推算，會造成回測與實盤不一致、`Expired` 與風控截止錯誤。

## 決定
- **唯一**交易日、節次（session）、假日與特殊交易日邏輯位於 `QuantTrading.TradingCalendar` 模組（Accept 後實作）；Risk、DataEngine、Backtest、Adapter **不得**自行推算夜盤歸日或 session 邊界。
- 資料來源：版本化設定（假日表、特殊交易日、TAIFEX 節次定義）；缺資料或版本未載入 → **拒絕啟動**（fail-fast）。
- 節次結束時核心發布 `SessionEnded(session, tradingDate)`（REQ-002 STM-024 等），驅動 `Expired`、當日風控結算等行為。
- 儲存時間戳仍為 UTC（ADR-005）；曆法與 session 判斷使用 `Asia/Taipei`。
- 連續月換月日與 holiday 調整與 ADR-004、REQ-006 協調，由 TradingCalendar 提供查詢 API。

## 未採用方案
各模組內嵌「+8 小時歸日」heuristic。依賴未驗證之第三方行事曆 API 作為唯一來源且無離線備援。

## 代價與重新檢討條件
假日表需人工維護與年度更新。新增交易所或 24h 商品時擴充 session 模型。

## 關聯
- 相關 ADR：[ADR-004](ADR-004-unadjusted-continuous.md)、[ADR-005](ADR-005-time-and-ordering.md)
- 相關 REQ：[REQ-001](../requirements/REQ-001-market-data.md)、[REQ-002](../requirements/REQ-002-order-management.md)（SessionEnded／Expired）
- Nautilus 對照：trading calendar / session 作為資料與執行邊界輸入（實作模組名不同）