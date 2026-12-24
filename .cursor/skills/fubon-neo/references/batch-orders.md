# 批次委託（一次送多筆、一次改價／改量／刪多筆）

> 證券 6 支方法五語言皆有（Python／Node.js／C#／Go／C++）；期貨期權 6 支只有 Python／Node.js／C#（Go／C++ 不支援期貨期權交易，見 SKILL.md CRITICAL #1）。
> 本頁依官方文件與 SDK v2.4.0，並於 2026-10-08 在官方測試環境實測。

## 什麼時候用

- 一次下多筆委託：同時買進多檔、網格多個價位、開盤前一次送出
- 一次改價、改量或刪掉多筆委託（例：收盤前刪掉今天所有沒成交的單）
- 一般一筆一筆送也可以；批次是把多筆包成一次請求。期權複式單也能放進批次（見 `combo-orders.md`）

## 方法對照

| 功能 | Python | Node.js | C# | Go | C++ |
|---|---|---|---|---|---|
| 建立批次委託 | `batch_place_order` | `batchPlaceOrder` | `BatchPlaceOrder` | `BatchPlaceOrder` | `batch_place_order` |
| 批次委託列表 | `batch_order_lists` | `batchOrderLists` | `BatchOrderLists` | `BatchOrderLists` | `batch_order_lists` |
| 批次委託明細 | `batch_order_detail` | `batchOrderDetail` | `BatchOrderDetail` | `BatchOrderDetail` | `batch_order_detail` |
| 批次改價 | `batch_modify_price`＋`make_modify_price_obj` | `batchModifyPrice`＋`makeModifyPriceObj` | `BatchModifyPrice`＋`MakeModifyPriceObj` | 同 C# 命名 | 同 Python 命名 |
| 批次改量（證券） | `batch_modify_quantity`＋`make_modify_quantity_obj` | `batchModifyQuantity`＋`makeModifyQuantityObj` | `BatchModifyQuantity`＋`MakeModifyQuantityObj` | 同 C# 命名 | 同 Python 命名 |
| 批次改量（期權） | **`batch_modify_lot`＋`make_modify_lot_obj`** | **`batchModifyLot`＋`makeModifyLotObj`** | **`BatchModifyLot`＋`MakeModifyLotObj`** | — | — |
| 批次刪單 | `batch_cancel_order` | `batchCancelOrder` | `BatchCancelOrder` | `BatchCancelOrder` | `batch_cancel_order` |

入口：證券 `sdk.stock`（C# `sdk.Stock`），期權 `sdk.futopt`（C# `sdk.FutOpt`）。**期權沒有 `batch_modify_quantity`**，改量一律是 lot 系列。

## ⚠️ 給範例前必須講的 7 件事

### 1. 每批最多 30 筆

超過 30 筆，SDK 直接回 `is_success=False`、`message="Exceeded the maximum limit for batch orders per order. Please reduce the number of orders in the batch order. Max of 30 orders."`，**整批都沒送出**（證券、期權皆同，2026-10-08 實測；官方文件頁未列此上限）。超過 30 筆就自己切成多批。

### 2. 速率：批次下單 10 次／秒

官方速率限制頁列「批次下單 10 / 秒」，超過會收到「業務系統流量控管」。官方沒寫是以請求數還是筆數計算——切多批連續送出時要自己節流，收到流量控管就降速，不要立刻重送。

### 3. 回傳只代表「系統受理」，不是委託成功

- 新單回傳的每一筆都是 `status=4`（受理），**沒有委託書號**（`order_no=None`）
- 證券每筆有流水號 `seq_no` 可比對；**期權的 `seq_no` 在官方測試環境是空字串**（官方期權回傳範例的 `seq_no`、`order_no` 有值），對應時靠 `user_def`，或事後查批次明細（期權 `user_def` 官方規格最長 10 字元，官方測試環境查詢只回前 6 字元，正式環境官方未載明，標記請用前 6 字元就能區別的寫法）
- 系統以多執行緒處理批次，主動回報到達的順序不一定等於送單順序
- 委託是否成功、委託書號是多少，看主動回報（證券 `set_on_order`、期權 `set_on_futopt_order`，成功為 `status=10`）或事後用 `get_order_results` 查

