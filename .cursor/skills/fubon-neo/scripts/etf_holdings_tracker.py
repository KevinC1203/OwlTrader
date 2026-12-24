#!/usr/bin/env python3
"""主動式 ETF 追蹤：每日成分股清單＋加減碼變化（REST ownership.etf_holdings，v2.2.9+）

用法：
  python etf_holdings_tracker.py <ETF 代號>                 # 至少帶一檔；不帶代號只印出本說明
  python etf_holdings_tracker.py <ETF 代號> <ETF 代號> ...  # 多檔 ETF
  加 --days N 看近 N 天（預設 7）；加 --csv 檔名 把每日成分股 append 成 CSV 做自己的歷史庫

環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）

API Key 權限：行情（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

要點（對應 references/api-quick-reference.md「持股結構」）：
  - ownership.etf_holdings(symbol, from, to, sort)：data 一日一筆（預設 desc，最新在前），每筆 components 內含
    symbol／name／quantity（股）／weight（%）／quantityChange／weightChange（相對前一個有資料日；首日省略）
  - 主動式 ETF 的「今天加碼／減碼了什麼」直接看 quantityChange；新進／剔除要自己比對前後兩天的 symbol 集合
  - 海外型 ETF 成分股代號可能是外國代號（如 `AAPL UQ`）
  - 成分資料整理自各 ETF 發行投信公開揭露的每日成分資訊，僅供參考，實際持股以各投信公告為準；本腳本只做查詢與比對，不構成投資建議
  - 這是盤後資料，一天更新一次，不需要 WebSocket；更新時點官方未載明（實測交易日白天查到的最新一筆是前一個交易日），
    排程請排在晚間並以回傳的 data.date 為準；查無資料回 200＋data: []（不是 404）；ownership 每分鐘額度官方未載明，多檔批次查詢請每秒不超過 1 次、收到 429 等 1 分鐘

驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：00981A 近 3 日（回 3 個資料日、52 檔成分股與股數／權重變化）實測通過；不帶代號時只印用法、以結束碼 1 結束。
          （先前：SDK v2.3.0、2026-09-09：00981A 近 5 日、0050 近 30 日實測通過。）
"""
import csv, os, sys, datetime

TPE = datetime.timezone(datetime.timedelta(hours=8))   # 台北時間 UTC+8：主機時區不是台北（雲端主機常預設 UTC）也以台北日期為準

def safe_path(p, suffix):
    """只允許目前工作目錄底下、指定副檔名的檔案（避免 AI 代跑時帶入的路徑跳出工作目錄）"""
    base = os.path.realpath(os.getcwd())
    full = os.path.realpath(os.path.join(base, p))
    if not full.startswith(base + os.sep) or not full.endswith(suffix):
        sys.exit(f"路徑須位於目前目錄底下且副檔名為 {suffix}：{p}")
    return full

CSV_HEADER = ["etf", "date", "symbol", "name", "quantity", "weight", "quantityChange", "weightChange"]
CRED_KEYS = ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD")
EMPTY_MARK = "無"                                       # 加碼／減碼／新進／剔除都沒有時顯示

def parse_args(argv):
    """解析參數，回傳 (ETF 代號清單, 天數, CSV 路徑或 None)；先取 --days 再取 --csv，最後才檢查有沒有帶代號"""
    args = list(argv)
    days = 7; csv_path = None
    if "--days" in args:
        i = args.index("--days"); days = int(args[i + 1]); del args[i:i + 2]
    if "--csv" in args:
        i = args.index("--csv"); csv_path = safe_path(args[i + 1], ".csv"); del args[i:i + 2]
    if not args:
        sys.exit(__doc__)                                # 不預設任何一檔：請帶要查的 ETF 代號
    return args, days, csv_path

def login_ownership_rest():
    """登入並初始化行情，回傳 (sdk, 股票 REST client)；本腳本只查盤後 ownership，不開 WebSocket"""
    from fubon_neo.sdk import FubonSDK
    user_id, api_key, password, cert_path, cert_pwd = (os.environ.get(k) for k in CRED_KEYS)
    if not (user_id and cert_path and cert_pwd and (api_key or password)):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    if api_key:                                          # 有 API Key 優先用 apikey_login
        accounts = sdk.apikey_login(user_id, api_key, cert_path, cert_pwd)
    else:
        accounts = sdk.login(user_id, password, cert_path, cert_pwd)
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")
    sdk.init_realtime()
    return sdk, sdk.marketdata.rest_client.stock

