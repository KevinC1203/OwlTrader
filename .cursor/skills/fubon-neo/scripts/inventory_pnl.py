#!/usr/bin/env python3
"""投資組合：庫存＋未實現損益＋現值＋權重，三個資料源各自的欄位語意，合成一張表

用法：python inventory_pnl.py
環境變數：FUBON_ID / FUBON_API_KEY 或 FUBON_PWD（二擇一）/ FUBON_CERT / FUBON_CERT_PWD；FUBON_URL（可選，測試環境）
API Key 權限：證券業務（帳務）＋行情（在富邦官網申請 API Key 時開啟；設了 FUBON_API_KEY 用 apikey_login，仍需憑證；沒有 API Key 時改設 FUBON_PWD（登入密碼），用 login() 登入，官方測試環境用這種方式）

資料源與語意（對應 references/api-quick-reference.md 帳務段）：
  1. sdk.accounting.inventories(account)               → 庫存數量。⚠️ 沒有成本價／買進價欄位（常被問「買進價格沒顯示」），
                                                          張數欄位是「股」；零股在 item.odd 子物件另計
  2. sdk.accounting.unrealized_gains_and_loses(account) → 成本價 cost_price、unrealized_profit／unrealized_loss（獲利與虧損分兩欄；官方範例的虧損欄以正數表示，例如 unrealized_loss: 10002）
                                                          ⚠️ method 名沒有 query_ 前綴、loses 拼法為 SDK 原樣
  3. sdk.marketdata.rest_client.stock.intraday.quote()  → 現價 lastPrice（單次快照；即時價請改 WebSocket，不要輪詢）

驗證紀錄：SDK v2.5.0（官網正式版）、官方測試環境、2026-12-03 盤中、以 login() 登入（FUBON_PWD）：1 與 3 實測通過（庫存 8 檔、現值與權重）；
          2 在測試環境仍回「證券報表/表單定義資料不存在」（測試環境資料缺口），成本價與損益欄位留空；欄位名依官方 UnrealizedPnLDetail 文件，未經正式環境實測。
          （先前：SDK v2.3.0、2026-09-09 結果相同。）
"""
import os, sys

def _login():
    """讀環境變數並登入；回傳 (sdk, 登入結果)。"""
    from fubon_neo.sdk import FubonSDK
    ID, API_KEY, PWD, CERT, CERT_PWD = (os.environ.get(k) for k in ("FUBON_ID", "FUBON_API_KEY", "FUBON_PWD", "FUBON_CERT", "FUBON_CERT_PWD"))
    if not all([ID, CERT, CERT_PWD]) or not (API_KEY or PWD):
        sys.exit("請設定環境變數 FUBON_ID / FUBON_CERT / FUBON_CERT_PWD，再加 FUBON_API_KEY（API Key 登入）或 FUBON_PWD（登入密碼；官方測試環境用這個）")
    url = os.environ.get("FUBON_URL")
    sdk = FubonSDK(30, 2, url=url) if url else FubonSDK()
    accounts = sdk.apikey_login(ID, API_KEY, CERT, CERT_PWD) if API_KEY else sdk.login(ID, PWD, CERT, CERT_PWD)   # 有 API Key 優先用 apikey_login
    if not accounts.is_success:
        sys.exit(f"登入失敗：{accounts.message}")
    return sdk, accounts

def _order_type_name(order_type):
    """OrderType.Stock → Stock（列舉或字串都取最後一段）。"""
    return str(order_type).split(".")[-1]

def _new_row(stock_no, order_type, today_qty, tradable_qty, odd_qty):
    """合表的一列；成本價、損益、現價先留空，之後由各資料源補。"""
    return {"stock_no": stock_no, "order_type": order_type,
            "today_qty": today_qty or 0, "tradable_qty": tradable_qty or 0, "odd_qty": odd_qty or 0,
            "cost_price": None, "unrealized": None, "last": None}