### 4. 改單、刪單傳的是「委託結果物件」

不是委託書號。物件有兩種來源：

| 來源 | 怎麼拿 | 適合 |
|---|---|---|
| ① 批次明細 | `batch_order_lists` 取一筆 → `batch_order_detail(account, 該筆)` 的 `data` | 改同一批送出的單 |
| ② 單筆委託查詢 | `get_order_results(account)` 的 `data` | 要最新狀態、或混不同批次與一般單 |

官方說明批次明細「僅供查詢批次送單執行結果」，要最新狀態用單筆委託查詢——**改單前建議用 ②，每一步改完重查一次**。兩種實測都能改。

改價、改量要先用 `make_modify_price_obj`／`make_modify_quantity_obj`（期權 `make_modify_lot_obj`）包成改單物件，再組成清單傳入；刪單直接傳委託結果物件。

### 5. 改量填「改完之後的總量」

- 填的是改後的委託量（**含已成交部分**），不是要減少的量
- **填 0 等於刪單**（證券、期權皆同，實測改完 `status=30`）
- 台股改量只能減不能加

### 6. 改價的限制

- `price` 與 `price_type` 擇一：有填 `price` 時 `price_type` 給 `None`
- 證券改價清單裡**不能有市價單**，有的話整批都不執行（官方說明）
- 市價與其他價格型態不能互改：SDK 會擋下「從市價改成其他型態」與「從其他型態改成市價」的改價（官方套件內的錯誤訊息 `MarketPrice cannot change to others`／`MarketPrice cannot change from others`），要在兩者之間切換只能刪單重下。限價與漲停、跌停、參考價等價格旗標之間的改價，官方改價物件的 `price_type` 列有這些值，實際能否受理以委託回報為準

### 7. 清單是空的就不要呼叫

篩選後沒有符合的單（例：剛送出還沒成立、已全部成交）時，清單會是空的。空清單在官方測試環境的實測行為（SDK v2.4.0，2026-10-08）：

| 呼叫 | 證券 | 期權 |
|---|---|---|
| `batch_place_order([])` | `is_success=False` | 💥 **`PanicException`，程式中斷** |
| `batch_modify_price([])`、改量 | `is_success=False` | 💥 **`PanicException`，程式中斷** |
| `batch_cancel_order([])` | `is_success=True`，`data` 夾帶一筆**不相干的舊委託紀錄**（沒有真的刪單） | 同左 |

`PanicException` 不是 `Exception` 的子類別，`try/except Exception` 接不住。**每次呼叫批次方法前先檢查清單非空**；刪單回 `is_success=True` 也別直接當作「已刪掉這些單」，以重查結果為準。

⚠️ Python 期權的 4 支批次方法（下單、改價、改量、刪單）只要後台回錯誤就會 `PanicException`，空清單只是其中一種觸發情境。常駐程式要在外層接住時用 `except BaseException`，並讓 `KeyboardInterrupt`／`SystemExit` 照常拋出：

```python
try:
    res = sdk.futopt.batch_modify_price(fut_acc, objs)
except (KeyboardInterrupt, SystemExit):
    raise
except BaseException as e:          # 含 pyo3_runtime.PanicException
    print("期權批次改價失敗：", e)
```

## 查批次列表回「查無任何資料」

當天沒有任何批次單時，回傳依帳戶類別與版本不同：**期權自 v2.5.0 起回 `is_success=True`＋空清單**（2026-11-11 官網 v2.5.0 實測；2026-11-12 同一時段對照：v2.4.0 仍回 `is_success=False`、`查無任何資料`，v2.5.0 回 `True`＋空清單）；證券，以及 v2.4.0 以前的期權，回 `is_success=False`、`message="查無任何資料"`（2026-10-08 v2.4.0 實測）。兩種都不是錯誤——程式判斷「沒有資料」要同時接受空清單與這個訊息，不要只看 `is_success`。

