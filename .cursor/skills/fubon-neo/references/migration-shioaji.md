# 從永豐 Shioaji 搬到富邦新一代 API（Python）

> 先讀 `migration-guide.md`（任何來源都要核對的十件事、回答規則、遷移步驟）。本頁只放 Shioaji 與富邦的逐項對照。
> 對方基準：永豐官方文件站（sinotrade.github.io），**v1.7.11，2026-11-13 查核**。富邦這一側以本 skill 其他 reference 的現行內容為準。
> 本頁對照 Python 寫法。Shioaji 另有 HTTP API 與 CLI 兩種介面，原程式若走那兩種，富邦這一側改用 SDK 呼叫（見 `migration-guide.md`「原程式不是 Python」）。

## 目錄

- [新舊寫法並存：先認出原程式是哪一種](#新舊寫法並存先認出原程式是哪一種)
- [要先用原程式或委託紀錄確認的事](#要先用原程式或委託紀錄確認的事)
- [Shioaji 搬移時要先核對的六件事](#shioaji-搬移時要先核對的六件事)
- [常數對照表](#常數對照表)
- [登入與憑證](#登入與憑證)
- [下單](#下單)
- [改單／刪單](#改單刪單)
- [回報 callback](#回報-callback)
- [即時行情](#即時行情)
- [歷史與快照](#歷史與快照)
- [帳務查詢](#帳務查詢)
- [期貨](#期貨)

## 新舊寫法並存：先認出原程式是哪一種

永豐現行官方文件與既有程式的寫法並存，用戶的程式兩種都可能出現，兩種搬到富邦的方式相同。取合約的新寫法是 v1.7.0 加的、`time_in_force` 是 v1.7.9 加的，其餘幾項官方沒有標版本。

| 用途 | 現行官方文件的寫法 | 舊程式常見的寫法 |
|---|---|---|
| 取合約 | `api.contracts.get("2330")`（v1.7.0 起） | `api.Contracts.Stocks["2330"]`（官方註明仍可用） |
| 訂閱行情 | `api.subscribe(contract, quote_type=sj.QuoteType.Tick)` | `api.quote.subscribe(...)`（現行文件只列出名稱，參數以原程式為準） |
| 委託效期 | `order_type=sj.OrderType.ROD`；v1.7.9 的發佈紀錄新增 `time_in_force` 欄位，`order_type` 保留為別名 | `order_type=sj.constant.OrderType.ROD` |
| 委託物件 | `sj.StockOrder(...)` | `api.Order(...)`（官方文件兩種都有） |
| 常數路徑 | `sj.Action`、`sj.StockPriceType`… | `sj.constant.Action`、`sj.constant.StockPriceType`… |

## 要先用原程式或委託紀錄確認的事

- **下單數量 `quantity` 的單位**：下單頁沒有標單位。行情頁與庫存頁的寫法顯示整股以張計（見下表第 1 項），動手前仍請用戶拿一筆原委託確認。
- **委託部分成交後的改量**：對方文件寫 `qty` 是新數量。原程式會在部分成交後改量時，請用戶拿一筆改量紀錄確認 `qty` 含不含已成交，再換算。

## Shioaji 搬移時要先核對的六件事

| # | 項目 | Shioaji | 富邦新一代 API |
|---|----|---------|----------------|
| 1 | **數量單位** | 整股以**張**計（`quantity=1` 是 1 張）。這是依永豐官方行情頁（成交量「整股：張；盤中零股：股」）與庫存頁（同一筆持股以整股查是 `quantity=1`、以 `Unit.Share` 查是 `quantity=1000`）得出的；下單頁的 `quantity` 本身沒有標單位，動手前請用戶拿一筆原委託確認 | `quantity` 一律是**股**（1 張要寫 `quantity=1000`）。沒換算的話，整股盤會因為數量不是 1,000 的倍數而不在可下單範圍 |
| 2 | **price 型別** | 數值（`price=580`） | **字串**（`price="580"`）。傳數值會 `TypeError` |
| 3 | **同名不同義的欄位** | `order_type` 是 ROD／IOC／FOK；現股／融資／融券是 `order_cond` | ROD／IOC／FOK 叫 **`TimeInForce`**；富邦的 **`OrderType`** 是委託種類：現股／融資／融券（對應 Shioaji 的 `StockOrderCond`），另有現沖先賣 `DayTrade`。不能照欄位名對搬 |
| 4 | **合約物件** | 先取合約物件再下單 | **沒有合約物件**，`symbol="2330"` 字串直接下；漲跌停、參考價另查行情 `intraday.ticker` |
| 5 | **模擬環境** | `sj.Shioaji(simulation=True)` 模擬模式 | **沒有模擬模式**，改連官方測試環境（連線位址、測試帳號、開放時段見 `prepare.md`）；**正式環境委託會真的送出** |
| 6 | **改量填什麼** | `api.update_order(trade=trade, qty=…)`。現行官方文件：`qty` 是「新數量（改量時帶，只能減少）」；零股頁的範例是原委託 10、`qty=2`，結果委託量 2、取消量 8 | 填**改完之後的總量**（單位是股、含已成交），`0` 等於刪單。原程式若會在部分成交後改量，或是照「要減少的量」寫的，先拿一筆改量紀錄確認 `qty` 的意思再換算 |

## 常數對照表

| 用途 | Shioaji | 富邦新一代 API |
|------|---------|----------------|
| 買賣別 | `Action.Buy` / `Action.Sell` | `BSAction.Buy` / `BSAction.Sell` |
| 委託效期 | `OrderType.ROD` / `.IOC` / `.FOK` | `TimeInForce.ROD` / `.IOC` / `.FOK` |
| 價格型態（證券） | `StockPriceType.LMT` / `.MKT` | `PriceType.Limit` / `.Market`（另有 `Reference`／`LimitUp`／`LimitDown`，非限價時 `price=None`） |
| 交易時段（盤別） | `StockOrderLot.Common` / `.IntradayOdd` / `.Odd` / `.Fixing` | `MarketType.Common` / `.IntradayOdd` / `.Odd` / `.Fixing`（另有興櫃盤別，見 `trading-rules.md` §6） |
| 現股／信用 | `StockOrderCond.Cash` / `.MarginTrading` / `.ShortSelling` | `OrderType.Stock` / `.Margin` / `.Short` |

- 永豐現行證券下單頁的價格型態只列 `LMT`、`MKT`。原程式若用了其他價格型態，富邦證券只有上列五種，依策略改用限價或市價重新設計。
- 永豐的 `StockOrderCond` 另有借券賣出兩種（`SBLShort`、`SBLShortPriceExempt`），本頁未對照；用到時請用戶說明用途，富邦這一側以富邦官方參數對照表為準，或洽富邦官方技術支援管道。
- 永豐的 `StockOrder` 另有 `daytrade_short`（官方：先賣後買；官方範例 1.0 以前的版本寫成 `first_sell=StockFirstSell.Yes`）。原程式帶這個欄位的賣單，富邦這一側不要照上表對成 `OrderType.Stock`：現沖先賣是 `order_type=OrderType.DayTrade`＋`buy_sell=BSAction.Sell`＋`market_type=MarketType.Common`，其餘現沖進出場才用 `OrderType.Stock`（`trading-rules.md`）。

## 登入與憑證

```python
# Shioaji：API Key 登入 ＋ 另外的憑證啟用步驟
api = sj.Shioaji()
api.login(api_key="KEY", secret_key="SECRET")
api.activate_ca(ca_path="Sinopac.pfx", ca_passwd="PWD", person_id="身分證字號")   # 正式環境下單前必須

# 富邦：同樣可用 API Key 登入，憑證直接是登入參數，沒有另外的啟用步驟
from fubon_neo.sdk import FubonSDK
sdk = FubonSDK()   # ⚠️ 這樣寫連的是正式環境，之後的委託會真的送出。搬移時先連官方測試環境：FubonSDK(30, 2, url=測試環境位址)，位址與測試帳號見 prepare.md
accounts = sdk.apikey_login("身分證字號", "API Key", "path/to/cert.p12", "憑證密碼")  # 憑證路徑填實際檔案（副檔名照實際檔案，例如 .p12 或 .pfx）
account = next(a for a in accounts.data if a.account_type == 'stock')  # 依 account_type 過濾，勿假設 index
```

- 永豐官方範例的 `activate_ca` 有帶 `person_id` 與不帶兩種寫法，搬到富邦都一樣：憑證資訊放進登入參數。
- `apikey_login` 需 v2.2.7+；API Key 不取代憑證，`apikey_login` 同樣要帶憑證路徑與憑證密碼。另有以登入密碼登入的 `login()`，兩者差異見 `login-flows.md`。
- 帳號選取：Shioaji 用 `api.stock_account`／`api.futopt_account`；富邦從 `accounts.data` 清單挑（依 `account_type` 判斷證券／期貨帳號），**不要假設 index 0 一定是證券帳號**。
- 清單裡同一種類型有不只一個帳號時（例如不同分公司），`next(...)` 只會取到第一個：請用戶指定要用哪一個，用 `branch_no` 加 `account` 比對（`login-flows.md`「多帳號處理」）。

## 下單

```python
# Shioaji（整股買 2 張 2330 @580）
contract = api.contracts.get("2330")          # 舊寫法：api.Contracts.Stocks["2330"]
order = sj.StockOrder(price=580, quantity=2,          # 舊寫法：api.Order(...)
                      action=sj.Action.Buy,
                      price_type=sj.StockPriceType.LMT,
                      order_type=sj.OrderType.ROD,
                      order_lot=sj.StockOrderLot.Common,
                      order_cond=sj.StockOrderCond.Cash,
                      account=api.stock_account)
trade = api.place_order(contract, order)

# 富邦（Shioaji 整股以張計，2 張換成 2000 股；price 是字串）
from fubon_neo.sdk import Order
from fubon_neo.constant import BSAction, MarketType, PriceType, TimeInForce, OrderType
order = Order(buy_sell=BSAction.Buy, symbol="2330",
              price="580", quantity=2000,
              market_type=MarketType.Common,
              price_type=PriceType.Limit,
              time_in_force=TimeInForce.ROD,
              order_type=OrderType.Stock)
result = sdk.stock.place_order(account, order)   # 正式環境會真的送出：先在測試環境跑通，送出前讓用戶確認
```

- Shioaji 的 `account` 放在 Order 內；富邦的 `account` 是 `place_order` 第一個參數。
- 富邦 `user_def`（自訂備註）最多 10 個英數字元，超長截斷、含非英數會被清空，委託仍會送出（見 `error-troubleshooting.md` 第 6 條）。

## 改單／刪單

```python
# Shioaji：對 trade 物件操作
api.update_order(trade=trade, price=585)   # 改價
api.update_order(trade=trade, qty=3)       # 改量（只能減）；假設原委託是 5 張，官方文件：qty 是新數量
api.cancel_order(trade)

# 富邦：先把委託結果包成改單物件，再傳 (account, 改單物件)
sdk.stock.modify_price(account, sdk.stock.make_modify_price_obj(order_result, "585"))
sdk.stock.modify_quantity(account, sdk.stock.make_modify_quantity_obj(order_result, 3000))  # 5 張減成 3 張：填改完之後的總量 3000（股）
sdk.stock.cancel_order(account, order_result)
```

- ⚠️ 富邦改價、改量要先包成改單物件，直接傳委託結果會 `TypeError`（v2.4.0 實測）；`order_result` 取自 `get_order_results(account).data`：改單、刪單前重新查一次，用下單時拿到的委託書號 `order_no` 找出**同一筆委託**的最新狀態（寫法見 `language-quickstart.md` 的 `find()`），不要取清單的最後一筆——清單是帳號當日的全部委託，官方測試環境還查得到其他測試者的單。
- 兩邊改量都**只能減不能加**；富邦限價不可改市價（反之亦然），要換價格型態只能刪單重下（`trading-rules.md` 改單規則）。
- 兩邊零股都不可改價，只能減量、取消。

## 回報 callback

```python
# Shioaji：單一入口，靠 OrderState 分流
def order_cb(stat, msg):
    if stat == OrderState.StockOrder:  ...   # 委託回報（新單、改單、刪單都走這裡）
    elif stat == OrderState.StockDeal: ...   # 成交回報
api.set_order_callback(order_cb)

# 富邦：四個獨立 callback
sdk.set_on_order(on_order)                  # 委託回報   ← StockOrder 裡的新單
sdk.set_on_order_changed(on_order_changed)  # 改單／刪單 ← StockOrder 裡的改單、刪單
sdk.set_on_filled(on_filled)                # 成交回報 ← StockDeal
sdk.set_on_event(on_event)                  # 連線／系統事件
```

- 永豐官方說明：每次 `place_order`、`update_order`、`cancel_order` 都會收到委託或成交回報；委託回報的訊息帶 `operation.op_type`（官方範例的新單是 `'New'`）。原程式若用它區分新單與改單、刪單，搬到富邦時分別放進 `set_on_order` 與 `set_on_order_changed`。
- `OrderState` 的匯入路徑以原程式為準。
- 遷移時把原本 `OrderState` 分流的邏輯拆進對應的 callback；**成交處理一律掛在 `set_on_filled`**。
- 四個 callback 可以在登入前註冊，委託回報與登入過程的連線事件都收得到（2026-12-03 官方測試環境實測）；官方範例是登入成功後才註冊。
- 期貨期權另有獨立的 callback：`set_on_futopt_order`／`set_on_futopt_filled`／`set_on_order_futopt_changed`（第三個的字序不同，見 `api-quick-reference.md`）。

## 即時行情

```python
# Shioaji：合約 ＋ QuoteType
api.subscribe(contract, quote_type=sj.QuoteType.Tick)    # 舊寫法：api.quote.subscribe(...)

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

| Shioaji | 富邦頻道 |
|---------|--------------|
| `QuoteType.Tick`（逐筆成交） | `trades` |
| `QuoteType.BidAsk`（五檔） | `books` |
| `QuoteType.Quote` | 沒有一對一的頻道；依原程式用到的欄位訂 `trades`＋`books`，或 Normal 模式的 `aggregates`，欄位逐一核對 |
| `QuoteType.KBar`（證券分 K 推播） | `candles`（只有 1 分 K，**僅 Normal 模式**） |
| `intraday_odd=True`（盤中零股） | 訂閱時加 `'intradayOddLot': True` |
| 指數即時行情（v1.7.0 起可訂閱，例如加權指數 `IX0001`；細節本頁未對照） | `indices`（僅證券） |

- **模式抉擇**：`init_realtime()` 預設 Speed（低延遲，只能訂 trades／books／indices）；要 aggregates／candles 用 `init_realtime(Mode.Normal)`。矩陣見 `mode-channel-matrix.md`。
- **上限的算法不同，原本的數字不能沿用**：富邦官方寫的是「單一連線 300 訂閱數；可同時開啟 7 連線」（證券、期貨的行情速率限制頁各列一次）；訂閱數的計法與連線規劃見 `websocket-lifecycle.md`，規劃時建議以檔數 × 頻道數合計不超過 300 保守估算，超過就拆多條連線。
- 連線生命週期（authenticated 後再訂閱、重連防呆、被封鎖時的處理）整套照 `websocket-lifecycle.md` 走，不要照搬 Shioaji 的重連寫法。
- 富邦所有頻道共用一個 `message` 事件，收到的是 **JSON 字串**，要先解析再處理（SKILL.md CRITICAL #10）。

## 歷史與快照

| 用途 | Shioaji | 富邦（`sdk.marketdata.rest_client.stock`） |
|------|---------|--------------------------------------------|
| 歷史 K 線 | `api.kbars(contract, ...)`（官方：分 K 線） | `historical.candles(symbol=...)`，分 K 或日 K 用 `timeframe` 指定（見 `api-quick-reference.md`） |
| 即時快照（單檔） | `api.snapshots([contract])` | `intraday.quote(symbol=...)` |
| 即時快照（多檔） | `api.snapshots([c1, c2, ...])` | `snapshot.quotes(market=..., type=...)`（取回整個市場，再依代號篩選；只有幾檔就逐檔 `intraday.quote`） |
| 商品基本資料／漲跌停 | 合約資訊 | `intraday.ticker(symbol=...)` |

⚠️ 富邦 REST 有每分鐘次數上限，而且依功能群組不同，歷史類的上限比日內類低（見 `websocket-lifecycle.md`「行情 REST 速率限制」）——**即時行情用 WebSocket 訂閱，REST 只做快照初始化、斷線補值與歷史查詢**（見 `websocket-lifecycle.md`「即時行情：用 WebSocket」）。

## 帳務查詢

| 用途 | Shioaji | 富邦 |
|------|---------|------|
| 庫存／部位 | `api.list_positions(account)`（預設整股單位；`unit=Unit.Share` 是零股單位） | `sdk.accounting.inventories(account)`（單位是股） |
| 未實現損益 | `api.list_positions`（含損益欄位） | `sdk.accounting.unrealized_gains_and_loses(account)` |
| 已實現損益 | `api.list_profit_loss(account, begin_date, end_date)` | `sdk.accounting.realized_gains_and_loses(account)`（**沒有日期參數**，回傳涵蓋的期間官方未載明；要看一段期間見 `inventory-reconcile.md`） |
| 交割款 | `api.settlements(account)` | `sdk.accounting.query_settlement(account, ...)` |

⚠️ 富邦帳務 method 名**多數沒有 `query_` 前綴**（`query_settlement` 是例外），別憑印象自行補前綴——正確名單見 `api-quick-reference.md` 帳務段。

## 期貨

- 富邦期貨、選擇權的數量單位是口，欄位叫 `lot`（不是 `quantity`）；改量用 `make_modify_lot_obj`＋`modify_lot`，列舉是 `FutOptOrderType`／`FutOptPriceType`／`FutOptMarketType`（見 `api-quick-reference.md`「期貨期權交易」）。
- 富邦期貨下單用 `FutOptOrder` ＋ `sdk.futopt.place_order(futopt_account, order)`，`symbol` 直接帶期交所的合約代號字串（月份碼規則：期貨 `A`～`L`＝1～12 月＋西元年末碼，例如 `TXFK6`）。不要自己拼，用 `sdk.futopt.convert_symbol` 轉換或查 `intraday.tickers`（見 `api-quick-reference.md`「月份代碼」）。
- 原程式若用 Shioaji 的連續月合約下單（例如 `api.contracts.get("TXFR1")`），搬到富邦時下單請帶具體的合約代號。富邦的連續月別名（`TXF1!` 等）是**行情**查詢與訂閱用的寫法（見 `api-quick-reference.md` 期貨行情段的「連續月別名」條目），下單端官方沒有寫明可以用別名。
- 富邦期貨行情是獨立 client（`websocket_client.futopt`，無 indices 頻道）；期權條件單限制（夜盤僅部分類型）見 `conditional-orders.md`。
