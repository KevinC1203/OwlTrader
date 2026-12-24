# 語言能力 × 版本門檻矩陣

## 語言能力對照（截至 v2.5.0 官網正式版，2026-12-04 查核）

> **支援的商品範圍**：國內證券（上市、上櫃、興櫃）與國內期貨選擇權。官方文件沒有複委託（海外股票）的帳務查詢與下單功能；有這個需求請向富邦官方管道提出。

| 功能 | Python | Node.js | C# | Go | C++ |
|------|:------:|:-------:|:--:|:--:|:---:|
| 證券交易（下單/改單/刪單） | ✅ | ✅ | ✅ | ✅ | ✅ |
| 證券批次委託（每批 ≤30 筆） | ✅ | ✅ | ✅ | ✅ | ✅ |
| 證券帳務查詢 | ✅ | ✅ | ✅ | ✅ | ✅ |
| 圈存（圈款/圈券，v2.2.9+） | ✅ | ✅ | ✅ | ✅ | ✅ |
| 條件單（停損停利/移動鎖利/分時分量） | ✅ | ✅ | ✅ | ✅ | ✅ |
| 期貨期權交易（含批次委託、複式單） | ✅ | ✅ | ✅ | ❌ | ❌ |
| 條件單（期貨期權） | ✅ | ✅ | ✅ | ❌ | ❌ |
| 行情訂閱（WebSocket） | ✅ | ✅ | ✅ | ❌ | ❌ |
| 行情查詢（REST API） | ✅ | ✅ | ✅ | ❌ | ❌ |

→ Go / C++ 僅支援**證券交易帳務及條件單**（官方「安裝與版本相容性」頁）。期貨期權與行情請改用 Python / Node.js / C#。
→ 圈存屬**證券帳務**範圍，因此 Go / C++ 也在支援範圍內（不受上述限制）。

> 說明：Go / C++ 未在語言層提供 MarketData client，因此不支援行情訂閱；期貨期權未在官方支援範圍，實際支援範圍以富邦官方公告為準。

## 環境最低版本

| 語言 | 最低版本 | 支援 OS | 安裝包 |
|------|---------|---------|--------|
| Python | 3.8 ~ 3.13（官網下載頁所列；v2.0.1 起停支援 3.7） | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | `pip install fubon-neo`（PyPI）或官網 `.whl` |
| Node.js | 16+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | `.tgz`（本地依賴） |
| C# | .NET Standard 2.0（建議 .NET Core 3.1+ 或 .NET Framework 4.7.2+） | Windows（x86、x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | `.nupkg` |
| C++ | C++20+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（x86-64） | SDK 檔案 |
| Go | 1.21+ | Windows（x86-64）／macOS（Arm64、x86-64）／Linux（Arm64、x86-64） | SDK 檔案 |

> **Android／iOS 手機不在支援平台內**：官方支援的作業系統是 Windows、macOS、Linux。Linux Arm64 的 Python 安裝包是 `manylinux_2_17_aarch64` 版本。在手機上另外跑一套 Linux 環境的作法沒有經過驗證，官方文件也沒有涵蓋；手機的省電機制可能暫停背景程式、網路切換也可能斷線，不建議用手機常駐執行自動下單程式。目前也沒有 Java／Kotlin 版 SDK。要在 ARM 小主機常駐執行，可以改用樹莓派等 Linux Arm64 主機或雲端主機。

## 版本 × 功能門檻

