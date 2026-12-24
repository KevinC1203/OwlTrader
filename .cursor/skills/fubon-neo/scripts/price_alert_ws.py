#!/usr/bin/env python3
"""庫存個股到價通知：WebSocket 訂閱骨架（authenticated 內訂閱、backoff 重連、liveness watchdog）＋到價通知 hook

用法：
  python price_alert_ws.py alerts.json            # 依設定檔監控（{"2330": {"above": 1000, "below": 900}, ...}）
  python price_alert_ws.py --inventory [pct]      # 讀庫存自動列標的，門檻＝參考價 ±pct%（預設 3）
  python price_alert_ws.py --selftest             # 不連線，用合成訊息驗證解析與到價判定
  加 --seconds N 可在 N 秒後自動結束（驗證用）

環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT（憑證檔路徑，例如 .p12 或 .pfx）/ FUBON_CERT_PWD
          FUBON_URL（可選；填官方測試環境 wss URL 時走測試環境）
          NOTIFY_WEBHOOK_URL（可選；有設就 POST JSON {"text": ..., "content": ...}，可接 Slack／Discord 類 webhook）

API Key 權限：行情；用 --inventory 時另需證券業務（帳務）（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

設計依據（對應 references/websocket-lifecycle.md）：
  - 訂閱一律寫在 authenticated callback 內：首次連線與每次重連都會再走一次，重訂閱天然發生
  - message 事件收到的是 JSON「字串」，先 json.loads；authenticated 收到的是 dict
  - disconnect 簽名是 (code, message, *reason)（SDK 健康檢查逾時會多帶第 3 個參數）；callback 裡只發通知，
    由獨立執行緒 exponential backoff 重連、上限 5 次；不寫無限 retry（會被視為攻擊封鎖）
  - 重連前先 disconnect() 重設狀態（省略的話 connect() 會在認證完成前就返回）；connect() 一律加逾時（網路不通或
    握手回 502 時 connect() 不會自己返回）；重連達上限就結束程式（逾時未返回的 connect() 會在背景持續佔用 CPU）
  - 自己呼叫 disconnect() 也會觸發 disconnect callback（code、message 皆為 None）→ 用 reconnecting 旗標略過
  - 一定註冊 error 事件：沒有 error listener 時，callback 一拋例外連線就會被關閉
  - watchdog 兩層：90 秒完全沒訊息＝連線已死 → 重連；盤中 180 秒沒 data＝疑似斷流 → 只重連一次
  - 單一連線上限 300 訂閱（官方速率限制頁）；本腳本只訂 trades，以檔數保守計算，超過就直接拒絕，請拆多條連線（計法見 references/websocket-lifecycle.md）
  - 試撮（isTrial）成交不觸發到價，避免 08:30–09:00 假訊號

⚠️ 本腳本只「通知」，不下單。正式帳戶委託會真實送出，任何自動下單設計請保留人工確認。
驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：--inventory 3（庫存 5 檔、REST 參考價設門檻、authenticated 後訂閱）實測通過，執行的 30 秒內價格沒有穿越 ±3% 門檻；
          另以設定檔把 2330、2881、0050 的門檻設在盤中一定會穿越的價位，收到成交推播後實際觸發到價通知 4 次。
          到價判定與 isTrial 過濾以 --selftest 合成訊息驗證。
          SDK v2.4.0（官網正式版）、正式環境期貨夜盤、2026-10-15：本腳本的重連寫法（reconnect_loop＋do_reconnect）
          連續多輪斷線重連實測通過（每輪都再收到 authenticated、資料恢復、無重複推播、自己 disconnect() 的事件被旗標擋下）。
"""
import json, os, sys, time, threading, random, datetime, urllib.request
import contextlib

TPE = datetime.timezone(datetime.timedelta(hours=8))   # 台北時間 UTC+8（台灣無日光節約）：主機時區不是台北（雲端主機常預設 UTC）也照台北時間判斷盤中時段；用固定時差，Windows 不必另裝 tzdata、Python 3.8 也能跑

def safe_path(p, suffix):
    """只允許目前工作目錄底下、指定副檔名的檔案（避免 AI 代跑時帶入的路徑跳出工作目錄）"""
    base = os.path.realpath(os.getcwd())
    full = os.path.realpath(os.path.join(base, p))
    if not full.startswith(base + os.sep) or not full.endswith(suffix):
        sys.exit(f"路徑須位於目前目錄底下且副檔名為 {suffix}：{p}")
    return full

