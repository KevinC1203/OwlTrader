# OwlTrader 策略撰寫手冊與 AI 生成規範

本文件描述 **OwlTrader / QuantTrading** 目前實作中、可供 Roslyn 腳本與內建策略使用的 **公開／保護 API**。所有簽名均對應 `src/QuantTrading.Strategy/` 原始碼；**請勿使用本文件未列出的方法或型別**。

適用對象：人工撰寫 C# 策略、圖表 UI「策略撰寫」、以及將本文件餵給 LLM 自動產生策略。

---

## 1. 快速上手

### 1.1 極簡均線交叉（約 15 行）

不需手動 `using`（Roslyn 會自動附加 `global using`）。可省略 `[Strategy]`（見 §2.2）。

```csharp
public sealed class EmaCrossMinimal : StrategyBase
{
    [Param] public int Fast { get; set; } = 9;
    [Param] public int Slow { get; set; } = 26;
    [Param] public int OrderQty { get; set; } = 1;

    public override int MaxBarsBack => Slow + 5;

    protected override void OnBarUpdate()
    {
        if (Data1.Count < Slow + 2) return;
        var fast = EMA(Close, Fast);
        var slow = EMA(Close, Slow);
        if (CrossOver(fast, slow)) { Buy(OrderQty); ExitShort(); }
        else if (CrossUnder(fast, slow)) { SellShort(OrderQty); ExitLong(); }
    }
}
```

### 1.2 台指期趨勢 ATR 停損／停利（精簡版）

與倉庫內 `strategies/TxTrendAtrStrategy.cs` 同源邏輯；保留策略 ID 與七個參數名稱以相容既有設定。

```csharp
[Strategy("tx-trend-atr", "台指期趨勢 ATR 停損停利", "EMA 交叉進場，ATR 停損停利與持有 K 數出場。")]
public sealed class TxTrendAtrStrategy : StrategyBase
{
    [Param("快 EMA 週期")] public int FastEmaLength { get; set; } = 9;
    [Param("慢 EMA 週期")] public int SlowEmaLength { get; set; } = 26;
    [Param("ATR 週期")] public int AtrLength { get; set; } = 14;
    [Param("停損 ATR 倍數")] public double StopLossAtr { get; set; } = 1.5;
    [Param("停利 ATR 倍數")] public double TakeProfitAtr { get; set; } = 3.0;
    [Param("最大持有 K 數")] public int MaxHoldBars { get; set; } = 48;
    [Param("下單口數")] public int OrderQty { get; set; } = 1;

    public override int MaxBarsBack =>
        System.Math.Max(System.Math.Max(FastEmaLength, SlowEmaLength), AtrLength) + 5;

    protected override void OnBarUpdate()
    {
        if (FastEmaLength >= SlowEmaLength || Data1.Count < System.Math.Max(SlowEmaLength, AtrLength) + 2) return;
        var fast = EMA(Close, FastEmaLength);
        var slow = EMA(Close, SlowEmaLength);
        var atr = ATR(AtrLength);
        if (atr > 0) { SetStopLoss(StopLossAtr * atr); SetProfitTarget(TakeProfitAtr * atr); }
        if (MarketPosition != 0)
        {
            if (BarsSinceEntry >= MaxHoldBars) { ExitAll("time-exit"); return; }
            if (MarketPosition > 0 && CrossUnder(fast, slow)) SellShort(OrderQty, "reversal");
            else if (MarketPosition < 0 && CrossOver(fast, slow)) Buy(OrderQty, "reversal");
            return;
        }
        if (atr <= 0) return;
        if (CrossOver(fast, slow)) Buy(OrderQty);
        else if (CrossUnder(fast, slow)) SellShort(OrderQty);
    }
}
```

---

## 2. 檔案與編譯規範（Roslyn 熱載入）

### 2.1 放置位置與 UI

