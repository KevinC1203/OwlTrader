# 圈存（圈款 / 圈券）

> **版本門檻：SDK fubon-neo v2.2.9 起提供**，4 支方法五語言（Python / Node.js / C# / C++ / Go）皆有。
> 屬證券帳務範圍，因此 Go / C++ 也支援（不受「Go/C++ 僅支援證券交易帳務及條件單」限制）。

## 什麼情況需要用

| 情境 | 需要的作業 | 說明 |
|---|---|---|
| 買進**處置股** | 圈款（預繳） | 處置期間買進採預收款，須先圈存足額款項再送出買進委託 |
| 賣出**處置股**或**全額交割股** | 圈券 | 採預收券，須先圈存標的庫存再送出賣出委託 |

一般標的的委託不需要這些作業，直接送出委託即可。標的是否被列為處置股或全額交割股會隨時間變動，下單前先確認當日狀態（見 `trading-rules.md`）。處置股不一定每筆都要預收：第一次處置是單筆或當日累積達門檻才預收（交易所規定），這檔股票從多少股數起要預收，看 `sdk.stock.daytrade_and_stock_info(account, symbol)` 的 `precollect_single`／`precollect_accumulate`（單筆／累積預收股數，`None`＝不需預收；見 `trading-rules.md` §3）。全額交割股買進依交易所規定同樣要預收價金，上表依官方說明只列賣出要圈券；全額交割股買進是否以圈款辦理，官方未載明，請洽富邦官方技術支援（證券 API：`pm.trading.sec@fubon.com`）。

SDK 目前（v2.5.0）**沒有自動圈存**：送出委託時不會幫你自動圈款或圈券，未先完成圈存就送出的委託會被拒絕。買進處置股要先 `reserve_cash`，再用 `query_reserves` 確認 `reserved_amount` 足額，最後才送買進委託（見下方「完整範例：圈款後確認再下單」）。把這幾步串成程式流程時，圈存仍然送出後不可逆、不可自動重試（見「作業特性」）。

## 開始之前（四個前置條件）

呼叫這組功能之前，帳戶需先完成：

1. **SDK 版本 fubon-neo v2.2.9 以上**
2. **完成電子集保相關約定的簽署**——未完成簽署時，作業會被後端拒絕
3. **API 金鑰需勾選「證券業務」權限**——這組功能的申請與查詢都需要這項權限
4. **圈款限交割銀行為台北富邦銀行的帳戶**——其他交割銀行的帳戶申請圈款會被後端拒絕

→ 用戶回報「一直被拒絕」時，先按這四點逐一排除，再看程式碼。

## ⚠️ 作業特性（給範例程式碼前必須講）

### 1. 送出後不可逆

這組作業**沒有取消或釋放的介面**。一旦送出申請，無法透過 API 撤回。

→ **程式逾時不要直接重送**：
- **圈款 / 圈券**：可先以查詢方法比對整戶彙總金額或圈存餘額的變化，確認前一筆是否已成立。查詢結果不會立即反映申請，請間隔一段時間再查；圈款的預收金額是扣除預收手續費後的金額（見「圈款」節），比對變化時以扣費後的金額為準（申請 10,000 元，預收金額增加 9,950 元）；無法確認時先洽營業員或分公司對帳

→ 寫自動化流程時**不要**設計成「失敗就自動 retry」，這是會造成實際重複圈存的設計。

### 2. 申請類作業有服務時段

圈款、圈券的**申請**服務時段為**交易日 08:00 ～ 14:30**，時段外送出會被後端拒絕並回覆訊息。**查詢類不受此限**。

### 3. 狀態不會主動回報

這組作業**不走委託回報通道**，不會有主動推送的狀態變化通知（`set_on_order` / `OnOrder` 這些 callback 收不到）。

→ 申請送出後間隔數秒再查詢；輪詢要設合理間隔與次數上限。
→ **圈款／圈券**：申請回傳只代表是否受理（圈款看 `status`，`10` 成功、`90` 失敗；圈券紀錄沒有 `status`，看 `is_success`）；**後續要不要送委託，以查詢結果為準**——圈款看 `query_reserves` 的 `reserved_amount`，圈券看 `query_reserved_stocks` 的 `reserved_share`。
## 4 支方法對照

| 作業 | Python | Node.js | C# / Go | C++ |
|---|---|---|---|---|
| 申請圈款 | `reserve_cash` | `reserveCash` | `ReserveCash` | `reserve_cash` |
| 查詢圈款 | `query_reserves` | `queryReserves` | `QueryReserves` | `query_reserves` |
| 申請圈券 | `reserve_stock` | `reserveStock` | `ReserveStock` | `reserve_stock` |
| 查詢圈券餘額 | `query_reserved_stocks` | `queryReservedStocks` | `QueryReservedStocks` | `query_reserved_stocks` |

入口皆為 **`sdk.stock`**（C# / Go 為 `sdk.Stock`、C++ 為 `sdk->stock->`）——**不是** `sdk.accounting`。

## 參數與回傳

以下用 Python 命名；其他語言只有大小寫慣例差異，參數順序相同。

### 圈款

```python
result = sdk.stock.reserve_cash(account, 10000)   # amount：預繳金額（新台幣元），int，須大於 0
```

回傳 `data` = **`ReserveCashRecord`**（8 欄）：`seq_no`／`date`／`time`／`branch_no`／`account`／`currency`（`TWD`）／`amount`／`status`（`10` 成功、`90` 失敗）。