# ── 設定 ─────────────────────────────────────────────────────────
MAX_SUBSCRIPTIONS = int(os.environ.get("FUBON_MAX_SUBS", "300"))   # 單一連線訂閱上限（官方速率限制頁；本腳本只訂 trades，以檔數保守計算）；官方調整上限時可用環境變數覆寫
MAX_RETRY = 5                  # disconnect 重連上限
HEARTBEAT_DEAD_SEC = 90        # 3 × server heartbeat 週期
FEED_DRY_SEC = 180             # 盤中無 data 視為斷流
WEBHOOK = os.environ.get("NOTIFY_WEBHOOK_URL")

# ── 通知 hook：改這裡接你的通知管道 ───────────────────────────────
def notify(text):
    stamp = datetime.datetime.now(TPE).strftime("%H:%M:%S")
    print(f"[{stamp}] 🔔 {text}", flush=True)
    if WEBHOOK:
        try:
            req = urllib.request.Request(
                WEBHOOK, data=json.dumps({"text": text, "content": text}).encode(),
                headers={"Content-Type": "application/json"})
            urllib.request.urlopen(req, timeout=5)
        except Exception as e:
            print(f"  webhook 失敗：{e}", flush=True)

# ── 到價判定（純邏輯，可單獨測試）───────────────────────────────
class AlertBook:
    """每檔 above/below 各觸發一次，價格穿回門檻另一側才重新武裝（避免同一價位連續狂響）。"""
    def __init__(self, alerts):
        self.alerts = alerts                      # {"2330": {"above": 1000, "below": 900}}
        self.armed = {s: {"above": True, "below": True} for s in alerts}
    def on_price(self, symbol, price):
        rule = self.alerts.get(symbol)
        if not rule:
            return []
        fired = []
        arm = self.armed[symbol]
        if "above" in rule:
            if price >= rule["above"] and arm["above"]:
                arm["above"] = False; fired.append(f"{symbol} 成交 {price} ≥ 上限 {rule['above']}")
            elif price < rule["above"]:
                arm["above"] = True
        if "below" in rule:
            if price <= rule["below"] and arm["below"]:
                arm["below"] = False; fired.append(f"{symbol} 成交 {price} ≤ 下限 {rule['below']}")
            elif price > rule["below"]:
                arm["below"] = True
        return fired

def parse_trade(raw):
    """message 事件 payload 是 JSON 字串。回 (symbol, price) 或 None（非 trades data／試撮／格式不符）。"""
    try:
        msg = json.loads(raw)
    except (json.JSONDecodeError, TypeError):
        return None
    if msg.get("event") != "data" or msg.get("channel") != "trades":
        return None
    d = msg.get("data") or {}
    if d.get("isTrial"):                      # 盤前試撮不算成交
        return None
    if d.get("symbol") is None or d.get("price") is None:
        return None
    return d["symbol"], d["price"]

def in_market_hours(now=None):
    """證券一般交易時段 09:00–13:30，以台北時間判斷（週一～五；未處理國定假日，平日遇休市時斷流偵測會多做一次重連）。"""
    now = now or datetime.datetime.now(TPE)
    return now.weekday() < 5 and datetime.time(9, 0) <= now.time() <= datetime.time(13, 30)

# ── 自我測試：不連線 ──────────────────────────────────────────────
def selftest():
    book = AlertBook({"2330": {"above": 1000, "below": 900}})
    seq = [
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":999,"isTrial":true}}', []),
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":1000}}', ["≥ 上限"]),
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":1005}}', []),        # 已觸發不重複
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":950}}', []),         # 穿回 → 重新武裝
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":1001}}', ["≥ 上限"]),
        ('{"event":"data","channel":"trades","data":{"symbol":"2330","price":899}}', ["≤ 下限"]),
        ('{"event":"heartbeat"}', []),
        ('not json', []),
    ]
    ok = True
    for raw, expect in seq:
        parsed = parse_trade(raw)
        fired = book.on_price(*parsed) if parsed else []
        good = (len(fired) == len(expect)) and all(e in f for e, f in zip(expect, fired))
        ok &= good
        print(("✅" if good else "❌"), raw[:70], "→", fired)
    print("SELFTEST", "PASS" if ok else "FAIL"); return ok