def dash_if_none(v):
    """變化欄位在首個有資料日會省略：None 顯示成 -（0 照常顯示）"""
    return v if v is not None else "-"

def print_top_components(comps):
    """依權重由大到小列前 10 檔成分股"""
    print(f"{'代號':<10}{'名稱':<10}{'權重%':>7}{'持股(股)':>14}{'股數變化':>12}{'權重變化':>9}")
    for c in sorted(comps, key=lambda c: c.get("weight") or 0, reverse=True)[:10]:
        print(f"{c.get('symbol',''):<10}{(c.get('name') or '')[:8]:<10}{c.get('weight',0):>7.2f}{c.get('quantity',0):>14,}"
              f"{dash_if_none(c.get('quantityChange')):>12}{dash_if_none(c.get('weightChange')):>9}")

def print_moves(comps):
    """加碼／減碼：有股數變化的成分股，依權重變化絕對值排序；整串最多印 200 字"""
    moves = [c for c in comps if c.get("quantityChange")]
    if not moves:
        return
    moves.sort(key=lambda c: abs(c.get("weightChange") or 0), reverse=True)
    print("加碼：", ", ".join(f"{c['symbol']}(+{c['quantityChange']:,})" for c in moves if c["quantityChange"] > 0)[:200] or EMPTY_MARK)
    print("減碼：", ", ".join(f"{c['symbol']}({c['quantityChange']:,})" for c in moves if c["quantityChange"] < 0)[:200] or EMPTY_MARK)

def print_membership_diff(comps, prev):
    """新進／剔除：比對最新與前一個資料日的成分股代號集合"""
    cur, old = {c["symbol"] for c in comps}, {c["symbol"] for c in (prev.get("components") or [])}
    print(f"對比 {prev.get('date')}：新進 {sorted(cur - old) or EMPTY_MARK}；剔除 {sorted(old - cur) or EMPTY_MARK}")

def append_history(writer, etf, daily):
    """把查詢區間內每個資料日的成分股逐筆寫進 CSV"""
    for d in daily:
        for c in d.get("components") or []:
            writer.writerow([etf, d.get("date"), c.get("symbol"), c.get("name"), c.get("quantity"),
                             c.get("weight"), c.get("quantityChange"), c.get("weightChange")])

def report_etf(rest, etf, window, writer):
    """查一檔 ETF 並印出最新成分股、加減碼與新進剔除；window＝(天數, from, to)；writer 為 None 時不寫 CSV"""
    days, frm, to = window
    r = rest.ownership.etf_holdings(**{"symbol": etf, "from": frm, "to": to})
    daily = r.get("data") or []                      # 預設 desc：最新在前
    if not daily:
        print(f"\n== {etf}：近 {days} 天無資料（代號錯誤或尚未公布）")
        return
    latest, prev = daily[0], (daily[1] if len(daily) > 1 else None)
    comps = latest.get("components") or []
    print(f"\n== {etf} 最新 {latest.get('date')}：{len(comps)} 檔成分股（近 {days} 天共 {len(daily)} 個資料日）")
    print_top_components(comps)
    print_moves(comps)
    if prev:
        print_membership_diff(comps, prev)
    if writer:
        append_history(writer, etf, daily)

def report_all(rest, etfs, window, writer):
    for etf in etfs:
        report_etf(rest, etf, window, writer)

def main():
    etfs, days, csv_path = parse_args(sys.argv[1:])
    sdk, rest = login_ownership_rest()
    today = datetime.datetime.now(TPE).date(); frm = (today - datetime.timedelta(days=days)).isoformat()
    window = (days, frm, today.isoformat())
    if csv_path:
        new = not os.path.exists(csv_path)
        with open(csv_path, "a", newline="", encoding="utf-8") as fh:
            writer = csv.writer(fh)
            if new:
                writer.writerow(CSV_HEADER)
            report_all(rest, etfs, window, writer)
        print(f"\n已寫入 {csv_path}")
    else:
        report_all(rest, etfs, window, None)
    print("※ 成分資料整理自各 ETF 發行投信公開揭露的每日成分資訊，僅供參考，實際持股以各投信公告為準；查詢結果不構成投資建議")
    sdk.logout()

if __name__ == "__main__":
    main()
