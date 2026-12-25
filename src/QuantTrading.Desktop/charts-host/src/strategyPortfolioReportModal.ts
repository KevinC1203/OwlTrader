import { sendJson } from './settingsApi';
import type { ChartStrategyEntry } from './strategyListPanel';
import { bringModalToFront } from './modalStack';
import {
  formatPercent,
  formatRatio,
  formatTwd,
  pnlClass,
  renderEquitySvg,
  type BacktestSummaryBucket,
} from './strategyReportFormat';

export type ChartPortfolioRunApiRequest = {
  label?: string | null;
  strategyId: string;
  parameters?: Record<string, string>;
  instrumentId: string;
  barType?: string | null;
  session?: string | null;
  maxBarsBack?: number | null;
  capitalAllocationTwd?: number | null;
  commissionPerUnit: number;
  slippagePerUnit: number;
  pointValueTwd?: number | null;
  lotSize?: number | null;
  executionInstrumentId?: string | null;
  startInclusiveUtc?: string | null;
  endExclusiveUtc?: string | null;
};

export type ChartPortfolioBacktestApiRequest = {
  runs: ChartPortfolioRunApiRequest[];
};

export type PortfolioLegBreakdown = {
  label: string;
  strategyId: string;
  netProfitTwd: number;
  totalTrades: number;
  winRatePercent: number;
  maxDrawdownTwd: number;
  contributionPercent: number;
};

export type PortfolioBacktestReport = {
  combinedEquityCurve: Array<{
    timeUtc: string;
    equityTwd: number;
    peakEquityTwd: number;
    drawdownTwd: number;
    drawdownPercent: number;
  }>;
  combinedDrawdownCurve: PortfolioBacktestReport['combinedEquityCurve'];
  portfolioSummary: BacktestSummaryBucket;
  legBreakdown: PortfolioLegBreakdown[];
  correlationLabels: string[];
  correlationMatrix: number[][];
};

export function chartStrategyEntryToPortfolioRun(entry: ChartStrategyEntry): ChartPortfolioRunApiRequest {
  const capital = Number(entry.initialCapital);
  return {
    label: entry.displayName ?? entry.strategyId,
    strategyId: entry.strategyId,
    parameters: { ...entry.strategyParameters },
    instrumentId: entry.instrumentId,
    barType: entry.barType,
    session: entry.session,
    maxBarsBack: entry.maxBarsBack,
    capitalAllocationTwd: Number.isFinite(capital) && capital > 0 ? capital : 1_000_000,
    commissionPerUnit: entry.commissionPerUnit,
    slippagePerUnit: entry.slippagePerUnit,
    pointValueTwd: entry.pointValueTwd ?? 200,
    lotSize: entry.lotSize,
    executionInstrumentId: entry.executionInstrumentId ?? undefined,
    startInclusiveUtc: entry.startDateTaipei || undefined,
    endExclusiveUtc: entry.endDateTaipei || undefined,
  };
}

function correlationCellStyle(value: number): string {
  if (!Number.isFinite(value)) return 'background:#21262d';
  const clamped = Math.max(-1, Math.min(1, value));
  if (clamped >= 0) {
    const alpha = 0.12 + clamped * 0.55;
    return `background:rgba(61,214,140,${alpha.toFixed(3)})`;
  }
  const alpha = 0.12 + -clamped * 0.55;
  return `background:rgba(240,113,120,${alpha.toFixed(3)})`;
}

