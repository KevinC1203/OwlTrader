# 五語言最小交易流程（登入 → 下單 → 回報 → 改價 → 刪單）

> 五個語言走同一條流程的完整程式：建立 SDK → 註冊回報 → 登入 → 依帳號類別取證券帳號 → 查跌停價 → 限價買單 → 查委託 → 改價 → 刪單 → 登出。把四個登入參數換成自己的就能執行（建議從環境變數讀取，不要把真實帳密直接寫進程式碼）。
> **範例預設連官方測試環境**（`test_environment.zip`；測試帳號與登入資訊見包內手冊，限制見 `prepare.md`「測試環境」）。五個語言的範例都以官網 v2.5.0 安裝檔在官方測試環境執行通過（紀錄見文末）。
> ⚠️ 改連正式環境（建構子不帶參數）之後，**送出的就是真實委託**。範例掛的是跌停價買單，平常不會成交，但行情急跌時仍可能成交——先在測試環境跑通，正式環境照 `prepare.md`「正式帳戶怎麼安全驗證？」的做法。
> 各方法的參數與回傳欄位：Python 見 `api-quick-reference.md`，其他語言見官方各語言 library 頁（路徑查 `official-docs-urls.md`）。

## 目錄

- [共通規則（五語言都一樣）](#共通規則五語言都一樣)
- [Python](#python)
- [Node.js](#nodejs)
- [C#](#c)
- [Go](#go)
- [C++](#c-1)
- [五語言容易寫錯的差異](#五語言容易寫錯的差異)
- [實測紀錄](#實測紀錄)

## 共通規則（五語言都一樣）

- **在送出第一筆委託前註冊回報**：官方範例在登入成功後註冊；本頁範例在登入前註冊，實跑都正常收到回報（見文末實測紀錄）。
- **依帳號類別取帳號**，不要直接拿清單第一筆（官方：有歸戶時會回傳多筆帳號；清單裡可能同時有證券與期權帳號）。
- **價格是字串**；數量單位是股。
- **每次呼叫先看成功旗標**，成功才取 `data`；失敗時原因在 `message`。
- **改價先包成改價物件**再送出；刪單直接傳委託結果物件。範例在改價後重新查一次委託，用最新的委託結果物件刪單。
- **主動回報在背景送達**，程式要留時間接收。範例以等待 1 秒示意；常駐程式改用佇列或事件處理，不要在回報函式裡做耗時工作。
- 範例的升降單位只處理 ETF（0050：50 元以上 0.05、未滿 50 元 0.01）；個股的級距不同，見 `trading-rules.md`「升降單位」。
- Go、C++ 僅支援證券交易帳務及條件單（官方「安裝與版本相容性」頁）。

## Python

安裝：`pip install fubon-neo`（裝完用 `fubon_neo.__version__` 對照官網下載頁的版號；PyPI 版本落後或離線時，改用官網下載並解壓後的 `.whl`，見 `upgrade-guide.md`）。

```python
import time
from fubon_neo.sdk import FubonSDK, Order
from fubon_neo.constant import TimeInForce, OrderType, PriceType, MarketType, BSAction

TEST_URL = "wss://neoapitest.fbs.com.tw/TASP/XCPXWS"
SYMBOL = "0050"

sdk = FubonSDK(30, 2, url=TEST_URL)  # 正式環境：FubonSDK()
sdk.set_on_order(lambda err, o: print("委託回報", o.order_no, o.status))
sdk.set_on_order_changed(lambda err, o: print("改單／刪單回報", o.order_no, o.status))
sdk.set_on_filled(lambda err, f: print("成交回報", f))

res = sdk.login("身分證字號", "登入密碼", "憑證路徑", "憑證密碼")
if not res.is_success:
    raise SystemExit(f"登入失敗：{res.message}")
account = next(a for a in res.data if a.account_type == "stock")

quote = sdk.stock.query_symbol_quote(account, SYMBOL)
if not quote.is_success:
    sdk.logout()
    raise SystemExit(f"查價失敗：{quote.message}")
limit_down = float(quote.data.limitdown_price)
price = f"{limit_down:g}"  # 價格一律用字串
tick = 0.05 if limit_down >= 50 else 0.01  # ETF 的升降單位
new_price = f"{round(limit_down + tick, 2):g}"

r = sdk.stock.place_order(account, Order(
    buy_sell=BSAction.Buy, symbol=SYMBOL, price=price, quantity=1000,
    market_type=MarketType.Common, price_type=PriceType.Limit,
    time_in_force=TimeInForce.ROD, order_type=OrderType.Stock, user_def="quick01"))
if not r.is_success:
    sdk.logout()
    raise SystemExit(f"下單失敗：{r.message}")
order_no = r.data.order_no
time.sleep(1)  # 等主動回報


def find():
    return next(o for o in sdk.stock.get_order_results(account).data if o.order_no == order_no)


m = sdk.stock.modify_price(account, sdk.stock.make_modify_price_obj(find(), new_price))
print("改價", m.is_success, m.message)
time.sleep(1)
c = sdk.stock.cancel_order(account, find())
print("刪單", c.is_success, c.message)
time.sleep(1)
print("刪單後狀態", find().status)  # 30＝已刪單
sdk.logout()
```

## Node.js

安裝：`package.json` 的 `dependencies` 加上 `"fubon-neo": "file:<官網下載並解壓後的 .tgz 路徑>"`，再 `npm install`。

```js
const { FubonSDK, BSAction, TimeInForce, OrderType, PriceType, MarketType } = require('fubon-neo');

const TEST_URL = 'wss://neoapitest.fbs.com.tw/TASP/XCPXWS';
const SYMBOL = '0050';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

(async () => {
  const sdk = new FubonSDK(30, 2, TEST_URL); // 正式環境：new FubonSDK()
  sdk.setOnOrder((err, o) => console.log('委託回報', o.orderNo, o.status));
  sdk.setOnOrderChanged((err, o) => console.log('改單／刪單回報', o.orderNo, o.status));
  sdk.setOnFilled((err, f) => console.log('成交回報', f));

  const res = sdk.login('身分證字號', '登入密碼', '憑證路徑', '憑證密碼');
  if (!res.isSuccess) { console.log('登入失敗', res.message); process.exit(1); }
  const account = res.data.find((a) => a.accountType === 'stock');

  const quote = sdk.stock.querySymbolQuote(account, SYMBOL);
  if (!quote.isSuccess) { console.log('查價失敗', quote.message); sdk.logout(); process.exit(1); }
  const limitDown = Number(quote.data.limitdownPrice);
  const price = String(limitDown); // 價格一律用字串
  const tick = limitDown >= 50 ? 0.05 : 0.01; // ETF 的升降單位
  const newPrice = String(Math.round((limitDown + tick) * 100) / 100);

  const r = sdk.stock.placeOrder(account, {
    buySell: BSAction.Buy, symbol: SYMBOL, price, quantity: 1000,
    marketType: MarketType.Common, priceType: PriceType.Limit,
    timeInForce: TimeInForce.ROD, orderType: OrderType.Stock, userDef: 'quick01',
  });
  if (!r.isSuccess) { console.log('下單失敗', r.message); sdk.logout(); process.exit(1); }
  const orderNo = r.data.orderNo;
  await sleep(1000); // 等主動回報

  const find = () => sdk.stock.getOrderResults(account).data.find((o) => o.orderNo === orderNo);
  const m = sdk.stock.modifyPrice(account, sdk.stock.makeModifyPriceObj(find(), newPrice));
  console.log('改價', m.isSuccess, m.message);
  await sleep(1000);
  const c = sdk.stock.cancelOrder(account, find());
  console.log('刪單', c.isSuccess, c.message);
  await sleep(1000);
  console.log('刪單後狀態', find().status); // 30＝已刪單
  sdk.logout();
  process.exit(0);
})();
```

## C#

安裝：把官網下載並解壓後的 `.nupkg` 放進本機 NuGet 來源，專案加入 `FubonNeo` 套件參考。

```csharp
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using FubonNeo.Sdk;

const string TestUrl = "wss://neoapitest.fbs.com.tw/TASP/XCPXWS";
const string Symbol = "0050";

var sdk = new FubonSDK(30, 2, TestUrl); // 正式環境：new FubonSDK()
sdk.OnOrder += (err, o) => Console.WriteLine($"委託回報 {o.orderNo} {o.status}");
sdk.OnOrderChanged += (err, o) => Console.WriteLine($"改單／刪單回報 {o.orderNo} {o.status}");
sdk.OnFilled += (err, f) => Console.WriteLine($"成交回報 {f.orderNo} {f.filledQty}");

var res = sdk.Login("身分證字號", "登入密碼", "憑證路徑", "憑證密碼");
if (!res.isSuccess) { Console.WriteLine($"登入失敗 {res.message}"); return; }
var account = res.data.First(a => a.accountType == "stock");

var quote = sdk.Stock.QuerySymbolQuote(account, Symbol);
if (!quote.isSuccess) { Console.WriteLine($"查價失敗 {quote.message}"); sdk.Logout(); return; }
double limitDown = Convert.ToDouble(quote.data.limitdownPrice);
string price = limitDown.ToString(CultureInfo.InvariantCulture); // 價格一律用字串
double tick = limitDown >= 50 ? 0.05 : 0.01; // ETF 的升降單位
string newPrice = Math.Round(limitDown + tick, 2).ToString(CultureInfo.InvariantCulture);

var r = sdk.Stock.PlaceOrder(account, new Order(
    BsAction.Buy, Symbol, price, 1000,
    MarketType.Common, PriceType.Limit, TimeInForce.Rod, OrderType.Stock, "quick01"));
if (!r.isSuccess) { Console.WriteLine($"下單失敗 {r.message}"); sdk.Logout(); return; }
var orderNo = r.data.orderNo;
Thread.Sleep(1000); // 等主動回報

OrderResult Find() => sdk.Stock.GetOrderResults(account).data.First(o => o.orderNo == orderNo);

var m = sdk.Stock.ModifyPrice(account, sdk.Stock.MakeModifyPriceObj(Find(), newPrice, null));
Console.WriteLine($"改價 {m.isSuccess} {m.message}");
Thread.Sleep(1000);
var c = sdk.Stock.CancelOrder(account, Find());
Console.WriteLine($"刪單 {c.isSuccess} {c.message}");
Thread.Sleep(1000);
Console.WriteLine($"刪單後狀態 {Find().status}"); // 30＝已刪單
sdk.Logout();
```

## Go

安裝：Go 1.21 以上、需啟用 CGO。`go.mod` 加上 `require fubon v0.0.0` 與 `replace fubon => <解壓後 SDK 內的 fubon 目錄>`，以 `CGO_ENABLED=1 go build` 建置。macOS 執行時若出現 `Library not loaded … library load disallowed by system policy`，依 SDK 包內 README 對解壓目錄執行一次 `xattr -cr <目錄>`。

```go
package main

import (
	"fmt"
	"fubon"
	"math"
	"strconv"
	"time"
)

const testURL = "wss://neoapitest.fbs.com.tw/TASP/XCPXWS"
const symbol = "0050"

func show(tag string, o fubon.OrderResult) {
	if o.OrderNo != nil && o.Status != nil {
		fmt.Println(tag, *o.OrderNo, *o.Status)
	}
}

func text(p *string) string {
	if p == nil {
		return ""
	}
	return *p
}

func main() {
	sdk := fubon.NewFubonSDKWithConfig(30, 2, testURL) // 正式環境：fubon.NewFubonSDK()
	sdk.OnOrder = func(err *string, o fubon.OrderResult) { show("委託回報", o) }
	sdk.OnOrderChanged = func(err *string, o fubon.OrderResult) { show("改單／刪單回報", o) }
	sdk.OnFilled = func(err *string, f fubon.FilledData) { fmt.Println("成交回報", f.OrderNo, f.FilledQty) }

	certPass := "憑證密碼"
	res, ferr := sdk.Login(
		"身分證字號",
		"登入密碼",
		"憑證路徑",
		&certPass,
	)
	if ferr != nil || !res.IsSuccess || res.Data == nil {
		fmt.Println("登入失敗", ferr, text(res.Message))
		return
	}
	var account *fubon.Account
	for i := range *res.Data {
		if (*res.Data)[i].AccountType == "stock" {
			account = &(*res.Data)[i]
			break
		}
	}
	if account == nil {
		fmt.Println("登入清單沒有證券帳號")
		return
	}

	quote, ferr := sdk.Stock.QuerySymbolQuote(*account, symbol, nil)
	if ferr != nil || !quote.IsSuccess || quote.Data == nil || quote.Data.LimitdownPrice == nil {
		fmt.Println("查價失敗", ferr, text(quote.Message))
		sdk.Logout()
		return
	}
	limitDown := *quote.Data.LimitdownPrice
	price := strconv.FormatFloat(limitDown, 'f', -1, 64) // 價格一律用字串
	tick := 0.01                                         // ETF 的升降單位
	if limitDown >= 50 {
		tick = 0.05
	}
	newPrice := strconv.FormatFloat(math.Round((limitDown+tick)*100)/100, 'f', -1, 64)

	userDef, unblock := "quick01", false
	r, ferr := sdk.Stock.PlaceOrder(*account, fubon.Order{
		BuySell: fubon.BsActionBuy, Symbol: symbol, Price: &price, Quantity: 1000,
		MarketType: fubon.MarketTypeCommon, PriceType: fubon.PriceTypeLimit,
		TimeInForce: fubon.TimeInForceRod, OrderType: fubon.OrderTypeStock, UserDef: &userDef,
	}, &unblock)
	if ferr != nil || !r.IsSuccess || r.Data == nil || r.Data.OrderNo == nil {
		fmt.Println("下單失敗", ferr, text(r.Message))
		sdk.Logout()
		return
	}
	orderNo := *r.Data.OrderNo
	time.Sleep(time.Second) // 等主動回報

	find := func() *fubon.OrderResult {
		lst, e := sdk.Stock.GetOrderResults(*account)
		if e != nil || !lst.IsSuccess || lst.Data == nil {
			return nil
		}
		for i := range *lst.Data {
			if o := (*lst.Data)[i]; o.OrderNo != nil && *o.OrderNo == orderNo {
				return &o
			}
		}
		return nil
	}

	if mine := find(); mine != nil {
		if obj, e := sdk.Stock.MakeModifyPriceObj(*mine, &newPrice, nil); e == nil {
			m, _ := sdk.Stock.ModifyPrice(*account, obj, &unblock)
			fmt.Println("改價", m.IsSuccess, text(m.Message))
		}
	}
	time.Sleep(time.Second)
	if mine := find(); mine != nil {
		c, _ := sdk.Stock.CancelOrder(*account, *mine, &unblock)
		fmt.Println("刪單", c.IsSuccess, text(c.Message))
	}
	time.Sleep(time.Second)
	if mine := find(); mine != nil && mine.Status != nil {
		fmt.Println("刪單後狀態", *mine.Status) // 30＝已刪單
	}
	sdk.Logout()
}
```

## C++

建置：C++20；把 SDK 包 `bindings/` 內的 `fubon.cpp` 一起編譯，並連結同目錄的原生函式庫（Windows 與其他建置方式依 SDK 包內 `CMakeLists.txt`）。macOS 的指令如下（Linux 依 SDK 包內說明另需連結 pthread，第二行加 `-lpthread`）：

```bash
g++ -std=c++20 -I <SDK>/bindings -c <SDK>/bindings/fubon.cpp -o fubon.o
g++ -std=c++20 -I <SDK>/bindings main.cpp fubon.o -L <SDK>/bindings -lfubon -Wl,-rpath,<SDK>/bindings -o quickstart
```

```cpp
#include <chrono>
#include <cmath>
#include <iomanip>
#include <iostream>
#include <memory>
#include <optional>
#include <sstream>
#include <string>
#include <thread>

#include "fubon.hpp"
#include "sdk.hpp"

using namespace fubon;

static const std::string TEST_URL = "wss://neoapitest.fbs.com.tw/TASP/XCPXWS";
static const std::string SYMBOL = "0050";

struct MyCallback : public Callback {  // 七個方法都要覆寫
    void on_event(const std::string &code, const std::string &data) override {}
    void on_order(std::optional<std::string> err, const OrderResult &o) override {
        std::cout << "委託回報 " << o.order_no.value_or("") << " " << o.status.value_or(-1) << std::endl;
    }
    void on_order_changed(std::optional<std::string> err, const OrderResult &o) override {
        std::cout << "改單／刪單回報 " << o.order_no.value_or("") << " " << o.status.value_or(-1) << std::endl;
    }
    void on_filled(std::optional<std::string> err, const FilledData &f) override {
        std::cout << "成交回報 " << f.order_no << " " << f.filled_qty << std::endl;
    }
    void on_futopt_order(std::optional<std::string> err, const FutOptOrderResult &o) override {}
    void on_futopt_order_changed(std::optional<std::string> err, const FutOptOrderResult &o) override {}
    void on_futopt_filled(std::optional<std::string> err, const FutOptFilledData &f) override {}
};

static std::string to_text(double v) {
    std::ostringstream os;
    os << std::setprecision(10) << v;
    return os.str();
}

static void wait_report() { std::this_thread::sleep_for(std::chrono::seconds(1)); }

int main() {
    FubonSDK sdk(30, 2, TEST_URL);  // 正式環境：FubonSDK sdk;
    sdk.register_callback(std::make_shared<MyCallback>());

    auto res = sdk.login("身分證字號", "登入密碼", "憑證路徑", "憑證密碼");
    if (!res.is_success || !res.data) {
        std::cout << "登入失敗 " << res.message.value_or("") << std::endl;
        return 1;
    }
    std::optional<Account> account;
    for (auto &a : *res.data) {
        if (a.account_type == "stock") { account = a; break; }
    }
    if (!account) {
        std::cout << "登入清單沒有證券帳號" << std::endl;
        return 1;
    }

    auto quote = sdk.stock->query_symbol_quote(*account, SYMBOL, std::nullopt);
    if (!quote.is_success || !quote.data || !quote.data->limitdown_price) {
        std::cout << "查價失敗 " << quote.message.value_or("") << std::endl;
        sdk.logout();
        return 1;
    }
    double limit_down = *quote.data->limitdown_price;
    std::string price = to_text(limit_down);       // 價格一律用字串
    double tick = limit_down >= 50 ? 0.05 : 0.01;  // ETF 的升降單位
    std::string new_price = to_text(std::round((limit_down + tick) * 100) / 100);

    Order order{BsAction::BUY, SYMBOL, price, 1000, MarketType::COMMON, PriceType::LIMIT,
                TimeInForce::ROD, OrderType::STOCK, std::string("quick01")};
    auto r = sdk.stock->place_order(*account, order, std::nullopt);
    if (!r.is_success || !r.data || !r.data->order_no) {
        std::cout << "下單失敗 " << r.message.value_or("") << std::endl;
        sdk.logout();
        return 1;
    }
    std::string order_no = *r.data->order_no;
    wait_report();  // 等主動回報

    auto find = [&]() -> std::optional<OrderResult> {
        auto lst = sdk.stock->get_order_results(*account);
        if (!lst.is_success || !lst.data) return std::nullopt;
        for (auto &o : *lst.data) {
            if (o.order_no.value_or("") == order_no) return o;
        }
        return std::nullopt;
    };

    if (auto mine = find()) {
        auto obj = sdk.stock->make_modify_price_obj(*mine, new_price, std::nullopt);
        auto m = sdk.stock->modify_price(*account, obj, std::nullopt);
        std::cout << "改價 " << m.is_success << " " << m.message.value_or("") << std::endl;
    }
    wait_report();
    if (auto mine = find()) {
        auto c = sdk.stock->cancel_order(*account, *mine, std::nullopt);
        std::cout << "刪單 " << c.is_success << " " << c.message.value_or("") << std::endl;
    }
    wait_report();
    if (auto mine = find()) {
        std::cout << "刪單後狀態 " << mine->status.value_or(-1) << std::endl;  // 30＝已刪單
    }
    sdk.logout();
    return 0;
}
```

## 五語言容易寫錯的差異

| 項目 | Python | Node.js | C# | Go | C++ |
|---|---|---|---|---|---|
| 命名 | `snake_case` | `camelCase` | 方法 `PascalCase`、欄位 `camelCase` | 方法與欄位 `PascalCase` | `snake_case` |
| 連測試環境的建構方式 | `FubonSDK(30, 2, url=…)` | `new FubonSDK(30, 2, …)` | `new FubonSDK(30, 2, …)` | `fubon.NewFubonSDKWithConfig(30, 2, …)` | `FubonSDK sdk(30, 2, …);` |
| 回報註冊 | `set_on_order(fn)` | `setOnOrder(fn)` | `sdk.OnOrder += …` | `sdk.OnOrder = func…` | 繼承 `Callback` 再 `register_callback` |
| 成功旗標 | `is_success` | `isSuccess` | `isSuccess` | `IsSuccess`（另回傳 `*FubonError`） | `is_success` |
| 可空欄位 | `None` | `undefined` | `null` | 指標，取值前判 `nil` | `std::optional` |
| 下單、改單、刪單最後一個參數（是否非阻塞） | 可省略 | 可省略 | 可省略 | `*bool`（範例傳 `false`） | `std::nullopt` 或 `bool` |
| 查商品報價的盤別參數 | 可省略 | 可省略 | 可省略 | 傳 `nil` | 傳 `std::nullopt` |
| 改價物件 | `make_modify_price_obj(order, price)` | `makeModifyPriceObj(order, price)` | `MakeModifyPriceObj(order, price, null)` | `MakeModifyPriceObj(order, &price, nil)` | `make_modify_price_obj(order, price, std::nullopt)` |
| 列舉寫法 | `BSAction.Buy`、`TimeInForce.ROD` | 同 Python | `BsAction.Buy`、`TimeInForce.Rod` | `fubon.BsActionBuy`、`fubon.TimeInForceRod` | `BsAction::BUY`、`TimeInForce::ROD` |

與官方各語言頁寫法不同的地方（本頁依官網 v2.5.0 SDK 包的型別宣告寫，五段範例 2026-12-03 於官方測試環境實跑通過）：

- Go 成交資料 `FilledData.OrderNo`／`FilledQty`：官方 Go 參數頁寫 `*string`／`*int64`；SDK 包為 `string`／`int32`，範例直接印值（實跑時沒有成交，這兩個欄位只依 SDK 包的型別宣告）。
- Go 報價 `LimitdownPrice`：官方 Go 參數頁寫 `*string`；SDK 包為 `*float64`，範例判 `nil` 後直接當數字用。
- C++ `query_symbol_quote`：官方範例只帶兩個引數（參數表標 Optional）；SDK 包的 `fubon.hpp` 第三個參數沒有預設值，只帶兩個引數編譯不過，範例傳 `std::nullopt`。

## 實測紀錄

2026-11-12 盤中，官方測試環境、官網 v2.5.0 各語言安裝檔、macOS（Arm64）。本頁五段範例只把四個登入參數換成測試帳號後原樣執行，登入、限價買單、委託回報、查委託、改價、改單回報、刪單、刪單後狀態 30 全數符合。

| 語言 | 執行環境 |
|---|---|
| Python | Python 3.13.12 |
| Node.js | Node.js 25.9.0 |
| C# | .NET 10（SDK 10.0.301） |
| Go | Go 1.26.5 |
| C++ | Apple clang 17.0.0（`-std=c++20`） |
