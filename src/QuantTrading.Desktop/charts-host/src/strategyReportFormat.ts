export type BacktestSummaryBucket = {
  totalNetProfitTwd: number;
  grossProfitTwd: number;
  grossLossTwd: number;
  profitFactor: number;
  totalTrades: number;
  winningTrades: number;
  losingTrades: number;
  evenTrades: number;
  winRatePercent: number;
  avgTradeNetProfitTwd: number;
  avgWinningTradeTwd: number;
  avgLosingTradeTwd: number;
  payoffRatio: number;
  largestWinningTradeTwd: number;
  largestLosingTradeTwd: number;
  maxConsecutiveWinners: number;
  maxConsecutiveLosers: number;
  maxDrawdownTwd: number;
  maxDrawdownPercent: number;
  returnOnMaxDrawdown: number;
  sharpeRatio: number;
  sortinoRatio: number;
  totalCommissionTwd: number;
  totalSlippageTwd: number;
  avgBarsInTrade: number;
};

export type BacktestPerformanceReport = {
  header: {
    strategyDisplayName: string;
    strategyId: string;
    instrumentId: string;
    barType: string;
    session: string;
    startDateTaipei?: string | null;
    endDateTaipei?: string | null;
    pointValueTwd: number;
    commissionPerUnit: number;
    slippagePerUnit: number;
    initialCapitalTwd: number;
    generatedAtUtc: string;
  };
  all: BacktestSummaryBucket;
  long: BacktestSummaryBucket;
  short: BacktestSummaryBucket;
  tradeList: Array<{
    tradeNumber: number;
    direction: string;
    entryTimeUtc: string;
    entryPrice: number;
    exitTimeUtc: string;
    exitPrice: number;
    quantity: number;
    pointsPnL: number;
    commissionTwd: number;
    slippageTwd: number;
    netProfitTwd: number;
    cumulativeNetProfitTwd: number;
    barsHeld: number;
    entrySignal: string;
    exitSignal: string;
  }>;
  equityCurve: Array<{
    timeUtc: string;
    equityTwd: number;
    peakEquityTwd: number;
    drawdownTwd: number;
    drawdownPercent: number;
  }>;
  monthlyReturns: Array<PeriodReturnRow>;
  annualReturns: Array<PeriodReturnRow>;
};

export type PeriodReturnRow = {
  period: string;
  netProfitTwd: number;
  trades: number;
  winningTrades: number;
  winRatePercent: number;
  maxDrawdownTwd: number;
  cumulativeNetProfitTwd: number;
};

export type OptimizationReportRow = {
  rank: number;
  parameters: Record<string, string>;
  netProfit: number;
  totalFees?: number;
  tradeCount: number;
  winRate: number;
  profitFactor: number;
  maxDrawdown: number;
  sharpeRatio: number;
  returnOverMaxDrawdown: number;
};

const TAIPEI = 'Asia/Taipei';

export function formatUtcToTaipei(isoUtc: string): string {
  if (!isoUtc) return '';
  const d = new Date(isoUtc);
  return d.toLocaleString('zh-TW', { timeZone: TAIPEI, hour12: false });
}

export function formatTwd(value: number, digits = 0): string {
  return value.toLocaleString('zh-TW', { maximumFractionDigits: digits, minimumFractionDigits: digits });
}

export function formatPercent(value: number, digits = 1): string {
  if (!Number.isFinite(value)) return '∞';
  return `${value.toFixed(digits)}%`;
}

export function formatRatio(value: number, digits = 2): string {
  if (!Number.isFinite(value)) return '∞';
  return value.toFixed(digits);
}

export function pnlClass(value: number): string {
  if (value > 0) return 'owl-pnl--pos';
  if (value < 0) return 'owl-pnl--neg';
  return '';
}

export function escapeCsvCell(value: string | number): string {
  const s = String(value);
  if (s.includes(',') || s.includes('"') || s.includes('\n')) {
    return `"${s.replaceAll('"', '""')}"`;
  }
  return s;
}

export function tradesToCsv(trades: BacktestPerformanceReport['tradeList']): string {
  const headers = [
    '交易編號',
    '方向',
    '進場時間(台北)',
    '進場價',
    '出場時間(台北)',
    '出場價',
    '口數',
    '點數損益',
    '手續費',
    '滑價',
    '淨損益',
    '累計淨利',
    'K棒數',
    '進場訊號',
    '出場訊號',
  ];
  const rows = trades.map((t) =>
    [
      t.tradeNumber,
      t.direction,
      formatUtcToTaipei(t.entryTimeUtc),
      t.entryPrice,
      formatUtcToTaipei(t.exitTimeUtc),
      t.exitPrice,
      t.quantity,
      t.pointsPnL,
      t.commissionTwd,
      t.slippageTwd,
      t.netProfitTwd,
      t.cumulativeNetProfitTwd,
      t.barsHeld,
      t.entrySignal,
      t.exitSignal,
    ].map(escapeCsvCell).join(','),
  );
  return `${headers.join(',')}\n${rows.join('\n')}`;
}

