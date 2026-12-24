# 庫存可賣量、委託對帳與費用（證券）

自動交易程式常遇到的三件事：還能賣多少、委託到底成功沒、這筆交易實際收付多少。本檔整理官方文件的欄位定義，以及規則需要另外確認時，程式端怎麼自保。

> 適用：證券（`sdk.stock`、`sdk.accounting`）。期權帳務另見 `api-quick-reference.md`。

## 目錄

- [1. 可賣量：欄位怎麼讀、哪些規則要另外確認](#1-可賣量欄位怎麼讀哪些規則要另外確認)
- [2. 建議做法：程式端自己維護可賣量](#2-建議做法程式端自己維護可賣量)
- [3. 委託與成交查詢](#3-委託與成交查詢)
- [4. 送單結果不明時：用 user_def 比對，不要直接重送](#4-送單結果不明時用-user_def-比對不要直接重送)
- [5. API Key 權限：委託與成交查詢屬於「下單」權限](#5-api-key-權限委託與成交查詢屬於下單權限)
- [6. 手續費、交易稅與入帳金額](#6-手續費交易稅與入帳金額)
- [7. 需向富邦官方確認的題目](#7-需向富邦官方確認的題目)

---

## 1. 可賣量：欄位怎麼讀、哪些規則要另外確認

`sdk.accounting.inventories(account)` 每檔回傳整股與零股兩組數字：

| 欄位 | 意義（單位：股） |
|---|---|
| `today_qty` | 整股庫存餘額 |
| `tradable_qty` | 整股可委託股數 |
| `odd.today_qty` | 零股庫存餘額（**不含整股部位**） |
| `odd.tradable_qty` | 零股可委託股數（**不含整股部位**） |

- 兩組分開計算：只持有整股（例如 1,000 股）時 `odd.today_qty`、`odd.tradable_qty` 都是 0。**交易所以委託股數認定零股交易，整股庫存在交易所規則上也能以盤中零股（`IntradayOdd`）委託賣出；富邦端是否受理、兩組可委託量怎麼扣，官方未載明**——所以不要用 `odd.tradable_qty` 判斷能不能用盤中零股賣、或能賣多少。
- 融資、融券列的 `odd` 怎麼填，官方未說明；讀零股數字時建議先篩 `order_type == Stock` 那筆。
- 同帳號由 App、網頁或其他 API Key 送出的委託，是否、何時反映在 `tradable_qty`，官方未載明（見第 7 節）；多通路下單時請照第 2 節自己維護可賣量。
- 條件單要觸發送單後才與後台風控比對（官方條件單使用說明）；未觸發的條件單是否影響 `tradable_qty`，官方未載明。
- SDK 不快取，每次呼叫 `inventories` 都是即時查詢；建議在收到委託、成交、刪單回報後再查一次。帳務查詢上限每秒 5 次。

官方**沒有說明**：

- 整股拆成盤中零股賣出後，`tradable_qty` 與 `odd.tradable_qty` 各怎麼扣量
- 未成交的賣出委託何時扣、刪單或部分成交後何時還回來
- `tradable_qty` 是否已排除處置、全額交割等交易限制（處置股、全額交割股賣出要先圈券，見 `reserve-transfer.md`）
- 是否包含未交割、當日買進的股數

→ **`tradable_qty` 與 `odd.tradable_qty` 不要直接相加當可賣量**，也不要自行推論後端規則。程式安全的做法見下一節；規則本身請洽富邦官方技術支援管道確認。

**官方測試環境的實測**（2026-11-12，SDK v2.5.0；整股、限價 ROD 賣單，兩檔股票共送出 7 次、減量 3 次、刪單 4 次，結果一致）：

- 未成交的整股賣單一送出，`tradable_qty` 就扣掉委託股數，`today_qty` 不變。
- 減量（`modify_quantity`）後還回減掉的股數；刪單後全數還回。
- 以上三種情況，都是 API 回覆後第一次查 `inventories` 就已反映。

這只代表測試環境當時觀察到的行為，官方文件沒有載明，**正式環境不保證相同**；盤中零股賣單、部分成交、其他通路的委託都沒有測到。回答時要講明這是測試環境的實測，程式仍照下一節自己維護可賣量。

## 2. 建議做法：程式端自己維護可賣量

不依賴後端怎麼算，送單前用自己的帳本設上限：

```
可賣量 = 總持股 − 所有未結束 SELL 委託的剩餘量

總持股     = today_qty + odd.today_qty
委託剩餘量 = after_qty − filled_qty      # after_qty＝有效委託股數，包含已成交部分（官方定義）
未結束     = 不在「已結束」清單內的狀態一律算，例如 0（預約單）、4（送往後台）、8（後台傳送中）、10（委託成功）；9（連線逾時）視為「狀態不明」，先查清楚再算
已結束     = 30（未成交刪單）、40（部分成交，剩餘取消）、50（完全成交）、90（失敗）
```

整股與零股的 SELL 委託都要扣，單位一律換成「股」。用「已結束」清單反過來篩：官方狀態表還列有 8（後台傳送中）與 19、29、39（改價、改量、刪單失敗）等狀態，沒列在已結束清單的一律當未結束扣量，寧可少算可賣量。

```python
from fubon_neo.constant import BSAction, OrderType

ENDED_STATUS = {30, 40, 50, 90}     # 已結束；其餘狀態（0、4、8、10 等）一律當未結束扣量
UNKNOWN_STATUS = {9}

def local_sellable(sdk, account, stock_no):
    inv = next((i for i in sdk.accounting.inventories(account).data
                if i.stock_no == stock_no and i.order_type == OrderType.Stock), None)  # 只取現股列
    held = 0 if inv is None else inv.today_qty + (inv.odd.today_qty if inv.odd else 0)

    pending, unknown = 0, []
    for o in sdk.stock.get_order_results(account).data:
        if o.stock_no != stock_no or o.buy_sell != BSAction.Sell:
            continue
        if o.status in UNKNOWN_STATUS:
            unknown.append(o)
        elif o.status not in ENDED_STATUS:
            pending += (o.after_qty or 0) - (o.filled_qty or 0)
    # 有狀態不明的委託時，先別送新的賣單
    return held - pending, unknown
```

- `inventories` 另有 `sell_qty`（整股委賣股數）、`odd.sell_qty`（零股委賣股數），但官方沒說明是否扣除已刪單、已成交部分，不要拿來取代上面的委託剩餘量。
- 委託狀態一有變動（成交、改量、刪單），用 `set_on_order`／`set_on_order_changed`／`set_on_filled` 的回報即時更新本地帳；`get_order_results` 只做定期對帳，不要高頻輪詢（官方速率限制頁列帳務查詢每秒 5 次；依富邦官方技術支援的說明，委託查詢也適用同一限制）。
- 程式重啟或斷線重連後，先 `get_order_results` 重建本地帳，再恢復送單。
- 這是保守做法：就算 `inventories` 與回報之間有時間差，也不會重複計算可賣量。真正的委託檢核仍以富邦後端為準，被拒時看回報的 `error_message`。

## 3. 委託與成交查詢

| 需求 | method | 重點 |
|---|---|---|
| 當日委託 | `sdk.stock.get_order_results(account)` | 只回當日 |
| 當日委託的狀態變化過程 | `sdk.stock.get_order_results_detail(account)` | 每筆委託附 `details` 異動紀錄 |
| 歷史委託 | `sdk.stock.order_history(account, start_date, end_date)` | 日期格式 `yyyyMMdd`；**迄日−起日 ≤ 30 天**（含頭尾最多 31 個日曆日） |
| 歷史成交 | `sdk.stock.filled_history(account, start_date, end_date)` | 同上 |

> 期權的歷史委託／歷史成交在 `sdk.futopt`，參數位置與證券不同（`filled_history` 的盤別必填且在第 2 個、`order_history` 的迄日必填），查詢範圍官方文件記載為最近兩日；寫法與範圍說明見 `api-quick-reference.md`「期貨期權特有功能」。

- **`end_date` 不填時等於 `start_date`**（官方：空值預設與開始日相同），不是「到今天」；要查到今天請明確帶入。迄日傳空字串 `""` 會回 `日期格式錯誤`，不想帶請傳 `None`。資料可往回查多久官方未載明；正式對帳以券商對帳單為準。
- `order_history` 回傳的 `date` 是**交易日期**（委託實際進市場的那個交易日，格式 `YYYY/MM/DD`，和查詢參數的 `yyyyMMdd` 不同），沒有「委託建立日期」欄位；`last_time` 只有時間（`HH:MM:SS.mmm`），解析前請先確認有值。要知道哪天掛的單，送單時把日期編進 `user_def`（僅英數、最多 10 字元），或在送單當下自己存檔。
- 唯一識別：委託用 `order_no`（委託書號），另有 `seq_no`（委託單流水序號）；成交用 `filled_no`（成交流水號）。
- ⚠️ `filled_history` 回傳的 `seq_no`、`user_def` 官方註明「只有主動回報才回傳此欄位」，歷史查詢不一定有值——要靠這兩個欄位對帳，請在收到主動回報時就存下來。
- 同帳號由 App、網頁或其他 API Key 送出的委託，是否都出現在查詢結果，官方未載明；以實際查詢結果為準。

### 查詢失敗怎麼分辨（`filled_history`／`order_history`）

看 `message`：

| `message` | 原因 |
|---|---|
| `日期格式錯誤` | 日期不是 `YYYYMMDD`（空字串 `""`、`YYYY-MM-DD` 都算錯；不想帶迄日請傳 `None`，不要傳 `""`） |
| `Maximum query period is 30 days. Please adjust the parameters.` | 區間超過 30 天，切段查 |
| `此 API KEY 未授權該功能` | API Key 沒開「下單」權限（見第 5 節） |
| `Login Error, 業務系統流量控管` | 超過速率限制（官方速率限制頁的超限訊息；帳務查詢上限每秒 5 次，委託、成交查詢依富邦官方技術支援的說明同此限制） |

**查無資料不是錯誤**：區間內沒有成交時回 `is_success=True`＋空清單（2026-12-03 官方測試環境實測，`filled_history` 查當日）——程式不要把空清單當失敗重試。起日晚於迄日時的回應官方未載明，送出前請自己檢查起訖日順序。

## 4. 送單結果不明時：用 user_def 比對，不要直接重送

逾時、沒拿到 `order_no`、`status` 為 `9`（連線逾時）時，委託可能其實已經成立。直接重送＝可能重複委託。

1. 送單時在 `user_def` 放自己產生的唯一 ID（僅英數、最多 10 字元；期權在官方測試環境查詢只回前 6 字元，正式環境官方未載明，期權標記請 ≤ 6 字元）
2. 結果不明時，用 `get_order_results` 依 `user_def` 找這筆
3. 找到 → 以查到的狀態為準；確認沒有 → 才重送

> ❌ 不要寫 `while not ok: place_order(...)` 這類自動重試迴圈。

## 5. API Key 權限：委託與成交查詢屬於「下單」權限

API Key 可限制功能權限（官方：例如僅查詢行情、不允許下單）。各方法對應的權限如下（依 SDK v2.5.0 的權限檢查整理）：

| 權限 | 方法 |
|---|---|
| 下單 | `get_order_results`、`get_order_results_detail`、`order_history`、`filled_history`（以及下單、改單、刪單） |
| 帳務 | `inventories`、`bank_remain`、`unrealized_gains_and_loses`、`realized_gains_and_loses`、`realized_gains_and_loses_summary`、`maintenance`、`query_settlement` |

**用程式確認目前這把 Key 的權限**（SDK 沒有直接列出權限的方法；下面都是唯讀呼叫，不會送出委託）：

```python
DENIED = "此 API KEY 未授權該功能"

def allowed(res):
    return not (not res.is_success and res.message == DENIED)

stock_trading    = allowed(sdk.stock.get_order_results(stock_acc))      # 證券下單（交易查詢回傳結果物件）
stock_accounting = allowed(sdk.accounting.inventories(stock_acc))       # 證券業務（帳務）

try:
    sdk.init_realtime()                                                 # 行情（行情初始化失敗會拋例外）
    market_data = True
except Exception as e:
    if DENIED in str(e):
        market_data = False
    else:
        raise                                                           # 其他錯誤照常處理
```

- 判斷依據是**登入時取得的金鑰權限**，不是網站上看到的設定；權限檢查在請求送出前就完成。
- 只適用於 `apikey_login` 登入的 session；用帳號密碼 `login()` 登入沒有 Key 權限限制，上面每一項都會通過。
- 期貨選擇權同理：`sdk.futopt.get_order_results(futopt_acc)` 檢查期貨下單、`sdk.futopt_accounting.query_margin_equity(futopt_acc)` 檢查期貨業務。
- 在網站上修改或停用這把 Key 後，使用它的 session 會被強制斷線（v2.2.8+ 只影響被變更的那把 Key），重新登入後再檢查一次。

- 只開「帳務」的 Key 可以查庫存、損益、交割款，**查不到委託與成交**；呼叫時會回「此 API KEY 未授權該功能」。
- 因此目前**無法做出「能查委託、但不能下單」的 Key**。想降低查詢程式誤下單的風險，建議：查詢程式另開一把 Key、IP 白名單只綁執行查詢的主機、程式碼不載入下單邏輯。
- 需要唯讀委託查詢權限屬功能需求，可向富邦官方管道提出。

## 6. 手續費、交易稅與入帳金額

- **費用看交割款**：`sdk.accounting.query_settlement(account, range)`
  - `range` 官方有效值只有 `"0d"`（當日）、`"3d"`
  - 每個交割日回傳 `sell_value` 賣出金額、`sell_fee` 賣出手續費、`sell_tax` 交易稅、`sell_settlement` 賣出應收付款、`total_settlement_amount` 合計交割金額（買方也有對應欄位）
  - 這是**依日期彙總**的數字，不是逐筆
- 成交回報與 `filled_history` 只有成交價、成交股數等成交資料（成交價金 `filled_money` 在委託結果裡），**沒有費用欄位**；SDK 目前沒有逐筆委託的費用查詢。
- `realized_gains_and_loses`（逐筆）／`realized_gains_and_loses_summary`（彙總）的損益是否已扣手續費與交易稅，官方未載明——建議拿一筆實際成交跟交割款比對，確認口徑後再寫進核對邏輯。

**已實現損益的限制**：
- **不能指定期間**：`realized_gains_and_loses`／`realized_gains_and_loses_summary` 只接受 `account`，**沒有日期參數**；回傳涵蓋哪段期間官方未載明（彙總版看回傳的 `start_date`／`end_date`），以富邦官方技術支援的答覆為準。要看一段期間：每個交易日收盤後查一次存檔，或用 `filled_history`（每次區間最多 30 天）的成交紀錄自行計算；正式對帳以券商對帳單為準。
- **沒有原始買進日、成本價、對應的買進成交**欄位，只有出場那筆的價量與損益。要做「每筆進場→出場」的配對，請用自己的成交紀錄（成交回報當下存檔，或 `filled_history`）依先進先出等規則自行配對。
- **`order_type` 不能拿來切當沖績效**：官方欄位說明列有 `DayTrade`（現沖先賣），但先買後賣的現股當沖本來就以 `Stock` 下單與記帳，和一般現股賣出無法區分。要做當沖／非當沖的績效歸因：下單時在 `user_def` 標記策略，於成交回報當下存檔，再依「同日、同檔、買賣量相抵」自行判定。
- 手續費怎麼算（逐筆成交或逐筆委託、最低手續費、折扣即時折抵或事後退還）是你與券商的收費約定，請洽營業員；正式對帳以券商對帳單為準。

## 7. 需向富邦官方確認的題目

以下問題官方文件沒有寫，一律以「官方未載明」看待：先用第 2、4 節的程式自保做法，需要確切規則再洽富邦官方技術支援管道（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`），不要推測：

- 整股拆零股賣出時兩組可委託量的扣量方式
- 未成交賣單占用與釋放可賣量的時點（官方測試環境的實測見第 1 節，正式環境官方未載明）
- 跨通路委託的反映時效與後端防超賣規則
- `inventories` 與委託回報的同步順序
- `tradable_qty` 是否含未交割或當日買進
- 查詢結果是否涵蓋其他通路的委託
- 已實現損益是否已扣費稅

---

官方文件（對外回覆給 HTML 版）：

- 庫存：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/accountManagement/Inventories
- 取得委託結果：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/trade/GetOrderResults
- 委託狀態變化：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/trade/GetOrderResultsDetail
- 歷史委託：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/trade/OrderHistory
- 歷史成交：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/trade/FilledHistory
- 交割款：https://www.fbs.com.tw/TradeAPI/docs/trading/library/python/accountManagement/QuerySettlement
- 速率限制：https://www.fbs.com.tw/TradeAPI/docs/trading/trade-rate-limit