| 項目 | 說明 |
| --- | --- |
| 預設目錄 | 應用程式 **Repo 根目錄** 下的 `strategies/`（`ChartLoopbackHost` 以 `{RepoRoot}/strategies` 建立 `RoslynStrategyLoader`） |
| 檔案規則 | 僅編譯該目錄**頂層**的 `*.cs`（`SearchOption.TopDirectoryOnly`），一檔可含一個或多個 `StrategyBase` 子類別 |
| 圖表 UI | 「策略撰寫」：新增、範本、匯入 `.cs`、編譯驗證、儲存並熱載入；API 路徑 `/api/chart/strategies/scripts` |
| 內建策略 | 組件內建類別（如 `QuantTrading.Strategy.BuiltIn.SmaCrossStrategy`）與腳本並存於目錄時，腳本 ID 重複則略過重複項 |

### 2.2 自動 `global using`（`RoslynStrategyLoader`）

編譯時**一律**附加獨立語法樹（不影響你檔案中的行號），內容為：

```csharp
global using System;
global using QuantTrading.Strategy;
```

因此策略檔**可不寫** `using QuantTrading.Strategy;`。使用者檔內仍可自行撰寫明確 `using`，與 `global using` 不衝突。

### 2.3 `[Strategy]` 屬性（可選）

```csharp
[Strategy(string id, string displayName, string description = "")]
```

| 情況 | 策略 ID（目錄／最佳化用） | 顯示名稱 |
| --- | --- | --- |
| 有 `[Strategy("tx-trend-atr", ...)]` | 屬性中的 `id` | 屬性中的 `displayName` |
| 省略 `[Strategy]` | `StrategyBase.ResolveStrategyId(型別)`：類名去尾綴 `Strategy` 後轉 **kebab-case**（例：`EmaCrossMinimal` → `ema-cross-minimal`） | 類別名稱 |

靜態輔助（供工具／測試，非策略內必用）：

- `public static string ResolveStrategyId(Type strategyType)`
- `public static string ResolveStrategyDisplayName(Type strategyType)`

### 2.4 編譯結果

- 成功：回傳 `LoadedStrategyType`（`StrategyId`、`DisplayName`、`Description`、`ClrType`、`SourceFile`）。
- 失敗：回傳 `RoslynCompileDiagnostic`（`FileName`、`Line`、`Column`、`Message`、`Severity`）；**重複診斷會去重**；`.__globals__.cs` 上的診斷不顯示給使用者。

---

## 3. 參數宣告規範

### 3.1 建議：`[Param]`（新策略）

```csharp
[Param] public int Fast { get; set; } = 9;
[Param("快 EMA 週期")] public int FastEmaLength { get; set; } = 9;
```

| 欄位 | 規則 |
| --- | --- |
| **參數名稱（Name）** | C# 屬性名稱（例：`FastEmaLength`） |
| **顯示名稱（DisplayName）** | `[Param("中文名稱")]`；省略時等同屬性名稱 |
| **預設值（Default）** | 屬性初始設定 `= 9`；由 `StrategyParameterDiscovery` 在**新建實例**上讀取 |
| **最佳化 Min／Max／Step** | **禁止寫在策略 `.cs` 內**；僅在圖表 UI「策略最佳化」表格設定（起始／結束／步進） |

支援型別：`int`、`double`、`decimal`、`bool`、`string`（與 `StrategyParameterDiscovery` 一致）。

### 3.2 相容：`[Parameter]`（舊腳本／內建）

```csharp
[Parameter("FastLength", "Fast length", Default = 10, Min = 2, Max = 500)]
public int FastLength { get; set; } = 10;
```

仍可選擇性在屬性上設定 `Min`、`Max`、`Step`；UI 會帶入這些邊界。**新撰寫腳本請改用 `[Param]`，最佳化範圍一律在 UI 設定。**

---

## 4. 序列與多商品 K 線 API

### 4.1 `StrategyBase` — Data1 價格序列（僅主商品）

| 成員 | 型別 | 說明 |
| --- | --- | --- |
| `Close` | `PriceSeries` | 等同 `Data1` 收盤價序列 |
| `Open` | `PriceSeries` | 開盤 |
| `High` | `PriceSeries` | 最高 |
| `Low` | `PriceSeries` | 最低 |
| `Volume` | `PriceSeries` | 成交量 |

### 4.2 `PriceSeries` / `IndicatorSeries`

