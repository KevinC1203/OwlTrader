# REQ-010 固定歷史行情與 Golden Test

狀態：Approved v0.1（已核准 2026-12-12 Asia/Taipei；得據以實作）

## 1. 範圍

- 版控**固定**歷史行情與設定 manifest，供資料驗證、回測確定性與回歸（Golden）使用。
- Golden Test：相同輸入下，引擎產出與**核准的黃金輸出**一致（或與 hash 一致）。

## 2. 目錄結構（目標）

```text
tests/fixtures/golden/
├── README.md
├── manifest.json          # 版本、hash、對應 REQ-010 AC
├── instruments.snapshot.json
├── bars/
│   └── TX_202401_1m.sample.csv
├── transcripts/
│   └── order_lifecycle_ac01_ac03.json   # 日後：事件轉錄
└── expected/
    └── backtest_tx_ema_v1.snapshot.json # 日後：核准的 golden 輸出
```

- 檔案小型、可讀；**不得**提交未授權之實盤或券商真實帳號資料。
- 初版 `bars/*.csv` 為**合成**樣本，僅用於管線與 schema；正式 golden 須在 REQ-000／REQ-005 核准後以更完整 fixture 替換。

## 3. Manifest（`manifest.json`）必填欄位

| 欄位 | 說明 |
| --- | --- |
| `fixtureVersion` | 語意化版本，變更 fixture 必遞增 |
| `schemaVersion` | Bar／transcript schema 版 |
| `instrumentMetadataVersion` | 對應商品規格檔 version |
| `barTimestampConvention` | `open` 或 `close`（未定義則不得標 Completed） |
| `files` | 路徑 + SHA-256 |
| `goldenExpected` | 預期輸出檔路徑與 hash（可選直到首個 golden 核准） |

## 4. Bar CSV 最低欄位（樣本）

`InstrumentId`（或 product+expiry）、`Open`、`High`、`Low`、`Close`、`Volume`、`StartTimestampUtc`（或文件鎖定之時間欄）。時間戳慣例與 REQ-001／DOMAIN_MODEL 一致前，測試標記 **Incomplete**。

## 5. Golden Test 類型

| GoldenId | 輸入 | 比對對象 | 目的 |
| --- | --- | --- | --- |
| GLD-DATA-01 | `bars/*.csv` + manifest | 匯入報告（列數、拒絕列、hash） | 資料管線 |
| GLD-DATA-02 | 故意缺棒／重複棒 | DataValidation 錯誤碼 | REQ-010 §6 |
| GLD-BT-01 | 固定 bar + 固定策略參數 | `expected/*.snapshot.json` 或整檔 hash | 回測確定性 |
| GLD-ORD-01 | order transcript | 委託終態與 INV-ORD-* | 與 REQ-008 聯動 |

## 6. 資料品質檢查（匯入／回測前）

與 `ARCHITECTURE.md` §4.16 **DataValidation** 對齊，fixture 須能觸發或通過：

- 重複 K 線
- 缺漏 K 線
- 時間順序錯誤
- 價格為零或異常跳動
- 成交量異常
- 契約到期日錯誤
- 換月資料錯置

## 7. 驗收標準

| AC | 情境 | 預期 |
| --- | --- | --- |
| 01 | `tests/fixtures/golden/` 存在 | 含 `README.md`、`manifest.json`、至少一個 bar 樣本 |
| 02 | `manifest.json` | `files` 內 hash 與實際檔案一致 |
| 03 | `GLD-DATA-01` | 測試名 `REQ010_GLD_DATA_01_...`；匯入結果與 manifest 宣告一致 |
| 04 | `GLD-BT-01` | 連續兩次 run 產出相同 hash；與 `expected/` 一致（核准後） |
| 05 | 變更 bar 或模型未更新 expected | Golden 測試失敗；**不得**改 expected 躲過（見 `AGENTS.md`） |
| 06 | CI | Golden 與 invariant 測試在 `dotnet test` 中執行（專案就緒後） |

## 8. 核准後仍待確認（實作邊界）

- K 線時間戳慣例（open vs close）。
- 首個正式 golden 回測範圍（商品、期間、策略參數）。
- Golden snapshot 含哪些欄位（PnL 四捨五入、序列化格式）。