# ADR-010 資料完整性與 Crash / Fail-closed 政策
狀態：Accepted（已接受）  
核准：專案負責人 · 2025-12-12

## 背景
回測與 Golden 測試依賴可驗證的資料目錄；Live 依賴不變量與可預期之故障恢復。Nautilus 強調 **data integrity** 與 **crash-only** 恢復哲學（重啟走同一套恢復路徑）。

## 決定

### A. DataValidation gate
- 回測執行前、資料 catalog 匯入／更新後，須通過 `QuantTrading.DataValidation`（或同等模組）檢查（REQ-010 §6、`docs/ARCHITECTURE.md` DataValidation 規劃）。
- **錯誤**級別：拒絕執行回測或發布該 catalog 版本。**警告**級別：可設定為阻擋或僅記錄。
- REQ-010 Golden fixture 須來自已通過驗證的資料快照；正式 expected 產出建立在同一 gate 之上。

### B. Crash-only 與停機（C# 桌面 MVP）
- **不變量違反**（例如部位與成交不一致且無法自動修復、核心 handler 未處理例外）：記錄診斷後**終止程序**；不採「僅平倉模式」作 MVP 預設（若未來需要須新 ADR）。
- **正常關機**：`StopAsync` → 排空 ingress（ADR-002）→ flush journal（ADR-006）→ 關閉 adapter。
- **重啟**：一律 journal replay + ADR-008 startup reconciliation；不採 Nautilus release 之 abort-on-panic，但採相同**恢復哲學**（不重複猜測外部副作用）。
- **RPO/RTO**：由營運設定與 journal 刷盤策略決定；文件化於部署檢查清單，不在程式硬編碼。

## 未採用方案
略過資料驗證直接跑 Golden。不變量違反後繼續送單。僅依賴程序內 try/catch 而不終止。

## 代價與重新檢討條件
驗證增加前置時間。終止程序造成短暫停機；需監控與自動重啟由營運層負責。

## 關聯
- 相關 ADR：[ADR-006](ADR-006-persistence-recovery.md)、[ADR-008](ADR-008-execution-reconciliation.md)
- 相關 REQ：[REQ-010](../requirements/REQ-010-golden-tests-and-fixtures.md)
- Nautilus 對照：data integrity checks、crash-only recovery narrative