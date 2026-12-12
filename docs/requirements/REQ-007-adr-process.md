# REQ-007 架構決策紀錄（ADR）制度

狀態：Approved v1.0（2025-12-12）

## 1. 範圍

建立並維護 `docs/decisions/` 下的 ADR：索引、範本、狀態生命週期，以及與 `AGENTS.md`、架構規格的分工。

## 2. 需求

- 所有架構級決策須有可追溯 ADR 或明確引用既有 ADR（`docs/ARCHITECTURE.md` §13 決策索引）。
- ADR-001～010 為目前 **Accepted** 決策集（2025-12-12）；變更須依 README 生命週期新增 ADR，不得改寫 Accepted「決定」內文。
- 新增決策須使用範本並更新索引（`docs/decisions/README.md`）。

## 3. 驗收標準

見 `docs/decisions/README.md` 一節 **驗收標準（REQ-007）** AC-01～AC-05。

## 4. 實作產物（文件，非程式）

| 產物 | 路徑 |
| --- | --- |
| ADR 索引與流程 | `docs/decisions/README.md` |
| ADR 範本 | `docs/decisions/ADR-TEMPLATE.md` |
| ADR 本文 | `docs/decisions/ADR-*.md` |
| Accept 後工程 Epic | `docs/implementation/EPIC-post-adr-accept.md` |