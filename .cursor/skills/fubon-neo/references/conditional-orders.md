# 條件單（智慧單 / Smart Condition）

範例依官方文件（`smart-condition/library/python/*.txt`）整理，Python import 路徑已於 v2.5.0 實跑確認（見「import 路徑」）。

## 目錄

- [4 種類型 + method 對照](#4-種類型--method-對照)
- [⚠️ 掛單成功 ≠ 委託已送出](#️-掛單成功--委託已送出雲端條件單的本質)
- [⚠️ 只能建立與取消，沒有修改介面](#️-條件單只能建立與取消沒有修改介面)
- [⚠️ 速率限制：查詢＝帳務查詢 5 / 秒，建立／取消未載明](#️-條件單的速率限制查詢與帳務查詢相同建立取消未載明)
- [期權條件單不能帶複式單](#期權條件單不能帶複式單)
- [期貨/選擇權夜盤支援限制](#期貨選擇權夜盤支援限制)
- [⚠️ import 路徑（Python）](#️-import-路徑pythonv250-實測)
- [⚠️ 條件單物件沒有 user_def](#️-條件單物件沒有-user_def)
- [共用 Enum 速查](#共用-enum-速查)
- [當沖條件單（證券）](#當沖條件單證券single_condition_day_trademulti_condition_day_trade)
- [已經持有部位，只想掛停損／停利](#已經持有部位只想掛停損停利)
- [證券範例（Python）](#證券範例python)
  - [TPSL：單條件停損停利](#tpsl單條件停損停利)
  - [Trail：移動鎖利](#trail移動鎖利)
  - [TimeSlice：分時分量](#timeslice分時分量)
  - [取消條件單](#取消條件單)
- [期貨範例（Python）](#期貨範例python)
  - [FutOpt TPSL](#futopt-tpsl)
- [Node.js / C# / C++ / Go 對應](#其他語言對應)
- [文件連結](#官方文件連結)

**使用條件單前要先簽署**（官方條件單「事前準備」頁）：證券條件單要簽「條件單使用同意書」（富邦 Online App →「更多」→「M櫃台」→「條件單同意書」）；期貨條件單要到富邦證券簽署中心選期貨，簽「期貨條件單風險預告書」。用戶第一次用條件單就失敗時，先確認是否已簽。

## 4 種類型 + method 對照

| 類型 | 證券 method | 期貨 method | 用途 |
|------|------------|------------|------|
| **TPSL（單一條件停損停利）** | `sdk.stock.single_condition` | `sdk.futopt.single_condition` | 設定 1 個觸發條件 + 進場單 + TP/SL 出場 |
| **Multi（多條件停損停利）** | `sdk.stock.multi_condition` | `sdk.futopt.multi_condition` | 多個觸發條件**全部成立（且）**才觸發——不是「或」 |
| **Trail（移動鎖利）** | `sdk.stock.trail_profit` | `sdk.futopt.trail_profit` | 跟著最高點往上拉停利點 |
| **TimeSlice（分時分量）** | `sdk.stock.time_slice_order` | `sdk.futopt.time_slice_order`（**夜盤不支援**，method 仍存在） | 分批拆單下市，控制下單衝擊 |
| **取消** | `sdk.stock.cancel_condition_orders(account, guid)` | `sdk.futopt.cancel_condition_orders(account, guid, market_type=None)` | 用 GUID 取消（期權一律帶與建立時相同的 `market_type`，不要依賴預設值） |
| **當沖（DayTrade）** | `sdk.stock.single_condition_day_trade` / `sdk.stock.multi_condition_day_trade` | — | v2.2.4+ 證券當沖條件單 |
| `*_stop`（官方文件未載） | `sdk.stock.single_condition_stop` / `sdk.stock.multi_condition_stop` | — | SDK 有此方法，官方文件未載明用法 |

⚠️ method 名以 SDK v2.5.0 為準：當沖是 `single_condition_day_trade`（**`day_trade` 有底線**，不是 `daytrade`）。

⚠️ **帳號要對上類別**：`sdk.futopt.*` 條件單＋`FutOpt*` 物件一定要傳**期權帳號**（`account_type == "futopt"`），`sdk.stock.*`＋`ConditionOrder` 傳**證券帳號**。帳號給錯會回 `帳號類別錯誤`，不會送出。股票期貨屬期權帳戶，不是證券帳戶。帳號請從本次登入回傳的清單依 `account_type` 取，不要自己組 Account 物件或沿用上一次登入的物件。

## ⚠️ 掛單成功 ≠ 委託已送出（雲端條件單的本質）

**這是條件單容易誤解的地方**——「條件單回成功但帳上查不到委託，是不是失敗了？」答案是沒失敗：

| | 回傳成功代表什麼 | 什麼時候進委託簿 |
|---|---|---|
| 一般委託 `place_order` | 券商已受理這筆委託，回傳委託結果（含委託狀態；非交易時段送出的可能是預約單，見 `trading-rules.md`） | 送出當下就回傳委託狀態（狀態碼見官方委託單狀態表） |
| **條件單** `single_condition` 等 | **條件已掛上富邦雲端、開始監控**——還沒送出任何委託 | 監控期間內條件被觸發後，系統才代送委託 |

→ 掛完立刻去查委託結果查不到，是**正常行為，不是失敗，不要重掛**（重掛會變成兩張條件單）。
→ 回傳的 `is_success: True` ＋ `guid` 只證明「掛上去了」。要看狀態必須用條件單自己的查詢：

```python
sdk.stock.get_condition_order(account)              # 監控中的條件單 + 狀態
sdk.stock.get_condition_order_by_id(account, guid)  # 用 guid 查單筆
sdk.stock.get_condition_history(account, ...)       # 歷史條件單
```

期權用 `sdk.futopt` 的同名方法，但多一個盤別參數、位置在狀態／類型之前：`get_condition_order(account, market_type?, condition_status?)`、`get_condition_history(account, start_date, end_date, market_type?, history_type?)`；盤別用 `FutOptConditionMarketType`（傳 `FutOptMarketType` 會丟 `TypeError`），其餘選填參數用關鍵字帶。

移動鎖利與分時分量另有各自的查詢方法（期權同名，在 `sdk.futopt` 底下、傳期權帳號）：

```python
sdk.stock.get_trail_order(account)                              # 有效的移動鎖利單
sdk.stock.get_trail_history(account, "20261001", "20261031")    # 歷史移動鎖利，起訖日 YYYYMMDD
sdk.stock.get_time_slice_order(account, batch_no)               # 分時分量單明細；batch_no（分時分量條件單號）必填
```

- 回傳的 `data` 是 `ConditionDetail` 清單（`guid`、`condition_type`、`symbol`、`status`、`last_time` 等，欄位見官方各查詢頁）。
- **條件單查詢查無資料時回 `is_success=False`、`message='查無資料'`、`data=None`**（2026-11-11 官網 v2.5.0 實測，`get_condition_order`、`get_trail_order`、`get_time_slice_order` 皆同）——這不是錯誤，程式先看 `message` 再決定要不要當成失敗。
- `get_time_slice_order` 少帶 `batch_no` 會直接 `TypeError`；帳號類別給錯（期權方法傳證券帳號）回 `帳號類別錯誤`。
- 這幾支查詢的節流請照下方「條件單的速率限制」：依富邦官方技術支援的說明，條件單查詢與帳務查詢同為每秒 5 次；保守做法是與帳務查詢合計每秒不超過 5 次。

→ 條件觸發、實際委託送出後，才會出現在一般委託查詢裡（官方：觸發後轉為一般委託，請用下單查詢功能查找）。觸發後的委託是否也會推送到程式的委託回報 callback，官方條件單文件未載明，請以委託查詢為準。

## ⚠️ 條件單只能「建立」與「取消」，沒有修改介面

一般委託有 `modify_price` / `modify_quantity`，**條件單沒有對應的修改方法**——不要類推出 `modify_condition` 這種不存在的 API。

→ 要調整已掛的條件單：`cancel_condition_orders(account, guid)` 取消後**重新建立**一張。

## ⚠️ 條件單的速率限制：查詢與帳務查詢相同，建立／取消未載明

官方速率限制頁（`/docs/trading/trade-rate-limit`）列的是連線數 10、每日登入 1,000 次、下單 50/秒、批次下單 10/秒、帳務查詢 5/秒，**沒有列條件單**。以下是富邦官方技術支援的補充說明（2026-09-30；如有異動，以富邦公告為準）：

- **條件單查詢與帳務查詢相同，每秒 5 次**。帳務查詢類包含：委託查詢、成交查詢、委託試算、整戶帳務查詢、整戶庫存查詢、客戶查詢、期貨部位查詢、期貨權益數查詢，皆為同一限制。
- 超過時與其他交易端超限相同，回 `Login Error, 業務系統流量控管`。輪詢條件單狀態時，請與其他帳務查詢一起節流（保守做法：所有查詢合計每秒不超過 5 次），不要在迴圈裡連續查。

仍需遵守：

- ✅ **可以講**：條件單查詢每秒 5 次（同帳務查詢）；條件單不會另外建立連線，與登入／交易 session 共用（上限 10）；行情端的限制與條件單分屬不同通道，不互相佔用。
- ❌ **不可講**：「條件單**建立／取消**計入下單 50 / 秒」或「條件單建立沒有任何限制」——富邦官方技術支援只說明了查詢的限制，建立／取消仍無出處，需要確切數字請洽富邦官方技術支援管道（證券 API：`pm.trading.sec@fubon.com`；期貨 API：`api.support.fut@fubon.com`）。

## 期權條件單不能帶複式單

期權條件單物件（`FutOptConditionOrder`）沒有第二腳欄位，**無法下複式條件單**（價差、跨式、勒式）。用戶要「到價才送價差單」：在自己的程式裡監看行情，條件成立時再用 `place_order` 送複式單（`combo-orders.md`），送出前確認的原則照舊。

## 期貨/選擇權夜盤支援限制

**夜盤（FutureNight / OptionNight）官方列出以下三類不支援，只能掛日盤：**

- ❌ Trail（移動鎖利）
- ❌ TimeSlice（分時分量）
- ❌ TimeCondition（時間觸發條件，trigger = Time）

期貨夜盤、選擇權夜盤皆適用。其餘價量觸發的單一／多條件單（含附停損停利）官方未列為不支援；夜盤使用前建議先在測試環境確認。

### 怎麼下夜盤條件單

下單物件的 `market_type`（盤別，`FutOptConditionMarketType`）要設成夜盤值：

| 盤別 | enum |
|---|---|
| 期貨日盤 | `Future` |
| 選擇權日盤 | `Option` |
| 期貨夜盤 | `FutureNight` |
| 選擇權夜盤 | `OptionNight` |

```python
# 夜盤價量觸發條件單：把 market_type 改成 FutureNight / OptionNight
order = FutOptConditionOrder(..., market_type=FutOptConditionMarketType.FutureNight, ...)
```

### ⚠️ 「SDK 不報錯」≠「夜盤支援」

支援與否以**官方文件為準**，不是看 SDK 有沒有擋——三類裡 SDK 行為並不一致，別被誤導：

- **TimeCondition（時間觸發）**：夜盤 + `Time` trigger 時 SDK 會**主動擋**，直接回 `NightOrderNotSupportTimeConditionError`。
- **Trail（移動鎖利）**：
  - **期貨夜盤**：官方文件明文不支援（「僅支援期貨日盤交易」＋ ≥2.2.0 版本注意事項），屬 by-design，直接當「不支援」處理。
  - **選擇權**：官方移動鎖利頁載明「僅支援期貨日盤交易」，沒有列出選擇權；夜盤（含選擇權夜盤）在官方盤別說明列為不支援。請**用在期貨日盤**；需要用在選擇權日盤時，先來信期貨 API 官方信箱 `api.support.fut@fubon.com` 確認後再使用。
- **TimeSlice（分時分量）**：夜盤時 SDK **不會擋**，但官方文件明定不支援——別因為沒跳 error 就以為能用。

> 重點：SDK 有沒有擋 ≠ 官方是否支援。支援與否一律以官方文件為準。

## ⚠️ import 路徑（Python，v2.5.0 實測）

條件單類別分在兩個模組，**沒有 `fubon_neo.enums`、`fubon_neo.order` 這兩個模組**：

| 從哪裡 import | 類別 |
|---|---|
| `fubon_neo.sdk` | `FubonSDK`、`Condition`、`ConditionOrder`、`ConditionDayTrade`、`FutOptConditionOrder` |
| `fubon_neo.constant` | 所有 enum（`BSAction`、`TimeInForce`、`TradingType`、`TriggerContent`、`Operator`、`StopSign`、`ConditionMarketType`、`ConditionPriceType`、`ConditionOrderType`、`Direction`、`TimeSliceOrderType`、`ConditionStatus`、`HistoryStatus`、`FutOptConditionMarketType`、`FutOptConditionPriceType`、`FutOptConditionOrderType`）＋ `TPSLOrder`、`TPSLWrapper`、`TrailOrder`、`SplitDescription`、`FutOptTPSLOrder`、`FutOptTPSLWrapper`、`FutOptTrailOrder` |

```python
# 證券條件單
from fubon_neo.sdk import FubonSDK, Condition, ConditionOrder, ConditionDayTrade
from fubon_neo.constant import (
    BSAction, TimeInForce, TradingType, TriggerContent, Operator, StopSign,
    ConditionMarketType, ConditionPriceType, ConditionOrderType,
    TPSLOrder, TPSLWrapper, TrailOrder, Direction, SplitDescription, TimeSliceOrderType,
)
```

- `from fubon_neo.sdk import TPSLOrder` 會 `ImportError: cannot import name 'TPSLOrder'`——停損停利物件在 `fubon_neo.constant`。
- 條件單範例會用到 `BSAction`、`TimeInForce`，記得一起從 `fubon_neo.constant` import（上面的 import 已包含）。
- **證券與期權的類別不能混用**：股票期貨、指數期貨、選擇權一律用 `FutOpt` 開頭的版本（`FutOptConditionOrder`、`FutOptTPSLOrder`、`FutOptTPSLWrapper`、`FutOptTrailOrder`），搭配期權帳號與 `sdk.futopt.*`；證券的 `ConditionOrder`／`TPSLOrder` 只能用在 `sdk.stock.*`。
- Node.js 全部從 `require('fubon-neo')` 取；C# 不需額外引入。

## ⚠️ 條件單物件沒有 user_def

`ConditionOrder`、`FutOptConditionOrder`（v2.5.0）都**沒有 `user_def` 參數**，硬帶會 `TypeError: ... unexpected keyword argument 'user_def'`。要標記「這張條件單屬於哪個策略」：

- 建立成功後把回傳的 `guid` 存進自己的對照表（`guid → 策略名`），之後查詢（`get_condition_order_by_id`）、取消（`cancel_condition_orders`）都用 `guid`。
- 條件觸發後送出的委託也帶不到自訂標記，要把觸發後的委託對回策略，請用 `guid` 查條件單明細，再以商品、買賣別、數量、時間比對委託查詢結果。

## 共用 Enum 速查

擷自 `smart-condition/library/python/EnumMatrix.txt`：

| Enum | 值 |
|------|---|
| `BSAction` | `Buy` / `Sell` |
| `ConditionMarketType` | `Common`（一般盤）/ `Fixing`（定盤）/ `IntradayOdd`（盤中零股）/ `Odd`（盤後零股） |
| `TradingType` | `Reference`（自動參考委託物件）/ `Scheduled`（時間） |
| `TriggerContent` | `BidPrice`（最佳買價）/ `AskPrice`（最佳賣價）/ `MatchedPrice`（成交價）/ `TotalQuantity`（當日成交總量）/ `Time`——**沒有委買／委賣「量」觸發**（官方文件只列這 5 種） |
| `Operator` | `GreaterThanOrEqual` / `LessThanOrEqual` / `GreaterThan` / `LessThan` |
| `StopSign` | `Full`（全部成交為止）/ `Partial`（部分成交為止）/ `UntilEnd`（效期結束為止） |
| `TimeInForce` | `ROD` / `FOK` / `IOC` |
| `ConditionPriceType` | `Limit` / `BidPrice` / `AskPrice` / `Market` / `MatchedPrice` / `LimitUp` / `LimitDown` / `Reference` |
| `ConditionOrderType` | `Stock`（現貨）/ `Margin`（融資）/ `Short`（融券） |
| `Direction` | `Up` / `Down`（移動鎖利方向） |
| `TimeSliceOrderType` | `Type1` / `Type2` / `Type3`（分時分量分單型態，細節查文件） |
| `ConditionStatus` | `Type1` ~ `Type11`（條件單狀態碼） |
| `HistoryStatus` | `Type1` ~ `Type6`（歷史條件單狀態碼） |

期貨用 `FutOptConditionMarketType` / `FutOptConditionPriceType` / `FutOptConditionOrderType`（值集不同，例：`Future` / `Option`、`New` / `Close`）。

要用「委買第一檔量大於 N 張」這類條件：自己訂閱行情 WebSocket `books` 頻道監看，條件成立時再用 `place_order` 送單（送單前確認原則照舊）。

## 當沖條件單（證券，`single_condition_day_trade`／`multi_condition_day_trade`）

呼叫順序（官方範例）：`sdk.stock.single_condition_day_trade(account, StopSign.Full, "130000", condition, order, daytrade_obj, tpsl, True)`——依序為帳號、停止條件、`end_time`（父單洗價結束時間 `HHMMSS`）、觸發條件、進場單、`ConditionDayTrade`、停損停利（不設傳 `None`）、是否定盤回補（`fix_session`）。用關鍵字傳最後兩個參數時，名稱是 `child_info`、`fix_session`（沒有 `tpsl` 這個關鍵字）。查詢用 `get_condition_daytrade_by_id(account, guid)`。

| 項目 | 行為 |
|---|---|
| 收盤前沖銷（`ConditionDayTrade.day_trade_end_time`） | 可設 `130100`～`132000`；到時間送出反向回補單 |
| 回補單的委託類別 | **SDK 依進場單自動帶入**：現股→現股、融資買進→融券賣出、融券賣出→融資買進（資券互抵）；`ConditionDayTrade` 沒有委託類別欄位可改 |
| 停損停利子單（`TPSLOrder.order_type`） | **照你填的送，不會自動換**——信用交易要自己填資券互抵的類別（融資買進的停損停利填 `Short`，融券賣出的填 `Margin`），填錯時後端怎麼處理官方未載明，送出前請先確認類別 |
| `TPSLWrapper.intraday` | 搭配當沖條件單時要設 `True` |
| 定盤回補（`fix_session=True`） | 另外掛一筆定盤時段的回補 |

⚠️ **進場只部分成交時，回補量官方未載明**：回補單是用進場單的委託量建立的，到沖銷時間是否只沖實際成交的部分，官方文件沒有寫。為避免超賣（現股或資券部位不足會被拒、或衍生券差），進場可能部分成交時：
- 沖銷時間前用 `get_condition_daytrade_by_id` 看 `condition_filled_volume`，並用 `inventories` 核對實際部位；
- 數量不一致時，先 `cancel_condition_orders` 取消，再自己依實際部位送回補單；
- 或進場改用 `FOK`，避免部分成交。
實際行為請洽富邦官方技術支援管道確認後再依賴。

出場彼此的關係：
- 停利與停損互斥（OCO）：一邊觸發，另一邊失效。
- 停損停利要等進場單**全部成交**後才開始監控；只部分成交時不會啟動。
- 停損停利已觸發後，收盤前沖銷、定盤回補是否自動取消，**官方未載明**。程式端請在收到停損停利的成交回報後，用 `get_condition_daytrade_by_id` 確認剩餘回補單狀態，必要時自行 `cancel_condition_orders`，避免重複回補。

## 已經持有部位，只想掛停損／停利

TPSL（`single_condition`／`multi_condition` 的最後一個參數，關鍵字名稱是 `child_info`，官方範例以位置參數傳入）是**依附在進場單上**的：進場單觸發並成交後才啟動，不能單獨套在既有部位上。既有部位改用「單一條件單＋平倉單」：

```python
# 已有 1 口台指期多單：成交價 <= 停損價 時送平倉賣單（代號、價格為示意）
stop = Condition(market_type=TradingType.Reference, symbol="TXFL6",
                 trigger=TriggerContent.MatchedPrice, trigger_value="47500",
                 comparison=Operator.LessThanOrEqual)
close_order = FutOptConditionOrder(buy_sell=BSAction.Sell, symbol="TXFL6", price=None, lot=1,
                 market_type=FutOptConditionMarketType.Future,
                 price_type=FutOptConditionPriceType.Market,   # 價格別、委託條件依期交所規則選擇
                 time_in_force=TimeInForce.IOC,
                 order_type=FutOptConditionOrderType.Close)
sdk.futopt.single_condition(futopt_account, "<起日YYYYMMDD>", "<迄日YYYYMMDD>", StopSign.Full, stop, close_order)
```

- 停損、停利要各掛一張單一條件單。官方文件沒有讓兩張單一條件單彼此連動（OCO）的設定，請當成兩張獨立的單：一張成交後，另一張要自己 `cancel_condition_orders` 取消，否則可能再送出一筆平倉單。
- 多條件單（`multi_condition`）的多個條件是**同時成立（且）**才觸發，不能拿來表達「停利或停損」。
- 送出前請先確認價格別與委託條件組合符合期交所規則（期交所的市價與一定範圍市價委託只接受 IOC／FOK；盤前的市價委託只接受 IOC，也不接受一定範圍市價）。

## 證券範例（Python）

以下範例的 import 見上方「import 路徑」。

### TPSL：單條件停損停利

```py
condition = Condition(
    market_type = TradingType.Reference,
    symbol = "2881",
    trigger = TriggerContent.MatchedPrice,
    trigger_value = "66",
    comparison = Operator.LessThan
)

order = ConditionOrder(
    buy_sell = BSAction.Buy,
    symbol = "2881",
    price = "66",
    quantity = 1000,
    market_type = ConditionMarketType.Common,
    price_type = ConditionPriceType.Limit,
    time_in_force = TimeInForce.ROD,
    order_type = ConditionOrderType.Stock
)

tp = TPSLOrder(
    time_in_force=TimeInForce.ROD,
    price_type=ConditionPriceType.Limit,
    order_type=ConditionOrderType.Stock,
    target_price="85",
    price="85"
)

sl = TPSLOrder(
    time_in_force=TimeInForce.ROD,
    price_type=ConditionPriceType.Limit,
    order_type=ConditionOrderType.Stock,
    target_price="60",
    price="60"
)

tpsl = TPSLWrapper(
    stop_sign=StopSign.Full,
    tp=tp,
    sl=sl,
    end_date="20240517",
    intraday=False
)

sdk.stock.single_condition(account, "20240426", "20240430", StopSign.Full, condition, order, tpsl)
```

簽名：`single_condition(account, start_date, end_date, stop_sign, condition, order, tpsl)`，日期格式 `YYYYMMDD`。

### Trail：移動鎖利

```py
trail = TrailOrder(
    symbol = "2330",
    price = "860",
    direction = Direction.Up,
    percentage = 5,
    buy_sell = BSAction.Buy,
    quantity = 2000,
    price_type = ConditionPriceType.MatchedPrice,
    diff = 5,
    time_in_force = TimeInForce.ROD,
    order_type = ConditionOrderType.Stock
)

sdk.stock.trail_profit(target_account, "20240427", "20240516", StopSign.Full, trail)
```

`percentage` 是上漲／下跌的 % 數（整數），方向由 `direction` 指定（`Up` 上漲、`Down` 下跌）；`diff` 是委託價依 `price_type` 加減的檔數（正值往上加檔、負值往下加檔），不是回檔金額。兩個欄位都必填，不是擇一。官方介紹頁的範例用 `Direction.Down`＋`BSAction.Sell`，參數頁的範例用 `Direction.Up`＋`BSAction.Buy`。

**期權的移動鎖利用 `FutOptTrailOrder`，參數與證券不同**：幅度是 `tick_num`（上漲／下跌的 tick 數，不是 %），數量是 `lot`（口數），價格別與委託類別用 `FutOptConditionPriceType`、`FutOptConditionOrderType`（`New` 新倉／`Close` 平倉）；沒有 `percentage`、`quantity`，照證券範例改寫會丟 `TypeError`。

```py
trail = FutOptTrailOrder(
    symbol = "TXFL4",
    price = "22000",
    direction = Direction.Down,
    tick_num = 5,          # 上漲／下跌的 tick 數
    buy_sell = BSAction.Sell,
    lot = 2,
    price_type = FutOptConditionPriceType.MatchedPrice,
    diff = 1,              # 委託價依 price_type 加減的檔數（向下為負值）
    time_in_force = TimeInForce.ROD,
    order_type = FutOptConditionOrderType.Close
)

sdk.futopt.trail_profit(account, "20240427", "20240516", StopSign.Full, trail)
```

### TimeSlice：分時分量

```py
split = SplitDescription(
    method=TimeSliceOrderType.Type1,
    interval=300,
    single_quantity=1000,
    total_quantity=10000,
    start_time='083000',
)

order = ConditionOrder(
    buy_sell = BSAction.Buy,
    symbol = "2881",
    price = "66",
    quantity = 1000,
    market_type = ConditionMarketType.Common,
    price_type = ConditionPriceType.Limit,
    time_in_force = TimeInForce.ROD,
    order_type = ConditionOrderType.Stock
)

sdk.stock.time_slice_order(target_account, "20240427", "20240516", StopSign.Full, split, order)
```

`interval` 單位為秒、`start_time` 格式 `HHMMSS`。

### 取消條件單

```py
sdk.stock.cancel_condition_orders(account, "c9df498a-3b28-4b50-a6f2-f7bd524e96df")
```

回傳 `Result { is_success, message, data: CancelResult { advisory: "成功筆數:1,失敗筆數:0!" } }`。GUID 從下單後回傳結果取得。

⚠️ **條件單取消只管「還沒送出」的部分**。條件觸發後送出的委託已轉為一般委託（官方條件單使用說明），`cancel_condition_orders` 取消不到；分時分量已送出的子單，官方沒有另外說明，建議同樣當成一般委託處理。分時分量執行到一半要停：
1. 用 `cancel_condition_orders(account, guid)` 取消該分時分量條件單（`guid` 為建立時回傳的條件單號）；能否停掉尚未送出的拆單官方未載明，取消後請用條件單查詢確認狀態；
2. 用 `get_order_results` 找出已送出、尚未成交的子單（商品、買賣別、時間對得上的），逐筆 `cancel_order`；
3. 已成交的部分無法取消。

期權條件單取消時，一律帶與建立時相同的 `market_type`（`FutOptConditionMarketType`：`Future`／`Option`／`FutureNight`／`OptionNight`），不要依賴預設值（參數預設為「日盤」）。例如取消下方範例的選擇權日盤單：`sdk.futopt.cancel_condition_orders(account, guid, FutOptConditionMarketType.Option)`；期貨夜盤單則帶 `FutOptConditionMarketType.FutureNight`。

## 期貨範例（Python）

### FutOpt TPSL

```python
from fubon_neo.sdk import FubonSDK, Condition, FutOptConditionOrder
from fubon_neo.constant import (
    TradingType, TriggerContent, Operator, BSAction, TimeInForce, StopSign,
    FutOptConditionMarketType, FutOptConditionPriceType, FutOptConditionOrderType,
    FutOptTPSLOrder, FutOptTPSLWrapper,
)

condition = Condition(
    market_type = TradingType.Reference,
    symbol = "TXO20000E4",
    trigger = TriggerContent.MatchedPrice,
    trigger_value = "100",
    comparison = Operator.LessThan
)

order = FutOptConditionOrder(
    buy_sell = BSAction.Buy,
    symbol = "TXO20000E4",
    price = "100",
    lot = 1,
    market_type = FutOptConditionMarketType.Option,
    price_type = FutOptConditionPriceType.Limit,
    time_in_force = TimeInForce.ROD,
    order_type = FutOptConditionOrderType.New
)

tp = FutOptTPSLOrder(
    time_in_force=TimeInForce.ROD,
    price_type=FutOptConditionPriceType.Limit,
    order_type=FutOptConditionOrderType.Close,
    target_price="85", price="85"
)
sl = FutOptTPSLOrder(
    time_in_force=TimeInForce.ROD,
    price_type=FutOptConditionPriceType.Limit,
    order_type=FutOptConditionOrderType.Close,
    target_price="60", price="60"
)
tpsl = FutOptTPSLWrapper(stop_sign=StopSign.Full, tp=tp, sl=sl, end_date="20240517")

sdk.futopt.single_condition(account, "20240426", "20240430", StopSign.Full, condition, order, tpsl)
```

期貨 `order_type` 用 `New`（新倉）/ `Close`（平倉），跟證券的 `Stock` / `Margin` / `Short` 不同。

## 其他語言對應

各語言文件路徑模式：
- 證券：`/docs/smart-condition/library/{python|nodejs|csharp|cpp}/...`
- 期貨：`/docs/smart-condition-future/library/{python|nodejs|csharp}/...`

關鍵頁面命名一致（檔名通用）：
- `SingleCondition.txt` / `SingleConditionTPSL.txt`
- `MultiCondition.txt` / `MultiConditionTPSL.txt`
- `trailprofit/TrailOrder.txt`
- `timeslice/TimeSliceOrder.txt`
- `daytrade/SingleConditionDayTrade.txt`（**僅證券有**）
- `CancelCondition.txt` / `GetConditionById.txt` / `GetConditionOrder.txt` / `GetConditionHistory.txt`
- `trailprofit/GetTrailOrder.txt` / `trailprofit/GetTrailHistory.txt` / `timeslice/GetTimeSliceOrder.txt`
- `EnumMatrix.txt`

✅ Go / C++ 支援**證券條件單**（官方支援範圍：僅證券交易帳務及條件單）；**期貨期權條件單未在 Go/C++ 官方支援範圍**，請用 Python / Node.js / C#。C++ 的 method 寫法見 `/docs/smart-condition/library/cpp/` 各頁；官方條件單文件沒有 Go 的獨立頁面。

## 官方文件連結

HTML 版：
- 證券條件單概覽：https://www.fbs.com.tw/TradeAPI/docs/smart-condition/introduction
- 期貨條件單概覽：https://www.fbs.com.tw/TradeAPI/docs/smart-condition-future/introduction
- 證券 TPSL 詳解：https://www.fbs.com.tw/TradeAPI/docs/smart-condition/advance/TPSL-introduce
- 證券 Trail 詳解：https://www.fbs.com.tw/TradeAPI/docs/smart-condition/advance/TrailProfit-introduce
- 錯誤碼：https://www.fbs.com.tw/TradeAPI/docs/smart-condition/error-codes

AI 抓取（`.txt` 版）：把上面 URL 末尾加 `.txt` 即是。
