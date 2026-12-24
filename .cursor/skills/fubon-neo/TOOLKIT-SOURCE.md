# Fubon Neo AI toolkit (Cursor)

This skill is copied from the official **富邦新一代 API AI 輔助工具包**.

| Item | Value |
| --- | --- |
| Download | https://www.fbs.com.tw/TradeAPI_SDK/sample_code/fubon-neo-plugin.zip |
| Doc page | https://www.fbs.com.tw/TradeAPI/docs/welcome/build-with-llm |
| Knowledge base version | 1.0.0 (2026-12-09) |
| SDK baseline | fubon-neo / FubonNeo **v2.5.0** |
| Installed for | **Cursor** (project skill at `.cursor/skills/fubon-neo/`) |

Official README targets Claude Code (plugin) and Codex CLI (copy to `~/.agents/skills/`).  
In this repo, use the project skill only; do not assume Claude/Codex plugins are loaded.

**Update:** download a newer zip, replace `skills/fubon-neo` in the zip into this folder, refresh this table from `CHANGELOG.md`, and re-ask the agent: 「你的知識涵蓋到哪一版 fubon-neo SDK？」

**Runtime SDK (separate):** OwlTrader uses `FubonNeo` NuGet from `packages/nuget/` — see `packages/nuget/README.md`. The AI skill does not replace the SDK.