export function mountStrategyPortfolioReportModal(host: HTMLElement): {
  open: (entries: ChartStrategyEntry[]) => void;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let runs: ChartPortfolioRunApiRequest[] = [];
  let report: PortfolioBacktestReport | null = null;
  let loading = false;
  let statusMsg = '';

  const overlay = document.createElement('div');
  overlay.className = 'owl-modal owl-strategy-modal owl-portfolio-report-modal';
  overlay.hidden = true;
  host.append(overlay);

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  function renderKpiStrip(summary: BacktestSummaryBucket): string {
    const items = [
      { label: '淨損益 (TWD)', value: formatTwd(summary.totalNetProfitTwd), cls: pnlClass(summary.totalNetProfitTwd) },
      { label: '最大回撤', value: formatTwd(summary.maxDrawdownTwd) },
      { label: '最大回撤 %', value: formatPercent(summary.maxDrawdownPercent) },
      { label: '報酬／回撤', value: formatRatio(summary.returnOnMaxDrawdown) },
      { label: '夏普值', value: formatRatio(summary.sharpeRatio) },
      { label: '獲利因子', value: formatRatio(summary.profitFactor) },
      { label: '勝率', value: formatPercent(summary.winRatePercent) },
      { label: '交易次數', value: String(summary.totalTrades) },
    ];
    return `<div class="owl-portfolio-kpi-grid">${items
      .map(
        (it) =>
          `<div class="owl-portfolio-kpi"><span class="owl-portfolio-kpi__label">${it.label}</span><span class="owl-portfolio-kpi__value owl-tabnum ${it.cls ?? ''}">${it.value}</span></div>`,
      )
      .join('')}</div>`;
  }

  function renderLegTable(): string {
    if (!report?.legBreakdown.length) {
      return `<p class="owl-muted">尚無策略分解資料。</p>`;
    }
    const head = `<tr><th>標籤</th><th>策略</th><th>淨損益</th><th>交易</th><th>勝率</th><th>最大回撤</th><th>貢獻 %</th></tr>`;
    const body = report.legBreakdown
      .map(
        (leg) => `<tr>
        <td>${escapeHtml(leg.label)}</td>
        <td>${escapeHtml(leg.strategyId)}</td>
        <td class="owl-tabnum ${pnlClass(leg.netProfitTwd)}">${formatTwd(leg.netProfitTwd)}</td>
        <td class="owl-tabnum">${leg.totalTrades}</td>
        <td class="owl-tabnum">${formatPercent(leg.winRatePercent)}</td>
        <td class="owl-tabnum">${formatTwd(leg.maxDrawdownTwd)}</td>
        <td class="owl-tabnum">${formatPercent(leg.contributionPercent)}</td>
      </tr>`,
      )
      .join('');
    return `<div class="owl-optimizer-table-wrap"><table class="owl-optimizer-table owl-report-table"><thead>${head}</thead><tbody>${body}</tbody></table></div>`;
  }

  function renderCorrelationMatrix(): string {
    if (!report) return '';
    const labels = report.correlationLabels ?? [];
    const matrix = report.correlationMatrix ?? [];
    if (labels.length === 0) {
      return `<p class="owl-muted">相關係數需要至少兩個策略腿。</p>`;
    }
    const corner = `<th></th>`;
    const colHead = labels.map((l) => `<th class="owl-tabnum">${escapeHtml(l)}</th>`).join('');
    const rows = labels
      .map((rowLabel, i) => {
        const cells = labels
          .map((_, j) => {
            const v = matrix[i]?.[j] ?? 0;
            return `<td class="owl-tabnum owl-corr-cell" style="${correlationCellStyle(v)}" title="${rowLabel} × ${labels[j]}">${formatRatio(v)}</td>`;
          })
          .join('');
        return `<tr><th>${escapeHtml(rowLabel)}</th>${cells}</tr>`;
      })
      .join('');
    return `<div class="owl-optimizer-table-wrap owl-portfolio-corr-wrap">
      <table class="owl-optimizer-table owl-corr-matrix"><thead><tr>${corner}${colHead}</tr></thead><tbody>${rows}</tbody></table>
    </div>`;
  }

  function renderRunsSummary(): string {
    if (runs.length === 0) {
      return `<p class="owl-muted">請從策略清單選擇至少一個策略後再開啟投資組合報告。</p>`;
    }
    const head = `<tr><th>標籤</th><th>策略</th><th>商品</th><th>週期</th><th>盤別</th><th>配置資金</th></tr>`;
    const body = runs
      .map(
        (r) => `<tr>
        <td>${escapeHtml(r.label ?? r.strategyId)}</td>
        <td>${escapeHtml(r.strategyId)}</td>
        <td>${escapeHtml(r.instrumentId)}</td>
        <td>${escapeHtml(r.barType ?? '')}</td>
        <td>${escapeHtml(r.session ?? '')}</td>
        <td class="owl-tabnum">${formatTwd(r.capitalAllocationTwd ?? 0)}</td>
      </tr>`,
      )
      .join('');
    return `<h3 class="owl-modal__section-title">組合腿 (${runs.length})</h3>
      <div class="owl-optimizer-table-wrap owl-portfolio-runs-table">
        <table class="owl-optimizer-table owl-report-table"><thead>${head}</thead><tbody>${body}</tbody></table>
      </div>`;
  }

  function renderCharts(): string {
    if (!report) return '';
    const curveForSvg = report.combinedEquityCurve.map((p) => ({
      timeUtc: p.timeUtc,
      equityTwd: p.equityTwd,
      peakEquityTwd: p.peakEquityTwd,
      drawdownTwd: p.drawdownTwd,
      drawdownPercent: p.drawdownPercent,
    }));
    const svg = renderEquitySvg(curveForSvg, 1040, 360);
    return `<div class="owl-report-equity-chart">${svg}</div>`;
  }

  async function runPortfolioBacktest(): Promise<void> {
    if (runs.length === 0 || loading) return;
    loading = true;
    statusMsg = '';
    report = null;
    render();
    try {
      report = await sendJson<PortfolioBacktestReport>('/api/strategies/portfolio-backtest', 'POST', {
        runs,
      } satisfies ChartPortfolioBacktestApiRequest);
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
    }
    loading = false;
    render();
  }

  function render(): void {
    if (!visible) {
      overlay.hidden = true;
      return;
    }
    overlay.hidden = false;

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-portfolio-report-dialog" role="dialog" aria-modal="true">
        <header class="owl-modal__header">
          <div>
            <h2 class="owl-modal__title">投資組合報告</h2>
            <p class="owl-muted owl-portfolio-subtitle">合併權益、回撤與策略間相關係數（MultiCharts 風格）</p>
          </div>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
        </header>
        <div class="owl-modal__body owl-portfolio-report-body">
          ${loading ? `<p class="owl-muted">投資組合回測執行中…</p>` : ''}
          ${statusMsg ? `<p class="owl-error">${escapeHtml(statusMsg)}</p>` : ''}
          ${renderRunsSummary()}
          ${report ? renderKpiStrip(report.portfolioSummary) : ''}
          ${report ? renderCharts() : ''}
          ${report ? `<h3 class="owl-modal__section-title">策略績效分解</h3>${renderLegTable()}` : ''}
          ${report ? `<h3 class="owl-modal__section-title">日報酬相關矩陣</h3>${renderCorrelationMatrix()}` : ''}
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--primary" data-run-portfolio ${runs.length === 0 || loading ? 'disabled' : ''}>執行投資組合回測</button>
          <button type="button" class="oac-btn oac-btn--ghost" data-close>關閉</button>
        </footer>
      </div>`;

    overlay.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
    overlay.querySelector('[data-run-portfolio]')?.addEventListener('click', () => void runPortfolioBacktest());
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  function open(entries: ChartStrategyEntry[]): void {
    bringModalToFront(overlay);
    visible = true;
    report = null;
    statusMsg = '';
    loading = false;
    runs = entries.map(chartStrategyEntryToPortfolioRun);
    render();
    if (runs.length > 0) {
      void runPortfolioBacktest();
    }
  }

  function close(): void {
    visible = false;
    overlay.hidden = true;
  }

  function destroy(): void {
    overlay.remove();
  }

  return { open, close, destroy };
}