# ADR-004 連續月不做價格還原
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
還原後價格不是實際可成交價。Nautilus 支援多種 continuous 拼接策略；本專案 MVP 刻意採 **unadjusted** 連續序列。

## 決定
保存各月原始價格，連續月僅串接並記錄換月點。券商或資料商之 `1!` 等連續代號**不得**作為權威成交價來源（REQ-006）。下單仍對應實際到期契約。

## 未採用方案
差額或比例還原：歷史價隨換月改變，影響重現與停損價位。

## 代價與重新檢討條件
換月跳空可能造成假訊號。長週期指標受影響時，另立 ADR 評估僅供訊號的還原序列。

## 關聯
- 相關 ADR：[ADR-009](ADR-009-trading-calendar.md)（換月與交易日）
- 相關 REQ：[REQ-006](../requirements/REQ-006-futures-rollover.md)
- Nautilus 對照：continuous instruments（本專案不採 back-adjust）