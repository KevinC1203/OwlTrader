#!/usr/bin/env python3
"""看盤介面：多檔即時報價＋最佳五檔第一層，終端機表格每秒重繪（trades＋books 兩個 channel）

用法：
  python watch_board.py 2330 2317 0050            # 指定證券代號
  python watch_board.py --inventory                # 用庫存股票當清單
  python watch_board.py --futopt TXF1! MXF1!       # 期貨日盤（連續月別名可用）
  python watch_board.py --futopt --night TXF1!     # 期貨夜盤：訂閱要帶 afterHours=True、REST 要帶 session='afterhours'（兩者預設都是日盤，不帶就拿不到夜盤資料）
  加 --seconds N 在 N 秒後自動結束（驗證用）

環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）

API Key 權限：行情；讀庫存列標的時另需證券業務（帳務）（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

要點（對應 references/websocket-lifecycle.md、mode-channel-matrix.md）：
  - 每檔訂 trades＋books 兩個 channel；單一連線上限 300 訂閱（官方速率限制頁），本腳本以「檔數 × 2」保守計算 → 最多 150 檔，超過請拆連線（計法見 references/websocket-lifecycle.md）
  - Speed mode 可訂 trades／books；要 candles／aggregates 才需 Mode.Normal
  - 啟動時用 REST intraday.quote 做一次初始化（收盤後也看得到參考價／最新價，2026-11-26 官方測試環境實測），之後一律靠 WS 推播，不輪詢 REST
  - 期貨的參考價取自 intraday.ticker（期貨 quote 沒有 referencePrice，不拿 previousClose 昨日收盤價代替）；漲跌% 啟動與推播都用同一個參考價計算，
    查不到參考價時只顯示啟動快照的 changePercent，有新成交後改顯示「-」，不換基準重算
  - message 事件是 JSON 字串先 json.loads；訂閱寫在 authenticated 內；一定註冊 error 事件
  - disconnect 簽名是 (code, message, *reason)（SDK 健康檢查逾時會多帶第 3 個參數）；callback 裡只發通知，
    由獨立執行緒退避重連：先 disconnect() 重設狀態（省略的話 connect() 會在認證完成前就返回）、connect() 加逾時
    （握手 502 時 connect() 不會自己返回）；重連達上限就結束程式（逾時未返回的 connect() 會在背景持續佔用 CPU）
  - 期貨與證券是兩個 client（websocket_client.stock / .futopt），期貨沒有 indices channel
  - ⚠️ 期貨 trades 推播的形狀與證券不同：成交在 data.trades[]（每筆 price／size／bid／ask），總量在 data.total.tradeVolume；證券是 data.price／size／volume
  - 完整的 liveness watchdog（半死連線／斷流偵測）見 scripts/price_alert_ws.py，這裡為了可讀性只保留 disconnect 重連

驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：證券模式（2881、0050，約 40 秒內收到推播 736 筆、報價即時更新）與期貨日盤（--futopt TXF1!，約 40 秒內收到推播 440 筆，漲跌% 以 intraday.ticker 的參考價計算）實測通過。
          期貨夜盤（--night）本次未測；最近一次為 SDK v2.3.0、官方測試環境、2026-09-09（trades／books 即時更新）實測通過。
          SDK v2.4.0（官網正式版）、正式環境期貨夜盤、2026-10-15：本腳本的重連寫法連續多輪斷線重連實測通過
          （每輪都再收到 authenticated、重新訂閱後資料恢復、無重複推播、背景只剩一條連線）。
"""
import json, os, sys, time, datetime, threading

TPE = datetime.timezone(datetime.timedelta(hours=8))   # 台北時間 UTC+8（台灣無日光節約）：主機時區不是台北（雲端主機常預設 UTC）也照台北時間顯示；用固定時差，Windows 不必另裝 tzdata、Python 3.8 也能跑

MAX_SUBSCRIPTIONS = int(os.environ.get("FUBON_MAX_SUBS", "300"))   # 單一連線訂閱上限（官方速率限制頁）；官方調整上限時可用環境變數覆寫
MAX_RETRY = 5