export function optimizationRowsToCsv(rows: OptimizationReportRow[]): string {
  const headers = ['排名', '參數', '淨利', '交易次數', '勝率%', '獲利因子', '最大回撤', '報酬回撤比', '夏普'];
  const body = rows.map((r) => {
    const param = Object.entries(r.parameters)
      .map(([k, v]) => `${k}=${v}`)
      .join('; ');
    return [
      r.rank,
      param,
      r.netProfit,
      r.tradeCount,
      (r.winRate * 100).toFixed(1),
      formatRatio(r.profitFactor),
      r.maxDrawdown,
      formatRatio(r.returnOverMaxDrawdown),
      formatRatio(r.sharpeRatio),
    ]
      .map(escapeCsvCell)
      .join(',');
  });
  return `${headers.join(',')}\n${body.join('\n')}`;
}

export type SortDir = 'asc' | 'desc';

export function sortOptimizationRows<T extends OptimizationReportRow>(
  rows: T[],
  key: keyof OptimizationReportRow | 'params',
  dir: SortDir,
): T[] {
  const mult = dir === 'asc' ? 1 : -1;
  const sorted = [...rows];
  sorted.sort((a, b) => {
    if (key === 'params') {
      const sa = JSON.stringify(a.parameters);
      const sb = JSON.stringify(b.parameters);
      return sa.localeCompare(sb) * mult;
    }
    const va = a[key] as number;
    const vb = b[key] as number;
    if (va === vb) return 0;
    return (va < vb ? -1 : 1) * mult;
  });
  return sorted;
}

export function optimizationMethodLabel(method: string, walkForward: boolean): string {
  if (walkForward) return 'Walk-Forward';
  if (method === 'genetic') return '基因演算法';
  return '窮舉';
}

export function renderEquitySvg(
  curve: BacktestPerformanceReport['equityCurve'],
  width: number,
  height: number,
): string {
  if (curve.length === 0) {
    return `<svg width="${width}" height="${height}" class="owl-report-svg"><text x="12" y="24" fill="#8b949e">尚無權益資料</text></svg>`;
  }
  const pad = { t: 12, r: 12, b: 12, l: 48 };
  const innerW = width - pad.l - pad.r;
  const halfH = (height - pad.t - pad.b) / 2 - 4;
  const eqTop = pad.t;
  const ddTop = pad.t + halfH + 8;
  const equities = curve.map((p) => p.equityTwd);
  const peaks = curve.map((p) => p.peakEquityTwd);
  const drawdowns = curve.map((p) => Math.abs(p.drawdownTwd));
  const minEq = Math.min(...equities, ...peaks);
  const maxEq = Math.max(...equities, ...peaks);
  const maxDd = Math.max(...drawdowns, 1);
  const n = curve.length;
  const x = (i: number) => pad.l + (n <= 1 ? innerW / 2 : (i / (n - 1)) * innerW);
  const yEq = (v: number) => eqTop + halfH - ((v - minEq) / Math.max(maxEq - minEq, 1)) * halfH;
  const yDd = (v: number) => ddTop + halfH - (v / maxDd) * halfH;

  const eqPath = equities.map((v, i) => `${i === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${yEq(v).toFixed(1)}`).join(' ');
  const peakPath = peaks.map((v, i) => `${i === 0 ? 'M' : 'L'}${x(i).toFixed(1)},${yEq(v).toFixed(1)}`).join(' ');
  const ddArea = [
    `M${x(0).toFixed(1)},${yDd(0).toFixed(1)}`,
    ...drawdowns.map((v, i) => `L${x(i).toFixed(1)},${yDd(v).toFixed(1)}`),
    `L${x(n - 1).toFixed(1)},${yDd(0).toFixed(1)}`,
    'Z',
  ].join(' ');

  return `<svg width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" class="owl-report-svg" role="img" aria-label="權益與回撤">
    <text x="${pad.l}" y="${eqTop + 10}" fill="#8b949e" font-size="10">權益 (TWD)</text>
    <polyline fill="none" stroke="#3b4252" stroke-width="1" points="${peaks.map((v, i) => `${x(i)},${yEq(v)}`).join(' ')}" />
    <path fill="none" stroke="#3dd68c" stroke-width="2" d="${eqPath}" />
    <text x="${pad.l}" y="${ddTop + 10}" fill="#8b949e" font-size="10">回撤 (TWD)</text>
    <path fill="rgba(240,113,120,0.35)" stroke="#f07178" stroke-width="1" d="${ddArea}" />
  </svg>`;
}