```csharp
public interface ISeries<out T> { T this[int barsAgo] { get; } }

public readonly struct PriceSeries : ISeries<double>
{
    public double this[int barsAgo] { get; }
    public static implicit operator double(PriceSeries series); // 等同 series[0]
}

public readonly struct IndicatorSeries : ISeries<double>
{
    public double this[int barsAgo] { get; }
    public static implicit operator double(IndicatorSeries series); // 等同 series[0]
}
```

| 用法 | 說明 |
| --- | --- |
| `Close[0]` | 當根 K 收盤（`double`） |
| `Close[1]` | 前一根 |
| `if (Close > Open)` | 隱式轉型為 `[0]`，可與 `double` 比較 |
| `EMA(Close, 10)` | 回傳 `IndicatorSeries`，可 `fast[0]`、`CrossOver(fast, slow)` |

### 4.3 `BarSeries`（`Data1` / `Data2` / `Data3` / `Data(n)`）

| 成員 | 型別 | 說明 |
| --- | --- | --- |
| `CurrentBar` | `int` | 目前 K 在序列中的索引（0-based） |
| `Count` | `int` | 至目前棒為止可用棒數（含當前） |
| `Close(int barsAgo)` | `decimal` | 收盤；`barsAgo == 0` 為當前 |
| `Open(int barsAgo)` | `decimal` | 開盤 |
| `High(int barsAgo)` | `decimal` | 最高 |
| `Low(int barsAgo)` | `decimal` | 最低 |
| `Volume(int barsAgo)` | `decimal` | 成交量 |
| `Time(int barsAgo)` | `DateTimeOffset` | K 線結束時間 |
| `CloseSeries` | `PriceSeries` | 與 `Close` 同概念，綁定此 `BarSeries` |
| `OpenSeries` | `PriceSeries` | |
| `HighSeries` | `PriceSeries` | |
| `LowSeries` | `PriceSeries` | |
| `VolumeSeries` | `PriceSeries` | |

`StrategyBase` 存取：

```csharp
public BarSeries Data1 { get; }
public BarSeries Data2 { get; }
public BarSeries Data3 { get; }
public BarSeries Data(int oneBasedIndex);  // 1 = 主商品，2/3 = 參考序列
```

參考序列在回測／圖表對齊時，僅能取**不晚於** `Data1` 當前結束時間的 K 線（無 lookahead）。

### 4.4 暖機（`MaxBarsBack`）

- 屬性：`public virtual int MaxBarsBack { get; set; }`（預設 `50`）。
- 引擎在 `Data1.Count < MaxBarsBack`（及各已載入參考序列）時**不呼叫** `OnBarUpdate()`。
- 指標另需足夠棒數：實務上請在 `OnBarUpdate()` 內再檢查，例如 `Data1.Count < Slow + 2`，或 `ATR` 需 `Count >= length + 1` 才非 0。

---

## 5. 內建指標與輔助函數

策略內請呼叫 **`StrategyBase` 的 `protected` 方法**（底層由 `StrategyIndicators` 實作）。

### 5.1 `StrategyBase` — 指標多載

