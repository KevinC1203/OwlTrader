# 從元大 SPARK API 搬到富邦新一代 API（範例為 Python）

> 先讀 `migration-guide.md`（任何來源都要核對的十件事、回答規則、遷移步驟）。本頁只放元大 SPARK API 與富邦的逐項對照。
> 對方基準：元大證券官方「元大 SPARK API」開發平台與說明文件站，**2026-11-13 查核**（文件站沒有標版號）。富邦這一側以本 skill 其他 reference 的現行內容為準。
> 範圍：只對照**國內證券**的登入、下單、回報、行情、帳務。對方的國內期貨、條件單另有文件頁，本頁沒有對照；用到時請用戶貼原程式，富邦這一側照 `api-quick-reference.md`、`conditional-orders.md` 寫。
> 對方另有 COM、Delphi、WPF 元件，本頁未涵蓋。原程式用這些元件時，只用 `migration-guide.md` 的核對清單，從富邦的五種 SDK 挑一種改寫。

## 目錄

- [先看懂兩邊的架構差異](#先看懂兩邊的架構差異)
- [要先用原程式或委託紀錄確認的事](#要先用原程式或委託紀錄確認的事)
- [元大 SPARK API 搬移時要先核對的五件事](#元大-spark-api-搬移時要先核對的五件事)
- [下單欄位對照表](#下單欄位對照表)
- [連線與登入](#連線與登入)
- [下單](#下單)
- [改單／刪單](#改單刪單)
- [回報](#回報)
- [即時行情](#即時行情)
- [K 線與報價查詢](#k-線與報價查詢)
- [帳務查詢](#帳務查詢)

## 先看懂兩邊的架構差異

這是改寫量最大的地方，先跟用戶講清楚再動手。

| | 元大 SPARK API | 富邦新一代 API |
|---|---|---|
| 元件 | 一個 .NET 8 元件 `YuantaSparkAPI.dll`；C# 直接引用，Python 透過 `pythonnet` 載入 | 各語言原生 SDK（安裝方式見 `upgrade-guide.md`） |
| 結果怎麼拿 | 登入、下單、查詢、訂閱的方法回傳 `bool`（`Open`／`Close` 沒有回傳值）；登入、下單、查詢的結果與主動回報、行情都從 `OnResponse(intMark, dwIndex, strIndex, objHandle, objValue)` 事件收，用 `strIndex`（功能名稱）分流 | 登入、下單、委託與帳務查詢回傳結果物件（`is_success`／`message`／`data`）；主動回報走四個獨立 callback；即時行情走 WebSocket 的 `message` 事件，行情查詢直接回傳資料 |
| 參數 | 多數欄位是代碼字串或數字（例如買賣 `"B"`、ROD `"0"`） | 具名列舉（例如 `BSAction.Buy`、`TimeInForce.ROD`） |
| 帳號 | 帳號字串（例如證券是 `S` 開頭）當參數傳入 | 登入回傳的**帳號物件**當參數傳入 |

搬的時候把 `OnResponse` 裡依功能名稱分流的邏輯拆開：下單與查詢的結果改讀回傳值；主動回報改掛 `set_on_order`／`set_on_order_changed`／`set_on_filled`；原本為了等回應而加的 `sleep` 不必照搬，但主動回報仍是在背景送達，程式要留時間接收。

原程式是 C# 就搬到富邦的 C# SDK。下方欄位的對應關係相同，名稱寫法不同（例如 `BsAction.Buy`、`TimeInForce.Rod`、回報用 `sdk.OnOrder += …`），C# 寫法見 `language-quickstart.md`。

## 要先用原程式或委託紀錄確認的事

- **下單數量 `OrderQty` 的單位**：國內證券下單頁只寫「委託單位」，沒有寫整股是張還是股，也沒有寫零股的單位。請用戶拿原券商的一筆委託紀錄確認原程式的單位，再換算成富邦的**股**。不要猜。
- **改價、改量、刪單怎麼送**：對方以 `StockOrder` 的 `TradeKind` 欄位區分 `00` 委託單、`03` 改量、`04` 取消、`07` 改價，本頁沒有對照改單、刪單的完整寫法。原程式怎麼組欄位以用戶貼的程式為準，不要自己推。
- **限價的 `PriceFlag` 值**：原程式可能寫成一個空白字元或空字串，兩種都對到富邦的 `PriceType.Limit`。以用戶原程式為準。

## 元大 SPARK API 搬移時要先核對的五件事

| # | 項目 | 元大 SPARK API | 富邦新一代 API |
|---|----|---------|----------------|
| 1 | **數量單位** | `OrderQty`（整數），文件只寫「委託單位」 | `quantity` 一律是**股**。先確認原程式的單位再換算 |
| 2 | **價格** | `Price` 是數值，非限價時填 `0`，價格型態另外放在 `PriceFlag` | `price` 是**字串**，非限價時是 `None`（空字串會被 SDK 擋），價格型態放在 `price_type` |
| 3 | **一次送多筆** | `SendStockOrder(帳號, 委託清單)`，清單可以放多筆 | `place_order` 一次一筆；多筆用批次委託（`batch-orders.md`，回傳只代表受理、要另外確認每筆結果） |
| 4 | **環境切換** | `Open(enumEnvironmentMode.UAT)` 測試、`Open(enumEnvironmentMode.PROD)` 正式 | 沒有這個參數。建立 `FubonSDK` 時不帶測試環境位址就是**正式環境，委託會真的送出**；測試環境的連法見 `prepare.md` |
| 5 | **自訂欄位長度** | `BasketNo`，文件：限 32 個英數字 | `user_def` 最多 **10 個**英數字元，超長截斷、含非英數會被清空。原本塞比較長的識別碼要重新設計 |

## 下單欄位對照表

對方的委託物件是 `StockOrder`，富邦是 `Order`。

| 用途 | 元大 `StockOrder` 欄位與值 | 富邦 `Order` |
|------|---------|----------------|
| 股票代號 | `StkCode`（字串） | `symbol`（字串） |
| 買賣別 | `BuySell`：`"B"` 買／`"S"` 賣 | `buy_sell`：`BSAction.Buy`／`BSAction.Sell` |
| 價格 | `Price`（數值；非限價填 `0`） | `price`（字串；非限價 `None`） |
| 價格型態 | `PriceFlag`：限價（見「要先用原程式或委託紀錄確認的事」）／`"M"` 市價／`"H"` 漲停／`"L"` 跌停／`"-"` 平盤 | `price_type`：`PriceType.Limit`／`.Market`／`.LimitUp`／`.LimitDown`／`.Reference` |
| 委託效期 | `Time_in_force`：`"0"` ROD／`"3"` IOC／`"4"` FOK | `time_in_force`：`TimeInForce.ROD`／`.IOC`／`.FOK` |
| 委託種類 | `OrderType`：`"0"` 現貨／`"3"` 融資／`"4"` 融券 | `order_type`：`OrderType.Stock`／`.Margin`／`.Short`（兩邊都叫 `OrderType`，意思相同） |
| 盤別 | `APCode`：`0` 一般／`2` 零股／`4` 盤中零股／`7` 盤後 | `market_type`：`0` → `MarketType.Common`；`4` → `MarketType.IntradayOdd`。`2` 與 `7` 對方文件沒有進一步說明，本頁不對照：先請用戶確認原程式這兩種單是在哪個時段送出，再從 `MarketType.Odd`（盤後零股）、`MarketType.Fixing`（定盤）選定 |
| 數量 | `OrderQty`（單位見上節） | `quantity`（股） |
| 自訂欄位 | `BasketNo`（限 32 個英數字） | `user_def`（最多 10 個英數字元） |
| 帳號 | `Account`（帳號字串，放在委託物件裡） | 不在 `Order` 裡；帳號物件是 `place_order` 的第一個參數 |
| 其他 | `Identify`（識別碼）、`TradeDate`（交易日期）、`TradeKind`（交易性質）、`OrderNo`（委託書號） | 新單不需要這些欄位 |

- 對方的 `OrderType` 另有 `"5"` 策略借券（賣出）、`"6"` 避險借券（賣出）、`"9"` 現股當沖委託控管，本頁未對照；用到時請用戶說明用途。現股當沖在富邦這一側見 `trading-rules.md` §4；借券賣出以富邦官方參數對照表為準，或洽富邦官方技術支援管道。

## 連線與登入

```python
# 元大 SPARK API（Python 透過 pythonnet 載入 .NET 元件）
from pythonnet import load
load("coreclr")
import clr
clr.AddReference("YuantaSparkAPI")
from YuantaOneAPI import YuantaSparkAPITrader, enumEnvironmentMode

api = YuantaSparkAPITrader()
api.OnResponse += on_response                 # 所有結果都從這裡收
api.Open(enumEnvironmentMode.PROD)            # UAT＝測試環境
api.Login('證券帳號字串', '密碼')              # Linux、macOS 另外要帶憑證檔的絕對路徑與憑證密碼

# 富邦
from fubon_neo.sdk import FubonSDK
sdk = FubonSDK()   # ⚠️ 這樣寫連的是正式環境，之後的委託會真的送出。搬移時先連官方測試環境：FubonSDK(30, 2, url=測試環境位址)，位址與測試帳號見 prepare.md
accounts = sdk.login("身分證字號", "登入密碼", "path/to/cert.p12", "憑證密碼")   # 直接回傳結果
account = next(a for a in accounts.data if a.account_type == 'stock')            # 依 account_type 過濾，勿假設 index
```

- 清單裡同一種類型有不只一個帳號時（例如不同分公司），`next(...)` 只會取到第一個：請用戶指定要用哪一個，用 `branch_no` 加 `account` 比對（`login-flows.md`「多帳號處理」）。
- 對方要先 `Open` 再 `Login`，結果從 `OnResponse` 收；富邦建立 `FubonSDK` 時就建立交易連線，`login()` 直接回傳帳號清單。
- 憑證的申請與匯出見 `prepare.md`；富邦在所有作業系統登入時都要帶憑證檔路徑（`login-flows.md` 有憑證密碼的規則）。
- 富邦另有 API Key 登入 `apikey_login()`，同樣要憑證，差異見 `login-flows.md`。
- 原程式為了載入 .NET 元件所寫的 `pythonnet`、`clr` 相關程式碼，搬到富邦的 Python SDK 時整段移除；安裝方式見 `upgrade-guide.md`。

## 下單

```python
# 元大 SPARK API
from System.Collections.Generic import List
o = StockOrder()
o.Identify = 1
o.Account = '證券帳號字串'
o.APCode = 0              # 一般
o.TradeKind = 0           # 委託單
o.OrderType = '0'         # 現貨
o.StkCode = '2330'
o.PriceFlag = ''          # 限價（官方 Python 範例的寫法）
o.Price = 580
o.OrderQty = 2            # 單位先向原券商確認
o.BuySell = 'B'
o.Time_in_force = '0'     # ROD
orders = List[StockOrder]()
orders.Add(o)
api.SendStockOrder('證券帳號字串', orders)     # 結果從 OnResponse 收

# 富邦（以下假設已向原券商確認 OrderQty=2 是 2 張；若原本就以股計，quantity 照填原值，不要乘 1,000）
from fubon_neo.sdk import Order
from fubon_neo.constant import BSAction, MarketType, PriceType, TimeInForce, OrderType
order = Order(buy_sell=BSAction.Buy, symbol="2330",
              price="580", quantity=2000,                 # 股；價格是字串
              market_type=MarketType.Common,
              price_type=PriceType.Limit,
              time_in_force=TimeInForce.ROD,
              order_type=OrderType.Stock)
result = sdk.stock.place_order(account, order)            # 直接回傳結果；正式環境會真的送出：先在測試環境跑通，送出前讓用戶確認
```

- 富邦 `place_order` 的回傳只代表委託送出的結果，後續狀態以主動回報或 `get_order_results(account)` 為準。

## 改單／刪單

對方怎麼送改單、刪單以用戶的原程式為準（見「要先用原程式或委託紀錄確認的事」）。富邦這一側是三個獨立的方法：

```python
sdk.stock.modify_price(account, sdk.stock.make_modify_price_obj(order_result, "585"))
sdk.stock.modify_quantity(account, sdk.stock.make_modify_quantity_obj(order_result, 3000))  # 假設原委託 5 張、要減成 3 張：填改完之後的總量 3000（股）
sdk.stock.cancel_order(account, order_result)
```

- `order_result` 是委託結果物件，不是委託書號字串；動手前重查 `get_order_results(account).data`，用下單回傳的 `order_no` 找出同一筆委託再傳入（寫法見 `language-quickstart.md` 的 `find()`），不要取清單的最後一筆。
- ⚠️ 改價、改量要先包成改單物件，直接傳委託結果會 `TypeError`。
- 改量填**改完之後的總量**（含已成交），`0` 等於刪單；只能減不能加。限價不可改市價（反之亦然）；零股不可改價（`trading-rules.md`）。

## 回報

| | 元大 SPARK API | 富邦新一代 API |
|---|---|---|
| 怎麼開始收 | 文件：即時回報「登入即訂閱」，從 `OnResponse` 收，`strIndex` 是 `RR_RealReport` | 註冊 callback（官方範例在登入成功後註冊；在登入前註冊也可以，還能收到登入過程的連線事件） |
| 委託回報 | `RptType` `50`（股票委託） | `sdk.set_on_order(on_order)` |
| 改單、刪單回報 | 同一個即時回報，以 `TradeKind` 區分（回報的代碼：`3` 改量／`4` 取消／`6` 改價，和下單時填的 `03`／`04`／`07` 不同；另有 `9` 交易所主動刪單，本頁沒有對照） | `sdk.set_on_order_changed(on_order_changed)` |
| 成交回報 | `RptType` `51`（股票成交） | `sdk.set_on_filled(on_filled)` |
| 連線事件 | `OnResponse` 的系統訊息（`intMark` 為 `0`） | `sdk.set_on_event(on_event)` |

- 回報的欄位名與狀態代碼兩邊不同，逐欄核對（`api-quick-reference.md`）。
- 對方即時回報的 `OrderQty` 官方註明是股數，和下單時填的單位不一定相同；原程式若拿回報數量回推部位，換算方式要一起確認。
- 斷線期間的回報重新連線後不會補送（依富邦官方技術支援的說明），重連後用 `get_order_results` 對帳（`login-flows.md`）。

## 即時行情

```python
# 元大 SPARK API：依資料種類呼叫不同的訂閱方法，資料從 OnResponse 收
api.SubscribeStockTick('證券帳號字串', 分時明細清單)      # 逐筆成交
api.SubscribeFiveTickA('證券帳號字串', 五檔清單)          # 最佳五檔

# 富邦：登入後初始化行情模組，走 WebSocket 頻道
import json
sdk.init_realtime()                          # 預設 Speed 模式
ws = sdk.marketdata.websocket_client.stock

def handler(raw):                            # raw 是 JSON 字串，不是物件：先解析再取欄位
    msg = json.loads(raw)
    if msg.get('event') == 'data':
        print(msg['data'])

def on_authenticated(message):               # 訂閱寫在這裡：重連完成後才會重新訂閱
    ws.subscribe({'channel': 'trades', 'symbol': '2330'})

ws.on('message', handler)                    # callback 都要在 connect 之前註冊
ws.on('error', lambda *a: print('error:', *a))   # 一定要註冊：沒有它，callback 一拋例外連線就會被關閉
ws.on('authenticated', on_authenticated)
ws.connect()
```

| 元大 SPARK API | 富邦頻道 |
|---------|--------------|
| `SubscribeStockTick`（分時明細） | `trades` |
| `SubscribeFiveTickA`（最佳五檔） | `books` |
| `SubscribeWatchlistAll`（行情報價表） | 沒有一對一的頻道；依原程式用到的欄位訂 `trades`＋`books`，或 Normal 模式的 `aggregates`，欄位逐一核對 |

- 對方訂閱時要指定市場別（例如 `enumMarketType.TWSE`）；富邦只帶 `symbol`。
- 富邦所有頻道共用一個 `message` 事件，收到的是 **JSON 字串**，要先解析再處理（SKILL.md CRITICAL #10）。
- 連線生命週期（註冊 `error` 事件、authenticated 後再訂閱、重連防呆）整套照 `websocket-lifecycle.md` 走。
- **模式抉擇**：`init_realtime()` 預設 Speed（只能訂 trades／books／indices）；要 aggregates／candles 用 `init_realtime(Mode.Normal)`。矩陣見 `mode-channel-matrix.md`。
- **上限的算法不同，原本的數字不能沿用**：富邦官方寫的是「單一連線 300 訂閱數；可同時開啟 7 連線」；訂閱數的計法與連線規劃見 `websocket-lifecycle.md`，規劃時建議以檔數 × 頻道數合計不超過 300 保守估算；下單與帳務查詢的每秒上限另計（SKILL.md CRITICAL #3）。
- Go、C++ 的富邦 SDK 不含行情；原程式是 C# 不受影響。

## K 線與報價查詢

| 用途 | 元大 SPARK API | 富邦（`sdk.marketdata.rest_client.stock`） |
|------|---------|--------------------------------------------|
| K 線 | `GetKLine(Account, KLineType, MarketType, StkCode, SDate, EDate)`，日期格式 `yyyy/MM/dd` | `historical.candles(symbol=...)`，週期與日期參數見 `api-quick-reference.md` |
| 報價查詢 | `GetWatchListAll(Account, 商品清單)` | 單檔 `intraday.quote(symbol=...)`；多檔 `snapshot.quotes(market=..., type=...)`（取回整個市場，再依代號篩選） |
| 漲跌停價、參考價 | `GetWatchListAll` 回傳的 `UpStopPrice`（漲停價）／`DownStopPrice`（跌停價）／`OpenRefPrice`（開盤參考價） | `intraday.ticker(symbol=...)` |

- 富邦的行情查詢直接回傳資料，不用帶帳號。
- ⚠️ 富邦歷史 K 線的成交量單位：整股標的日／週／月 K 是股，分 K 是張；興櫃、指數另有規則（`api-quick-reference.md`）。
- ⚠️ 富邦 REST 有每分鐘次數上限——即時行情用 WebSocket 訂閱，REST 只做快照初始化、斷線補值與歷史查詢（`websocket-lifecycle.md`）。

## 帳務查詢

| 用途 | 元大 SPARK API | 富邦 |
|------|---------|------|
| 庫存 | `GetStoreSummary(Account)` | `sdk.accounting.inventories(account)`（單位是股） |
| 未實現損益 | `GetUnrealizedGainLossDetail(Account, MarketType, StkCode)`（帶市場別與股票代號） | `sdk.accounting.unrealized_gains_and_loses(account)`（只帶帳號） |
| 已實現損益 | `GetHisRealizedGainLoss(Account, SDate, EDate)`（可帶起訖日） | `sdk.accounting.realized_gains_and_loses(account)`（**沒有日期參數**，回傳涵蓋的期間官方未載明；要看一段期間見 `inventory-reconcile.md`） |
| 交割款 | `GetStkTransactionOutlay(Account)` | `sdk.accounting.query_settlement(account, ...)` |
| 銀行餘額 | `GetBankBalance(Account)` | `sdk.accounting.bank_remain(account)` |

- 富邦帳務方法直接回傳結果物件（`is_success`／`message`／`data`），欄位名逐一核對，不要假設同名（`api-quick-reference.md` 帳務段）。
