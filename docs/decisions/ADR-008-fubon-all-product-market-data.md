# ADR-008 富邦全商品行情與本機 Parquet
狀態：Accepted（已核准 2026-12-24 Asia/Taipei）

## 背景

Desktop 商品頁需要從富邦列出期貨、選擇權與證券，把即時報價畫上圖，並把 Tick、1 分 K、日 K 存成本機 parquet。既有 REQ-001 與 `fubon-market-data.md` 以期貨 WebSocket 為準。交易範圍仍由 README／REQ-002 鎖在台灣期貨單式；證券與選擇權下單規則尚未定義。

## 決定

1. **行情範圍**：看盤與本機 catalog 可涵蓋富邦期貨、選擇權、證券。商品代號來自富邦 `products`／`tickers` 與本機 overlay／catalog，程式不寫死可交易清單。
2. **交易範圍不變**：Live 下單仍只允許已核准的台灣期貨單式（REQ-002）。證券與選擇權委託在 REQ-013 核准前一律 Denied。
3. **看盤連線與 Live 分離**：只看盤時可登入行情、訂閱與回補，不啟動 Trading Core、不跑對帳、不送單。
4. **本機儲存**：Tick、1m、1d 寫入既有 parquet 路徑。回補與即時落地使用 merge／去重／排序後重寫；CSV 匯入仍可整檔覆寫。
5. **富邦限制**：沒有歷史逐筆；Tick 只能回補最近一個交易日並之後累積。連續月 `1!`／`2!`／`3!` 只供圖表，不得寫入回測權威 catalog。
6. **分層**：Desktop／Charts 不呼叫 Fubon SDK。REST／WebSocket 只在 `QuantTrading.Adapters.Fubon`；Application 負責目錄、回補、看盤 session。

## 未採用方案

- 看盤必須先啟動 Live：會把行情綁上交易閘與對帳，超出看盤需求。
- 回補直接呼叫既有整檔 `WriteBarsAsync`：會蓋掉區間外舊資料。
- 在核准前實作證券／選擇權下單：交易行為未定義。

## 代價與重新檢討條件

- Tick 歷史只能從啟用當日開始累積。
- 證券 1 分 K 量為張、日 K 量為股，catalog 保存富邦原始單位，不在寫入時換算。
- 若 REQ-013 核准證券／選擇權交易，需另補 adapter 下單路徑與風控，不在本 ADR 授權。

## 關聯

- ADR-002、ADR-003、ADR-004
- REQ-001、REQ-006、REQ-012、REQ-013
- [`docs/integrations/fubon-market-data.md`](../integrations/fubon-market-data.md)