| 方法 | 簽名 | 回傳 | 說明 |
| --- | --- | --- | --- |
| SMA | `protected double SMA(Func<int, decimal> series, int length)` | `double` | `series(0)` 為當前棒 |
| SMA | `protected double SMA(BarSeries series, int length)` | `double` | 使用 `series.Close` 委託 |
| SMA | `protected IndicatorSeries SMA(PriceSeries series, int length)` | `IndicatorSeries` | 序列版，支援 `[barsAgo]` |
| EMA | `protected double EMA(Func<int, decimal> series, int length)` | `double` | |
| EMA | `protected double EMA(BarSeries series, int length)` | `double` | |
| EMA | `protected IndicatorSeries EMA(PriceSeries series, int length)` | `IndicatorSeries` | |
| ATR | `protected double ATR(BarSeries data, int length)` | `double` | 資料不足時 `StrategyIndicators.ATR` 回傳 `0` |
| ATR | `protected double ATR(int length)` | `double` | 預設 `Data1` |
| ATR | `protected IndicatorSeries ATRSeries(int length)` | `IndicatorSeries` | 歷史偏移用 `ATRAt` |
| Highest | `protected double Highest(Func<int, decimal> series, int length)` | `double` | |
| Highest | `protected IndicatorSeries Highest(PriceSeries series, int length)` | `IndicatorSeries` | |
| Lowest | `protected double Lowest(Func<int, decimal> series, int length)` | `double` | |
| Lowest | `protected IndicatorSeries Lowest(PriceSeries series, int length)` | `IndicatorSeries` | |
| CrossOver | `protected bool CrossOver(double a, double b, double aPrevious, double bPrevious)` | `bool` | 前一根 `a≤b` 且當前 `a>b` |
| CrossUnder | `protected bool CrossUnder(double a, double b, double aPrevious, double bPrevious)` | `bool` | 前一根 `a≥b` 且當前 `a<b` |
| CrossOver | `protected bool CrossOver(ISeries<double> a, ISeries<double> b)` | `bool` | 比較 `[0]` 與 `[1]` |
| CrossUnder | `protected bool CrossUnder(ISeries<double> a, ISeries<double> b)` | `bool` | 同上 |
| RSI | `protected double RSI(int period)` | `double` | Wilder 平滑；預設 `Close` |
| RSI | `protected double RSI(PriceSeries series, int period)` | `double` | 自訂來源 |
| RSI | `protected IndicatorSeries RSISeries(int period)` / `RSISeries(PriceSeries, int)` | `IndicatorSeries` | |
| MACD | `protected MacdValue MACD(int fast=12, int slow=26, int signal=9)` | `MacdValue` | 含 `Macd`／`Signal`／`Histogram` |
| MACD | `protected IndicatorSeries MacdLine(...)` / `MacdSignal(...)` / `MacdHist(...)` | `IndicatorSeries` | 便利序列 |
| Bollinger | `protected BollingerValue BollingerBands(int period=20, decimal stdDevMultiplier=2m)` | `BollingerValue` | `Upper`／`Middle`／`Lower` |
| Bollinger | `protected IndicatorSeries BollingerUpper/Middle/Lower(...)` | `IndicatorSeries` | |
| Stochastic | `protected StochasticValue Stochastic(int k=9, int kSmooth=3, int d=3)` | `StochasticValue` | 台股 KD；`K`／`D` |
| Stochastic | `protected IndicatorSeries StochasticK(...)` / `StochasticD(...)` | `IndicatorSeries` | |
| ADX | `protected AdxValue ADX(int period=14)` | `AdxValue` | Wilder；含 `PlusDi`／`MinusDi` |
| ADX | `protected IndicatorSeries AdxSeries/PlusDiSeries/MinusDiSeries` | `IndicatorSeries` | |
| StdDev | `protected double StdDev(int period)` / `StdDev(PriceSeries, int)` | `double` | |
| StdDev | `protected IndicatorSeries StdDevSeries(int period)` | `IndicatorSeries` | |
| ROC | `protected double ROC(int period)` | `double` | 變化率 % |
| ROC | `protected IndicatorSeries ROCSeries(int period)` | `IndicatorSeries` | |
| VWAP | `protected double VWAP()` | `double` | 依台北日曆日 session 重置 |
| VWAP | `protected IndicatorSeries VWAPSeries()` | `IndicatorSeries` | |

`length <= 0` 時 `SMA`／`EMA` 會拋出 `ArgumentOutOfRangeException`。

**暖機建議**

| 指標 | 建議最少 `Data1.Count` |
| --- | --- |
| SMA / EMA / Highest / Lowest（長度 L） | `L`（序列版跨棒時建議 `L + barsAgo`） |
| ATR（長度 L） | `L + 1`（需前一根收盤算 TR） |
| RSI（L） | `L + 若干根`（Wilder 需向前遞推） |
| MACD（f, s, sig） | `slow + sig + 安全邊際` |
| Bollinger（L） | `L` |
| Stochastic | `kPeriod + kSmooth + dPeriod` |
| ADX（L） | `2L + 2` 以上 |
| VWAP | 當日至少 1 根 |
| `CrossOver(fast, slow)`（序列版） | 慢線週期 + 2 以上較穩妥 |

### 5.2 `StrategyIndicators`（靜態實作，一般不直接在腳本呼叫）

腳本僅能使用繼承自 `StrategyBase` 的 `protected` 包裝；下列為對照與行為說明：

