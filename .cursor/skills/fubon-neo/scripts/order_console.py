#!/usr/bin/env python3
"""下單介面：終端機互動下單機——看報價、下限價／市價單、查今日委託、刪單；送出前要輸入 YES 確認（正式環境一律由人在終端機手動輸入）

用法：python order_console.py [--no-confirm]   然後輸入指令：
  q 2330                  看報價（參考價／最新價／漲跌／五檔第一層）
  buy <代號> <股數> <價格>  例：buy 2330 1000 950 ＝買 2330 1000 股（一張）、限價 950（價格寫 market＝市價）
  sell <代號> <股數> <價格> 例：sell 0050 1000 market ＝賣 0050 1000 股、市價
  orders                  今日委託清單
  cancel <委託書號>        刪單（同樣要 YES）
  exit                    離開
  --no-confirm            關閉送出前的 YES 確認，只在官方測試環境生效；正式環境忽略此參數，送出前一律要輸入 YES
環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）
API Key 權限：證券下單＋行情（查今日委託也屬於證券下單權限）（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）
非互動用法（驗證用）：把指令用換行接進 stdin，例如 printf 'q 0050\\nexit\\n' | python order_console.py
  正式環境只執行唯讀指令（q／orders），buy／sell／cancel 不會送出；要用這種方式驗證下單流程，請連官方測試環境（設 FUBON_URL）

要點（對應 references/api-quick-reference.md 證券交易段、trading-rules.md）：
  - Order 的 price 是「字串」，float 會 TypeError；市價單 price=None、price_type=Market
  - 多帳號依 account_type=='stock' 過濾，勿取 accounts.data[0]
  - 回報走四個 callback（set_on_order 委託／set_on_order_changed 改單刪單／set_on_filled 成交／set_on_event 連線事件），本腳本在登入前註冊（官方範例是登入成功後註冊；登入前註冊可收到登入事件與委託回報，2026-12-03 官方測試環境實測）；不要輪詢 get_order_results
  - 交易 session 速率：下單 50 / 秒、帳務查詢 5 / 秒；連線數上限 10（超過＝「超過本應用程式連線限制==>[10]」）
  - 盤中零股用 market_type=IntradayOdd：價格別可用 Limit／LimitUp／LimitDown／Reference（不收市價），時效只有 ROD；處置股達預收門檻時要先圈款（reserve_cash，不可逆）——本腳本不代辦

⚠️ 正式帳戶委託會真實送出。正式環境送出前一律要在終端機手動輸入 YES（不採用 --no-confirm，也不接受由管線帶入的 YES）；要自動化請用官方條件單或自己的策略程式。AI 只寫程式，不代客下單；投資判斷由用戶自行決定。
驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：q／buy（2881 一張，限價取測試環境參考價的跌停價）／orders／cancel 實測通過，
          委託回報（status 10）與改單／刪單回報（status 30）都有收到；加 --no-confirm 時在測試環境實際送出一筆買單並刪單，兩步都沒有要求輸入 YES，同樣收到 status 10、30 的回報。
          正式環境的確認規則（指令不是從終端機輸入時只執行 q／orders、--no-confirm 不生效）以替身模組離線測試驗證，未在正式環境送單。
          本次沒有觸發成交回報與連線事件（300／304）。
          當天 09:50 前後測試環境的委託查詢曾延遲數分鐘（下單回成功、orders 暫時查不到該筆，也沒有收到委託回報），10:00 恢復後重跑通過；遇到這種情形先等再查，不要重複下單。
          已知限制：測試環境的委託上下限依測試環境後台的參考價，與 q 顯示的行情參考價不同；價格超出範圍回「單價輸入錯誤[4385715]」（見 references/prepare.md 測試環境段）。
"""
import os, sys, threading, types

_ORDER_NO, _STOCK_NO, _STATUS = "order_no", "stock_no", "status"   # 委託／回報物件的欄位名


# ---------- 回報 callback（四個都在登入前註冊；官方範例是登入成功後註冊） ----------

def _print_report_error(err):
    print(f"\n[回報錯誤] {err}", flush=True)


def _order_ref(content):                              # 回報共用：委託書號＋代號
    return f"{getattr(content, _ORDER_NO, '')} {getattr(content, _STOCK_NO, '')}"


def on_order(err, content):                           # 委託回報
    if err:
        _print_report_error(err)
    else:
        print(f"\n[委託回報] {_order_ref(content)} status={getattr(content, _STATUS, '')}", flush=True)


def on_order_changed(err, content):                   # 改單／刪單回報
    if err:
        _print_report_error(err)
    else:
        print(f"\n[改單／刪單回報] {_order_ref(content)} status={getattr(content, _STATUS, '')}", flush=True)


