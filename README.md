# OwlTrader

QuantTrading specification and agent guidance for a Taiwan futures trading engine (C#/.NET).

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (any **8.0.x** at or above the minimum in [`global.json`](global.json); `rollForward: latestFeature` picks the highest installed 8.0 SDK).
- Windows desktop UI: SDK workload includes `net8.0-windows` (WPF).
- **Charts host (optional):** Node.js and `npm` are only required when you change the WebView2 frontend under `src/QuantTrading.Desktop/charts-host/`. Prebuilt `charts-host/dist` is committed; `dotnet build`, `dotnet run`, and `dotnet publish` for Desktop work without Node.js on `PATH`.

If Visual Studio reports that it cannot resolve the SDK in `global.json`, install or update the .NET 8 SDK, then run `dotnet --list-sdks` and confirm a `8.0.xxx` entry exists.

- **[AGENTS.md](AGENTS.md)** — start here for AI-assisted development
- **[docs/STRATEGY_AUTHORING_GUIDE.md](docs/STRATEGY_AUTHORING_GUIDE.md)** — 策略撰寫 API 完整列表、Roslyn 腳本規範與 **AI 生成策略 Prompt**（繁中）
- **[docs/](docs/)** — architecture specs, requirements (REQ-*), ADRs, TAIFEX instrument config
- **`.cursor/skills/`** — project Cursor Agent Skills