| 方法 | 簽名 | 備註 |
| --- | --- | --- |
| SMA | `public static double SMA(Func<int, decimal> series, int length)` | |
| EMA | `public static double EMA(Func<int, decimal> series, int length)` | |
| Highest | `public static double Highest(Func<int, decimal> series, int length)` | |
| Lowest | `public static double Lowest(Func<int, decimal> series, int length)` | |
| ATR | `public static double ATR(BarSeries data, int length)` | `Count < length + 1` → `0` |
| ATRAt | `public static double ATRAt(BarSeries data, int length, int barsAgo)` | 不足棒數 → `0` |
| CrossOver | `public static bool CrossOver(double seriesA, double seriesAPrevious, double seriesB, double seriesBPrevious)` | |
| CrossUnder | `public static bool CrossUnder(double seriesA, double seriesAPrevious, double seriesB, double seriesBPrevious)` | |
| RSI / RSIAt | Wilder RSI | |
| MACD / MACDAt | EMA 快慢線差 + signal EMA | |
| BollingerBands(At) | SMA ± 標準差倍數 | |
| Stochastic(At) | KD（%K 平滑後再算 %D） | |
| ADX(At) | Wilder DI / ADX | |
| StdDev(At) / ROC(At) | | |
| VWAP(At) | 當台北交易日累積 TP×V / V | |

---

## 6. 部位、下單與風險管理

### 6.1 唯讀狀態

| 成員 | 型別 | 說明 |
| --- | --- | --- |
| `MarketPosition` | `int` | `>0` 多、`0` 空倉、`<0` 空 |
| `CurrentContracts` | `int` | 淨口數（可正可負） |
| `EntryPrice` | `decimal` | 目前部位平均進場價；空倉為 `0` |
| `BarsSinceEntry` | `int` | 空倉為 `0`；**進場當根**為 `0`；恢復部位後首棒 ≥ `1` |

### 6.2 下單（產生意圖，於棒結束後由引擎撮合）

| 方法 | 簽名 | 說明 |
| --- | --- | --- |
| Buy | `protected void Buy(int quantity = 1, string? label = null)` | 做多／回補空單後做多 |
| SellShort | `protected void SellShort(int quantity = 1, string? label = null)` | 做空／平多後做空 |
| ExitLong | `protected void ExitLong(int? quantity = null, string? label = null)` | 僅在多單時有效；`quantity` 預設全平 |
| ExitShort | `protected void ExitShort(int? quantity = null, string? label = null)` | 僅在空單時有效 |
| ExitAll | `protected void ExitAll(string? label = null)` | 依 `MarketPosition` 呼叫 `ExitLong` 或 `ExitShort` |

### 6.2.1 下一根 Stop／Limit（MultiCharts 風格）

於**當根 `OnBarUpdate` 送出**，僅在**下一根 K**有效；未觸發則**自動作廢**（不保留）。

| 方法 | 說明 |
| --- | --- |
| `BuyNextBarAtStop(decimal stopPrice, int qty = 1, string? signalName = null)` | 多單停損買進（價格向上觸發） |
| `BuyNextBarAtLimit(decimal limitPrice, ...)` | 多單限價買進 |
| `SellShortNextBarAtStop` / `SellShortNextBarAtLimit` | 空單進場 |
| `SellNextBarAtStop` / `SellNextBarAtLimit` | 多單出場（平倉） |
| `BuyToCoverNextBarAtStop` / `BuyToCoverNextBarAtLimit` | 空單回補 |

回測 bar 模式：同一根 K 上 `Buy`／`SellShort` 可與平倉組合，引擎以**淨額**處理反手（先平後開）。

### 6.2.2 Bar 模式撮合與 intrabar 成交價

| 類型 | 觸發條件（當根或次根 OHLC） | 成交價 |
| --- | --- | --- |
| **Market**（`Buy` 等） | 棒收盤後 | `Close ± slippage`（買加、賣減） |
| **Stop** 買/回補 | `High >= stop` | 若 `Open > stop`（跳空）：`Open + slip`；否則 `stop + slip` |
| **Limit** 買/回補 | `Low <= limit` | 跳空有利：`min(Open, limit)`；否則 **`limit`**（不套用不利滑價） |
| **Stop** 賣/做空 | `Low <= stop` | 跳空：`Open - slip`；否則 `stop - slip` |
| **Limit** 賣/做空 | `High >= limit` | 跳空有利：`max(Open, limit)`；否則 **`limit`**（不套用不利滑價） |