def on_filled(err, content):                          # 成交回報
    if err:
        _print_report_error(err)
    else:
        print(f"\n[成交回報] {_order_ref(content)} {getattr(content,'filled_qty','')} 股 @ {getattr(content,'filled_price','')}", flush=True)


def _report_event(disconnected, code):                # 交易連線事件；代碼是字串
    if code in ("300", "304"):
        disconnected.set()
        why = "API Key 被修改或停用，已強制登出" if code == "304" else "交易連線已中斷"
        print(f"\n[連線事件 {code}] {why}：請重新啟動本程式，啟動後先用 orders 對帳", flush=True)


def _make_on_event(disconnected):
    def on_event(code, _content):                     # 只轉給 _report_event；判斷不放在這裡
        _report_event(disconnected, code)
    return on_event


def _register_callbacks(sdk, disconnected):
    sdk.set_on_order(on_order)                        # 四個回報都在登入前註冊
    sdk.set_on_order_changed(on_order_changed)
    sdk.set_on_filled(on_filled)
    sdk.set_on_event(_make_on_event(disconnected))


# ---------- 委託與表格 ----------

def _new_order(api, cmd, sym, qty, px, market):      # 現股 ROD；price 是字串，市價單 price=None
    return api.Order(buy_sell=api.BSAction.Buy if cmd == "buy" else api.BSAction.Sell, symbol=sym,
                     price=None if market else str(px), quantity=qty,
                     market_type=api.MarketType.Common, price_type=api.PriceType.Market if market else api.PriceType.Limit,
                     time_in_force=api.TimeInForce.ROD, order_type=api.OrderType.Stock, user_def="CONSOLE")


def _level_price(level):                              # 五檔價格為 0 時顯示「市價」（市價委託的揭示方式，官方行情文件未載明）
    price = level.get("price")
    return "市價" if price == 0 else price


def _cell(o, k):                                      # enum 只留成員名；數值原樣；None 顯示 -
    v = getattr(o, k, None)
    if v is None:
        return "-"
    t = str(v)
    return t.split(".")[-1] if (t and t[0].isalpha() and "." in t) else t


