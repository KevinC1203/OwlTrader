# WebSocket 連線生命週期完整指南

## 目錄

- [連線上限](#連線上限)
- [行情 REST 速率限制](#行情-rest-速率限制每分鐘請求數)
- [即時行情：用 WebSocket，不要 REST 輪詢](#即時行情用-websocket不要-rest-輪詢)
- [標準連線 sequence](#標準連線-sequence)
- [多連線範例（>300 訂閱）](#多連線範例要訂超過-300-訂閱時)
- [Heartbeat / Ping-Pong](#heartbeat--ping-pong)
- [認證事件](#認證事件)
- [盤前何時建立訂閱](#盤前何時建立訂閱)
- [斷線重連策略 + 禁忌](#斷線重連)
- [重連後狀態補齊](#重連後狀態補齊實戰建議)
- [半死連線與斷流偵測（liveness watchdog）](#半死連線與斷流偵測liveness-watchdog)
- [錯誤與斷線訊息分流（1001／502／連線數／訂閱數）](#錯誤與斷線訊息看出現在哪裡訊息文字不要只看數字)
- [被 ban 後的處理](#被-ban-後的處理)

## 連線上限

| 限制項目 | 上限 | 違反後果 |
|---------|------|---------|
| 同時連線數 | **證券 7 條、期貨/選擇權 7 條**（兩個市場的官方速率限制頁各寫 7 連線） | 超過上限的新連線會收到 `Maximum number of connections reached` 後被伺服器關閉；兩個市場是否分開計算、是否以整個帳號跨機器跨程式合計，官方未載明（見下方說明） |
| 單條連線訂閱數 | **300 訂閱** | 請自行把每條連線控制在 300 以內；超過時會在 `message` 事件收到 `Subscription limit exceeded` 的 error（見「錯誤與斷線訊息」），**不要依賴錯誤事件來發現超量** |
| 短時間重連次數 | （未公開具體數字） | 被視為惡意攻擊，連線請求被阻擋，回應 404（以 IP 或帳號封鎖，官方未載明） |

> ⚠️ **7 條是兩個市場的官方速率限制頁各自寫的數字。** 證券與期貨/選擇權各用自己的 WebSocket client
> （`websocket_client.stock`／`websocket_client.futopt`）。兩個市場是否分開計算（同時做兩個市場能不能用到 14 條），
> 以及是否以整個帳號、跨機器與程式合計，官方都未載明，請以富邦官方技術支援的答覆為準。規劃時建議保守估算：
> 把所有機器、所有程式同時在線的連線一起算，並在程式裡處理 `Maximum number of connections reached`。
> 本文其他地方寫「7 條」時，指該市場速率限制頁的數字。

### ⚠️ 單條連線的訂閱上限：以官方記載為準，規劃時以「檔數 × 頻道數」保守估算

官方對單一連線上限有兩種寫法，計算單位不同：速率限制頁寫「單一連線 300 訂閱數」，建立連線頁寫「每條連線可訂閱 300 檔」。官方訂閱回應的範例中，每個「頻道＋代號」各有一個 `id`。上限以官方記載為準；單一連線（Speed 模式）訂到 481 個（331 檔的 `trades`／`books`）都沒有被拒，`subscriptions()` 也回 481 筆（2026-12-04 官方測試環境實測）——測試環境無法驗證這個上限，不能據此認定正式環境可以超過 300。確切的計算單位請以富邦官方技術支援的答覆為準。

規劃時建議以「**檔數 × 頻道數**」合計不超過 300 保守估算（同一檔同時訂 `trades` 與 `books` 算 2 個；期貨同一商品日盤 `afterHours: False` 與夜盤 `afterHours: True` 都訂時再各算 1 個，見 `mode-channel-matrix.md`「期貨夜盤：訂閱與快照是兩種拼法」）：

| 情境 | 檔數 × 頻道數 | 保守估算下單條連線夠不夠 |
|---|---|---|
| 200 檔 × `trades` | 200 | ✅ |
| 200 檔 × (`trades` + `books`) | **400** | ❌ 超過 300，建議拆 2 條 |
| 150 檔 × (`trades` + `books`) | 300 | ✅ 剛好 300 |

→ **估連線數前先確認要訂幾個頻道**：訂多個頻道時只按檔數估，可能少估。

> **出處**：官方速率限制頁 `/docs/market-data/rate-limit` 載明「單一連線 300 訂閱數；可同時開啟 7 連線」；官方建立連線頁載明「WebSocket 每條連線各可訂閱 300 檔標的」。
> https://www.fbs.com.tw/TradeAPI/docs/market-data/rate-limit

### ⚠️ 「一條連線」到底是哪個動作建立的

**算一條連線的是 `ws.connect()`，不是 `init_realtime()`，更不是 `login()`。**

- 限制是用「**連線**」算的，不是用「登入」算的 → **登入一次，底下就可同時開多條 WebSocket 連線**（上限見上表；不是登入 7 次）。
- `sdk.init_realtime(Mode)`：**初始化**行情模組（決定 Speed/Normal、取得 websocket client 物件），此時會向行情服務取得授權，但**還沒建立行情 WebSocket 連線、不算連線數**——真正建立連線的是下一步的 `connect()`。這一步容易被誤解成「已經連上了」，導致把連線數算在 `init_realtime()` 上。（`init_realtime()` 這一步就會連網換取行情授權，網路不通時可能在這一步就失敗，不一定到 `connect()` 才出錯。）
- `ws.connect()`：**真正撥一條 WebSocket 連線並認證** → 計入連線數上限的是這一步開出的連線（證券 7／期貨 7；兩個市場是否分開計算見上方說明）。
- 一句話：**1 條連線 = 1 次成功的 `ws.connect()`**；單條連線的訂閱上限見上方「單條連線的訂閱上限」（保守以檔數 × 頻道數合計 300 估算），超過才需要多條。

> **登入一次即可開多條**：每呼叫一次 `sdk.init_realtime()` 會換一組新的行情 client（`sdk.marketdata` 被替換），先把上一組的 `websocket_client.stock`／`futopt` 存到自己的變數再呼叫下一次，就能同時持有多條連線。**舊的 client 不會因為再次 `init_realtime()` 而自動斷線**——沒留參照又沒 `disconnect()` 的連線會一直佔著名額。

## 行情 REST 速率限制（每分鐘請求數）

官方速率限制頁列出的額度：

| API 群組 | 上限 |
|------|------|
| 日內行情 intraday | 300 / min |
| 行情快照 snapshot | 300 / min |
| 歷史行情 historical | 60 / min |

超過會收到 `429 Rate limit exceeded`，需等 1 分鐘。

**技術指標 `technical`、股務事件 `corporate_actions`、持股結構 `ownership` 的每分鐘額度官方未載明**，是否與上表某一組合併計算也未載明。批次查詢（逐檔查技術指標、補歷史股務或籌碼資料）時保守節流：每秒不超過 1 次，股務事件再放慢（例如每 2 秒 1 次）；收到 `429` 就等 1 分鐘再繼續，不要立刻重送。

**官方寫的是「Web API 速率限制為所有連線共用」**：開幾條連線都共用同一份每分鐘額度。額度是否以帳號（登入身分）計、跨程式與語言合計，以及同一群組內的 endpoint（例如 `historical` 的 `candles`＋`stats`）是否合計，官方未載明，請以富邦官方技術支援的答覆為準。建議保守估算：同一帳號的所有程式、同一群組的 endpoint 合併計算，多程式並行時在程式外統一節流，不要各自算 60 次。

> 本表是**行情**額度，與下單／帳務的交易 session 速率限制（連線數 10、下單 50/秒、批次 10/秒、帳務查詢 5/秒）是官方分列在兩頁的兩組限制，錯誤訊息也不同（行情吃 `429`，交易吃 `業務系統流量控管`）。

**偶發 5xx／`Connection closed`／`Remote end closed connection`**：行情 REST 每次呼叫都是獨立請求，遇到這類錯誤建議先**退避重試**（例如 1、2、4 秒，最多 3 次），不必先重新 `init_realtime()`。重新 `init_realtime()` 會換掉 `sdk.marketdata` 底下所有行情 client，**已連著的 WebSocket 不會跟著關**——如果真的要重 init（例如持續回認證錯誤），先對手上的 WebSocket client 呼叫 `disconnect()`，再重 init、重連、重新訂閱。重試仍失敗再回報富邦官方技術支援管道。連線層錯誤丟出的 `FugleAPIError` 沒有 `status_code`（為 None），訊息以 `ConnectionError:` 開頭，可據此和 HTTP 錯誤分開處理。

## 即時行情：用 WebSocket，不要 REST 輪詢

**要「即時」就訂 WebSocket；REST 是快照與歷史，不是串流。**用 `intraday.quote` 迴圈輪詢當即時行情是常見的錯誤整合方式：

- REST 有 **300 req/min** 上限——10 檔股票每 2 秒輪一次就撞頂，超過後收到 `429`、要等 1 分鐘
- 輪詢拿到的是**兩次請求之間的快照**，逐筆成交（trades）與五檔變化（books）會漏
- WebSocket 訂閱一次就持續推播，單一連線就能訂多檔（上限見「連線上限」，保守以檔數 × 頻道數合計 300 估算）

REST 的正確角色（搭配 WS，不是取代 WS）：

1. **啟動／開盤前初始化**：`snapshot.quotes`／`intraday.quote` 建立現值基準
2. **斷線後補值**：見「重連後狀態補齊」
3. **歷史資料**：`historical.candles` 等

## 標準連線 sequence

每條 WebSocket 連線正確的生命週期：

```python
import json

# 1. SDK 初始化 + 登入
sdk = FubonSDK()
sdk.apikey_login(...)

# 2. 初始化行情模組（決定 Mode；此時會取得行情授權，但還沒建立行情 WebSocket 連線，不算連線數）
sdk.init_realtime(Mode.Speed)  # 或 Mode.Normal

# 3. 取得 WebSocket client（證券/期貨）
ws = sdk.marketdata.websocket_client.stock
# ws = sdk.marketdata.websocket_client.futopt  # 期貨

# 4. 定義並註冊 callback（必須在 connect 之前）
def handle_message(raw):
    msg = json.loads(raw)          # ⚠️ message 事件收到的是 JSON「字串」，先解析再取值（見下方「訊息格式」）
    if msg.get('event') == 'data':
        print(msg['data'])

def handle_authenticated(message): # 此事件收到的已是 dict（與 message 事件型別不同）；必收 1 個參數
    ws.subscribe({'channel': 'trades', 'symbol': '2881'})  # ⭐ 訂閱統一寫在這裡

ws.on('message', handle_message)
ws.on('connect', handle_connect)
ws.on('disconnect', handle_disconnect)   # def handle_disconnect(code, message, *reason)——見「斷線重連」
ws.on('error', handle_error)             # 一定要註冊：沒有 error listener 時，callback 一拋例外連線就會被關閉
ws.on('authenticated', handle_authenticated)

# 5. 連線（← 這一步才真正建立 WebSocket，1 次成功 connect() = 計入「該市場 7 條」的 1 條）
ws.connect()
# 訂閱由 authenticated callback 觸發：等認證完成再訂閱；重連完成後也會再走一次（重訂閱天然發生）
```

⚠️ **少任何一步都會壞**：
- 沒 login → init_realtime 會失敗
- 沒 init_realtime → 還沒有行情用戶端可用（v2.5.0 Python 讀取 `sdk.marketdata` 會丟 `AttributeError`，Node.js 為 `undefined`）
- callback 沒註冊就 connect → 訊息收不到
- connect 還沒完成就 subscribe → 連線還沒建立時，Python 會直接丟例外（`Connection is already closed.`）；認證完成前送出的訂閱伺服器怎麼處理，官方未載明——一律等 `authenticated` 後再訂
- 把 JSON 字串當 dict 取值 → callback 內 TypeError；有註冊 `error` 事件時轉成 error 事件，沒註冊時連線直接被關閉，表象為「畫面永遠沒資料」或「收到第一筆就斷線」（見「訊息格式」）
- 沒註冊 `error` 事件 → callback 任何例外都會讓連線被關閉

## 訊息格式：`message` 事件收到的是 JSON 字串

`ws.on('message')` 的 payload 是**原始 JSON 字串**（SDK 原樣轉發，不代為解析）；`authenticated` 事件收到的則是解析後的 dict——**兩個事件型別不一致**；遇到「訊息有來但取不到值」先查這一點。

```python
import json

def handle_message(raw):
    try:
        msg = json.loads(raw)                 # str → dict
    except json.JSONDecodeError:
        print('non-JSON:', repr(raw)[:100]); return
    event = msg.get('event')                  # 'data' / 'heartbeat' / 'pong' / 'error' ...
    if event == 'data':
        d = msg['data']                       # 欄位以官方 trades/books 頻道文件為準
        print(d.get('symbol'), d.get('price'))
```

- **Node.js**：`const msg = JSON.parse(message)`
- **C#**：`OnMessage` 收到的同樣是字串（2026-09-16 正式環境實測，SDK v2.4.0）——`JsonSerializer.Deserialize<JsonElement>(msg)`
- **Python 的 `disconnect`**：callback 收 `(code, message)`；SDK 健康檢查逾時斷線時會**多帶第 3 個參數** `{'reason': 'health-check-timeout'}`。只宣告兩個參數的 handler 在這種斷線時根本不會被正確呼叫（重連邏輯不會執行）——一律寫成 `def on_disconnect(code, message, *reason)`。
- **Node.js 的 `disconnect`**：callback 收 `(event, reason)`。`event` 是 CloseEvent，**`JSON.stringify(event)` 會印出 `{}`**，要讀 `event.code`、`event.reason`；`reason` 只有 SDK 健康檢查逾時才會帶，內容為 `{ reason: 'health-check-timeout' }`。
- ⚠️ **callback 內的例外**：有註冊 `error` 事件時，例外會轉成 `error` 事件、連線不斷；**沒註冊 `error` 事件時，callback 一拋例外連線就會被關閉**（表象：收到第一筆資料就斷線，或「畫面永遠沒資料」）。一律註冊 `ws.on('error', ...)`，handler 最外層再包 try/except 印 traceback。
- **callback 跑在 SDK 的背景接收執行緒，不是 GUI 主執行緒**：PySide／PyQt／Tkinter 等 GUI 元件只能在主執行緒更新，在 callback 裡直接改畫面會讓程式崩潰或連線中斷。callback 只做 `json.loads` 後把資料丟進 `queue.Queue`（Qt 可用 signal），由主執行緒取出更新畫面。
- **callback 要快進快出**：同一條連線的所有訊息排隊在同一條執行緒處理，callback 裡寫檔、打 REST、做重計算會讓後面的訊息延遲，看起來像行情停住；處理時間長時，SDK 的健康檢查也可能誤判連線逾時而斷線。重的工作丟到別的執行緒。
- 第一次接任何頻道，先印 `repr(raw)[:200]` 確認實際格式再寫消費邏輯（repr 有引號＝字串）
- 證券 `books` 的 `bids`／`asks`：官方欄位表寫「最佳五檔」，但沒有保證每則都有 5 檔——取值前先判斷陣列長度與是否為空，也不要把 `price` 為 0 的檔位直接濾掉，說明見 `api-quick-reference.md`「五檔 `bids`／`asks`」

## 多連線範例（要訂超過 300 訂閱時）

> 每條連線各呼叫一次 `init_realtime()` 取得獨立 client，並自己保存參照（下例存進 `websockets` list）。算連線數的是每次成功的 `ws.connect()`；連線數上限的計數範圍（是否以整個帳號、跨機器與程式加總）官方未載明，規劃時建議把所有機器、所有程式同時在線的連線一起算。

要訂 1,000 檔股票的**單一 channel**，至少分到 4 條連線（每條 ≤300 訂閱；證券最多 7 條）。
⚠️ 若同一批 1,000 檔要同時訂 `trades` ＋ `books`，以保守估算（檔數 × 頻道數）是 **2,000**，需要 7 條、已到證券的連線上限——**規劃時把頻道數乘進去，別只用檔數估**（計算單位見「連線上限」）。

### Python

```python
from fubon_neo.sdk import FubonSDK, Mode

def make_handlers(name):
    # ⚠️ Python WS 事件 callback 一律宣告成能接收事件參數的簽名（即使不用也要收）；
    #    寫成 0 參數（如 def on_auth(): ...）會 TypeError → 認證中斷 → 表象為連線 timeout
    #    各事件參數個數（SDK v2.4.0 起；v2.3.0 的健康檢查逾時斷線只帶 2 個參數）：connect 0、message 1（JSON 字串）、authenticated 1（dict）、
    #    disconnect 2 個（code, message），健康檢查逾時時 3 個（多一個 {'reason': 'health-check-timeout'}）
    #    → 不確定時一律 def handler(*args) 接住，再依事件取值
    def on_msg(raw): print(f'[{name}] {raw}')  # raw 是 JSON 字串，取值前先 json.loads（見「訊息格式」）
    def on_conn(*args): print(f'[{name}] connected')   # connect 事件實測不帶參數；用 *args 最保險
    def on_disc(code, msg, *reason): print(f'[{name}] disconnect: {code} {reason}')
    def on_err(err): print(f'[{name}] error: {err}')
    return on_msg, on_conn, on_disc, on_err

sdk = FubonSDK()
sdk.apikey_login(...)

websockets = []
for i in range(4):  # 本例 4 條（證券上限 7 條，見「連線上限」）
    sdk.init_realtime()
    ws = sdk.marketdata.websocket_client.stock
    on_msg, on_conn, on_disc, on_err = make_handlers(f'ws{i}')
    ws.on('message', on_msg)
    ws.on('connect', on_conn)
    ws.on('disconnect', on_disc)
    ws.on('error', on_err)
    ws.connect()
    websockets.append(ws)

# 1000 檔分到 4 條（每條 ≤300）
all_symbols = [...]  # 1000 個
for i, ws in enumerate(websockets):
    chunk = all_symbols[i*300:(i+1)*300]
    ws.subscribe({'channel': 'trades', 'symbols': chunk})
```

### C#

```csharp
var sdk = new FubonSDK();
sdk.Login(...);

var websockets = new List<object>();
for (int i = 0; i < 4; i++)
{
    int idx = i;  // ⚠️ C# 的 for 迴圈變數是共用的——lambda 直接捕獲 i，迴圈跑完全部印 [ws4]；先複製到區域變數再捕獲
    sdk.InitRealtime();
    var ws = sdk.MarketData.WebSocketClient.Stock;
    ws.OnMessage = (msg) => Console.WriteLine($"[ws{idx}] {msg}");
    ws.OnConnected = (msg) => Console.WriteLine($"[ws{idx}] connected");
    ws.OnDisconnected = (msg) => Console.WriteLine($"[ws{idx}] disconnect");
    ws.OnError = (msg) => Console.WriteLine($"[ws{idx}] error: {msg}");
    await ws.Connect();
    websockets.Add(ws);
}
```

## Heartbeat / Ping-Pong

每 30 秒 server 主動送 heartbeat：

```json
{"event": "heartbeat", "data": {"time": "<Timestamp>"}}
```

SDK 每 30 秒自動送一次 ping，也可手動：

```python
stock.ping('my-app-1')  # 直接傳值（必填）；SDK 會包成 {"state": 值} 送出，不需要時傳空字串 ''
```

Server 回應：
```json
{"event": "pong", "data": {"time": "<TIMESTAMP>", "state": "my-app-1"}}
```

⚠️ Python 的 `ping(message)` 參數必填，而且不要傳 dict：寫成 `stock.ping({'state': 'my-app-1'})`，pong 回來的 `state` 會多包一層（`{"state": {"state": "my-app-1"}}`）；不帶參數的 `stock.ping()` 會丟 `TypeError`（2026-12-03 官方測試環境實測，SDK v2.5.0）。

Python／Node.js SDK 另有內建的連線健康檢查：連續兩次 ping 週期（約 1 分鐘）沒有收到任何新訊息，就主動斷線並觸發 `disconnect`（Python 第 3 個參數、Node.js 第 2 個參數會帶 `health-check-timeout`）。所以 `disconnect` 的 handler 必須接得住這個多出來的參數，見「訊息格式」與「斷線重連」。

## 認證事件

連線後 server 會傳回認證結果：

成功：
```json
{"event": "authenticated", "data": {"message": "Authenticated successfully"}}
```

失敗：
```json
{"event": "error", "data": {"message": "Invalid authentication credentials"}}
```

→ 收到 `authenticated` 才是真正可用，建議在這個事件後再 subscribe。

⚠️ **`authenticated` callback 會收到 1 個參數**（同 `on_disc(code, msg, *reason)`／`on_err(err)` 都帶參數的慣例）：

```python
def on_authenticated(message):   # 寫成無參數會 TypeError: takes 0 positional arguments but 1 was given → 認證中斷 → connect 逾時
    ws.subscribe({"channel": "trades", "symbol": "2330"})

ws.on('authenticated', on_authenticated)
```

## 盤前何時建立訂閱

官方文件沒有載明行情服務每日初始化完成的時間點，所以本文不給「幾點之後訂閱才安全」的數字。保守做法：

- **建議不要在清晨建立行情訂閱後就一路等到開盤、不做檢查**：官方未載明盤前建立的訂閱一定會延續到開盤後。
- 不論幾點建立，**開盤後都要確認資料有到達**（證券 09:00、期貨日盤 08:45、夜盤 15:00 開盤〔股票期貨等商品 17:25〕；證券開盤前約 30 分鐘、期貨開盤前約 10～15 分鐘的盤前收單時段，就可能收到試撮訊息）。開盤數分鐘仍沒有任何 data，就**斷線重連並重新訂閱**（見下方重連寫法與「半死連線與斷流偵測」）。
- 交易端（委託回報）收得到，不代表行情訂閱正常——兩者是不同連線。

## 斷線重連

**交易與行情的斷線是兩條線，恢復方式不同**：

| | 行情 WebSocket（本文） | 交易連線（登入、下單、帳務、委託回報） |
|---|---|---|
| 斷線通知 | 該 websocket client 的 `disconnect` 事件 | `sdk.set_on_event` 收到代碼 `"300"` |
| 恢復方式 | 退避後重新 `connect()`、重新訂閱，**不需要重新登入** | `logout()` → 重建 `FubonSDK` → **重新登入** → 登入成功後重新設定所有事件 callback（官方範例的順序；見 `login-flows.md`「交易連線生命週期」） |

**行情 WebSocket 斷線不會通知到 `set_on_event`**；`set_on_event` 的 `300`／`301`／`302` 都是交易連線的事件。兩邊要各自處理：交易端收得到回報不代表行情連線正常，反之亦然。

**重連不會自動恢復訂閱**——SDK 不會自動重連，也不保留原有訂閱，重連成功後必須重新 subscribe。本文的慣例是把訂閱統一寫在 `authenticated` callback 內，重連完成會再次觸發該事件，重訂閱天然發生。

> **與官方範例寫法的關係**：官方範例是在 `connect()` 返回後逐一呼叫 `subscribe()`。Python 的 `connect()` 在認證完成後才返回，所以兩種寫法等效，前提是：①訂閱清單只有一份、每次連線（含重連）都完整重送；②**只選一處訂閱**——不要 `authenticated` 內訂一次、`connect()` 後又訂一次（重送時伺服器回同一個 `id`、`subscriptions()` 筆數不變（2026-12-04 官方測試環境實測），但沒有必要）。

### 建議的重連策略

重點：`disconnect` callback 裡**只發通知**，重連交給另一條執行緒；重連前先 `disconnect()` 重設狀態（省略的話，Python 的 `connect()` 會在認證完成前就立刻返回，逾時與認證錯誤都抓不到）；`connect()` 一定要加逾時（網路不通或伺服器重啟、握手回 502 時，Python 的 `connect()` 不會自己返回）。

```python
import threading, time

SUBSCRIPTIONS = [                                   # 初次訂閱與重連後重新訂閱共用同一份清單
    {'channel': 'trades', 'symbols': ['2330', '2881']},
]
MAX_RETRY = 5
state = {'retry': 0, 'reconnecting': False, 'stop': False}
reconnect_needed = threading.Event()

def handle_authenticated(message):                  # 首次連線與每次重連成功都會走到這裡 → 重訂閱天然發生
    state['retry'] = 0
    for params in SUBSCRIPTIONS:
        ws.subscribe(params)

def handle_disconnect(code, message, *reason):      # ⚠️ 健康檢查逾時會多帶第 3 個參數，一定要用 *reason 接住
    print(f'disconnect: {code}, {message}, {reason}')
    if state['stop'] or state['reconnecting']:      # 自己呼叫 disconnect() 造成的那一次略過
        return
    reconnect_needed.set()                          # callback 裡只發通知，不在這裡 sleep 或重連

def connect_with_timeout(seconds=10):
    # 網路不通或伺服器重啟（握手回 502）時 connect() 不會自己返回，必須加逾時
    result = {}
    def run():
        try:
            ws.connect()
        except Exception as e:
            result['error'] = e
    t = threading.Thread(target=run, daemon=True)
    t.start(); t.join(seconds)
    if t.is_alive():
        raise TimeoutError('connect timeout')
    if 'error' in result:
        raise result['error']

def reconnect_loop():
    while not state['stop']:
        if not reconnect_needed.wait(timeout=1):
            continue
        reconnect_needed.clear()
        state['retry'] += 1
        if state['retry'] > MAX_RETRY:
            print('重連達上限——檢查網路，或洽富邦官方技術支援管道')
            state['stop'] = True                    # 讓主程式跟著結束（主迴圈請檢查 state['stop']），見下方說明
            return
        time.sleep(min(60, 2 ** state['retry']))   # 2、4、8、16、32 秒——不要無限重連，會被視為攻擊
        state['reconnecting'] = True
        try:
            try:
                ws.disconnect()                     # 先重設連線狀態；省略的話 connect() 會在認證完成前就返回
            except Exception:
                pass
            connect_with_timeout()                  # 成功後 authenticated 會再觸發並重新訂閱
        except Exception as e:
            print(f'reconnect #{state["retry"]} failed: {e}')
            reconnect_needed.set()
        finally:
            state['reconnecting'] = False

ws.on('authenticated', handle_authenticated)
ws.on('disconnect', handle_disconnect)
ws.on('error', lambda *a: print('error:', *a))
threading.Thread(target=reconnect_loop, daemon=True).start()
connect_with_timeout()
```

以上寫法已用 Python SDK 在正式環境期貨夜盤實測（每輪都是：斷線 → 退避 → 重連 → 再次收到 `authenticated` → 重新訂閱 → 資料恢復；重連後沒有重複推播、背景只剩一條連線）：

- **每次重連成功都會再觸發 `authenticated`**，訂閱寫在裡面即可恢復資料。
- **自己呼叫 `disconnect()` 會觸發 `disconnect` callback**（`code`、`message` 都是 `None`），而且在這一輪重連完成前就送達，所以 `reconnecting` 旗標擋得住；不設旗標就會多重連一次。
- **逾時的那次 `connect()` 不會自己結束**：它會留在背景持續佔用 CPU，直到之後有一次連線認證成功才跟著結束。所以重連達上限、決定放棄時，請讓程式結束（再交給排程或程序管理工具重啟），不要讓程式帶著它繼續掛著。

- **Node.js 重連**：照官方範例，重連時先 `disconnect()` 舊 client，再 `sdk.initRealtime()` 取得新的 client、重新綁定 `message`／`disconnect` 等事件並 `connect()`，不要在同一個 client 物件上反覆 `connect()`；舊 client 的 `disconnect` 事件要略過（比對 client 是否為目前那一個）。`connect()` 回傳的 Promise 在網路不通時不會結束，用 `Promise.race` 加逾時。

### ⚠️ 重連禁忌

- ❌ **不要 `while True: connect()` 無 sleep** — 會被 ban
- ❌ **不要每次都重新 sdk.login()** — 沒必要且會浪費登入次數（`Login()` **每日上限 1,000 次**，證券、期貨共通；斷線重連迴圈裡呼叫 login 很快就會撞上限）。這條只針對**行情** WebSocket 斷線；交易連線斷線（`on_event` 收到 `"300"`）必須重新登入，見 `login-flows.md`「交易連線生命週期」
- ❌ **不要 catch 所有 exception 後 silent retry** — 可能蓋住 auth 失敗、帳號鎖定等真正問題
- ❌ **不要用「重新賦值變數」換連線** — 覆蓋變數不會關閉底層連線（背景執行緒仍持有），舊連線照佔該市場的 7 條額度；要換連線先 `ws.disconnect()` 再建新的
- ❌ **不要每次重連都再呼叫 `init_realtime()` 卻不關舊的**——它會換一組新的 client，舊連線仍在背景佔名額；連線數上限的計數範圍官方未載明（若以整個帳號計，一台機器殘留的舊連線也會讓另一台連不上，見「連線上限」）。程式結束前（含例外路徑）對每條連線呼叫 `disconnect()`；程序被強制結束時，伺服器多久釋放那條連線官方未載明，短時間內不要狂連
- ❌ **不要在 `disconnect` callback 裡 `sleep` 或直接 `connect()`** — callback 會卡住接收執行緒，遇到握手 502 時 `connect()` 不返回，整個重連就停住
- ✅ **要 exponential backoff** + 上限重試次數 + `connect()` 逾時
- ✅ **要把訂閱寫在 authenticated callback 內**，重連後重訂閱天然發生；訂閱清單多變時記住 channel/symbol 清單統一重放

### 重連後狀態補齊（實戰建議）

re-subscribe 只會收到「之後」的推播；官方沒有提供補送斷線期間訊息的方式，**斷線區間要自己補**。重連成功（收到 `authenticated`）後：

- **行情端**：用 REST 重建現值——單檔 `intraday.quote`、多檔 `snapshot.quotes`；策略依賴分 K 時用 `intraday.candles` 補斷線區間，再交回 WS 接續。
- **交易端**：斷線期間的委託／成交回報，重新連線後**不會補送**（依富邦官方技術支援的說明）——重連後呼叫委託結果查詢 `sdk.stock.get_order_results(account)`（官方頁 `docs/trading/library/python/trade/GetOrderResults`）把最新委託狀態與成交數量拉回來，與本地紀錄逐筆比對；有出入以查詢結果為準。期貨夜盤用 `sdk.futopt.get_order_results(account, FutOptMarketType.FutureNight)`（選擇權夜盤 `OptionNight`；查夜盤委託建議明確帶盤別，不帶盤別時查得到哪些委託官方未載明，見 `api-quick-reference.md`「期貨期權特有功能」）。
- **補值先於恢復交易**：自動化策略應在「行情現值重建＋委託對帳完成」後才恢復送單，避免拿斷線前的舊狀態做決策。

## 半死連線與斷流偵測（liveness watchdog）

**上面的重連策略全部掛在 `disconnect` 事件上——但最陰險的故障模式是 `disconnect` 根本不會觸發**：

- **半死連線（half-open）**：網路中斷但客戶端沒收到 FIN/RST，TCP 看起來還連著。Python／Node.js SDK 內建的健康檢查（約 1 分鐘沒有新訊息就斷線，見「Heartbeat / Ping-Pong」）會處理大部分這類情況；下方的連線層 watchdog 是**額外保險**（例如 handler 簽名寫錯導致 `disconnect` 沒被正確處理，或沒有開啟健康檢查——C# 預設關閉，要用 `Connect(5000, true)` 開啟）。
- **資料停止推送（斷流）**：連線與 heartbeat 都正常，但行情資料事件不再推送。此時連「完全沒訊息」的偵測都抓不到，因為 heartbeat 還在跳——**這一層只能靠應用層自己偵測**。

被動等 `disconnect` 不夠，要在應用層自己養一隻 watchdog，分兩層偵測：

| 層級 | 訊號 | 判定 | 動作 |
|------|------|------|------|
| 連線層 | 任何 message（含 heartbeat／pong）的最後時間 | server 每 30 秒送 heartbeat → 超過 **90 秒**（3 倍週期）完全沒訊息＝連線已死 | 主動 `disconnect()` → 走 backoff 重連 |
| 資料層 | 高流動性 canary（如 2330 trades）的最後 data 時間 | heartbeat 正常但**盤中**canary 超過數分鐘沒 data＝疑似斷流 | 先重連一次（重訂閱天然發生）；重連後仍斷流 → 告警＋暫用 REST snapshot 補值（注意 300 req/min），並向官方技術支援管道回報 |

**重送一樣的 `subscribe` 不能救回靜默**：同一條連線上重送相同的訂閱（同 channel、symbol、`afterHours`），伺服器回的是原本那個 `id`，`subscriptions()` 的筆數也不變（2026-12-04 官方測試環境實測）——等於沒有重新訂閱。偵測到靜默時要做的是**斷線重連＋重新訂閱**，不是在原連線重送。期貨連續月別名與它當下對應的具體合約（如 `TXF1!` 與 `TXFL6`）也回同一個 `id`。

```python
import json, time, threading, random

last_msg_time = time.time()    # 任何訊息（含 heartbeat/pong）
last_data_time = time.time()   # 只算 data 事件
# reconnecting 旗標沿用「重連策略」範例的 state['reconnecting']——兩邊必須共用同一個，
# handle_disconnect 才擋得住 watchdog 自己呼叫 disconnect() 觸發的那次事件
wd_strikes = 0                 # 連續 watchdog 觸發次數（收到任何訊息即歸零）
dry_retry_used = False         # 資料層重連只試一次（資料恢復後歸零）

def handle_message(raw):
    global last_msg_time, last_data_time, wd_strikes, dry_retry_used
    last_msg_time = time.time()            # 收到任何東西都算連線活著
    wd_strikes = 0
    try:
        msg = json.loads(raw)
    except json.JSONDecodeError:
        return
    if msg.get('event') == 'data':
        last_data_time = time.time()       # 只有真資料才算沒斷流
        dry_retry_used = False
        ...                                # 原本的資料處理

def force_reconnect(reason):
    global last_msg_time, last_data_time
    state['reconnecting'] = True
    try:
        print(f'watchdog: {reason}, force reconnect')
        try:
            ws.disconnect()                # 先關舊連線（避免殭屍連線佔額度）
        except Exception:
            pass
        connect_with_timeout()             # 同「重連策略」：connect() 一定要加逾時；authenticated 觸發後重訂閱天然發生
        last_msg_time = last_data_time = time.time()   # ⭐ 重置計時：給新連線完整觀察期
                                           # （不重置的話 10 秒後又觸發 → 秒級重連迴圈 → 被 ban）
    except Exception as e:
        print(f'watchdog reconnect failed: {e}')       # 失敗要接住，別讓 watchdog 執行緒死掉
    finally:
        state['reconnecting'] = False

def watchdog():
    global wd_strikes, dry_retry_used
    while True:
        time.sleep(10)
        if state['reconnecting']:
            continue
        if wd_strikes >= 5:
            continue    # 連續觸發達上限：停止自動重連（此時多半是大範圍異常，繼續重連
                        # 只是加重伺服器負擔）——發一次告警、等人工介入或訊息恢復自動歸零
        now = time.time()
        grace = 90 * (2 ** wd_strikes) + random.uniform(0, 30)  # backoff＋jitter
                        # jitter 防「所有用戶程式在事件後同一秒重連」的群聚效應
        if now - last_msg_time > grace:                          # 基準 90 秒＝3× heartbeat 週期
            wd_strikes += 1
            force_reconnect(f'no message for {int(now - last_msg_time)}s (dead connection)')
        elif in_market_hours() and now - last_data_time > 180:
            if not dry_retry_used:
                dry_retry_used = True
                force_reconnect('heartbeat alive but no data for 180s (feed dry-up)')
            # 已試過重連仍斷流＝多半不是你這端的連線問題：告警＋REST snapshot 低頻補值（≥10 秒一次），
            # 等資料恢復推送（data 一進來 dry_retry_used 自動歸零），不反覆重連

threading.Thread(target=watchdog, daemon=True).start()
```

**注意事項**：

- **資料層判定必須用「盤中時段」gate**（`in_market_hours()` 依商品時段自行實作，以台北時間判斷，期貨夜盤另計）——不加 gate 的話每天收盤後都會誤判斷流、白白重連。主機時區不是台北（雲端主機常預設 UTC）時，不帶時區的 `datetime.now()` 會讓整個時段錯開 8 小時：盤中不偵測、收盤後反而誤重連。
- **canary 要選高流動性標的**（2330 的 `trades`、加權指數的 `indices` 等），冷門股本來就可能久久一筆，拿它判斷斷流全是誤報。
- **每個實際用到的頻道各自設 canary**：各頻道是分開的訂閱（官方訂閱回應中每個頻道＋代號各有一個 `id`），只拿 `trades` 當 canary，偵測不到 `candles`／`aggregates` 等其他頻道停更——依 `channel` 分別記最後 data 時間，期貨夜盤要另用夜盤時段判斷。
- **門檻值是建議值**：連線層 90 秒＝3 倍 heartbeat 週期；資料層依策略對延遲的容忍度調整，太短會在正常的清淡時段誤觸發。
- 主動 `disconnect()` 會觸發 `disconnect` callback（`code`、`message` 都是 `None`）——用同一個 `state['reconnecting']` 旗標防止 watchdog 與 disconnect callback 兩邊同時重連（雙進入），`handle_disconnect` 看到旗標就略過（同「重連策略」）。兩邊可能同時想重連時再加一把鎖，完整寫法見 `scripts/price_alert_ws.py` 的 `do_reconnect()`。
- 資料層重連**只試一次**（code 用 `dry_retry_used` enforce）：重連後仍斷流，多半不是你這端的連線問題，反覆重連不會好、還可能被當攻擊——改走告警＋REST 補值。
- 重連成功後同樣要走「重連後狀態補齊」。
- **對系統零常態負擔**：watchdog 純被動觀察既有訊息的時間戳，不多發任何請求（SDK 本來就每 30 秒自動 ping）；健康連線永遠不會觸發。異常時的動作頻率被三道機制封頂——重連後**重置計時**（給新連線完整觀察期，杜絕秒級重連迴圈）、連續觸發 **backoff＋jitter＋次數上限**（大範圍異常時停止自動重連改告警，也避免全體用戶同秒重連的群聚效應）、資料層**單次重試**。REST 補值另受 300 req/min 上限天花板。

## 錯誤與斷線訊息：看「出現在哪裡」＋「訊息文字」，不要只看數字

同一個數字（例如 1001）在 `message` 事件裡和在 `disconnect` 的 close code 裡是兩回事；程式請依下表的**位置＋訊息文字**分流，不要寫成「收到 1001 就怎樣」。

| 你看到的 | 出現位置 | 意義 | 程式該做的事 |
|---|---|---|---|
| `{"event":"error","code":1001,"data":{"message":"Subscription limit exceeded"}}` | `message` 事件 | 這條連線的訂閱數超過上限（300；計算單位見「連線上限」） | 多出來的訂閱改到另一條連線；收到後連線是否保留官方未載明，請同時留意 `disconnect` 事件。平常就該自行控制在 300 以內，不要靠這個錯誤發現超量 |
| `{"event":"error","code":1003,"data":{"message":"Maximum number of connections reached"}}`，隨後伺服器關閉連線（close code `1013`） | `message` 事件收到 error 後連線被關閉；Python 的 `connect()` 會拋 `authentication timeout` | 同時在線的行情連線已達上限（計數範圍見「連線上限」） | **不要立刻重試開新連線**：先找出還開著的舊連線（其他機器、沒關掉的舊程序、被覆蓋掉變數但沒 `disconnect()` 的物件）並關閉，再連 |
| `disconnect` 的 close code 為 `1001` | `disconnect` 事件 | WebSocket 標準碼 going away：伺服器端關閉連線（例如維護或重啟） | 照「斷線重連」**退避後重連並重新訂閱**，並用 REST 補斷線區間 |
| `error` 事件內容含 `Handshake status 502 Bad Gateway` | 連線／重連的握手階段 | HTTP 502：伺服器端閘道暫時無法回應 | 官方記載的封鎖回應是 404，502 不是那一種；退避後重試，持續發生再洽富邦官方技術支援。Python 的 `connect()` 此時不會自己返回，一定要加逾時（見「斷線重連」） |
| `{"event":"error","code":1000,"data":{"message":"Invalid authentication credentials"}}` | `message` 事件 | 行情認證失敗 | 不要用同一組授權反覆重試；建議先 `disconnect()` 舊連線，再重新 `init_realtime()` 取得新的行情授權後再連，仍失敗就洽富邦官方技術支援 |
| 連線回 404 | 握手階段 | 短時間大量建立連線被判定異常 | 見「被 ban 後的處理」 |

官方 rate-limit 頁列了訂閱數超限（`1001`）與連線數超限（`1003`＋close code `1013`）兩種範例；code 值可能隨服務版本調整，**判斷以 `data.message`／close reason 的文字為準**。

**代號打錯不會報錯**：訂閱不存在的代號照樣回 `subscribed`（有 `id`），也會列在 `subscriptions()` 裡（2026-12-04 官方測試環境實測），之後不會有 data；是否佔訂閱額度官方未載明，保守以佔 1 個估算。訂閱前先用 REST 驗證代號——期貨用 `futopt.intraday.ticker(symbol=...)`（不存在時丟 `FugleAPIError`、狀態碼 404（2026-12-04 官方測試環境實測））或 `futopt.intraday.tickers(...)` 清單查；`FITX…` 這類帳務商品代號（`convert_symbol` 的輸入）不能拿來訂行情，行情要用 `TXF` + 月份碼 + 年尾碼（如 `TXFL6`）或連續月別名 `TXF1!`；夜盤用 `afterHours: True`，不是在代號裡加字。

## 被 ban 後的處理

收到 404 連線錯誤、無法連線 → 多半是短時間內大量建立連線，被系統判定為惡意攻擊而阻擋。

**步驟**：
1. 停止所有連線嘗試（持續重試會繼續被判定為大量建立連線）
2. 檢查程式碼是否有 retry loop bug
3. 來信富邦官方技術支援信箱（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）：建議附上登入 ID、IP、發生時間，方便查詢
4. 等候富邦解封