⚠️ **申請金額不會全數成為可動用額度**：後端會先扣除申請金額**千分之四**作為預收手續費，不足新台幣 50 元以 50 元計。例如申請 10,000 元，手續費 40 元未達下限、以 50 元計，可動用的預收金額為 9,950 元；回傳的 `amount` 是申請金額，不是可動用金額。委託成交後依實際成交價金計算實際手續費，多收的部分於交易日下午結帳後計入返還金額退還。

→ 要讓可動用額度涵蓋預估委託價金 N 元，申請金額至少取「N + 50」與「N ÷ 0.996（無條件進位）」兩者中較大的；官方未載明手續費的進位方式，金額請略留餘裕，送出委託前以 `query_reserves` 的 `reserved_amount` 實際值確認。

```python
result = sdk.stock.query_reserves(account)
```

回傳 `data` = **`ReserveCashSummary`**——⚠️ 這是**整戶預繳彙總（單一物件）**，**不是紀錄清單**，別寫成 for 迴圈跑清單。欄位：`branch_no`／`account`／`currency`／`reserved_amount`（預收金額：扣除預收手續費後的可動用預收金額）／`returned_amount`（返還金額：交易日下午結帳後更新，盤中查詢不會反映當日的返還金額）／`ordered_amount`（已委託金額）。

### 圈券

```python
result = sdk.stock.reserve_stock(account, "2330", 1000)   # quantity：圈存股數，單位為「股」（1 張＝1,000 股），須大於 0
```

回傳 `data` = **`ReserveStockRecord`**（3 欄）：`seq_no`／`stock_no`／`reserved_share`。
⚠️ **圈券紀錄沒有 `status` 欄位**（與圈款不同），不要照抄圈款的 `status` 判斷寫法。

```python
result = sdk.stock.query_reserved_stocks(account)
```

回傳 `data` = `List[ReserveStockItem]`（查無資料時為**空列表**）：`stock_no`／`market`／`reserved_share`。

⚠️ `Market` 常數要從 **`fubon_neo.constant`** import，不是 `fubon_neo.sdk`。

## 錯誤契約

這 4 支**一律走 `is_success` / `message` 回傳**，`data` 內**沒有**錯誤欄位：

- 成功 → `is_success=True`，`data` 帶對應 record／summary／list
- 失敗 → `is_success=False`，`message` 帶錯誤訊息，`data` 不回 record

→ **C++ 不需要 try/catch**；其他語言也不要在這組方法上套 `try/except FugleAPIError` 的寫法。
→ ⚠️ **不要照抄委託電文（下單回報）的錯誤處理模式**——那一套與這組不同，不可類推。

## 完整範例：圈款後確認再下單

```python
from fubon_neo.sdk import FubonSDK

# 1. 送出圈款申請
result = sdk.stock.reserve_cash(account, 10000)
if not result.is_success:
    print(f"圈款失敗：{result.message}")
elif result.data.status != 10:
    print(f"圈款未成立，status={result.data.status}")
else:
    # 2. 間隔數秒後查詢整戶彙總確認（不要立刻查、也不要無限輪詢）
    #    ⚠️ 逾時或沒查到不要直接重送——這組作業無法取消
    reserves = sdk.stock.query_reserves(account)
    if reserves.is_success:
        print(f"預收 {reserves.data.reserved_amount}／已委託 {reserves.data.ordered_amount}")
    # 3. reserved_amount 是扣除預收手續費後的可動用金額（申請 10,000 元＝9,950 元），
    #    確認足以支應預估委託價金後，再送出處置股買進委託
    #    ⚠️ 不足時不要自動補圈（送出即不可逆），交給使用者決定補圈金額
```

## 常見錯誤情境

### 「呼叫 reserve_cash 說找不到方法 / AttributeError」

→ 先確認 SDK 版本 **≥ v2.2.9**（這組是 v2.2.9 新增）；再確認是打在 `sdk.stock` 而不是 `sdk.accounting`。

### 「申請一直被拒絕」

→ 依序排除：① 現在是不是交易日 08:00～14:30 之外（申請類有時段限制）② 電子集保相關約定是否已簽署 ③ API 金鑰是否勾選「證券業務」權限 ④ 圈款的話，交割銀行是不是台北富邦銀行。

### 「圈款回 status=10，處置股買進委託還是被拒」

→ 先檢查可動用額度：可動用的是申請金額扣除千分之四預收手續費（不足 50 元以 50 元計）後的金額，照委託價金剛好申請會不足。以 `query_reserves` 的 `reserved_amount` 確認實際可動用額度；要補圈時由使用者決定金額再送出，不要在程式裡自動補圈或重送。

### 「query_reserves 回傳的東西沒辦法迭代」

→ 它回的是**整戶彙總單一物件 `ReserveCashSummary`**，不是清單。要看逐檔圈券餘額請用 `query_reserved_stocks`（那支才回 list）。

### 「圈券紀錄取 status 報錯」

→ `ReserveStockRecord` 只有 `seq_no`／`stock_no`／`reserved_share` 三欄，**沒有 `status`**。

## 官方文件

- 教學指南：`/docs/trading/guide/reserve-transfer`
- API Reference：`/docs/trading/library/{lang}/reserveTransfer/{方法名}`（`{lang}` = `python` / `nodejs` / `csharp` / `cpp` / `go`；方法名為 PascalCase，如 `ReserveCash`、`QueryReservedStocks`）
