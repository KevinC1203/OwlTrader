# 從凱基 kgisuperpy 搬到富邦新一代 API（Python）

> 先讀 `migration-guide.md`（任何來源都要核對的十件事、回答規則、遷移步驟）。本頁只放 kgisuperpy 與富邦的逐項對照。
> 對方基準：凱基官方 SUPER PY 網站的「Kgisuperpy 2.0 操作手冊」台股部分與 PyPI 套件頁，**kgisuperpy v2.1.2（2026-09-22 發布），2026-11-13 查核**。富邦這一側以本 skill 其他 reference 的現行內容為準。
> 範圍：只對照**台股證券**。對方網站另有期貨、美股的部分，本頁沒有查核、也沒有對照。期貨：請用戶貼原程式，富邦這一側照 `api-quick-reference.md` 寫。美股：富邦新一代 API 官方文件沒有複委託（海外股票）的帳務查詢與下單功能（`language-version-matrix.md`），先搬國內證券與期貨選擇權的部分，美股的需求請用戶向富邦官方管道提出。

## 目錄

- [要先用原程式或委託紀錄確認的事](#要先用原程式或委託紀錄確認的事)
- [kgisuperpy 搬移時要先核對的六件事](#kgisuperpy-搬移時要先核對的六件事)
- [常數對照表](#常數對照表)
- [登入](#登入)
- [下單](#下單)
- [改單／刪單](#改單刪單)
- [回報](#回報)
- [即時行情](#即時行情)
- [快照](#快照)
- [帳務查詢](#帳務查詢)

## 要先用原程式或委託紀錄確認的事

- **下單數量 `qty` 的單位**：手冊只寫「股票的數量」，沒有寫整股是張還是股，也沒有寫零股的單位。請用戶拿原券商的一筆委託紀錄確認原程式的 `qty` 是什麼單位，再換算成富邦的**股**。不要猜。
- **歷史 K 線的查詢方法**：本頁查核的手冊頁面沒有涵蓋，沒有對照。富邦這一側用 `historical.candles`（`api-quick-reference.md`）；原程式的參數與回傳欄位請用戶貼出來，再逐項對。

## kgisuperpy 搬移時要先核對的六件事

| # | 項目 | kgisuperpy | 富邦新一代 API |
|---|----|---------|----------------|
| 1 | **數量單位** | `qty`（整數），手冊未寫單位 | `quantity` 一律是**股**。先確認原程式的單位再換算 |
| 2 | **價格與價格型態共用一個參數** | `price` 可以放數字（限價），也可以放 `kgi.PriceType.MKT` 等常數 | 拆成兩個：`price`（**字串**，非限價時 `None`）＋ `price_type` |
| 3 | **沒給價格時的預設** | 手冊：買進預設 `kgi.PriceType.LimitUp`（漲停價）、賣出預設 `kgi.PriceType.LimitDown`（跌停價） | `price_type` 要明確寫。原程式若省略 `price`，先請用戶確認原程式實際送出的是什麼價格（手冊記載的預設是漲停價買進、跌停價賣出），確認後再明確寫 `price_type`；確認前不要自行補上，也不要改成市價 |
| 4 | **`Odd` 的意思相反** | `kgi.OddLot.Odd` 是**盤中**零股；盤後零股是 `kgi.OddLot.Odd_AfterMarket` | `MarketType.Odd` 是**盤後**零股；盤中零股是 `MarketType.IntradayOdd`。照名字對搬會下到另一個時段 |
| 5 | **測試與正式用同一個參數切換** | `kgi.login(...)` 的第三個參數 `simulation`，預設 `True`（測試環境） | 沒有這個參數。不帶測試環境位址就是**正式環境，委託會真的送出**；測試環境的連法見 `prepare.md` |
| 6 | **改量填什麼** | `update_order(order_id, qty=…)`，手冊：`qty` 是「欲減少的數量」 | 改量填**改完之後的總量**（含已成交、單位是股），`0` 等於刪單。原程式的 `qty` 要重算 |

## 常數對照表

| 用途 | kgisuperpy | 富邦新一代 API |
|------|---------|----------------|
| 買賣別 | `kgi.Action.Buy` / `kgi.Action.Sell` | `BSAction.Buy` / `BSAction.Sell` |
| 委託效期 | `kgi.TimeInForce.ROD` / `.IOC` / `.FOK` | `TimeInForce.ROD` / `.IOC` / `.FOK`（同名） |
| 價格型態 | `price` 參數放數字（限價）或 `kgi.PriceType.MKT` / `.LimitUp` / `.LimitDown` / `.Reference` | `PriceType.Limit` / `.Market` / `.LimitUp` / `.LimitDown` / `.Reference`（非限價時 `price=None`） |
| 盤別 | `kgi.OddLot.Common`（整股）/ `.Fixing`（盤後定價）/ `.Odd`（盤中零股）/ `.Odd_AfterMarket`（盤後零股） | `MarketType.Common` / `.Fixing` / `.IntradayOdd` / `.Odd` |
| 現股／信用 | `kgi.OrderCond.CASH` / `.MARGIN` / `.SHORT_SELLING` | `OrderType.Stock` / `.Margin` / `.Short` |
| 自訂標記 | `name`（手冊：策略代號） | `user_def`（最多 10 個英數字元，超長截斷、含非英數會被清空，委託仍會送出，見 `error-troubleshooting.md` 第 6 條） |

- 對方的 `kgi.OrderCond` 另有 `Lend_SELLING`（借券賣出）、`CASH_SELLING`（現股賣出／現股先賣）；回報的事件物件另有 `MARGIN_DayTrade`（當沖融資）、`SHORT_DayTrade`（當沖融券）。這幾種本頁未對照，用到時請用戶說明用途（`CASH_SELLING` 要確認是一般現股賣出還是當沖先賣）：現股當沖在富邦這一側見 `trading-rules.md` §4；借券賣出以富邦官方參數對照表為準，或洽富邦官方技術支援管道。

## 登入

```python
# kgisuperpy：模組函式登入，回傳的物件底下分 Order／Account／Quote／Data
import kgisuperpy as kgi
api = kgi.login(person_id,
                person_pwd,
                simulation)     # simulation 預設 True＝測試環境

# 富邦：建立 SDK 物件後登入，憑證路徑與密碼是登入參數
from fubon_neo.sdk import FubonSDK
sdk = FubonSDK()   # ⚠️ 這樣寫連的是正式環境，之後的委託會真的送出。搬移時先連官方測試環境：FubonSDK(30, 2, url=測試環境位址)，位址與測試帳號見 prepare.md
accounts = sdk.login("身分證字號", "登入密碼", "path/to/cert.p12", "憑證密碼")
account = next(a for a in accounts.data if a.account_type == 'stock')  # 依 account_type 過濾，勿假設 index
```

- 原程式的 `kgi.login(...)` 若沒帶第三個參數，連的是對方的測試環境；富邦這一側 `FubonSDK()` 不帶位址是**正式環境**，要明確帶測試環境位址才是測試（`prepare.md`）。
- 清單裡同一種類型有不只一個帳號時（例如不同分公司），`next(...)` 只會取到第一個：請用戶指定要用哪一個，用 `branch_no` 加 `account` 比對（`login-flows.md`「多帳號處理」）。
- 憑證的申請與匯出見 `prepare.md`。對方的憑證是另外安裝在環境裡（手冊「申請並啟用 CA 憑證」）；富邦是登入時直接帶憑證檔路徑與憑證密碼。
- 富邦另有 API Key 登入 `apikey_login()`，同樣要憑證，差異見 `login-flows.md`。
- 對方登入後的操作掛在 `api.Order`／`api.Account`／`api.Quote`／`api.Data` 底下，交易帳號是登入後另外設定一次（手冊「設定交易帳號」：`api.set_Account(...)`），之後的呼叫不再帶帳號；富邦是 `sdk.stock`（下單與委託查詢）、`sdk.accounting`（帳務）、`sdk.marketdata`（行情）；`sdk.stock` 與 `sdk.accounting` 的呼叫**第一個參數是帳號物件**，行情呼叫不帶帳號。

## 下單

```python
# kgisuperpy
trade = api.Order.create_order(action=kgi.Action.Buy,
                               symbol='2330',
                               qty=2,                               # 單位先向原券商確認
                               price=580,                           # 或 kgi.PriceType.MKT 等
                               time_in_force=kgi.TimeInForce.ROD,
                               order_cond=kgi.OrderCond.CASH,
                               odd_lot=kgi.OddLot.Common,
                               name='st001')

# 富邦（以下假設已向原券商確認 qty=2 是 2 張；若原本就以股計，quantity 照填原值，不要乘 1,000）
from fubon_neo.sdk import Order
from fubon_neo.constant import BSAction, MarketType, PriceType, TimeInForce, OrderType
order = Order(buy_sell=BSAction.Buy, symbol="2330",
              price="580", quantity=2000,                 # 股；價格是字串
              market_type=MarketType.Common,
              price_type=PriceType.Limit,
              time_in_force=TimeInForce.ROD,
              order_type=OrderType.Stock,
              user_def="st001")
result = sdk.stock.place_order(account, order)   # 正式環境會真的送出：先在測試環境跑通，送出前讓用戶確認
```

- 對方回傳 `Trade` 物件，之後用**委託書號字串**改單、刪單；富邦改單、刪單要傳**委託結果物件**：動手前重查 `get_order_results(account).data`，用下單回傳的 `order_no` 找出同一筆委託再傳入（寫法見 `language-quickstart.md` 的 `find()`），不要取清單的最後一筆。

## 改單／刪單

```python
# kgisuperpy：用委託書號
api.Order.update_order('Y001A', price=42)     # 改價
api.Order.update_order('Y000Y', qty=3)        # 改量；手冊：qty 是欲減少的數量（假設原委託 5 張、要減 3 張），price 與 qty 只能擇一
api.Order.cancel_order('Y0011')               # 刪單
api.Order.cancel_order_all()                  # 刪除所有委託

# 富邦：先把委託結果包成改單物件，再傳 (account, 改單物件)
sdk.stock.modify_price(account, sdk.stock.make_modify_price_obj(order_result, "585"))
sdk.stock.modify_quantity(account, sdk.stock.make_modify_quantity_obj(order_result, 2000))  # 原委託 5 張減 3 張：填改完之後的總量 2000（股），不是填 3
sdk.stock.cancel_order(account, order_result)
```

- ⚠️ 富邦改價、改量要先包成改單物件，直接傳委託結果會 `TypeError`。
- 改量的換算：先確認原程式 `qty` 的單位，兩邊都換成股再算——富邦要填的值＝目前的有效委託量（含已成交）− 要減少的量。
- 富邦沒有「刪除所有委託」的單一呼叫：先用 `get_order_results` 取出**這支程式自己送出、還在委託中**的單（用 `user_def` 與 `status` 篩，寫法見 `batch-orders.md` 的 `my_live_orders()`），清單不是空的再用批次刪單 `batch_cancel_order`（每批最多 30 筆）。不要把查到的委託全部刪掉：官方測試環境是共用帳號，查得到其他測試者的單。
- 富邦限價不可改市價（反之亦然）；零股不可改價，只能減量、取消（`trading-rules.md`）。

## 回報

```python
# kgisuperpy：單一入口，靠 event.task 分流
def my_event_handler(event):
    ...   # event.task：NewOrder／UpdatePrice／UpdateQty／CancelOrder／Deal；event.status：Pending／Success／Failed
api.Order.set_event(my_event_handler)

# 富邦：四個獨立 callback（官方範例在登入成功後註冊；在登入前註冊也可以）
sdk.set_on_order(on_order)                  # 委託回報   ← Task.NewOrder
sdk.set_on_order_changed(on_order_changed)  # 改單／刪單 ← Task.UpdatePrice／UpdateQty／CancelOrder
sdk.set_on_filled(on_filled)                # 成交回報   ← Task.Deal
sdk.set_on_event(on_event)                  # 連線／系統事件
```

- 把原本依 `event.task` 分流的邏輯拆進對應的 callback；callback 的參數與欄位不同，逐欄核對（`api-quick-reference.md`）。
- 斷線期間的回報重新連線後不會補送（依富邦官方技術支援的說明），重連後用 `get_order_results` 對帳（`login-flows.md`）。

## 即時行情

```python
# kgisuperpy：先設 callback，再依資料種類呼叫不同的訂閱方法
api.Quote.set_cb_tick(callback)
api.Quote.subscribe_tick('2330', odd_lot=False)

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

| kgisuperpy | 富邦頻道 |
|---------|--------------|
| `api.Quote.subscribe_tick(...)`＋`set_cb_tick` | `trades` |
| `api.Quote.subscribe_bidask(...)`＋`set_cb_bidask` | `books` |
| `api.Quote.subscribe_kbar(symbol, 分鐘數)`＋`set_cb_kbar`（1／3／5／15／30／60 分） | `candles`（**只有 1 分 K，僅 Normal 模式**）；其他週期用 1 分 K 自行合併，或用 REST `intraday.candles` |
| `odd_lot=True`（零股行情） | 訂閱時加 `'intradayOddLot': True`（只涵蓋盤中零股） |

- 富邦所有頻道共用一個 `message` 事件，收到的是 **JSON 字串**，要先解析再處理（SKILL.md CRITICAL #10）。
- 連線生命週期（註冊 `error` 事件、authenticated 後再訂閱、重連防呆）整套照 `websocket-lifecycle.md` 走。
- **模式抉擇**：`init_realtime()` 預設 Speed（只能訂 trades／books／indices）；要 candles／aggregates 用 `init_realtime(Mode.Normal)`。矩陣見 `mode-channel-matrix.md`。
- **上限的算法不同，原本的數字不能沿用**：富邦官方寫的是「單一連線 300 訂閱數；可同時開啟 7 連線」；訂閱數的計法與連線規劃見 `websocket-lifecycle.md`，規劃時建議以檔數 × 頻道數合計不超過 300 保守估算。

## 快照

| 用途 | kgisuperpy | 富邦（`sdk.marketdata.rest_client.stock`） |
|------|---------|--------------------------------------------|
| 單檔報價 | `api.Data.get_snapshots(['2330'])` | `intraday.quote(symbol=...)` |
| 多檔報價 | `api.Data.get_snapshots(['2330', '2454'])` | `snapshot.quotes(market=..., type=...)`（取回整個市場，再依代號篩選；只有幾檔就逐檔 `intraday.quote`） |
| 漲跌停價、參考價 | 快照回傳的 `limit_up`／`limit_down`／`reference_price` | `intraday.ticker(symbol=...)` |

⚠️ 富邦 REST 有每分鐘次數上限——即時行情用 WebSocket 訂閱，REST 只做快照初始化、斷線補值與歷史查詢（`websocket-lifecycle.md`）。

## 帳務查詢

| 用途 | kgisuperpy | 富邦 |
|------|---------|------|
| 庫存 | `api.Account.InventorySum('A')`（`'A'` 以張數顯示、`'B'` 以股數顯示） | `sdk.accounting.inventories(account)`（單位是股） |
| 庫存損益 | `api.Account.Inventory(FType='D')` | `sdk.accounting.unrealized_gains_and_loses(account)` |
| 已實現損益 | `api.Account.RealizePL('D', '20250102', '20250307')`（可帶起訖日） | `sdk.accounting.realized_gains_and_loses(account)`（**沒有日期參數**，回傳涵蓋的期間官方未載明；要看一段期間見 `inventory-reconcile.md`） |
| 交割款 | `api.Account.SettleAmt(FType='SS')`（近三日） | `sdk.accounting.query_settlement(account, ...)` |

- 對方的帳務方法回傳表格、呼叫時不帶帳號；富邦回傳結果物件（`is_success`／`message`／`data`），第一個參數是帳號物件，欄位名逐一核對，不要假設同名（`api-quick-reference.md` 帳務段）。
- 對方庫存可選張或股顯示，富邦一律是股：原程式若以 `'A'`（張數）計算部位，要換算成股（1 張＝1,000 股）。