def level_price(level):
    """五檔某一檔的價格；price 為 0 時顯示成「市價」而不是 0（市價委託的揭示方式，官方行情文件未載明）。"""
    p = level.get("price")
    return "市價" if p == 0 else p

def parse_args(args):
    """解析命令列；回傳 (代號清單, run_seconds, use_futopt, night, from_inventory)。沒給代號也沒 --inventory 就印用法結束。"""
    run_seconds = None
    if "--seconds" in args:
        i = args.index("--seconds"); run_seconds = int(args[i + 1]); del args[i:i + 2]
    use_futopt = "--futopt" in args
    if use_futopt: args.remove("--futopt")
    night = "--night" in args
    if night: args.remove("--night")
    from_inventory = "--inventory" in args
    if from_inventory: args.remove("--inventory")
    if not args and not from_inventory:
        sys.exit(__doc__)
    return args, run_seconds, use_futopt, night, from_inventory

def inventory_symbols(sdk, accounts, symbols):
    """--inventory：把證券庫存有部位的代號（整股或零股）排序後接在命令列代號後面，去重。"""
    stock_account = next((a for a in accounts.data if a.account_type == "stock"), None)
    if stock_account is None:
        sys.exit("沒有證券帳號")
    inv = sdk.accounting.inventories(stock_account)
    if not inv.is_success:
        sys.exit(f"庫存查詢失敗：{inv.message}")
    symbols += sorted({i.stock_no for i in (inv.data or []) if (i.today_qty or 0) > 0 or (i.odd and (i.odd.today_qty or 0) > 0)})   # 零股在 i.odd 另計
    return list(dict.fromkeys(symbols))

def market_clients(sdk, use_futopt):
    """期貨與證券是兩個 client（websocket_client.stock / .futopt）；回傳 (REST client, WebSocket client)。"""
    if use_futopt:
        return sdk.marketdata.rest_client.futopt, sdk.marketdata.websocket_client.futopt
    return sdk.marketdata.rest_client.stock, sdk.marketdata.websocket_client.stock

def apply_top_of_book(row, d):
    """最佳五檔取第一層寫進該列（啟動快照與 books 推播共用）。"""
    bids, asks = d.get("bids") or [], d.get("asks") or []
    if bids: row.update(bid=level_price(bids[0]), bid_size=bids[0].get("size"))
    if asks: row.update(ask=level_price(asks[0]), ask_size=asks[0].get("size"))

def reference_price(rest, s, q, use_futopt, sess):
    """漲跌% 的基準價。期貨 quote 沒有 referencePrice：參考價查 ticker，不用 previousClose 代替；查不到回 None。"""
    if not use_futopt:
        return q.get("referencePrice") or q.get("previousClose")
    try:
        return rest.intraday.ticker(symbol=s, **sess).get("referencePrice")
    except Exception as e:
        print(f"{s} 參考價查詢失敗，漲跌% 不自行計算：{e}", flush=True)
        return None

def init_symbol(board, rest, s, use_futopt, night):
    """用 REST intraday.quote 做一次初始化快照，寫進 board（key 用推播會帶的具體代碼）；失敗時以原代號留一列空白。"""
    row = {"name": "", "ref": None, "last": None, "chg": None, "bid": None, "bid_size": None,
           "ask": None, "ask_size": None, "size": None, "volume": None, "time": "", "ticks": 0}
    try:
        sess = {"session": "afterhours"} if (use_futopt and night) else {}
        q = rest.intraday.quote(symbol=s, **sess)       # 單次初始化快照
        ref = reference_price(rest, s, q, use_futopt, sess)
        last = q.get("lastPrice")
        row.update(name=q.get("name", ""), ref=ref, last=last,
                   chg=round((last - ref) / ref * 100, 2) if (ref and last) else q.get("changePercent"),
                   volume=(q.get("total") or {}).get("tradeVolume"))
        apply_top_of_book(row, q)
        key = q.get("symbol", s)                        # 期貨別名會解析成具體代碼，推播用具體代碼
        board[key] = row; row["alias"] = s
    except Exception as e:
        print(f"{s} 初始化失敗：{e}", flush=True); board[s] = row; row["alias"] = s