def _load_inventories(sdk, account):
    """1. 庫存：以 (代號, 類型) 為 key 建表；零股在 item.odd 子物件另計。"""
    inv = sdk.accounting.inventories(account)
    if not inv.is_success:
        sys.exit(f"庫存查詢失敗：{inv.message}")
    rows = {}
    for i in inv.data or []:
        key = (i.stock_no, _order_type_name(i.order_type))
        rows[key] = _new_row(i.stock_no, key[1], i.today_qty, i.tradable_qty, i.odd.today_qty if i.odd else 0)
    return rows

def _merge_unrealized(sdk, account, rows):
    """2. 未實現損益（成本價在這裡，不在庫存）；查詢失敗時只警告，成本價與損益留空。"""
    pnl = sdk.accounting.unrealized_gains_and_loses(account)
    if not pnl.is_success:
        print(f"⚠️ 未實現損益查詢失敗（{pnl.message}）——成本價與損益欄位留空", flush=True)
        return
    for u in pnl.data or []:
        ot = _order_type_name(u.order_type)
        r = rows.setdefault((u.stock_no, ot), _new_row(u.stock_no, ot, u.today_qty, u.tradable_qty, 0))
        r["cost_price"] = u.cost_price
        r["unrealized"] = (u.unrealized_profit or 0) - (u.unrealized_loss or 0)

def _set_last(rows, symbol, last):
    """同一代號的每一列（現股、融資…）都填同一個現價。"""
    for k, r in rows.items():
        if k[0] == symbol:
            r["last"] = last

def _fill_last_prices(sdk, rows):
    """3. 現價（單次快照）：每個代號查一次；單檔失敗只警告，現價留空。"""
    sdk.init_realtime()
    rest = sdk.marketdata.rest_client.stock
    for s in sorted({k[0] for k in rows}):
        try:
            q = rest.intraday.quote(symbol=s)
            last = q.get("lastPrice") or q.get("closePrice") or q.get("referencePrice")
            _set_last(rows, s, last)
        except Exception as e:
            print(f"⚠️ {s} 現價查詢失敗：{e}", flush=True)

def _fmt(v, w=10):
    """數字靠右、千分位；float 取兩位小數；非數字（None 等）顯示 -。"""
    if isinstance(v, float):
        return f"{v:>{w},.2f}"
    if isinstance(v, int):
        return f"{v:>{w},}"
    return f"{'-':>{w}}"

def _fill_values(rows):
    """現值＝(今日餘額＋零股) × 現價；空手或負餘額、沒有現價的不計。回傳合計現值。"""
    for r in rows.values():
        qty = r["today_qty"] + r["odd_qty"]
        r["value"] = int(qty * r["last"]) if (r["last"] is not None and qty > 0) else None
    return sum(r["value"] for r in rows.values() if r["value"])

def _print_table(rows, total_value):
    """依 (代號, 類型) 排序印表；權重＝各檔現值 ÷ 合計現值。"""
    print(f"{'代號':<8}{'類型':<8}{'今日餘額(股)':>12}{'可交易(股)':>12}{'零股':>8}{'成本價':>10}{'現價':>10}{'現值':>14}{'權重%':>7}{'未實現損益':>12}")
    for k in sorted(rows):
        r = rows[k]
        weight = round(r["value"] / total_value * 100, 1) if (r["value"] and total_value) else None
        print(f"{r['stock_no']:<8}{r['order_type']:<8}{_fmt(r['today_qty'],12)}{_fmt(r['tradable_qty'],12)}{_fmt(r['odd_qty'],8)}"
              f"{_fmt(r['cost_price'])}{_fmt(r['last'])}{_fmt(r['value'],14)}{_fmt(weight,7)}{_fmt(r['unrealized'],12)}")
    print(f"合計現值（依快照現價估算）：{total_value:,}；權重＝各檔現值 ÷ 合計現值（空手或負餘額不計）")

def main():
    sdk, accounts = _login()
    account = next((a for a in accounts.data if a.account_type == "stock"), None)   # 依 account_type 過濾，勿取 data[0]
    if account is None:
        sys.exit("沒有證券帳號")

    rows = _load_inventories(sdk, account)
    _merge_unrealized(sdk, account, rows)
    _fill_last_prices(sdk, rows)
    total_value = _fill_values(rows)
    _print_table(rows, total_value)
    sdk.logout()

if __name__ == "__main__":
    main()