滑價 `slippage` 價格點 = UI／請求之 `SlippagePerUnit / PointValueTwd`。

**內建 `SetStopLoss`／`SetProfitTarget`／`SetTrailingStop`**：同 bar 以 **High/Low 觸價** 模擬 intrabar 成交（非收盤價）；停損視為 **Stop** 單、停利視為 **Limit** 單。同一根 K **停損優先於停利**（兩者皆在區間內時 conservatively 先出停損）。

### 6.3 內建停損／停利／移動停損（點數距離）

| 方法 | 簽名 | 說明 |
| --- | --- | --- |
| SetStopLoss | `protected void SetStopLoss(double points, string? label = "stop-loss")` | `points <= 0` 忽略；**可於空倉時呼叫**以預先武裝，進場後生效 |
| SetProfitTarget | `protected void SetProfitTarget(double points, string? label = "take-profit")` | 同上 |
| SetTrailingStop | `protected void SetTrailingStop(double points, string? label = "trailing-stop")` | 同上；多單追蹤高點、空單追蹤低點 |

點數為**價格點**相對 `EntryPrice`（例：停損 `EntryPrice - points`（多））。

### 6.4 每棒執行順序（Bar 回測／最佳化／Live 核心一致）

1. 更新 `Data1`（及對齊之 `Data2`／`Data3`）當前索引。  
2. 若未達 `MaxBarsBack`，跳過。  
3. 第一次達標時呼叫 `Initialize()`（預設會重置風險追蹤狀態）。  
4. 呼叫 **`OnBarUpdate()`**（你的邏輯；可 `SetStopLoss`、`Buy` 等）。  
5. 呼叫 **`EvaluateManagedExits()`**（內建，不可覆寫）：  
   - 若 `MarketPosition == 0` 或 **`BarsSinceEntry == 0`（進場當根）**，不評估內建停損／停利／移動停損。  
   - 否則依序：**停損 → 停利 → 移動停損**；最多觸發一筆出場；若觸發會**清除當棒既有下單意圖**並送出標籤對應之 `ExitLong`／`ExitShort`。  
   - 多單：停損看 `Low[0]` 觸價；停利看 `High[0]` 觸價。空單對稱。成交價見 §6.2.2。

平倉後 `OnFlat()` 會清除內建停損／停利／移動停損設定。

### 6.5 Live 重啟與部位恢復

引擎在恢復虛擬／訊號部位時呼叫 **`internal void RestoreSignalPosition(int netQuantity, decimal avgEntryPrice)`**（策略作者不需呼叫）。行為摘要：

- 設定 `MarketPosition`、`CurrentContracts`、`EntryPrice`。  
- 非零部位：標記恢復狀態，於下一棒將 `_entryBarIndex` 設為 `CurrentBar - 1`，使 **`BarsSinceEntry >= 1`**，內建停損／停利與 `BarsSinceEntry` 條件可正常運作。

### 6.6 生命週期鉤子

| 成員 | 說明 |
| --- | --- |
| `protected virtual void Initialize()` | 首次執行棒前呼叫一次；可 `override` 並建議 `base.Initialize()` |
| `protected abstract void OnBarUpdate()` | **必須實作**；每棒（通過暖機後）呼叫 |
| `public virtual bool EvaluateOnTick => false` | `true` 時另於盤中 tick 觸發 bar 邏輯（進階） |
| `public virtual void OnStart(IStrategyContext context)` | Live／主機啟動 |
| `public virtual void OnQuote` / `OnTrade` / `OnBar` / `OnOrderEvent` / `OnStop` | 進階事件（多數腳本僅用 `OnBarUpdate`） |

---

## 7. AI 策略生成專屬規範（System / Prompt）

將下列區塊整段貼給 LLM，作為產生 OwlTrader Roslyn 策略的系統指示。