def init_board(rest, symbols, use_futopt, night):
    board = {}   # symbol → dict
    for s in symbols:
        init_symbol(board, rest, s, use_futopt, night)
    return board

def apply_futopt_trade(row, d, ticks):
    """期貨成交推播：data.trades[] 取最後一筆（price／size／bid／ask）＋ data.total.tradeVolume；這一包沒有成交明細回傳 False。"""
    trades = d.get("trades") or []
    if not trades: return False
    last = trades[-1]
    row.update(last=last.get("price"), size=last.get("size"), bid=last.get("bid") or row["bid"],
               ask=last.get("ask") or row["ask"], volume=(d.get("total") or {}).get("tradeVolume"), ticks=ticks)
    return True

def apply_trade(row, d, use_futopt):
    """成交推播寫進該列；試撮、或期貨這一包沒有成交明細時回傳 False（成交欄位與時間都不更新）。"""
    if d.get("isTrial"):                      # 試撮不更新成交欄位
        return False
    ticks = row["ticks"] + 1
    if use_futopt:                            # 期貨：data.trades[] ＋ data.total.tradeVolume
        if not apply_futopt_trade(row, d, ticks): return False
    else:
        row.update(last=d.get("price"), size=d.get("size"), volume=d.get("volume"), ticks=ticks)
    if row["ref"] and row["last"]:
        row["chg"] = round((row["last"] - row["ref"]) / row["ref"] * 100, 2)
    else:                                     # 沒有參考價：不換基準重算，也不留啟動時的舊漲跌%
        row["chg"] = None
    return True

def connect_with_timeout(ws, seconds=10):
    """connect() 加逾時：握手 502 時 connect() 不會自己返回。"""
    result = {}
    def run():
        try: ws.connect()
        except Exception as e: result["error"] = e
    t = threading.Thread(target=run, daemon=True)
    t.start(); t.join(seconds)
    if t.is_alive(): raise TimeoutError("connect timeout")
    if "error" in result: raise result["error"]


class BoardFeed:
    """WS callback 與重連執行緒共用的狀態：看盤表、訂閱清單、重連次數與停止旗標。"""

    def __init__(self, ws, board, symbols, use_futopt, night):
        self.ws, self.board, self.symbols = ws, board, symbols
        self.use_futopt, self.night = use_futopt, night
        self.retry, self.stop, self.events, self.reconnecting = 0, False, 0, False
        self.reconnect_needed = threading.Event()

    def on_message(self, raw):
        try:
            self.apply_message(json.loads(raw))
        except Exception:
            import traceback; traceback.print_exc()

    def apply_message(self, msg):
        if msg.get("event") != "data":
            return
        d = msg.get("data") or {}
        row = self.board.get(d.get("symbol"))
        if row is None:
            return
        self.events += 1
        channel = msg.get("channel")
        if channel == "trades" and not apply_trade(row, d, self.use_futopt):
            return
        if channel == "books":
            apply_top_of_book(row, d)
        t = d.get("time")
        if t: row["time"] = datetime.datetime.fromtimestamp(t / 1_000_000, tz=TPE).strftime("%H:%M:%S")

    def on_authenticated(self, _message):
        self.retry = 0
        extra = {"afterHours": True} if (self.use_futopt and self.night) else {}
        self.ws.subscribe({"channel": "trades", "symbols": self.symbols, **extra})
        self.ws.subscribe({"channel": "books", "symbols": self.symbols, **extra})

    def on_disconnect(self, code, message, *reason):     # 健康檢查逾時會多帶第 3 個參數，用 *reason 接住
        if self.stop or self.reconnecting:             # 自己呼叫 disconnect() 造成的那一次略過
            return
        print(f"disconnect: {code} {message} {reason}", flush=True)
        self.reconnect_needed.set()                    # callback 裡只發通知，不在這裡 sleep 或重連

    def reconnect_loop(self):
        while not self.stop:
            if not self.reconnect_needed.wait(timeout=1):
                continue
            self.reconnect_needed.clear()
            self.retry += 1
            if self.retry > MAX_RETRY:
                print("重連達上限，結束程式（檢查網路或洽富邦官方技術支援管道）", flush=True)
                self.stop = True                                 # 主迴圈看到後結束
                return
            time.sleep(min(60, 2 ** self.retry))                # exponential backoff
            self.reconnect_once()

    def reconnect_once(self):
        self.reconnecting = True
        try:
            try:
                self.ws.disconnect()                            # 先重設連線狀態；省略的話 connect() 會在認證完成前就返回
            except Exception:
                # 本來就斷線時 disconnect() 可能丟例外，不影響接下來的 connect()
                pass
            connect_with_timeout(self.ws)                       # 成功後 authenticated 再觸發 → 重訂閱、retry 歸零
        except Exception as e:
            print(f"reconnect #{self.retry} failed: {e}", flush=True)
            self.reconnect_needed.set()
        finally:
            self.reconnecting = False

    def close(self):
        self.stop = True
        try:
            self.ws.disconnect()
        except Exception:
            # 結束前的 disconnect() 失敗不影響登出
            pass

