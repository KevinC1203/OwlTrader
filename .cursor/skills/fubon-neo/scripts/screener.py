#!/usr/bin/env python3
"""選股介面：用你自己的規則篩選全市場快照，再對候選股查技術指標（REST：snapshot ＋ technical）

用法：
  python screener.py                 # 未帶規則檔時用內建示範規則（見 DEFAULT_RULES；只示範條件寫法，請改成你自己的規則）
  python screener.py rules.json      # 你自己的規則檔（欄位同 DEFAULT_RULES；只套用檔案裡寫的條件，不混入示範規則）
  加 --sort change 依漲跌幅排序（預設依代號排序，避免把篩選結果看成排名或推薦）

環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）

API Key 權限：行情（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

要點（對應 references/api-quick-reference.md 行情 REST 段）：
  - 全市場一次拿：snapshot.quotes(market='TSE'|'OTC', type='COMMONSTOCK'|'ALLBUT0999')，每檔含 lastPrice／changePercent／tradeVolume／tradeValue；
    type 只收這兩個值，其他值回 400（訊息 type must be one of the following values: ALLBUT0999, COMMONSTOCK）
  - 排行也有現成的：snapshot.movers（漲跌幅）、snapshot.actives（成交量／值）
  - 技術指標是逐檔查：technical.sma / rsi / macd / kdj / bb（布林通道；官方文件頁名叫 bbands，端點路徑與方法名都是 bb），帶 timeframe 與 period；`from` 是 Python 保留字，用 dict 展開
  - ⚠️ REST 每分鐘上限依群組不同（官方速率限制頁）：snapshot／intraday 300、historical 60；technical 額度官方未載明 → 技術指標只對前 N 名候選查，並間隔 ≥1 秒
  - 收盤後 snapshot 仍回當日資料（2026-11-26 官方測試環境收盤後實測），可離線篩選；盤中要即時就把候選丟給 WebSocket（見 watch_board.py）

⚠️ 篩選規則請換成你自己的規則；內建規則只示範條件寫法，不是建議的選股條件。本腳本不推薦標的、不預測漲跌；「符合規則」不等於「該買」。
驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：內建示範規則的快照篩選與 SMA 逐檔查詢實測通過（TSE 快照 1,061 檔，快照規則命中 31 檔，逐檔查後 29 檔符合全部規則）。
          SDK v2.3.0、2026-09-09 實測：TSE 快照：不帶 type 回 1,540 檔（含 ETF／可轉債／特別股），帶 type="COMMONSTOCK" 回 1,057 檔；
          OTC 帶 type="COMMONSTOCK" 回 888 檔。母體差異即本腳本要示範的坑。
          2026-10-15 正式環境：TSE 帶 type="ALLBUT0999" 回 1,323 檔；誤寫 "ALLBUT099" 回 400。
"""
import json, operator, os, sys, time, datetime

TPE = datetime.timezone(datetime.timedelta(hours=8))   # 台北時間 UTC+8：主機時區不是台北（雲端主機常預設 UTC）也以台北日期為準

def safe_path(p, suffix):
    """只允許目前工作目錄底下、指定副檔名的檔案（避免 AI 代跑時帶入的路徑跳出工作目錄）"""
    base = os.path.realpath(os.getcwd())
    full = os.path.realpath(os.path.join(base, p))
    if not full.startswith(base + os.sep) or not full.endswith(suffix):
        sys.exit(f"路徑須位於目前目錄底下且副檔名為 {suffix}：{p}")
    return full

# 示範規則：只示範各類條件（漲跌幅、成交值、價格區間、技術指標）怎麼寫，不是建議的選股條件；請改成你自己的規則
DEFAULT_RULES = {
    "market": "TSE",                 # TSE 上市 / OTC 上櫃
    "type": "COMMONSTOCK",           # COMMONSTOCK 一般股票 / ALLBUT0999 一般股票、特別股及 ETF（官方說明）
    "changePercent": {"gte": 3},     # 今日漲幅 ≥ 3%
    "tradeValue": {"gte": 3e8},      # 成交值 ≥ 3 億
    "lastPrice": {"gte": 20, "lte": 500},
    "technical": {"sma_period": 20, "above_sma": True},   # 站上 20 日均線（只對前 limit 名候選查）
    "limit": 50                      # 逐檔查技術指標的上限（每檔間隔 1.1 秒，50 檔約 55 秒）
}

# 條件鍵 → 「不符合」的比較；依 gte、lte、gt、lt 的順序檢查，一項不符合就停
FAILS_WHEN = (("gte", operator.lt), ("lte", operator.gt), ("gt", operator.le), ("lt", operator.ge))

def meets(v, cond):
    """單一欄位是否符合條件；沒有值（None）一律不符合"""
    if v is None:
        return False
    return not any(key in cond and fails(v, cond[key]) for key, fails in FAILS_WHEN)

def passes(item, rules):
    for field in ("changePercent", "tradeValue", "lastPrice"):
        cond = rules.get(field)
        if cond and not meets(item.get(field), cond):
            return False
    return True

