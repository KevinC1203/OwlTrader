#!/usr/bin/env python3
"""期貨連續月別名：TXF1!/2!/3! 解析成具體合約＋即時報價＋1 分 K；對照 convert_symbol 的月碼組法

用法：python futures_continuous_quote.py [ROOT]   # ROOT 預設 TXF（大台），也可帶其他期貨商品代號，例如 MXF（小台）。ROOT 只影響連續月別名查詢，最後的 convert_symbol 示範固定用大台的帳務商品代號 FITX
環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）
API Key 權限：行情（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

要點（對應 references/api-quick-reference.md 期貨段）：
  - 連續月別名 {ROOT}1!/2!/3! ＝ 第 1～3 近月；REST 每次呼叫都重新解析，結算後自然換到新近月；回傳 symbol 是解析後的具體代碼（如 TXFI6）
  - ⚠️ WebSocket 用別名訂閱只在訂閱當下解析一次，跨結算日不會自動換月——長駐程式換月後要 unsubscribe 再重新 subscribe
  - ⚠️ 別名不會出現在 intraday.products / intraday.tickers 清單裡，只能直接拿別名查
  - ⚠️ 結算日前後用別名查詢時，以回應的 symbol 確認實際解析到哪張合約再使用
  - 具體代碼要自己組時用 sdk.futopt.convert_symbol("FITX", "yyyyMM")（月碼是期交所規則 A～L＝1～12 月＋年末碼，不是 CME 月碼）
  - 期貨 REST 沒有 snapshot；行情需 Python / Node.js / C#（Go / C++ 未內建行情）

驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：TXF 連續月別名 1!／2!／3! 解析與報價、1 分 K、convert_symbol 實測通過。
          （先前：SDK v2.3.0、2026-09-09 同項目實測通過。）
"""
import os, sys, datetime

TPE = datetime.timezone(datetime.timedelta(hours=8))   # 台北時間 UTC+8：主機時區不是台北（雲端主機常預設 UTC）也以台北日期為準

def main():
    from fubon_neo.sdk import FubonSDK
    root = (sys.argv[1] if len(sys.argv) > 1 else "TXF").upper()
    ID, API_KEY, PWD, CERT, CERT_PWD = (os.environ.get(k) for k in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    if not all([ID, CERT, CERT_PWD]) or not (API_KEY or PWD):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    accounts = sdk.apikey_login(ID, API_KEY, CERT, CERT_PWD) if API_KEY else sdk.login(ID, PWD, CERT, CERT_PWD)   # 有 API Key 優先用 apikey_login
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")
    sdk.init_realtime()                          # 行情模組初始化（還沒建 WS 連線）
    fo = sdk.marketdata.rest_client.futopt

    print(f"{'別名':<8}{'解析後代碼':<10}{'名稱':<12}{'最新價':>10}{'漲跌':>8}{'漲跌%':>8}")
    for n in (1, 2, 3):
        alias = f"{root}{n}!"
        try:
            q = fo.intraday.quote(symbol=alias)
            print(f"{alias:<8}{q.get('symbol',''):<10}{q.get('name',''):<12}{q.get('lastPrice','-'):>10}{q.get('change','-'):>8}{q.get('changePercent','-'):>8}")
        except Exception as e:
            print(f"{alias:<8} 查詢失敗：{e}")

    alias = f"{root}1!"
    try:
        c = fo.intraday.candles(symbol=alias)    # 預設 1 分 K（timeframe "1"）
        bars = c.get("data") or []
        print(f"\n{alias} → {c.get('symbol')} 今日 1 分 K 共 {len(bars)} 根，最後 3 根：")
        for b in bars[-3:]:
            print(f"  {b['date'][11:16]}  O {b['open']}  H {b['high']}  L {b['low']}  C {b['close']}  V {b['volume']}")
    except Exception as e:
        print(f"candles 查詢失敗：{e}")

    # 自己組具體代碼：convert_symbol(帳務商品代號, yyyyMM)；這裡固定示範大台 FITX，不隨 ROOT 變（其他商品要換成該商品的帳務商品代號）
    ym = datetime.datetime.now(TPE).strftime("%Y%m")
    try:
        print(f"\nconvert_symbol('FITX', '{ym}') → {sdk.futopt.convert_symbol('FITX', ym)!r}（固定示範大台，不隨 ROOT 變）")
    except Exception as e:
        print(f"convert_symbol 失敗：{e}")
    sdk.logout()

if __name__ == "__main__":
    main()
