# 富邦證券行情整合（Fubon Stock Market Data）

狀態：**Approved v0.1**（看盤與 catalog；不含下單）  
核心規則：[REQ-012](../requirements/REQ-012-instrument-directory-catalog.md)  
對應專案：`QuantTrading.Adapters.Fubon`

## 1. REST

- 商品列表：`stock.intraday.tickers`，`type=Equity`，`exchange=TWSE` 與 `TPEx` 分開查。
- 歷史 K：`stock.historical.candles`（SDK 型別為 `History.Candles`）。`timeframe=1` 為分 K，`D` 為日 K。單次區間 < 1 年。
- 當日 K：`stock.intraday.candles`。
- 當日逐筆：`stock.intraday.trades`，`limit` 最多 500，翻頁直到不足 500。
- `serial=99999999` 為 14:30 盤後定價，不寫入盤中 tick／1 分 K。
- 查無資料回 404，不當成空陣列成功。

## 2. WebSocket

- `init_realtime` 使用 Normal。
- 證券走 Stock WS `trades`。
- 時間欄位為 Unix 微秒。

## 3. 成交量單位

- 整股日 K `volume` 為股。
- 分 K 與日內 `volume` 為張。
- Catalog 保存富邦原始單位，不在寫入時換算。

## 4. VALIDATION

- VALIDATION: TWSE／TPEx tickers 抽樣代號與名稱。
- VALIDATION: 日 K 與 1 分 K 時間戳轉成 `open` 慣例。
- VALIDATION: `serial=99999999` 列已排除。