| 功能 / 變更 | 最低版本 | 備註 |
|------------|---------|------|
| 期貨／選擇權歷史日行情 `futopt.historical.daily` | **v2.5.0** | 某交易日的全部合約（期貨各月份與價差、選擇權各履約價買賣權），可用 `contractMonth` 只取單一月份；日盤與夜盤；屬行情 REST，Go / C++ 不支援。見 `api-quick-reference.md`「期貨／選擇權歷史日行情」 |
| 期貨歷史 K 線支援選擇權 | **v2.5.0** | `futopt.historical.candles` 多帶 `strikePrice`＋`callPut`（要一起帶）；選擇權不支援連續合約，須帶具體 `contractMonth` |
| 期貨帳務與期權批次列表「查無資料」的回傳 | **v2.5.0** | `query_single_position`、`close_position_record`、期權 `batch_order_lists` 查無資料改回 `is_success=True`＋空清單（原本回失敗＋「查無任何資料」）。**用 `is_success` 判斷有沒有資料的程式要改成判斷 `data` 是否為空** |
| 期貨歷史 K 線 `futopt.historical.candles` | **v2.4.0** | 日／週／月與分 K（1／5／10／15／30／60，無 3）、日盤與夜盤（`session='afterhours'`）、連續合約 `1!`～`3!`；以 `product`＋`contractMonth` 查詢；選擇權自 v2.5.0 起支援、價差尚未提供；舊版呼叫回 403；屬行情 REST，Go / C++ 不支援 |
| 期貨 `intraday.ticker`／`tickers` 漲跌停價欄位 | **v2.4.0** | `referencePrice`／`limitUpPrice`／`limitDownPrice`；分階漲跌幅商品另有 `priceLimitLevels`、`limitUpLevel`／`limitDownLevel` |
| Linux Arm64（aarch64）安裝包 | — | v2.5.0 官網下載頁提供 Python `manylinux_2_17_aarch64` wheel（PyPI 也有，`pip install fubon-neo` 會自動挑）；官方相容性表 Python、Node.js、C#、Go 列 Linux Arm64（C++ 只列 Linux x86-64）。ARM 主機（樹莓派、AWS Graviton、Apple Silicon 上的 Linux VM／Docker）請裝官網最新正式版 |
| 盤後籌碼三端點（三大法人買賣超／集保戶股權分散／董監持股） | **v2.4.0** | `ownership.institutional_trades`／`tdcc_distribution`／`director_holdings`；屬行情 REST，Go / C++ 不支援。見 `api-quick-reference.md`「持股結構」 |
| 圈存（圈款／圈券共 4 支） | **v2.2.9** | `sdk.stock` 底下；五語言皆有。另需完成電子集保相關約定簽署、API 金鑰勾選「證券業務」權限。見 `reserve-transfer.md` |
| ETF 持股資料 `ownership.etf_holdings` | **v2.2.9** | ETF 每日成分股清單（持股數／權重／變動） |
| 期貨期權進階行情欄位 | **v2.2.9** | `books` 的 `derivedBid`／`derivedAsk`（衍生一檔）與 `isTrial`、`aggregates` 的 `lastTrial` |
| 期貨價差契約查詢 | **v2.2.9** | `intraday.tickers(..., isSpread=True)`；不帶此參數時清單預設排除價差契約 |
| 期貨試撮成交明細查詢 | **v2.2.9** | `intraday.trades(..., isTrial=True)`，與正式成交為獨立查詢模式 |
| 期貨連續月別名（`TXF1!` 等） | **v2.2.9** | 第 1～3 近月別名；REST 每次呼叫重新解析，WebSocket 只在訂閱當下解析、跨結算日不會自動換月；不出現在 products／tickers 清單回應中 |
| API Key 登入 | **v2.2.7** | 之前版本只能用帳號密碼＋憑證登入；API Key 取代的是登入密碼，登入仍需憑證。**C++ 的 `apikey_login` 需 v2.5.0 以上**（官方 C++ API Key 登入頁） |
| 網頁憑證匯出登入 | **v2.2.8** | 從富邦網頁匯出檔案後可用於 API 登入 |
| 股務事件 `corporate_actions`（資本變動／除權息／申請上市櫃公司） | **v2.2.8** | `capital_changes`／`dividends`／`listing_applicants`；屬行情 REST，Go / C++ 不支援。見 `api-quick-reference.md`「公司事件」 |
| 還原股價 `historical.candles` 的 `adjusted` | **v2.2.8** | 帶字串 `"true"`；只對日／週／月 K 生效。見 `api-quick-reference.md`「歷史（historical）」 |
| user_def 欄位規則檢核（證券委託單） | v2.2.4（**v2.2.8 規則更新**） | v2.2.4～v2.2.7：可用 ASCII 33–126 範圍字元（含 `-`、`_` 等符號）、最多 10 字元；**v2.2.8 起：僅可用大小寫英文字母及 0-9**、最多 10 字元。超長會截斷（事件代碼 `400`）、字元不合規會清空（事件代碼 `401`），但**委託仍照常送出**；從 v2.2.8 以前升上來，含 `-`、`_` 等符號的 user_def 會變空，靠 user_def 對帳的程式要一起改 |
| TPSL trigger 參數 | v2.2.0 | trigger 可設成交價/最佳買價/最佳賣價，default = 成交價。C# 預設值要傳 `null` |
| 行情 API Exception 處理 | **v2.2.4** | Python 行情 Web API 的例外情況改用 Exception 回報（官方版本注意事項）；`FugleAPIError` 從 `fubon_neo.fugle_marketdata.rest.base_rest` 匯入 |
| 行情 `FugleAPIError` 改由 `fubon_neo.sdk` 匯入 | **v2.2.6** | 官方範例：2.2.6 及以後版本可直接 `from fubon_neo.sdk import FugleAPIError`；技術指標也是 2.2.6 新增。股務事件（資本變動、除權息等）是 v2.2.8 才新增的 API，見上方「股務事件」列 |
| 條件單功能（不支援期貨夜盤） | v2.2.0 | a. 分時分量 / b. 移動鎖利 / c. 時間觸發 三類條件單期貨夜盤都不支援 |
| Python 3.7 停止支援 | v2.0.1 | Python 3.7 用戶必須留在 v1.x |
| Python 支援版本 | — | 官網下載頁列 3.8～3.13；不在清單內的版本以官網下載頁的最新說明為準（PyPI 的套件資訊標示 3.7 以上可安裝，但 3.7 不在支援清單內） |