## Python：證券批次（下單 → 查 → 改價 → 改量 → 刪單）

```python
import time
from fubon_neo.sdk import FubonSDK, Order
from fubon_neo.constant import TimeInForce, OrderType, PriceType, MarketType, BSAction

stock_acc = next(a for a in accounts.data if a.account_type == "stock")   # CRITICAL #9

def buy(symbol, price, quantity, tag):
    return Order(buy_sell=BSAction.Buy, symbol=symbol, price=price, quantity=quantity,  # price 是字串
                 market_type=MarketType.Common, price_type=PriceType.Limit,
                 time_in_force=TimeInForce.ROD, order_type=OrderType.Stock,
                 user_def=tag)                                          # 最多 10 字元、英數

orders = [buy("0050", "95", 2000, "grid1"), buy("0050", "94.5", 2000, "grid2")]  # 每批 ≤ 30 筆；價格依當下行情調整
res = sdk.stock.batch_place_order(stock_acc, orders)        # 一律用位置參數
if not res.is_success:
    print("整批沒有送出：", res.message)
else:
    for r in res.data:                                      # status=4 受理、order_no=None
        print(r.user_def, r.seq_no, r.status, r.order_no)

def my_live_orders(prefix="grid"):
    """每次改單前重查，拿最新的委託結果物件（status 10＝委託中）"""
    data = sdk.stock.get_order_results(stock_acc).data or []
    return [o for o in data if (o.user_def or "").startswith(prefix) and o.status == 10]

time.sleep(2)   # 示範用：等委託成立（實務上看 set_on_order 主動回報）

# 批次改價：先包成改價物件；清單空的就不要呼叫（第 7 點）
objs = [sdk.stock.make_modify_price_obj(o, "94") for o in my_live_orders()]
if objs:
    sdk.stock.batch_modify_price(stock_acc, objs)

# 批次改量：填改完之後的總量（含已成交），0＝刪單
objs = [sdk.stock.make_modify_quantity_obj(o, 1000) for o in my_live_orders()]
if objs:
    sdk.stock.batch_modify_quantity(stock_acc, objs)

# 批次刪單：直接傳委託結果物件
live = my_live_orders()
if live:
    sdk.stock.batch_cancel_order(stock_acc, live)
```

- ⚠️ **一律用位置參數**，依參數表的順序傳入。參數表上的名稱（`order_object`、`batch_order_list`、`cancel_object`）用來說明參數意義，與 SDK 實際的參數名不同，不要寫成關鍵字參數。
- 改價、改量、刪單的回傳一樣是 `status=4`（受理）；結果看 `set_on_order_changed` 主動回報或重查。

## Python：期權批次

```python
import time
from fubon_neo.sdk import FutOptOrder
from fubon_neo.constant import TimeInForce, BSAction, FutOptMarketType, FutOptPriceType, FutOptOrderType

fut_acc = next(a for a in accounts.data if a.account_type == "futopt")

def fbuy(symbol, price, lot, tag):
    return FutOptOrder(buy_sell=BSAction.Buy, symbol=symbol, price=price, lot=lot,
                       market_type=FutOptMarketType.Future, price_type=FutOptPriceType.Limit,
                       time_in_force=TimeInForce.ROD, order_type=FutOptOrderType.Auto,
                       user_def=tag)                    # ⚠️ 官方測試環境查詢只回前 6 字元（正式環境官方未載明），標記請 ≤ 6 字元

res = sdk.futopt.batch_place_order(fut_acc, [fbuy("TXFJ6", "46900", 2, "g1"),   # 代號依合約月份替換
                                             fbuy("TXFJ6", "46800", 2, "g2")])
# 期權回傳（官方測試環境實測）：status=4、order_no=None，連 seq_no 都是空字串（官方回傳範例有值）→ 用 user_def 或事後查詢對應

def my_fut_orders(tags=("g1", "g2")):
    data = sdk.futopt.get_order_results(fut_acc).data or []
    return [o for o in data if o.user_def in tags and o.status == 10]

time.sleep(2)   # 示範用：等委託成立（實務上看 set_on_futopt_order 主動回報）

# ⚠️ 期權用空清單呼叫批次方法會 PanicException、程式中斷——一律先檢查
objs = [sdk.futopt.make_modify_price_obj(o, "46950") for o in my_fut_orders()]
if objs:
    sdk.futopt.batch_modify_price(fut_acc, objs)
objs = [sdk.futopt.make_modify_lot_obj(o, 1) for o in my_fut_orders()]   # 改後總口數；0＝刪單
if objs:
    sdk.futopt.batch_modify_lot(fut_acc, objs)
live = my_fut_orders()
if live:
    sdk.futopt.batch_cancel_order(fut_acc, live)
```

