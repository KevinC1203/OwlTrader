# API Quick Reference

精簡 API 對照。完整參數、所有 endpoint、回傳 schema 請查 llms-full.txt。

## 目錄

- [行情 REST API](#-行情-rest-api)
  - [證券（intraday / snapshot / historical / technical / corporate-actions / ownership）](#證券sdkmarketdatarest_clientstock)
  - [期貨](#期貨sdkmarketdatarest_clientfutopt)
  - [REST 範例（v2.2.6+ Exception 風格）](#rest-範例v226-exception-風格)
- [行情 WebSocket API](#-行情-websocket-api)
- [證券交易](#-證券交易sdkstock)（下單 / 改單 / 刪單 / 帳務）
- [圈存（v2.2.9+）](#-圈存v229)
- [期貨期權交易](#-期貨期權交易sdkfutopt)
- [條件單（簡介）](#-條件單)
- [Callback 註冊（交易事件）](#callback-註冊交易事件)
- [目前沒有提供的資料](#目前沒有提供的資料不要找替代-endpoint)（歷史逐筆、歷史五檔、券商分點、交易日曆、市值）
- [不在 skill 範圍的](#不在-skill-範圍的要查官方文件的)

## 🔵 行情 REST API

> ⏱️ **每分鐘請求上限依群組不同**（官方速率限制頁）：intraday / snapshot 300、historical 60；technical、corporate_actions、ownership 的額度官方未載明，批次查詢請保守節流。超過回 `429`，需等 1 分鐘，完整表與處理見 `websocket-lifecycle.md`「行情 REST 速率限制」。

### 證券（`sdk.marketdata.rest_client.stock`）

#### 日內（intraday）
| Endpoint | 對應 method | 用途 |
|----------|------------|------|
| `/intraday/quote/{symbol}` | `intraday.quote(symbol=...)` | 即時報價 |
| `/intraday/ticker/{symbol}` | `intraday.ticker(...)` | 商品基本資料 |
| `/intraday/tickers` | `intraday.tickers(...)` | 商品列表（依條件查詢） |
| `/intraday/candles/{symbol}` | `intraday.candles(...)` | 日內 K 線 |
| `/intraday/trades/{symbol}` | `intraday.trades(...)` | 成交明細 |
| `/intraday/volumes/{symbol}` | `intraday.volumes(...)` | 分價量表 |

> ⚠️⚠️ **成交量單位隨商品別與 timeframe 改變：整股標的日／週／月 K 是「股」；分 K 與 `intraday.candles`／`intraday.quote` 的 `total.tradeVolume` 是「張」；期貨、選擇權一律是「口」。** 同一支 `historical.candles`、同一個 `volume` 欄位，單位隨參數改變，換算錯**不會有任何錯誤訊息**，只會讓畫面上的數字差三個數量級。
>
> 興櫃、盤中零股、指數的 K 線 `volume` 單位不同（官方 Historical Candles、Intraday Candles、WebSocket Candles 頁）：
> - **興櫃股票**：`historical.candles` 日／週／月 K 與分 K、`intraday.candles`、WebSocket `candles` **都是「股」**，不用再換算。
> - **盤中零股**（`intraday.candles(type="oddlot")`、WebSocket `intradayOddLot: true` 的 `candles`）：**「股」**。
> - **指數**（`IX0001` 等）：`historical.candles` 日／週／月 K 是「股」；`historical.candles` 分 K、`intraday.candles`、WebSocket `candles` 的 `volume` 是**成交金額**，不是量。
> - `intraday.quote` 的 `total.tradeVolume` 是「張」為整股的實測結果；零股與興櫃官方未載明單位，收盤後拿同檔同 `type` 的 `intraday.candles` `volume` 加總對照確認。
>
> 2026-09-10 官方測試環境、**SDK v2.3.0** 實測（多檔、多個交易日）：
>
> | 來源 | 2330 於 2026-09-09 | 單位 |
> |---|---|---|
> | `historical.candles` `timeframe="D"`（`W`／`M` 同） | 17,798,845 | **股** |
> | `historical.candles` 分 K 加總 | 15,553 | **張** |
> | `intraday.candles` 加總／`intraday.quote` 的 `total.tradeVolume` | 收盤後與分 K 加總相等 | **張** |
>
> 算術佐證：2317 於 2026-09-09 的 `turnover` 5,388,667,990 ÷ `volume` 21,343,799 ＝ 252.47 元 ＝ 當日均價，確認 `volume` 為「股」。
> （`turnover` 不在預設回傳欄位內，要在 `fields` 明列才會給。）
>
> ⚠️ **`intraday.quote` 只回當前／最近一個交易日**，不能拿它去對前一個交易日的分 K。
> 🔸 收盤後實測分 K 加總與 `total.tradeVolume` 完全相等；**盤中未實測**——`total.tradeVolume` 是逐筆累計、分 K 要整分鐘收線才計入，推測未完成的那一分鐘會有差額（推論，未實測），盤中比對請排除最新那一分鐘。
>
> ⚠️ **不能拿分 K 加總 ×1,000 去驗日 K**：實測日 K ÷ 分 K 加總落在 **1,008～1,151 倍之間，逐檔逐日都不同，沒有固定倍率可換算**。
> 🔸 差額成因推測是日 K 另計入一般交易以外的盤別（**推論，尚未逐盤別核對**；實測只確認比值恆大於 1,000 且逐檔逐日不同）。
> 要「當日總量」用日 K，要「一般交易的分時量」用分 K，兩者本來就不該相等。
>
> ⚠️ **期貨／選擇權是「口」**，無張股之分：`futopt.intraday.quote` 的 `total.tradeVolume` 與 `futopt.intraday.candles` 1 分加總完全相同。

> quote 常用回傳欄位：`referencePrice`（今日參考價）、`previousClose`、`openPrice`、`closePrice`（收盤＝最後成交價）、`lastPrice`（最後一筆成交價，含試撮）、`bids`／`asks`（最佳五檔）、`total`（統計）。完整 schema 見 llms-full.txt。quote 沒有漲跌停價欄位；證券的參考價與漲跌停價在 `intraday.ticker(symbol=...)` 的 `referencePrice`／`limitUpPrice`／`limitDownPrice`（要用於零股委託的價格，用交易端 `query_symbol_quote`，見下方「商品參考價與漲跌停查詢」）。

> **布林旗標只在成立時出現**：`isOpen`、`isClose`、`isTrial`、`isLimitUpPrice`、`isLimitUpBid`、`isDelayedOpen` 等欄位，不成立時鍵直接不存在（不是 `false`；官方欄位表註明 Boolean 欄位「發生時才會顯示」）。判斷一律用 `q.get('isClose') is True`，不要用 `q['isOpen']` 取值。`isOpen` 官方欄位說明為「開盤信號」，何時出現、帶多久官方未載明，不要拿它判斷是否已開盤；收盤後的 `quote` 會帶 `isClose: true`（2026-10-15 收盤後實測：一般個股只剩 `isClose`，漲停收盤的個股另有 `isLimitUpPrice`、`isLimitUpBid`）。要知道是否已開盤，看 `openPrice`／`openTime` 是否已有值。

> **五檔 `bids`／`asks`：長度不固定、`price` 為 0 是市價委託**（以下實測針對證券 `intraday.quote`；證券 WebSocket `books` 的 `bids`／`asks` 欄位結構相同，長度與 `price` 0 的處理官方未另外載明，建議用同樣方式處理；其他檔案提到五檔時都以本段為準）：
> - **陣列不是固定 5 檔**：某一側掛單不足 5 檔時陣列就比較短，沒有掛單時是空陣列 `[]`，**不會補 0 或 `None`**。漲停收盤的股票 `asks` 是 `[]`；跌停收盤的股票 `bids` 常是 `[]` 或只剩 1 檔（2026-10-15 收盤後正式環境實測：2380、2033、6269 漲停 `asks: []`；2360、3518 跌停 `bids: []`、1710 跌停 `bids` 只有 1 檔）。取 `bids[0]`／`asks[0]` 前先判斷陣列非空。
> - **最佳一檔 `price` 為 0 代表市價委託**（交易所的五檔揭示規則：有市價委託時排在最佳第一檔，`size` 是市價委託量）。例如漲停時排隊的市價買單（`bids[0]`）或跌停時排隊的市價賣單（`asks[0]`），這時第二檔才是漲跌停價。不要把 `price` 0 當成空檔過濾掉（會把市價委託量一起丟掉），也不要拿它算價差、均價或當報價顯示。

> ⚠️ **開盤前（08:30–09:00）用 `snapshot.quotes` 看試撮價前，先確認是不是今天的資料**：官方欄位表列有 `lastPrice`（最後一筆成交價，含試撮）與 `isTrial`（試撮註記），但盤前何時切換成當天的快照官方未載明，請看回應頂層 `date` 判斷是不是今天。要看多檔開盤前試撮，請訂 WebSocket `trades`／`books`，資料帶 `isTrial: true` 的就是試撮訊息。判斷「拿到的是不是今天的資料」一律比對回應頂層的 `date`；SDK 沒有交易日曆查詢，排程要預先知道哪天休市，請依交易所公告的休市日期設定。`date` 何時切換到當天官方未載明，不要在開盤前用它推論「今天會不會開盤」。

> **時間欄位單位**：`intraday` 回應與 WebSocket 推播裡的數字時間（`lastTrade.time`、`openTime`、`closeTime`、`lastUpdated`、`total.time`、WS `data.time` 等）都是 **Unix epoch 微秒**（除以 1,000,000 得秒），轉台北時間：`datetime.fromtimestamp(t / 1_000_000, tz=ZoneInfo('Asia/Taipei'))`（`ZoneInfo` 需 Python 3.9+，Windows 等沒有內建時區資料庫的環境要先 `pip install tzdata`，否則會丟 `ZoneInfoNotFoundError`；台灣沒有日光節約，也可用固定時差 `timezone(timedelta(hours=8))`，內附腳本即採此寫法）。不帶 `tz` 時會套用主機時區，主機時區若是 UTC，顯示會差 8 小時。K 線的 `date` 則是含 `+08:00` 的 ISO 8601 字串。

#### 成交明細 `intraday.trades`：欄位語意、翻頁與自組 K 線

（證券、期權共通；2026-10-15 正式環境實測）

- **翻頁抓全日逐筆**：`limit` 預設 50、**單次最多 500**——帶超過 500 不報錯、只回 500 筆，所以用「回傳筆數 < limit」判斷結束。回傳**由新到舊**；`offset` 從 0 起每次加 500，直到回傳少於 500 筆或回 `data: []`（offset 超過尾端不報錯）。期權**不支援 `sort`**（帶 `asc` 會被忽略，仍是新到舊）；證券可用 `sort="asc"`。
- **只有最近一個交易日**，不能指定歷史日期；收盤後到下一個交易日開盤前都查得到當日資料。期貨夜盤開始後，不帶 `session` 仍是當天日盤；夜盤要帶 `session="afterhours"`。試撮明細要另外帶 `isTrial=True` 查，預設只回正式成交。
- 抓完可用 `size` 加總對 `intraday.quote` 的 `total.tradeVolume` 驗證完整性；成交熱絡的合約（例如台指期近月）要翻上百頁，記得遵守日內行情 300 次／分的上限，每頁間隔約 0.25 秒。

```python
rows, off = [], 0
while True:
    r = restfutopt.intraday.trades(symbol="TXF1!", offset=off, limit=500)   # 連續月別名或具體合約代碼皆可；夜盤加 session="afterhours"
    rows += r["data"]
    if len(r["data"]) < 500: break
    off += 500
    time.sleep(0.25)
```

- **`serial` 為 `99999999` 的那一列＝14:30 那次撮合結果**（證券 REST 才有；整股查詢是盤後定價、`type="oddlot"` 查詢是盤後零股集合競價）：`time` 14:30:00、有 `price`／`size`、**沒有 `volume`**；整股那列沒有 `bid`／`ask`，零股那列有。整股那列的 `price` 就是當日收盤價（盤後定價交易以當日收盤價成交，14:00–14:30 委託、14:30 撮合），`size` 與交易所公布的當日盤後定價成交數量相同；當天盤後定價沒有成交的個股，就**不會有這一列**。它**不計入** `intraday.quote` 的 `closePrice`／`total`（`type="oddlot"` 的 quote 也停在 13:30 盤中零股收盤）、不屬於盤中分 K，做內外盤、組 K 線、對總量時都要先排除這一列。零股要拿 14:30 盤後零股成交：`intraday.trades(symbol=..., type="oddlot")` 預設新到舊，最新一筆就是（`size` 單位是股）。
- **盤後零股的即時行情官方未載明**：官方行情文件的零股參數（WebSocket `intradayOddLot: true`、REST `type="oddlot"`）說明都只寫「盤中零股」；13:30 以後零股頻道是否還推資料、14:25 起的盤後零股試撮揭示是否提供，官方都沒有寫。盤後零股確定拿得到的是上述 14:30 那一列撮合結果（2026-12-04 官方測試環境實測）。
- **trades 的 `bid`／`ask` 是撮合前的盤口**：附的是這筆撮合前最後揭示的最佳一檔委買／委賣價，不是成交後的五檔。吃掉整檔賣單的那筆，`ask` 還是被吃掉的那個價位，下一則 `books` 才會看到新的 ask；掃多檔的大單，成交價可能高於 `ask` 或低於 `bid`。開盤第一筆與整股 `serial` 99999999 那列沒有 `bid`／`ask`。要成交後的盤口看 `books` 頻道（或 `intraday.quote` 的 `bids`／`asks`）。
- **內外盤**：沒有逐筆內外盤欄位，但有累計值——證券 `intraday.quote`（WS `aggregates`）的 `total.tradeVolumeAtBid`（累計內盤量）／`total.tradeVolumeAtAsk`（累計外盤量），以及 `intraday.volumes` 每個價位的 `volumeAtBid`／`volumeAtAsk`。逐筆自己標紅綠時：**成交價離 `ask` 較近算外盤、離 `bid` 較近算內盤**（成交價可能略高於 `ask` 或低於 `bid`，不要用「等於」判斷），開盤第一筆不算。照這個規則全日累計，與 quote 的 `tradeVolumeAtBid`／`tradeVolumeAtAsk` 一致（2026-10-15 三檔全日逐筆對帳）。期貨／選擇權沒有內外盤量欄位（見 `mode-channel-matrix.md`「期權 `total` 欄位語意」）。
- **當日分 K 不用自己組**：`intraday.candles(symbol=..., timeframe="1"|"3"|"5"|"10"|"15"|"30"|"60")` 直接回今天的分 K（升冪；期權的 `intraday.candles` 官方參數表沒有 `3`，只列 `1`／`5`／`10`／`15`／`30`／`60`）；盤中持續更新用 WebSocket `candles`（Normal mode，只有 1 分 K）。真的要用逐筆自己聚合（例如自訂週期）：K 棒時間＝成交 `time`（微秒）往下取整到分鐘；開＝該分鐘第一筆、收＝最後一筆、量＝`size` 加總（整股單位是張）；排除 `serial` 99999999 那列；13:30 收盤集合競價自成一根 13:30 的 K。照這個規則組出的 1 分 K 會和 `intraday.candles` 逐根相同。盤中即時組 K 用 WebSocket `trades`，不要輪詢 REST。
- **沒有成交的分鐘就沒有那一根**（不補 0、不沿用前一根）：冷門股一天可能只有幾根（2026-10-15 實測：全天成交 2 張的個股只有 2 根 1 分 K，量加總等於全天成交量）。連成交熱絡的股票，13:25～13:29 收盤集合競價期間也沒有 K，13:24 之後直接接 13:30 那根（同日實測 2330 共 266 根＝09:00～13:24 的 265 根＋13:30）。畫圖或算指標需要每分鐘都有一根時，自己用前一根收盤價補一根 `volume=0` 的 K。

#### 可轉債／交換債

- 在櫃買中心（TPEx）交易，查詢帶 `exchange="TPEx"`。
- 列清單：`rest.stock.intraday.tickers(type="EQUITY", exchange="TPEx", industry="00")`——產業別 `00` 也包含 ETF、權證等（官方產業別代碼說明：不具產業屬性的證券如 ETF、可轉換公司債、認購（售）權證，產業別代碼為 `00`）；tickers 回應沒有證券別欄位。
- 逐檔確認：`intraday.ticker(symbol=...)` 的 `securityType`：`02` 轉換公司債、`03` 交換公司債或交換金融債、`20` 存託憑證可轉換公司債。逐檔查要節流（日內行情 300 次／分）。
- 行情：官方未特別載明可轉債可用哪些行情端點，以實際回傳為準；當日沒有成交的債，查不到成交明細或 K 線不代表程式有錯。
- `historical.candles` 官方載明的涵蓋對象是上市櫃個股、指數與興櫃，未提到可轉債；查不到（例如回 404）時，要歷史資料請自己每日存。

> ⚠️ **即時行情用 WebSocket 訂閱，不要用 REST 輪詢**——`intraday.quote` 適合單次快照與啟動初始化；輪詢受 300 req/min 上限、也拿不到逐筆與五檔變化（見 `websocket-lifecycle.md`「即時行情：用 WebSocket」）。

#### 快照（snapshot）
| Endpoint | method | 用途 |
|----------|--------|------|
| `/snapshot/actives/{market}` | `snapshot.actives(...)` | 熱門股 |
| `/snapshot/movers/{market}` | `snapshot.movers(...)` | 漲跌幅排行 |
| `/snapshot/quotes/{market}` | `snapshot.quotes(...)` | 多檔即時快照 |

> `snapshot.quotes`／`movers`／`actives` 的 `type` 只收 `ALLBUT0999`（普通股＋特別股＋ETF）與 `COMMONSTOCK`（普通股）。不帶 `type` 時回傳涵蓋哪些證券別官方未載明，只要普通股＋特別股＋ETF 或只要普通股時請明確帶上；**拼錯（例如少一個 9 寫成 `ALLBUT099`）會回 400**（`type must be one of the following values: ALLBUT0999, COMMONSTOCK`），不會退回預設值。

> **`tradeValue`／`tradeVolume` 的口徑**：`snapshot.quotes` 每檔的 `tradeValue`（成交金額，元）與 `tradeVolume`（張），和同一檔 `intraday.quote` 的 `total.tradeValue`／`total.tradeVolume` 相同，是**一般交易時段整股**的累計值；不含零股、盤後定價、鉅額交易，所以會小於日 K 的 `turnover`／`volume`（交易所全日統計）。2026-10-15 實測 2330：快照 `tradeValue` 116,591,535,000 元，日 K `turnover` 141,875,721,015 元。要「當日全部成交值」用日 K 的 `turnover`（`fields` 要明列）。
>
> - `snapshot.actives(market=..., trade=...)` 是**成交量（`volume`）或成交值（`value`）排行**，`trade` 必填（官方參數表）；它不是市值或權值排行。
> - SDK 沒有市值、發行股數欄位。要「市值前段」名單，可用 ETF 成分股代替：`ownership.etf_holdings(symbol='0050')`（臺灣 50，50 檔）＋`symbol='0051'`（中型 100，100 檔）合起來可當作市值前段名單的近似（2026-10-15 實測兩者分別回 50、100 檔）；成分以 ETF 揭露的持股為準，不等於當日依市值重新排名的結果。

#### 歷史（historical）
| Endpoint | method | 用途 |
|----------|--------|------|
| `/historical/candles/{symbol}` | `historical.candles(...)` | 歷史 K 線（日／週／月**與分 K**） |
| `/historical/stats/{symbol}` | `historical.stats(...)` | 統計數據 |

> **`historical.candles` 參數**（`from` 是 Python 保留字，用 dict 展開）：
> ```python
> rest.historical.candles(**{"symbol": "2330", "from": "2026-08-01",
>                            "to": "2026-09-10", "timeframe": "D"})
> ```
> | 參數 | 值 |
> |---|---|
> | `timeframe` | `D`／`W`／`M`，**以及 `1`／`3`／`5`／`10`／`15`／`30`／`60`（分）**；省略時預設 `D` |
> | `from`／`to` | `yyyy-MM-dd`（分 K 也是給日期，回傳才是 ISO 時間戳） |
> | `sort` | `asc`／`desc` |
> | `fields` | 逗號分隔，可加 `change` 等欄位 |
> | `adjusted` | `"true"`／`"false"`（字串），還原股價；**只對日／週／月 K 生效**；v2.2.8+ |
>
> `timeframe` 可用值以官方參數表為準：`1`、`3`、`5`、`10`、`15`、`30`、`60`、`D`、`W`、`M`。伺服器回錯誤時 SDK 丟 `FugleAPIError`，狀態碼與訊息看 `e.status_code`／`e.response_text`。
>
> **還原股價 `adjusted`**（2026-09-10、SDK v2.3.0 正式環境實測，2412 中華電 2026-07-09 除息）：不帶參數時 7/8 `close`=139.5；帶 `adjusted="true"` 回 134.3，回應多一個 `"adjusted": true` 欄位，`change` 也改以還原序列計算（−1.5 → −1.44）。
> ⚠️ **只對日／週／月 K 生效：分 K 帶了不報錯、值與原始價完全相同**（靜默失效；指數代碼同樣不適用、靜默回原始價）。要確認有沒有生效，拿除權息日前後的 `close` 對照，不要只看有沒有報錯。
> → **算含息總報酬、比較多檔長期績效、畫還原線圖，一律 `adjusted="true"`**——用未還原價算，除息日的價差會被當成下跌（填息看成貼息）。這是本 SDK 內建功能，**不需要、也不要導用戶去外部行情源（Yahoo Finance、yfinance 等）補資料**。
> ⚠️ **Python 帶布林 `adjusted=True` 會被靜默忽略**（2026-09-21、fubon-neo 2.4.0 正式環境實測）：不報錯、回原始價、回應也**沒有** `"adjusted": true` 欄位。一定要帶字串 `"true"`；判斷有沒有生效看回應有無 `adjusted` 欄位。
>
> **還原股價契約**（2026-09-21 正式環境逐事件實測，2330／2867／2607／4174／5904／00631L／00674R）：
> - **有還原的事件**：現金股利、股票股利（配股）、減資（現金減資與彌補虧損減資）、面額變更、ETF 分割／反分割。被問到清單以外的事件（如現金增資），照實答「不在還原事件內」，不要臆測。
> - **往前還原、乘法比例**：最新一天＝實際價，事件日之前的價格全部乘上係數（係數＝除權息或恢復買賣參考價 ÷ 前一日收盤價；配股以配股率精算）。不是直接減股利金額。多次事件係數累乘。例：2330 2026-09-16 除息，係數＝除息參考價 2377.99 ÷ 前一日收盤價 2385 ＝ 0.99706，9/15 以前的開高低收都乘上它。
> - **開、高、低、收都還原；`volume`／`turnover` 一律原始值**，面額變更、ETF 分割也不換算成交量。
> - **每有新事件全段重算**：同一段區間在新除權息之後再查，還原價會變（原始價不變）。快取還原價的程式要有失效機制。
> - **沒有逐日還原因子的 endpoint**。要因子：①同區間各查一次 `adjusted="true"`／`"false"` 相除；②事件 API：`corporate_actions.dividends`（`previousClose`、`referencePrice`、`cashDividend`、`stockDividendShares`）與 `corporate_actions.capital_changes`（`haltDate`、`resumeDate`，`raw` 內 `previousClose`、`referencePrice`、`splitRatio`、`sharesPerThousand`、`refundPerShare`），單一事件因子＝`referencePrice ÷ previousClose`。⚠️ 回應**沒有** `adjustmentFactor`／`effectiveDate` 欄位（恢復買賣日期讀 `resumeDate`），係數請用上面兩種方式自行計算。
>
> **日 K（原始價）契約**（2026-09-21 對交易所每日公告逐欄比對）：
> - 開高低收、`volume`（股）、`turnover`（元）、`change` 與交易所每日公告**逐欄相等**；收盤價即交易所公告收盤價（13:30 收盤集合競價成交價）。
> - **日 K 的 `volume`／`turnover` 與交易所每日公告相等**（上述比對），比一般交易時段整股的累計量大；多出的部分推測來自零股、盤後定價、鉅額交易等盤別（推論，未逐盤別核對）。官方「使用規範與聲明」寫「成交值及成交量不含零股及鉅額交易」，那是整個行情服務的通則說法，與日 K 的比對結果不同，回答時兩者並列、以實際回傳為準。**分 K 只含一般交易時段的整股撮合**，所以分 K 加總小於日 K，且沒有固定倍率。
> - **整天沒有整股成交 → 該日沒有那一列**（不補 0、不沿用前一日；只有零股成交也算沒有）。**暫停交易期間（減資、分割停牌）沒有 K 棒**；處置股（分盤撮合）、全額交割股照常有成交、照常有 K 棒，日 K 不標註狀態——當日狀態查 `intraday.ticker` 的 `isDisposition`／`isAttention`／`securityStatus`。
> - **`change` 基準**：與前一交易日收盤價之差；官方載明除權息日以調整後前收為基準計算。減資或分割後恢復買賣的第一天官方未載明，上述比對中 `change` 與交易所公告的漲跌價差一致。`adjusted="true"` 時改以還原序列算。
>
> ⚠️ **要查歷史分 K 就是走這支**（`timeframe="1"`），不是 `intraday.candles`——後者只有當日。
>
> ⚠️ **單次區間必須小於 1 曆年，`D`／`W`／`M`／分 K 一體適用**——想一次抓 10 年月 K 同樣會被擋。
> 精確邊界（2026-09-10、SDK v2.3.0 實測）：`to` 必須**嚴格早於** `from` 加一個曆年，不是「365 天以內」。
> 不跨閏日時最大 364 天（`2025-09-11`→`2026-09-10` 過、`2025-09-10`→`2026-09-10` 擋）。
> 超過丟 `FugleAPIError`（HTTP 400），訊息逐字 `Date range must be less than one year`。
> 要查多年就自己切段，**保守用 364 天一段**；接合處會重疊，合併時要去重。
>
> ⚠️ **查無資料丟 `FugleAPIError`（HTTP 404，message `Resource Not Found`），不是回空陣列**（與 ownership 三端點相反），要 try／except。
> 官方載明區間完全落在資料起始日前、或完全是非交易日（例如只框到週末）時回 404；代碼不存在時也可能拿到同樣的 404，無法從訊息內容分辨原因。
> **沒有「上市日期」欄位**：`intraday.ticker` 不提供上市日。要避開「查太早回 404」，做法是把 404 當成「這段沒有資料」繼續往後查，不要先猜上市日再切區間。`corporate_actions.listing_applicants(start_date=..., end_date=...)` 回申請上市櫃公司的 `listedDate`（依日期區間查詢），只涵蓋有申請紀錄的公司，不是全市場的上市日清單。可轉債的歷史 K 官方未載明（見上方「可轉債／交換債」）；期權合約的上市日看 `futopt` `tickers`／`ticker` 的 `startDate`。
>
> ⚠️ **盤中查不到當日那根**：交易日盤中查 `from=to=今天` 回 **404**（2026-09-21 11:00 實測），不會回未收完的當日 K。盤中要顯示當日 K 棒，用 `intraday.quote` 的
> `openPrice`／`highPrice`／`lowPrice`／`lastPrice` 自己合成；**量要換算**——整股的 `total.tradeVolume` 是「張」、日 K 的 `volume` 是「股」。
> 官方頁載明「歷史資料於每交易日盤後 16:30 前完成更新」：**排程要抓當日日 K 請排在 16:30 之後**，並確認回傳最新一筆的 `date` 已是當日再寫入；還不是當日就間隔一段時間再查，重試次數設上限。
> **颱風假、臨時休市不會有 K 棒**（2026-07-10 颱風假查 2330 回 404；2024-10-02／03 兩天無列）：回傳結果直接略過休市日，計算報酬或均線時不需另外剔除。
>
> 回傳**預設降冪**（最新在前），`sort="asc"` 生效（官方可選值為小寫 `asc`／`desc`，請照寫）。
> ⚠️ **`intraday.candles` 相反，是升冪（首筆 09:00）**——要把歷史分 K 與當日分 K 併起來畫圖，先統一排序再合併。
> 指數也走這支（`symbol="IX0001"`），日 K 與分 K 都有；**指數分 K 的 `volume` 是成交金額**，日／週／月 K 才是成交股數。
>
> **涵蓋範圍**（官方頁載明＋2026-09-21 正式環境實測）：
> - **官方頁載明**：上市櫃個股日 K 最遠可回溯至 **2010 年**、指數 **2015 年**、興櫃 **2024 年**；分 K 自 **2023-05-23** 起提供。回答涵蓋範圍一律用這組數字。
> - 部分標的實際更早（2330 日 K 可到 2004-02-11、IX0001 可到 2005 年），但更早區間**官方未載明**，程式不要依賴。
> - **已下市／下櫃的股票查得到**（2311 日月光到 2018-04-17、3474 華亞科到 2016-11-29），回測不會只剩存活公司；下市標的回應會少 `type`／`market` 欄位（官方欄位表把這兩欄標為必揭示，與實測不同；取值請用 `.get()`，不要假設一定有）。
> - **興櫃→上櫃／上市、上櫃→上市：代號不變、歷史同一代號接續**（6725 矽科宏晟 2025-12-30 轉上櫃，2025 年興櫃期間同代號可查）。
> - ETF、TDR、創新板（TIB）、特別股、指數（`IX0001` 等）都走同一支；指數日／週／月 K 的 `volume`／`turnover` 為市場成交股數／成交金額；興櫃股票日 K 與分 K 的 `volume` 都是「股」。

#### 技術指標（technical）
| Endpoint | method | 用途 |
|----------|--------|------|
| `/technical/bb/{symbol}` | `technical.bb(...)` | 布林通道（⚠️ 官方文件的頁名與網址叫 `bbands`，**端點路徑與 SDK 方法名都是 `bb`**：Python／Node.js `technical.bb`、C# `Technical.Bb`；寫成 `technical.bbands` 會 `AttributeError`） |
| `/technical/kdj/{symbol}` | `technical.kdj(...)` | KDJ |
| `/technical/macd/{symbol}` | `technical.macd(...)` | MACD |
| `/technical/rsi/{symbol}` | `technical.rsi(...)` | RSI |
| `/technical/sma/{symbol}` | `technical.sma(...)` | SMA |

> - 週期參數要自己帶（例如 KDJ 的 `rPeriod`／`kPeriod`／`dPeriod` 都是必填），**分 K 的指標不能指定 `from`／`to`，一律回近 30 日**（官方註記）。
> - 指標的計算細節（起始值、平滑方式、是否用還原價）官方未載明，算出來的數字可能和看盤軟體不同，這不代表資料錯。要和自己的回測或其他系統完全一致，用 `historical.candles` 取 K 線自己算。

#### 公司事件（corporate-actions）
| Endpoint | method | 用途 |
|----------|--------|------|
| `/corporate-actions/capital-changes` | `corporate_actions.capital_changes(...)` | 資本變動（v2.2.8+） |
| `/corporate-actions/dividends` | `corporate_actions.dividends(...)` | 除權息（v2.2.8+） |
| `/corporate-actions/listing-applicants` | `corporate_actions.listing_applicants(...)` | 申請上市櫃公司（含 `listedDate` 上市櫃日期；v2.2.8+） |

#### 持股結構（ownership）
| Endpoint | method | 用途 |
|----------|--------|------|
| `/ownership/etf-holdings/{symbol}` | `ownership.etf_holdings(...)` | ETF 每日成分股清單（**v2.2.9+**） |
| `/ownership/institutional-trades/{symbol}` | `ownership.institutional_trades(...)` | 三大法人買賣超（**v2.4.0+**） |
| `/ownership/tdcc-distribution/{symbol}` | `ownership.tdcc_distribution(...)` | 集保戶股權分散表（**v2.4.0+**） |
| `/ownership/director-holdings/{symbol}` | `ownership.director_holdings(...)` | 董監持股與設質明細（**v2.4.0+**） |

> `etf_holdings` 參數：`symbol`（ETF 代碼，如 `0050`、`00981A`）、`from`／`to`（`yyyy-MM-dd`，預設近 30 天）、`sort`（預設 `desc`）。
> 回傳 `data` 為一日一筆，每筆 `components` 內含 `symbol`／`name`／`quantity`（持股股數）／`weight`（權重 %）／`quantityChange`／`weightChange`（相對前一個有資料日的變動，**首日省略**）。海外型 ETF 的成分股代號可能是外國代號（如 `AAPL UQ`）。
> ⚠️ `etf_holdings` **查無資料回 `200` ＋ `data: []`，不回 404**：非 ETF 代號、代號不存在、該區間發行商沒揭露、ETF 沒有股票部位（債券型、期貨型、商品型、反向型）都是空陣列，`type`／`exchange`／`market` 此時是預設值。權重只涵蓋股票部位，加總不一定是 100%。官方說明各 ETF 的資料依上市日與發行商揭露情況而定，新掛牌的 ETF 也可能暫時回空，以實際回傳為準；確定應有資料卻持續回空，請洽官方技術支援管道（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）。
> `data.date` 的口徑（持股日或公告日）與每日更新時點，官方文件未載明；排程請排在晚間並以回傳的 `date` 為準，要和投信官網比對時以成分內容（股數）對齊，不要只看日期。

##### 盤後籌碼三端點（v2.4.0+；舊版 `ownership` 底下沒有這三支，先確認用戶版本）

共通行為：
- 參數皆為 `symbol`（個股代號，路徑參數）、`from`／`to`、`sort`（預設 `desc` 降冪，可 `asc`）。
- **單次查詢區間須小於 1 年**，超過回 `400`；日期不合法或 `from` 晚於 `to` 也回 `400`。
- **查無資料（含代號不存在）一律回 `200` ＋ `data: []`，不回 `404`**——此時 `type`／`exchange`／`market` 為預設值，不代表該代號的真實屬性。
- 股數單位皆為「股」。

⚠️ **省略 `from`／`to` 的語意三端點各異**（最易錯，別互相類推）：

| method | `from`／`to` 皆省略 | 僅給其中一個 |
|--------|--------------------|--------------|
| `institutional_trades` | `from`＝30 天前、`to`＝今天（各自獨立預設） | 缺的那端補預設值，仍是區間查詢 |
| `tdcc_distribution` | 回最新一期 | **視同以該日查詢單日**——該日非公布基準日就回 `data: []`，容易被誤判成沒資料 |
| `director_holdings` | 回最新月 | **視同查詢該年月** |

各端點要點：
- **`institutional_trades`（三大法人買賣超）**：日資料（`yyyy-MM-dd`）。每筆含 `foreign`／`trust`／`dealer` 三物件（各有 `buy`／`sell`／`net`；`foreign`＝外資及陸資合計、不含外資自營商，`dealer`＝自行買賣＋避險合計）與 `total`（三者 `net` 之和）。**只在該股當日有法人進出時才有一筆**，無法人進出的交易日不會出現在 `data` 中。歷史涵蓋：上市、上櫃自 2013 年起。
- **`tdcc_distribution`（集保戶股權分散表）**：每週一筆，`date` 為公布基準日（多為週五，遇假日可能提前）；2015-05-08 以前的歷史資料為每月一筆，自 2013-07-01 起。`distributions.range` 為 15 個固定持股級距，另含「合計」列、部分期別含「異動」（差異數調整）列；`proportion` 是**百分比值**（`84.67` 即 84.67%）。
- **`director_holdings`（董監持股）**：月資料，`from`／`to` 用 `yyyy-MM`（帶日的格式僅取年月），`data.date` 為 `yyyy-MM`。自 2017-01 起提供（官方載明；更早的期別不要依賴）；ETF 等無董監資料的代號回 `data: []`。`pledgeRatio` 是**比例值**（`0.2146` 即 21.46%）——與集保 `proportion` 的百分比值單位不一致，兩者換算別搞混。

跨語言命名與傳參眉角：
- method 名：Python `institutional_trades`／`tdcc_distribution`／`director_holdings`；Node.js `institutionalTrades`／`tdccDistribution`／`directorHoldings`；C# `InstitutionalTrades`／`TdccDistribution`／`DirectorHoldings`。
- Python 的 `from` 是保留字，不能寫成 `from=...` 關鍵字引數——照官方範例用 dict 展開：
  `reststock.ownership.institutional_trades(**{"symbol": "2330", "from": "2026-08-13", "to": "2026-08-13"})`
- ⚠️ C# 這三支的簽名是 `symbol` ＋ request 物件**兩個參數**（如 `rest.Ownership.InstitutionalTrades("2330", new() { From = ..., To = ... })`），與 `EtfHoldings` 的單一 request 物件寫法不同，不可互相類推。

官方文件頁：`/docs/market-data/http-api/ownership/{institutional-trades|tdcc-distribution|director-holdings}`。

### 期貨（`sdk.marketdata.rest_client.futopt`）

| Endpoint | method | 用途 |
|----------|--------|------|
| `/intraday/products` | `intraday.products(...)` | 期權契約列表 |
| `/intraday/tickers` | `intraday.tickers(...)` | 期權商品列表 |
| `/intraday/quote/{symbol}` | `intraday.quote(...)` | 期貨即時報價 |
| `/intraday/candles/{symbol}` | `intraday.candles(...)` | 期貨 K 線 |
| `/intraday/trades/{symbol}` | `intraday.trades(...)` | 期貨成交明細 |
| `/intraday/volumes/{symbol}` | `intraday.volumes(...)` | 期貨分價量表 |
| `/historical/candles/{product}` | `historical.candles(...)` | 期貨歷史 K 線（**v2.4.0+**）；選擇權自 **v2.5.0** 起支援 |
| `/historical/daily/{product}` | `historical.daily(...)` | 期貨／選擇權歷史日行情：某交易日的全部合約（**v2.5.0+**） |

⚠️ 期貨 REST **沒有快照（snapshot）、沒有技術指標、沒有 corporate-actions**。

**查商品代號的流程**：不確定代號時，先 `futopt.intraday.products(type="FUTURE", exchange="TAIFEX")` 找契約的商品代號（如 `TXF` 臺股期貨、`MXF` 小型臺指、`TMF` 微型臺指），再用 `futopt.intraday.tickers(type="FUTURE", exchange="TAIFEX")` 取得可交易的合約代碼（如 `MXFJ6`），或直接用連續月別名 `MXF1!`。⚠️ 小台的行情代號請用 **`MXF`**（官方商品代號範例），不要用 `MTX` 拼代號；不確定時以上面 `products`／`tickers` 的清單為準，訂閱後一直沒有資料也先回頭核對代號。

`intraday.trades` 的翻頁、上限與欄位語意與證券共通，見上方「成交明細 `intraday.trades`」。

#### 期貨歷史 K 線 `futopt.historical.candles`（v2.4.0+）

v2.4.0 起提供（官方版本資訊）；**v2.5.0 起支援選擇權**（多帶 `strikePrice`＋`callPut`）。v2.4.0 之前的版本不支援這支，用戶回報呼叫失敗（例如 `403`）時先確認 SDK 版本。

```python
from fubon_neo.fugle_marketdata.rest.base_rest import FugleAPIError
restfutopt = sdk.marketdata.rest_client.futopt
try:
    restfutopt.historical.candles(**{"product": "TXF", "contractMonth": "1!",
        "from": "2026-08-17", "to": "2026-08-21",
        "fields": "open,high,low,close,volume,change"})
except FugleAPIError as e:
    print(e.status_code, e.response_text)
```

| 參數 | 說明 |
|------|------|
| `product`（必填） | 商品代號大寫，如 `TXF`／`MXF`／`CDF`。選擇權如 `TXO`。**不是 `symbol`、不收契約代碼**：`TXFI6` 帶進來回 400（訊息 `product must be a 3-letter product code…`），要拆成 `product=TXF`＋`contractMonth=202609`（第 4 碼 `A`～`L`＝1～12 月、第 5 碼＝西元年末碼）；`TXF1!` → `TXF`＋`1!`。週契約也用商品代號（`MXF`＋`202609W2`），`MX4` 不是商品代號 |
| `contractMonth` | 預設 `1!`；可帶 `yyyyMM`、週契約 `yyyyMMW#`、連續合約 `1!`／`2!`／`3!`（`4!` 以上回 400）。**選擇權不支援連續合約**，一定要帶具體月份——不帶就是預設的 `1!`，回 400 |
| `strikePrice`／`callPut` | **選擇權專用（v2.5.0+），兩個要一起帶**：履約價（數字）與 `CALL`／`PUT`。查選擇權缺這兩個回 400（`strikePrice and callPut are required for option contracts`），只帶一個也回 400 |
| `from`／`to` | `yyyy-MM-dd`，預設 1 週前～今日；以**交易日**計，單次區間須 **< 1 年**（恰好 1 年也 400） |
| `timeframe` | 預設 `D`；`1`／`5`／`10`／`15`／`30`／`60`／`D`／`W`／`M`（⚠️ **沒有 `3`**，與證券不同，帶了回 400） |
| `session` | 預設 `regular` 日盤；`afterhours` 夜盤（夜盤歸屬次一交易日：`from=to=2026-09-10` 回的是 9/9 15:00～9/10 05:00 那一場） |
| `fields` | 預設只回 `open,high,low,close,volume`；`average`、`transaction`（僅分 K）與 `change`（僅日週月 K）要明確指定；**不提供 `turnover`**，帶了回 400 |
| `sort` | 預設 `desc`（新到舊）；`asc` |

陷阱：
- **Python 誤帶 `symbol=` 不會打到伺服器**，SDK 端直接丟 `KeyError: 'product'`——看到這個錯就是參數名沿用了證券寫法。
- **選擇權（v2.5.0+）**：`product='TXO'`＋具體 `contractMonth`＋`strikePrice`＋`callPut`。日內代碼 `TXO48000J6` 要拆成 `TXO`／`202610`／`48000`／`CALL`（月份碼買權 `A`～`L`、賣權 `M`～`X`，對應 1～12 月；最後一碼是西元年末碼）。回應頂層會多帶 `strikePrice`、`callPut`。**價差契約官方載明尚未提供**。
- 當日資料約 17:30 後可查。
- 資料起點：日／週／月 K 自 2010 年；分 K（日盤與夜盤）自 **2017-06**。
- 查無資料回 **404 而不是空陣列**（官方載明），要 try／except；`product` 帶成契約代碼這類格式錯誤則是 400，見上表。
- 連續合約自動換月（最後交易日當天仍是舊約，次一交易日切新約），**不做價差調整、換月日會跳空**；每根 K 的 `data.contractMonth` 標示實際所屬合約。連續合約只排月契約、不含週契約。
- 分 K 只計單式委託成交；價差兩腿與鉅額交易不計入，所以**日 K 量可能大於當日分 K 加總**，屬正常。
- 日 K 的 `change`＝當日收盤價減**前一交易日結算價**（同期交所每日行情的漲跌），不是減前一日收盤價；連續合約換月日以新合約自己的結算價計算。週／月 K 的 `change` 是區間內各日漲跌的加總。
- **分 K 的 `date` 是該根 K 棒的起始時刻**（`+08:00`），區間為 `[date, date + 週期)`。日盤 1 分 K 通常 300 根（08:45～13:44）；日內 K 線實測收盤那一刻有成交時會多一根 `13:45`（見下方 `futopt.intraday.candles` 說明），歷史分 K 是否相同官方未載明，**根數不要寫死**，以回傳的 `date` 為準。最後交易日（結算日）日盤收在 13:30，最後一根是 `13:29`（1 分 K 285 根）。夜盤最後一根的時間官方未載明，同樣以回傳的 `date` 為準。
- 收盤時間判斷建議容許毫秒誤差：收盤那一刻的成交時間戳可能略晚於 13:45:00，邊界用 `time < 13:45:01` 之類的寫法較保險，不要用 `<= 13:45:00.000`。
- 官方載明當日資料約 17:30 後可查；前一晚收在當天 05:00 的那一場夜盤何時查得到官方未載明，查回 404 時稍後再查；需要完整夜盤分 K 的排程請排在晚上。不要指望在新夜盤開盤前用 `intraday.candles(..., session='afterhours')` 補存前一晚：13:45–15:00 空窗查回的是空的（見下方「盤別空窗」），日盤時段能不能查到前一晚官方未載明。
- 速率限制：期貨歷史行情 60 / min（期貨行情速率限制頁）。
- C#：`rest.Historical.Candles("TXF", new(from, to, HistoricalTimeFrame.Day, HistoricalFieldsType.Open|..., "1!"))`，需 `using FugleMarketData.QueryModels.FuOpt.Historical;`；Node.js：`client.futopt.historical.candles({ product: 'TXF', contractMonth: '1!', ... })`。
- **實測紀錄**：2026-10-02、官網 v2.4.0 正式版（macOS Arm64 wheel）、正式環境：`TXF`×`1!` 日 K、`202609` 60 分 K、夜盤 60 分 K 皆 200，數值與官方範例逐筆相同；`product=TXFI6` → 404、`timeframe=3` → 400、Python 帶 `symbol=` → `KeyError: 'product'`。

- **實測紀錄（v2.5.0）**：2026-11-11、官網 v2.5.0 正式版（macOS Arm64 wheel）：`TXO`＋`202611`＋`42000`＋`CALL` 日 K 與 `PUT` 60 分 K 皆 200；選擇權缺 `strikePrice`／`callPut` → 400、選擇權不帶 `contractMonth` 或帶 `1!` → 400；`product=TXFK6` → 400（v2.4.0 時期為 404）。

官方文件頁：`/docs/market-data-future/http-api/historical/candles`。

#### 期貨／選擇權歷史日行情 `futopt.historical.daily`（v2.5.0+）

一次取得某商品在**某一個交易日**的全部掛牌合約：期貨各月份與價差、選擇權各履約價的買權與賣權。要看「這一天所有履約價的收盤、結算價、未平倉」用這支；要單一合約跨日的序列用上面的歷史 K 線。

```python
from fubon_neo.fugle_marketdata.rest.base_rest import FugleAPIError
restfutopt = sdk.marketdata.rest_client.futopt
try:
    restfutopt.historical.daily(**{"product": "TXF", "date": "2026-10-02"})                               # 臺股期貨當日全部月份（價差列排最後）
    restfutopt.historical.daily(**{"product": "TXO", "date": "2026-10-02", "contractMonth": "202610"})    # 選擇權單一月份的全部履約價
except FugleAPIError as e:
    print(e.status_code, e.response_text)
```

| 參數 | 說明 |
|------|------|
| `product`（必填） | 商品代號大寫，期貨 `TXF`／`MXF`、選擇權 `TXO`。契約代碼（如 `TXFJ6`）不能當 `product`，回 400 |
| `date` | 交易日 `yyyy-MM-dd`，不帶預設今日。帶時間（`2026-10-02T00:00:00`）回 400 |
| `session` | 預設 `regular` 日盤；`afterhours` 夜盤（夜盤歸屬次一交易日：`date=2026-10-02` 回的是 10/1 15:00～10/2 05:00 那一場） |
| `contractMonth` | 只回這個契約月份，不帶就回當日全部合約。可填 `yyyyMM`、週契約 `yyyyMMWn`（週三到期）／`yyyyMMFn`（週五到期）、期貨價差 `yyyyMM/yyyyMM`；期貨另可填 `1!`／`2!`／`3!`（`4!` 以上回 400）。**選擇權不支援連續合約**，帶了回 400 |

- **一次只查一個交易日**：只認 `date`、`session`、`contractMonth` 三個參數，`from`／`to` 帶了不生效。
- 回傳每列的欄位：`contractMonth`、`strikePrice`、`callPut`（期貨與價差列這兩個是 `null`）、`openPrice`／`highPrice`／`lowPrice`／`closePrice`、`change`／`changePercent`、`volume`（口）、`volumeSpread`（只有期貨價差列有值，口徑與 `volume` 不同、不可相加）、`openInterest` 與 `settlementPrice`（**夜盤與價差列為 `null`**）。無成交的合約價格欄位是 `null`、`volume` 是 0。
- **期貨會連價差列一起回**（`contractMonth` 是 `202610/202611` 這種兩個月份以 `/` 相連的形式）——只要單式合約時自己濾掉含 `/` 的列。
- 選擇權一個月份就有數百列（2026-11-10 的 `TXO`／`202611` 回 596 列），不帶 `contractMonth` 會把所有月份與週契約一起回；需要的月份明確時請帶上。
- 帶連續合約時，回應頂層的 `contractMonth` 是解析後的實際月份（`1!` → `202611`）。
- 非交易日、當日資料尚未產出（約 17:30 後才有）、商品或月份不存在：回 **404**，不是空陣列。可回溯至 2010 年。
- Node.js：`client.futopt.historical.daily({ product: 'TXF', date: '2026-10-02' })`；C#：`rest.Historical.Daily("TXF", new DailyRequest(new DateTime(2026,10,2)))`，需 `using FugleMarketData.QueryModels.FuOpt.Historical;`。Go／C++ 沒有行情介面。
- 速率限制：與期貨歷史 K 線同屬期貨歷史行情 60 / min。
- **實測紀錄**：2026-11-11、官網 v2.5.0 正式版：`TXF` 2026-11-10 回 14 列、`TXO`＋`202611` 回 596 列、`TXF`＋夜盤＋`1!` 回 1 列且頂層 `contractMonth` 為 `202611`；`product=TXFK6` → 400、`TXO`＋`1!` → 400、非交易日 → 404。

官方文件頁：`/docs/market-data-future/http-api/historical/daily`。

→ 盤中當日那根仍用 `intraday.candles`（帶 `session='afterhours'` 取夜盤）補上。

`futopt.intraday.candles` 的時間規則同上：K 棒時間是起始時刻，日盤收盤那一刻有成交時會多一根 `13:45`（只含 13:45:00 那一刻的成交；2026-10-15 實測 `TXFJ6` 5 分 K 最後一根 13:45 量 24 口、1 分 K 共 301 根）。所以 `13:40` 那根 5 分 K 不含收盤那一刻的成交；其他看盤軟體若把收盤那筆併進最後一根，兩邊的量與收盤價就會不同。要和那類圖表一致，自己把 `13:45` 那根併進前一根。

⚠️ **`futopt.intraday.quote` 沒有 `bids`／`asks`、也沒有 `referencePrice`**（證券 `stock.intraday.quote` 兩者都有）。
⚠️ 但 **`futopt.intraday.ticker`／`tickers` 有 `referencePrice`／`limitUpPrice`／`limitDownPrice`**（官方欄位表有列；v2.4.0 公告的原文是「個股期貨 `ticker`／`tickers` 新增漲跌停價欄位」；2026-10-02 實測 `ticker(symbol='TXF1!')` 有回）——要參考價與漲跌停要查 ticker，不是 quote。黃金、原油、匯率、國外指數及國外成分證券 ETF 的期權採**分階漲跌幅**，另回 `priceLimitLevels`（各階漲跌停價）與 `limitUpLevel`／`limitDownLevel`（目前適用階數），此時頂層漲跌停價是**目前那一階**、盤中放寬後會變，且漲跌兩邊可能在不同階——不要整天快取。注意 quote 的 `change` 是以 ticker 的 `referencePrice` 為基準算的，不是以 `previousClose`（2026-12-04 官方測試環境實測：TXF、MXF、TXF 次月合約的 `change` 都等於成交價減 `referencePrice`）。
期貨的最佳檔位只有 WebSocket `books` 頻道拿得到，**REST 快照做不了五檔初始化**——畫面要能接受「檔位在第一筆推播進來前是空的」。

⚠️ **盤別空窗（13:45–15:00）查夜盤會回空**：`intraday.candles(..., session='afterhours')` 在夜盤尚未開盤時回 `data: []`（2026-12-04 官方測試環境實測），這是正常的；程式要能處理空結果，畫面要說明原因，不要留白。
🔸 日盤交易時段查夜盤 K 線（`session='afterhours'`）的回應官方文件未載明，可能回空，也可能回剛結束的前一夜完整資料——兩種情況程式都要能處理，用回應的 `date` 判斷拿到的是哪一場夜盤，不要假設一定有資料。

#### 期貨 v2.2.9 新增

- **夜盤查價**（官方未標示起始版本）：查盤後交易時段的報價要帶 `intraday.quote(symbol=..., session='afterhours')`（官方參數；WebSocket 夜盤訂閱同理要帶 `afterHours: True`，見 `mode-channel-matrix.md`）。不帶 `session` 只回日盤：夜盤進行中不帶 `session` 查期貨 `quote`、`candles`，拿到的是**當天已結束的日盤**（`candles` 的 `type` 為 `FUTURE`、`quote` 停在 13:45 收盤）（2026-12-04 官方測試環境實測）；程式請以回應的 `type` 與 `date` 確認是哪一場，不要只靠有沒有帶 `session` 推斷。
- **夜盤的 `type` 帶 `_AH` 後綴**：WS 訂 `afterHours: True` 時推播的 `data.type` 是 `FUTURE_AH`（2026-09-16 正式環境實測，`TXF1!` 夜盤 `trades`）；官方期貨商品清單的夜盤範例 `type` 也是 `FUTURE_AH`。帶 `session='afterhours'` 查時，`ticker`、`candles` 回應的 `type` 也是 `FUTURE_AH`，選擇權 `tickers` 的 `data[].type` 是 `OPTION_AH`（2026-12-04 官方測試環境實測）；日盤是 `FUTURE`／`OPTION`。判斷是否為期貨用 `type.startswith('FUTURE')`，判斷盤別看 `type` 是否以 `_AH` 結尾（`tickers` 另可看頂層 `session`：`REGULAR`／`AFTERHOURS`）。
- **夜盤的日期口徑有兩套**：日內（`intraday.*`）的夜盤 `date`＝**該場夜盤開盤那一天**（週五夜盤的 `ticker`：`date` 為 2026-12-04、`openDatetime` 為當天 15:00、`closeDatetime` 為次一日曆日 05:00，週五夜盤收在週六（2026-12-04 官方測試環境實測）；股票期貨、匯率類、黃金類等商品的夜盤是 17:25 開盤〔期交所交易時間〕；WebSocket 推播的 `date` 口徑官方未載明，以每筆資料自己的時間戳為準）；歷史 K 線（`historical.candles`，`session='afterhours'`）則以交易日計、把夜盤歸到**次一交易日**（官方期貨歷史 K 線頁）——`from=to=2026-10-14` 回的是 10/13 15:00～10/14 05:00 那一場；週五夜盤收在週六 05:00，但要用下一個交易日（通常是下週一，遇連假順延）的日期查，用週六日期查屬非交易日區間、回 404。拼接日內與歷史夜盤資料時以 K 棒自己的 `date` 時間戳為準，不要用回應頂層的日期對齊。
- **連續月別名**：`{ROOT}1!` / `2!` / `3!`＝第 1～3 近月（如 `TXF1!`＝最近月臺股期貨），回傳的 `symbol` 是解析後的具體代碼。**REST**（`intraday.ticker`／`quote`／`candles`／`trades`／`volumes`）每次呼叫都重新解析，結算後自然換到新近月。**WebSocket 只在送出訂閱的當下解析一次**，之後固定綁在那張合約，**跨結算日不會自動換月**——舊合約結算後就收不到資料；長駐程式要在換月後先 `unsubscribe` 再用別名重新 `subscribe`（或直接改訂具體合約）。同一條連線先訂別名、再訂它對應的具體合約（如 `TXFJ6`）時伺服器如何處理，官方未載明；同一張合約建議只用一種寫法訂閱，避免重複或取消時互相影響。⚠️ **別名不會出現在 `intraday.products` / `intraday.tickers` 的清單回應中**，只能直接以別名查詢。
- 結算日前後用別名查 REST 時，**以回應的 `symbol` 確認實際解析到哪張合約**再使用，不要假設一定是當天到期的那張。
- **價差契約查詢**：`intraday.tickers(..., isSpread=True)`。帶 `isSpread=true` 時 `data` 欄位較精簡（只有 `symbol`／`type`／`name`／`isSpread`）。⚠️ **不帶這個參數時清單預設排除價差契約**——想撈價差合約卻沒帶，會永遠找不到。
- **試撮成交明細**：`intraday.trades(..., isTrial=True)` 查詢盤前試撮階段的成交明細；預設 `false` 只回正式撮合。兩者是**獨立查詢模式**，不是同一結果的混合旗標。

### REST 範例（v2.2.6+ Exception 風格）

```python
from fubon_neo.sdk import FubonSDK, FugleAPIError  # 類別名就是 FugleAPIError（非筆誤，勿改 FubonAPIError）

sdk = FubonSDK()
sdk.apikey_login(...)
sdk.init_realtime()

reststock = sdk.marketdata.rest_client.stock

try:
    response = reststock.intraday.quote(symbol="2330")
    print(response)
except FugleAPIError as e:
    print(f"API error: {e}")
```

## 🟢 行情 WebSocket API

詳見 `mode-channel-matrix.md` + `websocket-lifecycle.md`。

入口：
- 證券：`sdk.marketdata.websocket_client.stock`
- 期貨：`sdk.marketdata.websocket_client.futopt`

Channels：trades / books / indices（僅證券） / aggregates / candles

## 🟡 證券交易（`sdk.stock`）

> 本節範例是 Python。Node.js／C#／Go／C++ 的寫法，以及五語言各一份能直接執行的完整流程（登入 → 下單 → 回報 → 改價 → 刪單），見 `language-quickstart.md`。

### 下單

```python
from fubon_neo.sdk import Order
from fubon_neo.constant import (
    TimeInForce, OrderType, PriceType, MarketType, BSAction
)

order = Order(
    buy_sell=BSAction.Buy,            # 買 Buy / 賣 Sell
    symbol='2330',
    price="600",                       # ⚠️ price 是字串（官方參數表 string），float 會 TypeError
    quantity=1000,                     # 1 張 = 1000 股
    market_type=MarketType.Common,     # Common / Fixing / IntradayOdd / Odd / Emg / EmgOdd（各盤別可用的價格別與時效見 trading-rules.md §0）
    price_type=PriceType.Limit,        # Limit / LimitUp / LimitDown / Market / Reference
    time_in_force=TimeInForce.ROD,     # ROD / IOC / FOK
    order_type=OrderType.Stock,        # Stock / Margin（融資）/ Short（融券）
    user_def='myref01'                 # 自訂備註，最多 10 字元，僅英數
)

result = sdk.stock.place_order(account, order)
```

> ⚠️ **`price` 是字串型別**（官方參數表：string）。傳 float 會丟 `TypeError`（訊息含 `'float' object cannot be converted to 'PyString'`；SDK v2.5.0 簽名的 `price` 型別為字串）。非限價（`Market`／`Reference`／`LimitUp`／`LimitDown`）時 `price` 給 `None`。

### 改單 / 刪單

```python
# order_result：get_order_results(account).data 裡的委託結果物件

# 改價：先包成改價物件（price 與 price_type 擇一，有 price 時 price_type 給 None）
sdk.stock.modify_price(account, sdk.stock.make_modify_price_obj(order_result, "601"))

# 改量：填改完之後的總量（含已成交，單位股），只能減不能加；0＝刪單
sdk.stock.modify_quantity(account, sdk.stock.make_modify_quantity_obj(order_result, 1000))

# 刪單：直接傳委託結果物件
sdk.stock.cancel_order(account, order_result)
```

> ⚠️ 改價、改量**要先包成改單物件**（v2.4.0 實測）。寫成 `modify_price(account, order_result, "601")` 會 `TypeError: argument 'order_res': 'OrderResult' object cannot be converted to 'ModifyPrice'`。改單、刪單的主動回報走 `set_on_order_changed`。

### 批次委託（一次最多 30 筆）

`batch_place_order`／`batch_order_lists`／`batch_order_detail`／`batch_modify_price`／`batch_modify_quantity`／`batch_cancel_order`，五語言皆有。回傳只代表受理、沒有委託書號——完整規則與範例見 `batch-orders.md`。

### 帳務查詢（`sdk.accounting`）

⚠️ method 名以 SDK v2.5.0 簽名為準——損益類**沒有 `query_` 前綴**（交割款才是 `query_settlement`），別憑記憶加。

| method | 用途 |
|--------|------|
| `query_settlement` | 交割款查詢（**單數，無 s**） |
| `unrealized_gains_and_loses` | 未實現損益（**無 `query_` 前綴**） |
| `realized_gains_and_loses` | 已實現損益（**無 `query_` 前綴**；沒有日期參數，只帶 `account`；回傳涵蓋的期間官方未載明） |
| `realized_gains_and_loses_summary` | 已實現損益彙總（沒有日期參數；彙總期間看回傳的 `start_date`／`end_date`） |
| `inventories` | 庫存查詢 |
| `bank_remain` | 銀行餘額 |
| `maintenance` | 維持率 |

> 可賣量怎麼算、整股與零股庫存、委託對帳、交割款手續費欄位：見 `inventory-reconcile.md`。

### 資券配額查詢（股票層級，`sdk.stock`）

`sdk.stock.margin_quota(account, "2330")` → `MarginShortQuota`：`margin_orig_quota`／`margin_tradable_quota`（融資餘額）、`shortsell_orig_quota`／`shortsell_tradable_quota`（融券餘額）、`margin_ratio`／`short_ratio`（融資／融券成數）。

> ⚠️ 這是依 `stock_no` 查詢的**資券配額**（官方用語）；它和個人信用額度、交易所公告的全市場融資融券餘額是什麼關係，官方未載明，請不要直接當成這兩者使用，以富邦官方技術支援的答覆為準。可用額度扣減時點與數量單位官方未載明，送單前當作參考，實際以委託回報為準。官方語意：**成數 `None`＝停資／停券**；額度 `0`＝無額度、`>0` 有額度、`None`＝無限制。下 `Margin`／`Short` 單前可先用它判定停資停券（見 `trading-rules.md` §5）。

### 額度類查詢：能查與不能查

| 想查 | API |
|---|---|
| 某檔股票的資券配額、融資／融券成數 | `sdk.stock.margin_quota(account, stock_no)` |
| 某檔股票可否當沖、現冲券餘額、處置／預收門檻 | `sdk.stock.daytrade_and_stock_info(account, stock_no)`（`daytrade_tradable_quota` 是**現冲券餘額**，不是帳戶的當沖額度） |
| 交割銀行餘額 | `sdk.accounting.bank_remain`（部分交割銀行不支援，會回訊息說明） |
| 融資融券維持率 | `sdk.accounting.maintenance` |
| 應收付交割款 | `sdk.accounting.query_settlement` |

❌ **整戶的電子下單額度、整戶融資／融券信用額度、帳戶當沖額度目前沒有 API**，請在富邦網頁、APP 或洽營業員確認。程式端可用 `bank_remain`＋`query_settlement`（未交割款）自行估算可用資金，但以券商實際受理結果為準。

### 商品參考價與漲跌停查詢（`sdk.stock`，v2.2.5+）

```python
from fubon_neo.constant import MarketType

r = sdk.stock.query_symbol_quote(stock_acc, "2881", MarketType.IntradayOdd)  # 不帶 market_type＝Common 整股
if r.is_success:
    q = r.data
    print(q.reference_price, q.limitup_price, q.limitdown_price, q.last_price)
else:
    print(r.message)            # 例：查無任何資料
```

- `market_type` 只支援 `Common`（整股）、`IntradayOdd`（盤中零股）、`Fixing`（定盤）；其他盤別回「不支援此 MarketType」。支援上市、上櫃標的。
- 回傳採 `is_success`／`message` 形式（不拋例外）。`status` 是 bitmask：1 平盤下可融券賣出、2 平盤下可借券賣出、4 可先買後賣當沖、8 可先賣後買當沖。
- 一次查多檔用 `query_symbol_snapshot(account, market_type, stock_types)`。這兩支只供漲跌停價等商品資訊查詢，不是即時行情；即時報價請用行情 API。
- 零股與整股用同一組漲跌幅（見 `trading-rules.md` §2）。
- 官方文件：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/trade/QuerySymbolQuote

## 🟣 圈存（v2.2.9+）

處置股買進達預收門檻時要先**圈款**（門檻見 `reserve-transfer.md`）、處置股／全額交割股賣出要先**圈券**。入口是 `sdk.stock`（**不是** `sdk.accounting`），4 支五語言皆有。

| method | 用途 | 回傳 `data` |
|--------|------|------|
| `reserve_cash(account, amount)` | 申請圈款（預繳，單位：元） | `ReserveCashRecord`（含 `status`） |
| `query_reserves(account)` | 查詢圈款 | `ReserveCashSummary`（**整戶彙總單一物件，非清單**） |
| `reserve_stock(account, stock_no, quantity)` | 申請圈券（單位：股） | `ReserveStockRecord`（**無 `status` 欄**） |
| `query_reserved_stocks(account)` | 查詢圈券餘額 | `List[ReserveStockItem]` |

> ⚠️ **送出後不可逆、沒有取消介面**；申請類服務時段為交易日 08:00 ～ 14:30；不走委託回報通道（callback 收不到），圈款申請回傳的 `status`（`10` 成功／`90` 失敗）代表是否受理（圈券紀錄沒有 `status`，看 `is_success`），圈款／圈券後續要不要送委託以查詢結果為準；圈款會先扣申請金額千分之四作為預收手續費（不足 50 元以 50 元計），可動用額度看 `query_reserves` 的 `reserved_amount`。錯誤一律走 `is_success`／`message`，`data` 內無錯誤欄位。

→ 完整參數、回傳欄位、範例與常見錯誤見 `reserve-transfer.md`。

## 🟠 期貨期權交易（`sdk.futopt`）

✅ 期貨期權（下單／帳務／條件單）支援 Python / Node.js / C#。Go / C++ 官方支援範圍為「僅支援證券交易帳務及條件單」，未含期貨期權（以富邦官方公告為準）。

```python
from fubon_neo.sdk import FutOptOrder
from fubon_neo.constant import (
    TimeInForce, FutOptOrderType, FutOptPriceType, FutOptMarketType
)

# 期貨下單
order = FutOptOrder(
    buy_sell=...,
    symbol='TXFA4',  # 商品代號（注意月份代碼規則）
    lot=1,
    market_type=FutOptMarketType.Future,
    price_type=FutOptPriceType.Limit,
    time_in_force=TimeInForce.ROD,
    order_type=FutOptOrderType.Auto,
    price="18000",   # 同證券單：price 是字串
)
sdk.futopt.place_order(futopt_account, order)
```

> **複式單**（價差、跨式、勒式、跨月價差）：同一個 `FutOptOrder` 多帶 `buy_sell2`＋`symbol2`。腳的順序有規定、選擇權組合只收 IOC／FOK——見 `combo-orders.md`。

### 期貨期權特有功能

⚠️ method 名以 SDK v2.2.8 為準（注意常見誤寫：`estimate_margin` / `symbol_convert` / `futopt_accounting.inventories` 都不對，正確見下表）。

下單／工具（`sdk.futopt`）：

| method | 用途 |
|--------|------|
| `query_estimate_margin(account, order)` | 商品保證金試算 |
| `convert_symbol(stock_symbol, expiry_date, strike_price?, call_put?)` | 商品代號轉換（第一參數用商品代號，如 `convert_symbol("FITX", "202607")` → `"TXFG6"`；範例慣例同下方註記） |
| `make_modify_price_obj(order_res, new_price)` → `modify_price(account, modify_obj)` | 改價。要先包成 modify 物件再傳入（**證券也一樣**）；直接把 `FutOptOrderResult` 傳進 `modify_price` 會 `TypeError` |
| `make_modify_lot_obj(order_res, lot)` → `modify_lot(account, modify_obj)` | 改量（期貨叫 `lot`，不是 `quantity`）；填改完之後的總口數，0＝刪單 |
| `batch_place_order`／`batch_modify_price`／`batch_modify_lot`／`batch_cancel_order` 等 6 支 | 批次委託，每批最多 30 筆；期權回傳的 `seq_no` 在官方測試環境是空的（官方回傳範例有值），見 `batch-orders.md` |
| `cancel_order(account, order_res)` | 刪單（直接傳 OrderResult 即可） |

- `convert_symbol` 直接**回傳字串**（如 `convert_symbol("FITX", "202607")` → `"TXFG6"`）；第一參數用帳務商品代號（如 `FITX`）。
- **股票期貨代號**：商品代碼（例如台泥 `DFF`、台積電 `CDF`、小型台積電 `QFF`）＋月份碼＋年末碼，例：台泥 2026 年 4 月＝`DFFD6`。其他平台的 `FIDFF04.TF` 這類寫法不能用。
  - 由股票代號找商品代碼：`rest.futopt.intraday.products(type="FUTURE", contractType="S")`，比對每筆的 `underlyingSymbol`（如 `1101`）。同一標的可能有兩個以上的商品（如 `PSF`／`PS1`，`contractSize` 不同，後者是契約調整後的商品），用 `contractSize` 分辨。
  - 現有合約清單：`rest.futopt.intraday.tickers(type="FUTURE", exchange="TAIFEX", contractType="S")`。
  - `convert_symbol` 的第一參數是**帳務商品代號**（`FI`＋商品代碼，例 `convert_symbol("FIDFF", "202604")` → `"DFFD6"`）；直接帶 `DFF` 或股票代號 `1101` 會丟 `ValueError: Symbol Name error`（2026-12-04 官方測試環境實測）。不確定時，直接用上一點的 `tickers` 取得現有合約代碼。
- ⚠️ 期貨 `user_def` 官方規格最長 10 字元。測試環境實測（2026-07-14、2026-10-08）下單回傳顯示完整 10 字元、事後查詢只回前 6 字元，正式環境是否相同官方未載明——要靠 `user_def` 事後過濾的程式，期貨自訂標記控制在 6 字元以內最保險。
- Python 期貨回報 setter：`set_on_futopt_order`／`set_on_futopt_filled`／`set_on_order_futopt_changed`（⚠️ 注意第三個的字序，寫成 `set_on_futopt_order_changed` 會 `AttributeError`）。
- ⚠️ **夜盤時段查委託建議明確帶盤別**：`sdk.futopt.get_order_results(account)` 不帶 `market_type` 時查的是哪個盤別、哪一天，官方說明未寫完整，請以富邦官方技術支援的答覆為準。夜盤時段（尤其過了午夜）請明確指定：`sdk.futopt.get_order_results(account, FutOptMarketType.FutureNight)`（選擇權夜盤用 `OptionNight`，期貨與選擇權要分兩次查），並核對查回的委託是否涵蓋當晚開盤後下的單。`get_order_results_detail` 同樣有 `market_type` 參數。
- ⚠️ **歷史查詢、條件單查詢與證券同名，但參數位置不同**（SDK v2.5.0 簽名；2026-12-03 官方測試環境實測），不要照證券寫法搬過來：
  - `sdk.futopt.filled_history(account, market_type, start_date, end_date?)`：盤別 `market_type` **必填、在第 2 個**，例 `sdk.futopt.filled_history(account, FutOptMarketType.Future, "20261202", "20261203")`。照證券寫法把日期放第 2 個會丟 `TypeError`（`'str' object cannot be converted to 'FutOptMarketType'`）。
  - `sdk.futopt.order_history(account, start_date, end_date, market_type?)`：`end_date` **必填**，只帶起日會丟 `TypeError`。
  - `sdk.futopt.get_condition_order(account, market_type?, condition_status?)`、`sdk.futopt.get_condition_history(account, start_date, end_date, market_type?, history_type?)`：盤別排在狀態／類型之前，而且要用條件單的列舉 `FutOptConditionMarketType`；傳 `FutOptMarketType` 會丟 `TypeError`（反過來，`filled_history`／`order_history` 只收 `FutOptMarketType`，兩個列舉不能互換）。選填參數建議用關鍵字帶（`condition_status=...`、`history_type=...`），避免放錯位置。
  - **查詢範圍**：官方文件記載期權的歷史委託、歷史成交「可查詢最近兩日之歷史資料」（證券才是每次最多 30 日的區間）。2026-12-03 官方測試環境實測，帶三週的區間有回傳較早日期的資料，區間超過 30 日回 `Maximum query period is 30 days`；正式環境能查多久以官方文件為準，不要把「查得到整個月」當成前提。要留存較久的期權委託與成交紀錄，請每日自行存檔，或以對帳單為準。

期貨帳務（`sdk.futopt_accounting`，**沒有 `inventories`**）：

| method | 用途 |
|--------|------|
| `query_margin_equity(account)` | 保證金權益數（回傳的 `date` 官方說明為「查詢日期」；非交易時段含假日的更新時點官方未載明，不要只憑 `date` 判斷資料是否為最新） |
| `query_single_position(account)` | 單式部位：每筆一個商品 |
| `query_hybrid_position(account)` | 混合部位：組合部位合成一筆，`is_spread=True`，各腳明細在 `spreads`；一般部位 `is_spread=False`、`spreads=None` |
| `close_position_record(account, start_date, end_date?)` | 平倉紀錄 |

- 有價差／組合部位、要看整組 → 用 `query_hybrid_position`；要逐腳看每個商品 → 用 `query_single_position`。單式部位物件沒有 `is_spread` 欄位（官方欄位表有列，但官方回傳範例與 Node.js 套件的型別宣告都沒有），判斷組合請用混合部位。
- **沒有部位／區間內沒有平倉時的回傳依版本不同**：v2.5.0 起 `query_single_position`、`close_position_record` 回 `is_success=True`＋空清單；v2.4.0 以前回 `is_success=False`、`message` 為「查無任何資料」。要同時相容兩種版本，就把「`is_success=False` 且訊息是查無任何資料」與「空清單」都當成沒有資料，其他訊息才當錯誤。
- **期貨已實現損益**：當日期貨平倉損益看 `query_margin_equity` 的 `fut_realized_pnl`（權益數彙總，非逐筆）。`close_position_record` 只有平倉成交價、口數、手續費、交易稅，**沒有損益欄位**，也沒有對應的新倉成本——要逐筆計算需自己保存新倉成交紀錄來配對。選擇權的 `opt_pnl` 是未平倉浮動損益，不是已實現。

### 月份代碼

期權商品代碼＝商品代碼＋月份碼＋西元年末碼（例：`TXFK6`＝臺股期貨 2026 年 11 月）。這是期交所的編碼方式，**不是 CME 月份碼**（CME 的 F／G／H…套進來全錯）：
- 期貨：`A`～`L`＝1～12 月
- 選擇權：買權 `A`～`L`、賣權 `M`～`X`＝1～12 月，履約價放在月份碼前面（`TXO20000D4`）
- 不要自己拼，用 `sdk.futopt.convert_symbol(帳務商品代號, "yyyyMM")` 轉換，或直接查 `intraday.tickers` 拿現有合約清單。官方對照表：參數對照表 `Month` 一節。

## 🔴 條件單

→ 詳見 `conditional-orders.md`（method 對照、完整 Python 範例、Enum 速查、期貨夜盤限制）。

## Callback 註冊（交易事件）

### Python
```python
def on_order(err, order_result): print('order:', order_result)
def on_order_changed(err, order_result): print('changed:', order_result)
def on_filled(err, filled_data): print('filled:', filled_data)
def on_event(code, content): print('event:', code, content)   # 第一個參數是事件代碼（字串，如 "300"），不是錯誤

sdk.set_on_order(on_order)
sdk.set_on_order_changed(on_order_changed)
sdk.set_on_filled(on_filled)
sdk.set_on_event(on_event)
```

### C#
```csharp
sdk.OnOrder += (err, orderResult) => { ... };
sdk.OnOrderChanged += (err, orderResult) => { ... };
sdk.OnFilled += (err, filledData) => { ... };
sdk.OnEvent += (code, msg) => { ... };   // code 是事件代碼字串
```

⚠️ 期貨期權有獨立 callback：`OnFutoptOrder` / `OnFutoptOrderChanged` / `OnFutoptFilled`。

`set_on_event` 收的是**交易連線**事件（`200` 登入、`300` 斷線、`301` 心跳未回應、`302` 自己登出、`304` API Key 被異動…），代碼是字串；建議在登入前註冊（2026-11-12 官方測試環境實測：登入前註冊可收到登入過程中的 `200`；官方範例是登入成功後才註冊）；完整代碼表與斷線後恢復流程見 `login-flows.md`「交易連線生命週期」。行情 WebSocket 的斷線請監聽行情用戶端的 `disconnect` 事件（見 `websocket-lifecycle.md`「斷線重連」）。

**交易 callback 在哪裡執行**（Python，v2.4.0 實測）：`set_on_order`／`set_on_filled`／`set_on_event` 等交易 callback 都在 SDK 的同一條背景執行緒上**依序**執行，一次一個、不會同時進來；不是主執行緒。所以：不要在 callback 裡直接更新 GUI、不要做耗時工作（會讓後面的回報排隊延遲）；與主執行緒共用的資料要加鎖，或把回報丟進 `queue.Queue` 由主程式處理。

## 目前沒有提供的資料（不要找替代 endpoint）

| 想要的資料 | 現況 | 可以怎麼做 |
|---|---|---|
| 歷史逐筆成交（tick） | 沒有；`intraday.trades` 沒有日期參數，只有最近一個交易日（見上方「成交明細」節的實測） | 每天收盤後用 `intraday.trades` 翻頁存檔，自己累積 |
| 歷史五檔／委託簿 | 沒有；五檔只有即時（WebSocket `books`、證券 `intraday.quote` 的 `bids`／`asks`） | 盤中訂 `books` 自己存 |
| 券商分點買賣超 | 沒有 | 法人層級的進出可用 `ownership.institutional_trades`（三大法人買賣超，v2.4.0+）；分點層級的需求可來信 `pm.trading.sec@fubon.com` 提出 |
| 交易日曆（休市日） | 沒有 | 依交易所公告的休市日期設定排程；執行時以回應的 `date` 確認資料日期 |
| 市值、發行股數（權值排序） | 沒有 | 見上方「快照」節：用 ETF 成分股取市值前段名單 |
| 海外市場、複委託 | 沒有 | 見 `language-version-matrix.md` |

遇到清單外的需求，先查本檔與官方 llms-full.txt；查不到時，先給 SDK 內做得到的最接近做法（像上表的自己存檔累積、改用相近的端點），再說明這項目前未提供並附官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）；不要導去外部資料源。

## 不在 skill 範圍的、要查官方文件的

- 完整參數列表跟回傳 schema → llms-full.txt 對應段落
- 條件單細節參數 → llms-full.txt 「條件單參數對照表」
- 月份代碼完整對照 → llms-full.txt 期貨「參數對照表」的 Month 一節
- 完整錯誤碼對照 → llms-full.txt 「錯誤碼與狀態碼對照表」
