# ADR-003 金額與價格使用 decimal
狀態：Accepted（已接受，2026-12-12 Asia/Taipei）

## 背景
二進位浮點會產生比較與累加誤差。

## 決定
價格、金額、費稅用 decimal，口數用 int。API 的 double 在 Adapter 邊界轉換並依最小升降單位驗證。指標統計可用 double，產生委託價前轉回並對齊 Tick。

## 未採用方案
全用 double：誤差風險。整數 Tick：各商品換算較複雜。

## 代價與重新檢討條件
運算較慢；量測顯示為瓶頸時重新檢討。