# ── 登入與監控清單 ────────────────────────────────────────────────
def login():
    """登入並初始化行情（失敗直接結束程式）；回 (sdk, 證券帳號)。"""
    from fubon_neo.sdk import FubonSDK, Mode
    ID, API_KEY, PWD, CERT, CERT_PWD = (os.environ.get(k) for k in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    if not all([ID, CERT, CERT_PWD]) or not (API_KEY or PWD):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()

    accounts = sdk.apikey_login(ID, API_KEY, CERT, CERT_PWD) if API_KEY else sdk.login(ID, PWD, CERT, CERT_PWD)   # 有 API Key 優先用 apikey_login
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")   # 先看訊息找原因，不要迴圈重試（登入每日有次數上限）
    stock_account = next((a for a in accounts.data if a.account_type == "stock"), None)  # 多帳號依 account_type 過濾，勿假設 index
    if stock_account is None:
        sys.exit("沒有證券帳號")

    sdk.init_realtime(Mode.Speed)   # 只訂 trades → Speed 即可；要 candles/aggregates 才需 Mode.Normal
    return sdk, stock_account

def inventory_alerts(sdk, stock_account, rest, args):
    """--inventory [pct]：讀庫存自動列標的，門檻＝參考價 ±pct%（預設 3）。"""
    pct = float(args[1]) if len(args) > 1 else 3.0
    inv = sdk.accounting.inventories(stock_account)
    if not inv.is_success:
        sys.exit(f"庫存查詢失敗：{inv.message}")
    symbols = sorted({i.stock_no for i in (inv.data or []) if (i.today_qty or 0) > 0 or (i.odd and (i.odd.today_qty or 0) > 0)})
    alerts = {}
    for s in symbols:
        q = rest.intraday.quote(symbol=s)            # 單次快照做初始化；即時價一律走 WS，不要輪詢
        ref = q.get("referencePrice")
        if ref:
            alerts[s] = {"above": round(ref * (1 + pct / 100), 2), "below": round(ref * (1 - pct / 100), 2)}
    print(f"庫存 {len(symbols)} 檔，門檻＝參考價 ±{pct}%：{json.dumps(alerts, ensure_ascii=False)}")
    return alerts

def load_alerts(sdk, stock_account, rest, args):
    """監控清單：--inventory 讀庫存，否則讀 JSON 設定檔；沒給參數就印用法結束。"""
    if not args:
        sys.exit(__doc__)
    if args[0] == "--inventory":
        return inventory_alerts(sdk, stock_account, rest, args)
    return json.load(open(safe_path(args[0], ".json"), encoding="utf-8"))

# ── WebSocket 監控：callback、重連執行緒、watchdog 共用同一份狀態 ──────
class PriceAlertMonitor:
    """訂閱寫在 authenticated callback 內；disconnect callback 只發通知，由 reconnect_loop 重連；watchdog 偵測死連線與斷流。"""
    def __init__(self, ws, alerts, book):
        self.ws = ws
        self.alerts = alerts
        self.book = book
        self.last_msg = time.time()
        self.last_data = time.time()
        self.reconnecting = False
        self.retry = 0
        self.strikes = 0
        self.dry_retry_used = False
        self.stop = False
        self.reconnect_needed = threading.Event()
        self.reconnect_lock = threading.Lock()          # watchdog 與 disconnect 重連共用，避免雙進入

    def on_message(self, raw):                      # raw 是 JSON 字串
        self.last_msg = time.time()
        self.strikes = 0
        try:
            parsed = parse_trade(raw)
            if parsed is None:
                msg = json.loads(raw) if isinstance(raw, str) else {}
                if msg.get("event") in ("subscribed", "error"):
                    print("WS:", raw[:200], flush=True)
                return
            self.last_data = time.time()
            self.dry_retry_used = False
            for text in self.book.on_price(*parsed):
                notify(text)
        except Exception:                           # 自己接住並印出來（沒註冊 error 事件時，例外會讓連線被關閉）
            import traceback
            traceback.print_exc()

    def on_authenticated(self, _message):           # 必收 1 個參數；收到的是 dict
        self.retry = 0
        self.ws.subscribe({"channel": "trades", "symbols": list(self.alerts)})   # ⭐ 訂閱統一寫在這裡，重連後自動重訂
        print(f"authenticated，已送出 {len(self.alerts)} 檔 trades 訂閱", flush=True)

    def on_disconnect(self, code, message, *reason):   # 健康檢查逾時會多帶第 3 個參數，用 *reason 接住
        print(f"disconnect: {code} {message} {reason}", flush=True)
        if self.stop or self.reconnecting:          # 自己呼叫 disconnect() 造成的那一次略過
            return
        self.reconnect_needed.set()                 # callback 裡只發通知，重連交給 reconnect_loop

    def connect_with_timeout(self, seconds=10):
        result = {}
        def run():
            try: self.ws.connect()
            except Exception as e: result["error"] = e
        t = threading.Thread(target=run, daemon=True)
        t.start(); t.join(seconds)
        if t.is_alive(): raise TimeoutError("connect timeout")
        if "error" in result: raise result["error"]

    def do_reconnect(self):
        """先 disconnect() 重設狀態，再加逾時 connect()；成功後 authenticated 會再觸發 → 重訂閱。"""
        with self.reconnect_lock:
            self.reconnecting = True
            try:
                with contextlib.suppress(Exception):    # 重設狀態用，失敗（例如本來就沒連上）不影響接著 connect()
                    self.ws.disconnect()
                self.connect_with_timeout()
                self.last_msg = self.last_data = time.time()   # ⭐ 重置計時，避免秒級重連迴圈
            finally:
                self.reconnecting = False

    def reconnect_loop(self):
        while not self.stop:
            if not self.reconnect_needed.wait(timeout=1):
                continue
            self.reconnect_needed.clear()
            self.retry += 1
            if self.retry > MAX_RETRY:
                notify("重連達上限，結束程式——檢查網路，或已被封鎖（洽富邦官方技術支援管道）")
                self.stop = True                    # 主迴圈與 watchdog 看到後結束
                return
            time.sleep(min(60, 2 ** self.retry))    # exponential backoff
            try:
                self.do_reconnect()
            except Exception as e:
                print(f"reconnect #{self.retry} failed: {e}", flush=True)
                self.reconnect_needed.set()

    def force_reconnect(self, reason):
        print(f"watchdog: {reason}, force reconnect", flush=True)
        try:
            self.do_reconnect()
        except Exception as e:
            print(f"watchdog reconnect failed: {e}", flush=True)   # 失敗要接住，別讓 watchdog 執行緒死掉

    def watchdog(self):
        while not self.stop:
            time.sleep(10)
            if self.reconnecting or self.strikes >= 5:
                continue
            now = time.time()
            grace = HEARTBEAT_DEAD_SEC * (2 ** self.strikes) + random.uniform(0, 30)
            if now - self.last_msg > grace:
                self.strikes += 1
                self.force_reconnect(f"no message for {int(now - self.last_msg)}s")
            elif in_market_hours() and now - self.last_data > FEED_DRY_SEC and not self.dry_retry_used:
                self.dry_retry_used = True
                self.force_reconnect(f"heartbeat alive but no data for {FEED_DRY_SEC}s")

    def run(self, run_seconds):
        """註冊事件、啟動重連與 watchdog 執行緒、建立連線，跑到 Ctrl-C／--seconds 到時／重連達上限。"""
        ws = self.ws
        ws.on("message", self.on_message)
        ws.on("connect", lambda *_a: print("connected", flush=True))   # connect 事件實測不帶參數（v2.4.0）；用 *_a 兩種簽名都吃
        ws.on("disconnect", self.on_disconnect)
        ws.on("error", lambda *a: print("error:", *a, flush=True))
        ws.on("authenticated", self.on_authenticated)
        threading.Thread(target=self.reconnect_loop, daemon=True).start()
        self.connect_with_timeout()                 # 這一步才真正建立連線（計入該市場 7 條上限）
        threading.Thread(target=self.watchdog, daemon=True).start()

        print(f"監控中（{len(self.alerts)} 檔），Ctrl-C 結束", flush=True)
        with contextlib.suppress(KeyboardInterrupt):    # Ctrl-C 直接往下收尾
            t0 = time.time()
            while not self.stop and not (run_seconds and time.time() - t0 > run_seconds):
                time.sleep(1)
        self.stop = True
        with contextlib.suppress(Exception):        # 收尾時連線可能已斷，disconnect() 失敗不影響登出
            ws.disconnect()

# ── 主流程 ────────────────────────────────────────────────────────
def main():
    args = sys.argv[1:]
    if "--selftest" in args:
        sys.exit(0 if selftest() else 1)
    run_seconds = None
    if "--seconds" in args:
        i = args.index("--seconds")
        run_seconds = int(args[i + 1])
        del args[i:i + 2]

    sdk, stock_account = login()
    rest = sdk.marketdata.rest_client.stock

    # 監控清單
    alerts = load_alerts(sdk, stock_account, rest, args)
    if not alerts:
        sys.exit("沒有可監控的標的")
    if len(alerts) > MAX_SUBSCRIPTIONS:
        sys.exit(f"{len(alerts)} 檔超過單一連線 {MAX_SUBSCRIPTIONS} 訂閱上限，請拆成多條連線（證券最多 7 條，計數範圍見 references/websocket-lifecycle.md）")

    book = AlertBook(alerts)
    ws = sdk.marketdata.websocket_client.stock
    PriceAlertMonitor(ws, alerts, book).run(run_seconds)
    sdk.logout()

if __name__ == "__main__":
    main()