- 期權回報的 `symbol` 是商品代號（如 `FITX`、`TXO`）加 `expiry_date`（如 `"202610"`），不是下單時的 `TXFJ6`——用代號比對會找不到，請用 `user_def`。
- 期權改單、刪單的主動回報走 `set_on_order_futopt_changed`，不走 `set_on_futopt_order`。

## 其他語言

**Node.js**（同步呼叫、欄位 camelCase）：

```js
const orders = [
  { buySell: BSAction.Buy, symbol: "2881", price: "45", quantity: 2000, marketType: MarketType.Common,
    priceType: PriceType.Limit, timeInForce: TimeInForce.ROD, orderType: OrderType.Stock, userDef: "grid1" },
];
const res = sdk.stock.batchPlaceOrder(account, orders);      // res.isSuccess／res.data
sdk.futopt.batchModifyLot(futAccount, [sdk.futopt.makeModifyLotObj(orderResult, 1)]);  // 期權改量是 Lot
```

**C#**：`sdk.Stock.BatchPlaceOrder(account, orders.ToList())`，`Order` 建構子 9 個參數依序傳入（`BsAction.Buy, "2881", "45", 2000, MarketType.Common, PriceType.Limit, TimeInForce.Rod, OrderType.Stock, "grid1"`）；期權入口是 `sdk.FutOpt`（大寫 O），`FutOptOrder` 建構子 11 個參數，第 3、4 個是複式單第二腳，單式單傳 `null, null`。

**Go**：`sdk.Stock.BatchPlaceOrder(account, orders)` 回傳結果與 `err`；`MakeModifyPriceObj` 也回傳 `(物件, error)`，不用的參數傳 `nil`。只有證券。

**C++**：`sdk->stock->batch_place_order(account, orders)`；列舉值全大寫（如 `BsAction::BUY`），不用的參數傳 `std::nullopt`；`message`、`data` 是 optional，取值前先檢查。只有證券。

**複製官方範例時**：C#、C++ 的批次改價、改量、刪單範例並列了兩種取得委託的方式（用批次明細、用單筆委託結果），請擇一保留，同一段程式裡同名變數只宣告一次。C# 期權批次下單的 `FutOptOrder` 照期權「建立委託單」頁的 11 個參數寫（單式單第 3、4 個傳 `null, null`）。Node.js 期權批次改量的方法是 `batchModifyLot`（頁面網址沿用 `BatchModifyQuantity`）。

## 官方文件

- 證券：`/docs/trading/library/{python|nodejs|csharp|go|cpp}/trade/batchOrder/{BatchPlaceOrder|BatchOrderList|BatchOrderDetail|BatchModifyPrice|BatchModifyQuantity|BatchCancelOrder}`
- 期權：`/docs/trading-future/library/{python|nodejs|csharp}/trade/batchOrder/`（同上 6 頁）
- 批次回報與 ACK 說明：`/docs/trading/guide/advance/callback/callback_example_standard`
- 速率限制：`/docs/trading/trade-rate-limit`、`/docs/trading-future/trade-rate-limit`

（給人看用 HTML 版，前綴 `https://www.fbs.com.tw/TradeAPI`；給 AI 抓取加 `.txt`，見 `official-docs-urls.md`）