class _Console:
    """終端機下單機：持有 sdk、證券帳號與送出前的確認規則，逐行執行指令"""

    def __init__(self, sdk, account, url, confirm_enabled, disconnected, order_api):
        self.sdk, self.account, self.disconnected, self.order_api = sdk, account, disconnected, order_api
        self.confirm_enabled = confirm_enabled
        self.is_test = bool(url) and "neoapitest" in url.lower()   # 只有官方測試環境位址算測試環境；其他位址一律當正式環境
        self.interactive = sys.stdin.isatty()                     # 指令由管線、檔案或部分 IDE 執行視窗帶入時為 False
        self.env = "測試環境" if self.is_test else "⚠️ 正式環境（委託會真實送出）"
        self.rest = None                                          # init_realtime 之後才設定

    def start(self):                                  # 開場訊息與提醒，再初始化行情
        masked = "*" * max(0, len(self.account.account) - 4) + self.account.account[-4:]   # 畫面只顯示後 4 碼
        print(f"帳號 {masked}（{self.env}）。指令：q / buy / sell / orders / cancel / exit", flush=True)
        if not self.is_test and not self.confirm_enabled:
            print("提醒：--no-confirm 只在官方測試環境生效，正式環境送出前仍要輸入 YES", flush=True)
        if not self.is_test and not self.interactive:
            print("提醒：輸入不是終端機，正式環境只執行 q／orders；buy／sell／cancel 要在終端機直接執行本程式才會送出", flush=True)
        self.sdk.init_realtime()
        self.rest = self.sdk.marketdata.rest_client.stock

    def quote(self, sym):
        q = self.rest.intraday.quote(symbol=sym)
        b, a = (q.get("bids") or [{}])[0], (q.get("asks") or [{}])[0]
        print(f"{sym} {q.get('name','')}  參考 {q.get('referencePrice')}  最新 {q.get('lastPrice')}  漲跌 {q.get('change')} ({q.get('changePercent')}%)"
              f"  買一 {_level_price(b)}×{b.get('size')}  賣一 {_level_price(a)}×{a.get('size')}  量 {(q.get('total') or {}).get('tradeVolume')}", flush=True)
        return q

    def confirm(self, summary):
        print(summary, flush=True)
        if self.is_test and not self.confirm_enabled:           # --no-confirm 只在官方測試環境生效
            return True
        if not self.is_test and not self.interactive:           # 正式環境：YES 只能由人在終端機輸入，不採用管線帶入的內容
            print("未送出：正式環境要在終端機直接執行本程式並手動輸入 YES", flush=True)
            return False
        ans = input("確認送出請輸入 YES：").strip()
        return ans == "YES"

    def list_orders(self):
        res = self.sdk.stock.get_order_results(self.account)
        rows = res.data or [] if res.is_success else []
        if not res.is_success:
            print(f"查詢失敗：{res.message}", flush=True)
            return []
        print(f"{'委託書號':<10}{'代號':<7}{'買賣':<6}{'價格':>8}{'數量':>7}{'成交':>7}{'狀態':>5}  備註", flush=True)
        for o in rows:
            print(f"{_cell(o,_ORDER_NO):<10}{_cell(o,_STOCK_NO):<7}{_cell(o,'buy_sell'):<6}{_cell(o,'price'):>8}{_cell(o,'quantity'):>7}"
                  f"{_cell(o,'filled_qty'):>7}{_cell(o,_STATUS):>5}  {_cell(o,'user_def')}", flush=True)
        return rows

    def trade(self, cmd, parts):                      # buy／sell：先看報價、建委託，確認後才送出
        sym, qty, px = parts[1], int(parts[2]), parts[3].lower()
        self.quote(sym)
        market = px == "market"
        order = _new_order(self.order_api, cmd, sym, qty, px, market)
        if self.confirm(f"→ {self.env}：{cmd.upper()} {sym} {qty} 股 @ {'市價' if market else px}（現股 ROD）"):
            r = self.sdk.stock.place_order(self.account, order)
            print(("✅ 已送出 委託書號 " + str(getattr(r.data, _ORDER_NO, r.data))) if r.is_success else f"❌ 失敗：{r.message}", flush=True)
        else:
            print("已取消", flush=True)

    def cancel(self, order_no):                       # 刪單（同樣要 YES）
        target = next((o for o in self.list_orders() if getattr(o, _ORDER_NO, "") == order_no), None)
        if target is None:
            print("找不到該委託書號", flush=True)
            return
        if self.confirm(f"→ 刪單 {order_no} {getattr(target,_STOCK_NO,'')} {getattr(target,'quantity','')} 股"):
            r = self.sdk.stock.cancel_order(self.account, target)
            print("✅ 已送出刪單（刪單結果看「改單／刪單回報」）" if r.is_success else f"❌ 失敗：{r.message}", flush=True)

    def handle(self, parts):                          # 執行一行指令；回傳 True＝離開
        cmd = parts[0].lower()
        if cmd == "exit":
            return True
        if cmd == "q" and len(parts) == 2:
            self.quote(parts[1])
        elif cmd in ("buy", "sell") and len(parts) == 4:
            self.trade(cmd, parts)
        elif cmd == "orders":
            self.list_orders()
        elif cmd == "cancel" and len(parts) == 2:
            self.cancel(parts[1])
        else:
            print("指令格式不對，見檔頭說明", flush=True)
        return False

    def run(self, lines):                             # 逐行讀指令，直到 exit、輸入結束或交易連線中斷
        for line in lines:
            if self.disconnected.is_set():
                print("交易連線已中斷，不再送出指令；請重新啟動本程式", flush=True)
                break
            parts = line.strip().split()
            if not parts:
                continue
            try:
                if self.handle(parts):
                    break
            except Exception as e:
                print(f"錯誤：{type(e).__name__}: {e}", flush=True)


def main():
    confirm_enabled = "--no-confirm" not in sys.argv
    from fubon_neo.sdk import FubonSDK, Order
    from fubon_neo.constant import TimeInForce, OrderType, PriceType, MarketType, BSAction
    ID, API_KEY, PWD, CERT, CERT_PWD = (os.environ.get(k) for k in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    if not all([ID, CERT, CERT_PWD]) or not (API_KEY or PWD):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    disconnected = threading.Event()                  # 收到 300／304 後不再接受指令
    _register_callbacks(sdk, disconnected)
    accounts = sdk.apikey_login(ID, API_KEY, CERT, CERT_PWD) if API_KEY else sdk.login(ID, PWD, CERT, CERT_PWD)   # 有 API Key 優先用 apikey_login
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")
    account = next((a for a in accounts.data if a.account_type == "stock"), None)
    if account is None:
        sys.exit("沒有證券帳號")
    order_api = types.SimpleNamespace(Order=Order, TimeInForce=TimeInForce, OrderType=OrderType,
                                      PriceType=PriceType, MarketType=MarketType, BSAction=BSAction)
    console = _Console(sdk, account, url, confirm_enabled, disconnected, order_api)
    console.start()
    console.run(sys.stdin)
    sdk.logout()

if __name__ == "__main__":
    main()
