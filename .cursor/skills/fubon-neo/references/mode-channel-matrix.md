# Mode × Channel × 市場矩陣

## 行情 Mode 對照

`init_realtime()` 預設是 **Speed**。要其他 channel 必須切 Normal。

```python
sdk.init_realtime()              # default = Speed
sdk.init_realtime(Mode.Speed)    # 顯式 Speed
sdk.init_realtime(Mode.Normal)   # 切 Normal
```

| Mode | 特性 | 適用情境 |
|------|------|---------|
| **Speed** | Low Latency | 對延遲較敏感、只需成交價與五檔的即時報價 |
| **Normal** | 完整資訊（含 K 線、聚合） | 一般行情顯示、技術分析 |

## Channel × Mode × 市場 全矩陣

| Channel | Speed (證券) | Normal (證券) | Speed (期貨) | Normal (期貨) | 說明 |
|---------|:----------:|:------------:|:----------:|:------------:|------|
| `trades` | ✅ | ✅ | ✅ | ✅ | 最新成交資訊 |
| `books` | ✅ | ✅ | ✅ | ✅ | 最佳五檔委買委賣（證券：不要假設一定有 5 檔，取值前先判斷陣列長度，見 `api-quick-reference.md`「五檔 `bids`／`asks`」） |
| `indices` | ✅ | ✅ | ❌ | ❌ | 指數行情（**僅證券**，期貨 channel 不存在） |
| `aggregates` | ❌ | ✅ | ❌ | ✅ | 聚合資料（**Speed 不支援**） |
| `candles` | ❌ | ✅ | ❌ | ✅ | K 線（**Speed 不支援**） |

## 期貨期權進階行情欄位（v2.2.9+）

需 SDK **v2.2.9 以上**才會收到；舊版收不到這些欄位。

| Channel | 新增欄位 | 說明 |
|---|---|---|
| `books`（期貨） | `derivedBid` / `derivedAsk` | 衍生最佳一檔（延伸一檔），各含 `price`／`size`。主要出現在**價差合約**的衍生報價；一般期貨通常 `price=0`／`size=0`（**無衍生檔位時是 0，不是缺欄位**） |
| `books`／`trades`（期貨） | `isTrial` | 試撮階段（開盤前試撮，以及盤中緩撮／試撮）為 `true`；**正常撮合時這個鍵通常直接不存在**——判斷請用 `data.get('isTrial') is True`（Node.js：`data.isTrial === true`），不要用 `data['isTrial']` 取值或拿 `== False` 判斷 |
| `aggregates`（期貨） | `lastTrial` | 開盤前試撮階段的最後一筆試撮揭示，含 `bid`／`ask`／`price`／`size`／`time`／`serial` |

⚠️ 試撮階段若無實際試撮成交，`trades` 頻道的 `trades[0].price`／`size` 會是 `0`——這是預期值，不是資料異常。

**證券 `trades` 也一樣要防欄位缺席**：證券 trades 必定有的只有 `symbol`、`type`、`exchange`、`time`、`serial`；`price`、`size`、`bid`、`ask`、`volume` 都可能不在訊息裡，布林旗標只在成立時出現（官方欄位表）。試撮階段的訊息會帶 `isTrial: true`（官方欄位表），這些不是成交，先 `if d.get('isTrial'): continue`，取價一律用 `d.get('price')` 並處理 `None`。

⚠️ 期貨 WebSocket 的 `trades`／`books` 在開盤前會推試撮訊息（`isTrial: true`、`total` 各項為 0），所以 WS 收到的第一筆 `trades` 訊息可能是試撮、時間早於 REST `intraday.trades` 的第一筆正式成交——REST 預設只回正式撮合，要看試撮明細另外帶 `isTrial=True` 查。統計成交量、觸發到價時先濾掉 `isTrial` 為 true 的訊息。不想收試撮訊息可在 `init_realtime(..., version={'futopt': 'v1.0'})` 指定期權連線版本（`aggregates` 在兩個版本都會推試撮期間的更新）。

