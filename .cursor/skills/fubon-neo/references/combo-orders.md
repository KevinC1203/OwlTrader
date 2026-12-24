# 期權複式單（價差、跨式、勒式、跨月價差）

> 期貨期權交易只支援 Python／Node.js／C#（Go／C++ 不支援，見 SKILL.md CRITICAL #1）。
> 複式單用一般下單 `place_order`，在 `FutOptOrder` 多帶第二腳 `buy_sell2`＋`symbol2`；不帶就是單式單。
> 本頁的組合、腳的順序與委託條件，2026-10-08 以 SDK v2.4.0 在官方測試環境逐一實測（用官方測試環境的期貨測試帳號，見 `prepare.md`）。

## 怎麼下（Python）

```python
from fubon_neo.sdk import FutOptOrder
from fubon_neo.constant import TimeInForce, BSAction, FutOptMarketType, FutOptPriceType, FutOptOrderType

fut_acc = next(a for a in accounts.data if a.account_type == "futopt")

# 買權多頭價差：買 49000 買權、賣 49500 買權（買權價差的腳 1 放高履約價）
order = FutOptOrder(
    buy_sell=BSAction.Sell, symbol="TXO49500J6",     # 腳 1
    buy_sell2=BSAction.Buy, symbol2="TXO49000J6",    # 腳 2；不帶就是單式單
    price="120",                                      # 整組的組合價，字串
    lot=1,
    market_type=FutOptMarketType.Option,
    price_type=FutOptPriceType.Limit,
    time_in_force=TimeInForce.IOC,                    # 選擇權組合只收 IOC／FOK
    order_type=FutOptOrderType.Auto,
    user_def="sp1",                                   # 官方測試環境查詢只回前 6 字元，標記請 ≤ 6 字元
)
res = sdk.futopt.place_order(fut_acc, order)
print(res.is_success, res.message)
```

- 代號依合約月份與履約價替換（`TXO` 履約價＋月份碼，買權 A～L、賣權 M～X；期貨 `TXF`＋月份碼）。
- Node.js 第二腳欄位是 `buySell2`、`symbol2`；C# 是 `FutOptOrder` 建構子的第 3、4 個參數（`BsAction?`、`string`），共 11 個參數。
- 範例只示範寫法，不構成交易建議；正式帳戶的委託會真實送出。

## ⚠️ 腳的順序有規定

順序錯了，後台一律回 `商品輸入錯誤[8481722]`——兩腳對調再送即可。各腳買或賣可以自由組合，買進或賣出整組都行。

| 組合 | 腳 1 | 腳 2 |
|---|---|---|
| 期貨跨月價差 | 近月 | 遠月 |
| 選擇權時間價差（同履約價、不同月份） | 近月 | 遠月 |
| 買權價差（同月份、不同履約價） | **高**履約價 | 低履約價 |
| 賣權價差（同月份、不同履約價） | **低**履約價 | 高履約價 |
| 跨式（同履約價的買權＋賣權） | 買權 | 賣權 |
| 勒式（不同履約價的買權＋賣權） | 買權 | 賣權 |

以上 6 種組合在測試環境皆受理；每一種把腳序對調都回 `商品輸入錯誤[8481722]`。

## ⚠️ 委託條件（time_in_force）

| 類型 | 可用 | 實測 |
|---|---|---|
| 選擇權組合（價差、時間價差、跨式、勒式） | **IOC、FOK** | ROD 被拒：`委託條件錯誤(ORDER-CONDITION)(後檯)[8482027]`，`status=90` |
| 期貨跨月價差 | ROD、IOC | ROD 可掛著，掛著時可改價（`make_modify_price_obj` → `modify_price`）、可刪單 |

選擇權組合送出後不會掛著——沒成交的部分直接取消，所以沒有改價、改量的情境；要調價就用新價格重送。

## 價格

- `price` 是整組的**組合價**（字串），可以是 `0` 或負數（實測受理）。
- 官方範例：賣 20000 買權、買 19900 買權、`price="90"`、IOC。
- 組合價是怎麼由兩腳算出來的，官方文件沒有寫明。**不要自己假設**；第一次使用時先在測試環境用小量、IOC 確認成交價是否符合預期。

## 回報怎麼看

- 委託結果與成交回報多 5 個第二腳欄位：`symbol_leg2`、`expiry_date_leg2`、`strike_price_leg2`、`call_put_leg2`、`buy_sell_leg2`（Node.js／C# 為 `symbolLeg2` 等 camelCase）；單式單這些欄位是 `None`。
- ⚠️ 下單用完整代號（`TXO49000J6`），回報會拆開：`symbol="TXO"`（期貨是 `FITX`）＋`expiry_date="202610"`＋`strike_price`＋`call_put`。不要用 `symbol == "TXO49000J6"` 比對。
- 判斷一筆是不是複式單：看 `symbol_leg2` 有沒有值。
- 輸入欄位是 `buy_sell2`／`symbol2`；`*_leg2` 只出現在回報。把 `buy_sell_leg2=` 傳進 `FutOptOrder` 會 `TypeError`。
- 組合部位：`sdk.futopt_accounting.query_hybrid_position(account)`（含組合單部位）。

## 批次

複式單可以放進 `batch_place_order`（實測受理），一樣每批最多 30 筆，回傳一樣只代表受理（見 `batch-orders.md`）。

## 不支援

- **條件單不能帶第二腳**：期權條件單物件沒有第二腳欄位，無法下複式條件單。要「到價才送價差單」，就在自己的程式裡監看行情、條件成立時再用 `place_order` 送複式單（AI 不代客下單，送出前確認的原則照舊）。
- 官方文件未提供：鉅額交易、部位組合與拆解。

## 官方文件

- 期權建立委託單（含單式與複式單範例）：`/docs/trading-future/library/{python|nodejs|csharp}/trade/PlaceOrder`
- 委託結果欄位（含 `*_leg2`）：同語言的 `EnumMatrix`

（前綴 `https://www.fbs.com.tw/TradeAPI`；給 AI 抓取加 `.txt`，見 `official-docs-urls.md`）