## 版本確認指令

幫用戶確認 SDK 版本：

### Python
```python
import fubon_neo
print(fubon_neo.__version__)
```

### Node.js
```bash
npm list fubon-neo
# 或從 package.json 查
```

### C#
```bash
# 看 .nupkg 檔名 FubonNeo.<version>.nupkg
# 或看專案檔（.csproj）裡 FubonNeo 的 PackageReference Version
```

> 升級的**實際做法**（安裝來源、各語言步驟、升版檢查清單、回滾）見 `upgrade-guide.md`。

## 建議用戶升級的時機

- 想改用 API Key 登入（取代登入密碼，仍需憑證） → **升 v2.2.7+**（C++ 需 **v2.5.0+**）
- 想把 Python 行情 REST API 的錯誤處理改成 Exception（`try/except FugleAPIError`）→ 升 v2.2.4+；v2.2.6+ 可直接 `from fubon_neo.sdk import FugleAPIError`（升版後行情那段的舊寫法要改成 `try/except`，見 `upgrade-guide.md`；官方版本說明的 Exception 改動只涉及行情 Web API，交易端的登入、下單、帳務、條件單在 v2.5.0 官方文件仍回結果物件）
- 要用網頁申請並匯出的憑證登入（官方：Windows／macOS／Linux 皆可，macOS、Linux 使用者請用此方式） → 升 v2.2.8+
- 要查除權息、資本變動，或用還原股價（`adjusted`）算含息報酬 → 升 v2.2.8+
- 要對處置股／全額交割股做圈款圈券 → **升 v2.2.9+**
- 要抓 ETF 成分股、期貨價差契約或盤前試撮資料 → **升 v2.2.9+**
- 要抓三大法人買賣超、集保戶股權分散或董監持股 → **升 v2.4.0+**
- 要抓期貨歷史 K 線（含夜盤、連續月）或期貨漲跌停價 → **升 v2.4.0+**
- 要查期貨／選擇權某一天全部合約的日行情（收盤、結算價、未平倉），或選擇權的歷史 K 線 → **升 v2.5.0+**
- 要在 Linux ARM64（aarch64）主機上跑 → Python 直接 `pip install fubon-neo`（pip 會自動挑 aarch64 安裝包）；其他語言從官網下載頁取 Linux Arm64 安裝包（v2.5.0 有提供）
- 還在 v1.x → 建議直接升到官網最新正式版（本知識基準為 v2.5.0），錯誤處理等跨版本改寫點見 `upgrade-guide.md`「升版檢查清單」

> 期貨歷史 K 線在 v2.4.0 之前呼叫回 `403 Forbidden`；v2.4.0 正式上線後可用（2026-10-02 實測）。用戶回報 403 → 先確認版本。詳見 `api-quick-reference.md`「期貨歷史 K 線」。