**期權 `total` 欄位語意**（`intraday.quote` 與 WS `aggregates`／`trades`）：`tradeVolume`＝累計成交量（口）；`totalBidMatch`／`totalAskMatch`＝**累計委買／委賣成交筆數**（單位是筆，不是口）。期權**沒有**證券那種內外盤量（`tradeVolumeAtBid`／`tradeVolumeAtAsk`），也沒有累計成交筆數（`transaction`）。不要把 `totalBidMatch`／`totalAskMatch` 當成內外盤成交量，兩者相加也不等於口數或成交筆數（2026-10-15 TXFJ6 日盤：59,301＋58,008 vs 81,787 口）。試撮階段這三個值都是 0。
- 期權當日沒有「累計成交筆數」欄位。需要近似值時，可以把當日 `intraday.trades` 全部翻頁後計算列數（每列是一筆成交明細），但官方沒有把它定義為交易所的成交筆數統計；**不要用 `totalBidMatch + totalAskMatch` 推算**。歷史分 K 可用 `futopt.historical.candles` 的 `fields="transaction"`。

## 訂閱範例

### Python / Node.js（dict 風格）

```python
# 證券單檔
stock.subscribe({'channel': 'trades', 'symbol': '2881'})

# 證券多檔
stock.subscribe({'channel': 'trades', 'symbols': ['2330', '2881']})

# 證券盤中零股
stock.subscribe({'channel': 'trades', 'symbol': '2881', 'intradayOddLot': True})

# 指數
stock.subscribe({'channel': 'indices', 'symbol': 'IX0001'})  # 發行量加權股價指數（大盤）

# 期貨
futopt.subscribe({'channel': 'trades', 'symbol': 'TXFA4'})
```

### C#（enum + method 風格）

```csharp
// 證券單檔
stock.Subscribe(StockChannel.Trades, "2881");

// 證券多檔
stock.Subscribe(StockChannel.Trades, "2330", "2881");

// 盤中零股
stock.Subscribe(StockChannel.Trades, new StockSubscribeParams {
    Symbol = "2881",
    IntradayOddLot = true
});

// 指數
stock.Subscribe(StockChannel.Indices, "IX0001");
```

## 取消訂閱

訂閱會回傳 `id`，取消用該 id：

```python
# 收到訂閱事件後保存 id
# {"event": "subscribed", "data": {"id": "xxx", ...}}
stock.unsubscribe({'id': 'xxx'})
```

## 常見錯誤情境

### 「我訂 candles 但收不到資料」

→ 先確認是不是在 Speed mode 訂 candles。Speed 不支援 candles／aggregates：Python 的 `subscribe()` 會直接丟 `ValueError: Speed mode doesn't support candles channel`、訂閱不會送出（2026-12-04 官方測試環境實測），Node.js 同樣丟例外。訂閱寫在 `authenticated` callback 裡時，這個例外可能讓 `connect()` 改丟 `authentication timeout`，要看 `error` 事件或 traceback 才看得到原因。
→ 解：`init_realtime(Mode.Normal)` 後重新 connect + subscribe。

### 「我用 sdk.marketdata.websocket_client.futopt 訂 indices 收不到指數行情」

→ 期貨 client 沒 indices channel。指數只在 stock client 有。
→ 改 `sdk.marketdata.websocket_client.stock.subscribe({'channel': 'indices', 'symbol': 'IX0001'})`。

### 「我訂閱成功但 message 收到的不是我要的格式」

→ 先確認是不是把 JSON 字串當 dict 用（`message` 事件收到的是字串，見 `websocket-lifecycle.md`「訊息格式」）。
→ 官方把 Normal 稱為「完整資訊」模式，但各頻道只有一份欄位表、沒有分模式列出差異；實測期貨 `trades`／`books` 在兩種模式的欄位相同（2026-12-04 官方測試環境實測）。需要 `candles`／`aggregates` 就切 Normal。具體 schema 請查 llms-full.txt 對應 channel 章節（搜「Receive data」）。

### 「candles 頻道可以訂 5 分 K 嗎？一根 K 收完前會一直推嗎？」