```text
你是 OwlTrader 量化策略程式產生器。你只能輸出「單一 .cs 檔案」的 C# 原始碼，類別必須繼承 StrategyBase，且必須 100% 只使用《OwlTrader 策略撰寫手冊》中列出的 API。

【輸出格式】
- 僅輸出一個 markdown 程式碼區塊，語言標籤 csharp，內容為完整 .cs 檔，不要解釋文字。
- 不要 using（Roslyn 已有 global using System 與 QuantTrading.Strategy）。
- 類別必須 sealed 或明確單一公開策略類別。
- 必須實作：public override int MaxBarsBack、protected override void OnBarUpdate()。

【參數】
- 可調參數一律用 [Param] 或 [Param("中文顯示名")]。屬性需有可編譯的預設值（例如 = 9）。
- 禁止在程式碼中撰寫最佳化 Min、Max、Step（禁止 [Parameter] 的 Min/Max/Step 除非使用者明確要求舊版相容）。
- 參數名稱一經使用勿隨意更名（會破壞已存設定）。

【允許的資料與指標 API】
- 價格：Close、Open、High、Low、Volume（PriceSeries）；或 Data1/Data2/Data3 的 Close(i) 等。
- 指標：SMA、EMA、ATR、ATRSeries、Highest、Lowest、RSI、MACD、BollingerBands、Stochastic、ADX、StdDev、ROC、VWAP 及文件列出的序列版；CrossOver、CrossUnder。
- 禁止自訂陣列指標、LINQ 掃歷未文件化 API。

【交易與風控】
- 市價：Buy、SellShort、ExitLong、ExitShort、ExitAll。
- 次根 Stop/Limit：BuyNextBarAtStop、BuyNextBarAtLimit、SellShortNextBarAtStop、SellShortNextBarAtLimit、SellNextBarAtStop、SellNextBarAtLimit、BuyToCoverNextBarAtStop、BuyToCoverNextBarAtLimit。
- 停損停利用 SetStopLoss、SetProfitTarget、SetTrailingStop（點數）；可在 OnBarUpdate 開頭無條件設定（含 ATR 倍數），但必須處理 atr<=0。
- 內建停損在進場當根（BarsSinceEntry==0）不會觸發；勿在 Buy 後同一根依賴內建停損。
- 使用 BarsSinceEntry、MarketPosition、EntryPrice 前理解語意（見手冊 §6）。

【禁止】
- 禁止檔案讀寫、網路、資料庫、手續費／滑價／保證金計算（由回測引擎與 UI 設定）。
- 禁止引用 QuantTrading.Domain broker SDK、禁止 double 累積資金帳務（價格比較可用 double 指標值）。
- 禁止執行緒、Task.Delay、非決定性 Random（回測需可重現）。

【健壯性】
- OnBarUpdate 開頭檢查 Data1.Count 與參數合理性（例如 快線 < 慢線）。
- ATR(length) 在棒數不足時為 0；所有 atr 除法或停損設定前先 if (atr > 0)。
- MaxBarsBack 必須 >= 所用最長週期 + 安全邊際（例如 +5）。

【策略中繼資料】
- 若使用者指定策略 id／顯示名稱，使用 [Strategy("id", "顯示名", "描述")]。
- 若未指定，可省略 [Strategy]（由類名自動 kebab-case）。

【範本風格】
- 偏好簡短 OnBarUpdate：先算指標 → 武裝停損停利 → 有部位則管理出場 → 無部位則進場。
- 均線交叉平倉：CrossOver 時 Buy + ExitShort()；CrossUnder 時 SellShort + ExitLong()；勿在 Buy 後立即 ExitAll()。

請依使用者自然語言需求產生符合上述規則、可直接在 OwlTrader「策略撰寫」編譯通過的策略。
```

---

## 8. 相關文件

- 架構與測試規範：[docs/README.md](README.md)、[ARCHITECTURE.md](ARCHITECTURE.md)
- 代理開發總則：[AGENTS.md](../AGENTS.md)
- 倉庫範例腳本：`strategies/`（含 `TxTrendAtrStrategy.cs`）

---

*文件版本：Wave 4（內建指標擴充、Stop/Limit、intrabar 成交）；API 以 `src/QuantTrading.Strategy` 原始碼為準。*