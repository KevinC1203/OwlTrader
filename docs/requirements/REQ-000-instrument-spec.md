# REQ-000 商品規格

狀態：**Approved v1.0**

## 1. 原則
新增或修改商品只改設定資料，不改程式。程式中不得出現以商品代號分支的邏輯。

## 2. 欄位
| 欄位 | 說明 |
|---|---|
| ProductCode | 內部商品代號 |
| BrokerSymbols | 下單、回報、行情、部位各自的代號對照（**唯一權威來源**；REQ-003 對帳映射） |
| Multiplier / Currency | 契約乘數、幣別 |
| TickTable | 價格級距與最小升降單位（支援多級距） |
| Sessions | 各時段起訖；可無夜盤 |
| MaxOrderQty | 依價格類型、時段 |
| PriceLimits | 當日漲跌停價，每日由資料來源更新 |
| Contracts | 到期代碼、最後交易日、當日收盤時間 |
| RolloverRule | 換月條件（REQ-006）：`TradingDaysBeforeExpiry(N)` 或 `VolumeCrossover`（參數於 spec） |
| Fees / TaxRate | 手續費、期交稅 |
| EffectiveDate | 規格生效日 |

## 3. 規則
- 缺必要欄位的商品不得交易；不套用其他商品的值。
- 規格需版本化；回測使用當時有效的版本。
- 盤中不熱更新；漲跌停價例外。
- 乘數或規格調整的契約（如股票期貨因權息調整）視為獨立規格。
## 3.1 內建檔與人工維護
- 內建 `docs/config/instruments.taifex.json` 為初版，之後人工維護，不由程式自動覆寫。
- 每次修改更新 version 與 effectiveDate，舊版保留（版本控制）。
- 實盤僅允許商品與契約皆 verified = true；人工核對後才可改為 true。
- contractCalendar 為各商品共用的月契約；商品有不同到期日時另行覆寫。
- 初版到期日依第三個星期三推算，未核對假日行事曆。
- 漲跌停價每日取得，referencePct 僅供參考。
- 啟動時驗證格式，錯誤即拒絕載入。

## 4. 驗收標準
| AC | 情境 | 預期 |
|---|---|---|
| 01 | 只在設定檔新增商品 | 不改程式即可下單與回測 |
| 02 | 商品不在設定檔 | Denied |
| 03 | 缺 Multiplier | 拒絕載入該商品 |
| 04 | 級距：<100 跳 0.1、≥100 跳 0.5；價 100.1 | Denied |
| 05 | 乘數 2000，買 1@100、賣 1@101 | 已實現 +2,000 |
| 06 | 無夜盤商品送夜盤單 | Denied |
| 07 | verified = false 的商品送實盤單 | Denied |
| 08 | 人工修改後 JSON 格式錯誤 | 拒絕啟動並指出欄位 |
