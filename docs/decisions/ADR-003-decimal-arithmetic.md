# ADR-003 金額與價格使用 decimal
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
二進位浮點會產生比較與累加誤差。  
對照 Nautilus `model` 層以精確型別表達價格／數量語意（非在會計邊界使用原生浮點）。

## 決定
價格、金額、費稅用 `decimal`，口數用 `int`。API 的 `double` 在 Adapter 邊界轉換並依最小升降單位驗證（`InstrumentPriceRules`、REQ-000 `TickTable`）。指標統計可用 `double`，產生委託價前轉回並對齊 Tick。

## 未採用方案
全用 double：誤差風險。整數 Tick：各商品換算較複雜。

## 代價與重新檢討條件
運算較慢；量測顯示為瓶頸時重新檢討。

## 關聯
- 相關 ADR：[ADR-007](ADR-007-broker-adapter-boundary.md)（adapter 邊界轉換）
- 相關 REQ：[REQ-000](../requirements/REQ-000-instrument-spec.md)、[REQ-003](../requirements/REQ-003-position-management.md)
- 實作：`QuantTrading.Domain`（`InstrumentPriceRules` 等）
- Nautilus 對照：financial model precision in `nautilus_model`