→ WebSocket `candles` **只有 1 分 K**，沒有 timeframe 參數。盤中每有新成交就推一次「當下這根 1 分 K」的最新開高低收量，同一分鐘會收到多則、`date` 相同（2026-12-04 官方測試環境實測，期貨夜盤）。用 `date` 當 key 覆蓋同一根，`date` 換了才代表上一根收完。
→ 要 5 分 K：自己用 1 分 K 聚合（`date` 往下取整到 5 分鐘），或用 REST `intraday.candles(symbol=..., timeframe="5")` 取當日已收的 5 分 K（初始化或斷線補值用，不要拿來輪詢）。
→ 只有 Normal mode 能訂 candles（Speed 不支援）。

## 常見指數 symbol（給 stock indices channel）

下表名稱以 `intraday.tickers(type="INDEX")` 回傳的 `name` 核對（2026-12-04 官方測試環境實測）：

| Symbol | 名稱 |
|--------|------|
| IX0001 | 發行量加權股價指數（大盤） |
| IX0043 | 櫃買指數 |
| IX0027 | 電子工業類指數 |
| IX0028 | 半導體類指數 |
| IX0039 | 金融保險類指數 |

⚠️ **`IR` 開頭是「報酬指數」**（把股利再投入），例如 `IR0001`＝發行量加權股價報酬指數，點數與大盤差很多（2026-10-15：IX0001 約 4.8 萬點、IR0001 約 11 萬點）；畫大盤請用 `IX0001`。
完整代號與名稱用 `rest.stock.intraday.tickers(type="INDEX", exchange="TWSE")` 查（上櫃改 `exchange="TPEx"`），以回傳的 `name` 為準。**`IX0002`～`IX0006` 目前沒有提供**：不在清單裡，`ticker`／`quote`／`historical.candles` 都回 404（2026-12-04 官方測試環境實測）。

## 期貨夜盤：訂閱與快照是兩種拼法

期貨／選擇權盤後時段要拿夜盤資料，**WebSocket 與 REST 的參數名不一樣，兩邊都要帶**：

| 介面 | 參數 | 寫法 |
|---|---|---|
| WebSocket `subscribe` | `afterHours`（**駝峰、布林**） | `ws.subscribe({"channel": "trades", "symbol": "TXF1!", "afterHours": True})` |
| REST `intraday.*` | `session`（`quote`／`ticker`／`candles`／`trades`／`volumes` 是**全小寫字串** `"afterhours"`；`products`／`tickers` 官方參數是大寫 `"AFTERHOURS"`） | `rest.intraday.quote(symbol="TXF1!", session="afterhours")` |

⚠️ **少帶不會報錯**：WS 少帶 `afterHours` 在夜盤時段收不到 data（訂閱照樣回 `subscribed`），REST 少帶 `session` 拿回的是日盤最後狀態（2026-12-04 官方測試環境實測）。畫面上的表現是「連得上、沒有錯誤訊息、就是不動或停在舊值」，容易被誤判成連線問題。

**日盤、夜盤是兩筆獨立訂閱**：同一條連線可以同時訂同一商品的 `afterHours: False`（日盤）與 `afterHours: True`（夜盤），各回一個不同的 `id`，`subscriptions()` 也各列一筆（2026-12-04 官方測試環境實測）；是否各佔 1 個訂閱額度官方未載明，估算時建議各算 1 個（trades＋books 日夜盤都訂以 4 個估，見 `websocket-lifecycle.md`「連線上限」）。`afterHours: True` 只收夜盤，不會連日盤一起收；要 24 小時不中斷就兩組都訂，或依時段切換（收盤後 `unsubscribe` 已結束的那組）。
- 盤前建立的 `afterHours: False` 訂閱在 15:00 之後收不到夜盤資料（2026-12-04 官方測試環境實測）；不用斷線重連，在同一條連線上補送 `afterHours: True` 的訂閱即可。
- `subscribed`／`unsubscribed`／`subscriptions` 回應**沒有獨立的事件名**，都從 `message` 事件進來（JSON 字串，用 `event` 欄位分辨）；認證結果另有獨立事件（`authenticated`，認證失敗時是 `unauthenticated`）。

證券沒有這組參數；盤後時段的定義見 `trading-rules.md`。參考實作：`scripts/watch_board.py`（`--night`）。