def fmt(v, w=9):
    if isinstance(v, str):
        return f"{v:>{w}}"
    return f"{v:>{w},}" if isinstance(v, (int, float)) and not isinstance(v, bool) else f"{'-':>{w}}"

def render(board, events):
    """清畫面控制碼＋整張看盤表（表頭、每檔一列、狀態列）。"""
    lines = [f"{'代號':<8}{'名稱':<10}{'最新':>9}{'漲跌%':>8}{'買一':>9}{'量':>7}{'賣一':>9}{'量':>7}{'總量':>10}{'時間':>10}"]
    for r in board.values():
        lines.append(f"{r['alias']:<8}{r['name'][:8]:<10}{fmt(r['last'])}{fmt(r['chg'],8)}{fmt(r['bid'])}{fmt(r['bid_size'],7)}"
                     f"{fmt(r['ask'])}{fmt(r['ask_size'],7)}{fmt(r['volume'],10)}{r['time']:>10}")
    lines.append(f"推播事件 {events}  {datetime.datetime.now(TPE):%H:%M:%S}  Ctrl-C 結束")
    return "\x1b[2J\x1b[H" + "\n".join(lines) + "\n"

def run_board(board, feed, run_seconds):
    """每秒重繪一次，直到 Ctrl-C、重連達上限或 --seconds 時間到。"""
    t0 = time.time()
    try:
        while not feed.stop and not (run_seconds and time.time() - t0 > run_seconds):
            sys.stdout.write(render(board, feed.events)); sys.stdout.flush()
            time.sleep(1)
    except KeyboardInterrupt:
        # Ctrl-C：往下走收尾（斷線、登出）
        pass

def main():
    args, run_seconds, use_futopt, night, from_inventory = parse_args(sys.argv[1:])

    from fubon_neo.sdk import FubonSDK, Mode
    ID, API_KEY, PWD, CERT, CERT_PWD = (os.environ.get(k) for k in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    if not all([ID, CERT, CERT_PWD]) or not (API_KEY or PWD):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    accounts = sdk.apikey_login(ID, API_KEY, CERT, CERT_PWD) if API_KEY else sdk.login(ID, PWD, CERT, CERT_PWD)   # 有 API Key 優先用 apikey_login
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")

    symbols = list(dict.fromkeys(args))
    if from_inventory:
        symbols = inventory_symbols(sdk, accounts, symbols)
    if len(symbols) * 2 > MAX_SUBSCRIPTIONS:
        sys.exit(f"{len(symbols)} 檔 × 2 channel 超過單一連線 {MAX_SUBSCRIPTIONS} 訂閱上限，請拆多條連線")

    sdk.init_realtime(Mode.Speed)
    rest, ws = market_clients(sdk, use_futopt)
    board = init_board(rest, symbols, use_futopt, night)
    feed = BoardFeed(ws, board, symbols, use_futopt, night)

    ws.on("message", feed.on_message)
    ws.on("authenticated", feed.on_authenticated)
    ws.on("disconnect", feed.on_disconnect)
    ws.on("error", lambda *a: print("error:", *a, flush=True))
    threading.Thread(target=feed.reconnect_loop, daemon=True).start()
    connect_with_timeout(ws)

    run_board(board, feed, run_seconds)
    feed.close()
    sdk.logout()

if __name__ == "__main__":
    main()