def load_rules(argv):
    """回傳 (篩選規則, 規則檔名或 None)；--開頭的選項與 --sort 的值 change 不當成規則檔"""
    args = [a for a in argv if not a.startswith("--") and a != "change"]
    if not args:
        return dict(DEFAULT_RULES), None
    rules = {k: DEFAULT_RULES[k] for k in ("market", "type", "limit")}   # 規則檔只套用檔案裡寫的篩選條件，不混入示範規則
    with open(safe_path(args[0], ".json"), encoding="utf-8") as fh:
        rules.update(json.load(fh))
    return rules, args[0]

def read_login_env():
    """讀登入用的環境變數，回傳 (ID, API Key, 登入密碼, 憑證路徑, 憑證密碼)；缺必要欄位就結束"""
    creds = tuple(os.environ.get(name) for name in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    ident, key, pwd, cert, cert_pwd = creds
    if not all([ident, cert, cert_pwd]) or not (key or pwd):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    return creds

def login_for_screening():
    """登入並初始化行情，回傳 sdk；選股只用 REST（snapshot／technical）"""
    from fubon_neo.sdk import FubonSDK
    creds = read_login_env()
    ident, key, pwd, cert, cert_pwd = creds
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    if key:                                              # 有 API Key 優先用 apikey_login
        result = sdk.apikey_login(ident, key, cert, cert_pwd)
    else:
        result = sdk.login(ident, pwd, cert, cert_pwd)
    if not result.is_success:
        sys.exit(f"登入失敗：{result.message}")
    sdk.init_realtime()
    return sdk

def sort_hits(hits, argv):
    """--sort change 依漲跌幅排序；其他情況依代號排序"""
    if "--sort" in argv and argv[argv.index("--sort") + 1] == "change":
        hits.sort(key=lambda x: x.get("changePercent") or 0, reverse=True)
    else:
        hits.sort(key=lambda x: x.get("symbol", ""))            # 預設依代號排序：篩選結果不是排名、不是推薦

def latest_sma(rest, x, window):
    """查一檔的最新 SMA（查不到或失敗回 None，失敗時印出原因）；window＝(from, to, period)"""
    frm, to, period = window
    sma = None
    try:
        r = rest.technical.sma(**{"symbol": x["symbol"], "from": frm, "to": to,
                                  "timeframe": "D", "period": period})
        pts = [p for p in (r.get("data") or []) if p.get("sma") is not None]
        sma = round(pts[-1]["sma"], 2) if pts else None   # data 依日期升冪，最後一筆最新
    except Exception as e:
        print(f"  {x['symbol']} SMA 查詢失敗：{str(e)[:80]}")
    time.sleep(1.1)                                  # 保守節流：每秒不超過 1 次（technical 額度官方未載明）
    return sma

def above_mark(above):
    """站上欄：✓ 站上、✗ 沒站上、- 沒有均線可比"""
    if above:
        return "✓"
    if above is False:
        return "✗"
    return "-"

def sma_status(rest, x, tech, window):
    """回傳 (最新 SMA 或 None, 是否站上)；沒設 technical 就不查，沒有均線可比時「是否站上」為 None"""
    sma = latest_sma(rest, x, window) if tech else None
    above = (x.get("lastPrice") or 0) > sma if sma else None
    return sma, above

def format_row(x, sma, above):
    return (f"{x['symbol']:<7}{x.get('name','')[:8]:<10}{x.get('lastPrice','-'):>8}{x.get('changePercent','-'):>7}"
            f"{(x.get('tradeValue') or 0)/1e8:>11.2f}{(sma if sma else '-'):>9}{above_mark(above):>5}")

def print_candidates(rest, candidates, tech):
    """逐檔驗技術指標並印出符合全部規則的候選，回傳印出幾檔；tech 為空時不查技術指標"""
    period = int(tech.get("sma_period", 20))
    today = datetime.datetime.now(TPE).date(); frm = (today - datetime.timedelta(days=period * 3)).isoformat()
    window = (frm, today.isoformat(), period)
    print(f"{'代號':<7}{'名稱':<10}{'最新':>8}{'漲跌%':>7}{'成交值(億)':>11}{'SMA'+str(period):>9}{'站上':>5}")
    shown = 0
    for x in candidates:
        sma, above = sma_status(rest, x, tech, window)
        if tech.get("above_sma") is True and above is False:
            continue
        shown += 1
        print(format_row(x, sma, above))
    return shown

def main():
    rules, rules_file = load_rules(sys.argv[1:])
    sdk = login_for_screening()
    rest = sdk.marketdata.rest_client.stock

    snap = rest.snapshot.quotes(market=rules["market"], type=rules["type"])
    universe = snap.get("data") or []
    hits = [x for x in universe if not x.get("isTrial") and passes(x, rules)]
    sort_hits(hits, sys.argv)
    limit = int(rules.get("limit", 15))
    print(f"{snap.get('date')} {rules['market']} 快照 {len(universe)} 檔 → 快照規則命中 {len(hits)} 檔，逐檔驗技術指標（最多 {limit} 檔）")

    shown = print_candidates(rest, hits[:limit], rules.get("technical") or {})
    src = f"規則檔 {rules_file}" if rules_file else "內建示範規則，只示範條件寫法，請改成你自己的規則"
    print(f"共 {shown} 檔符合全部規則（規則來源：{src}；篩選結果不構成投資建議）")
    sdk.logout()

if __name__ == "__main__":
    main()
