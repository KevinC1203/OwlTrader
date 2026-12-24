import { getJson } from './settingsApi';
import type { ChartStrategyEntry } from './strategyListPanel';
import { bringModalToFront } from './modalStack';
import {
  formatPercent,
  formatRatio,
  formatTwd,
  formatUtcToTaipei,
  pnlClass,
  renderEquitySvg,
  tradesToCsv,
  type BacktestPerformanceReport,
  type BacktestSummaryBucket,
} from './strategyReportFormat';

export type StrategyBacktestReportModalOptions = {
  onRunBacktest?: (entry: ChartStrategyEntry) => Promise<void>;
};

type TabId = 'summary' | 'equity' | 'periods' | 'trades';

const SUMMARY_ROWS: Array<{ label: string; key: keyof BacktestSummaryBucket; fmt: 'twd' | 'pct' | 'ratio' | 'int' | 'dec' }> = [
  { label: '淨損益 (TWD)', key: 'totalNetProfitTwd', fmt: 'twd' },
  { label: '總獲利', key: 'grossProfitTwd', fmt: 'twd' },
  { label: '總虧損', key: 'grossLossTwd', fmt: 'twd' },
  { label: '獲利因子', key: 'profitFactor', fmt: 'ratio' },
  { label: '交易次數', key: 'totalTrades', fmt: 'int' },
  { label: '獲利次數', key: 'winningTrades', fmt: 'int' },
  { label: '虧損次數', key: 'losingTrades', fmt: 'int' },
  { label: '平手次數', key: 'evenTrades', fmt: 'int' },
  { label: '勝率', key: 'winRatePercent', fmt: 'pct' },
  { label: '平均交易淨利', key: 'avgTradeNetProfitTwd', fmt: 'twd' },
  { label: '平均獲利 / 平均虧損', key: 'payoffRatio', fmt: 'ratio' },
  { label: '最大連勝', key: 'maxConsecutiveWinners', fmt: 'int' },
  { label: '最大連敗', key: 'maxConsecutiveLosers', fmt: 'int' },
  { label: '最大回撤 (TWD)', key: 'maxDrawdownTwd', fmt: 'twd' },
  { label: '最大回撤 %', key: 'maxDrawdownPercent', fmt: 'pct' },
  { label: '報酬／回撤', key: 'returnOnMaxDrawdown', fmt: 'ratio' },
  { label: '夏普值', key: 'sharpeRatio', fmt: 'ratio' },
  { label: '索提諾值', key: 'sortinoRatio', fmt: 'ratio' },
  { label: '手續費合計', key: 'totalCommissionTwd', fmt: 'twd' },
  { label: '滑價合計', key: 'totalSlippageTwd', fmt: 'twd' },
  { label: '平均持有 K 數', key: 'avgBarsInTrade', fmt: 'dec' },
];

function formatCell(bucket: BacktestSummaryBucket, key: keyof BacktestSummaryBucket, fmt: string): string {
  const v = bucket[key] as number;
  if (fmt === 'twd') return formatTwd(v);
  if (fmt === 'pct') return formatPercent(v);
  if (fmt === 'ratio') return formatRatio(v);
  if (fmt === 'int') return String(Math.round(v));
  if (fmt === 'dec') return formatTwd(v, 1);
  return String(v);
}

export function mountStrategyBacktestReportModal(
  host: HTMLElement,
  options: StrategyBacktestReportModalOptions = {},
): {
  open: (entry: ChartStrategyEntry, report?: BacktestPerformanceReport | null) => Promise<void>;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let entry: ChartStrategyEntry | null = null;
  let report: BacktestPerformanceReport | null = null;
  let activeTab: TabId = 'summary';
  let statusMsg = '';
  let loading = false;

  const overlay = document.createElement('div');
  overlay.className = 'owl-modal owl-strategy-modal owl-backtest-report-modal';
  overlay.hidden = true;
  host.append(overlay);

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  function renderSummaryTable(): string {
    if (!report) return '';
    const head = `<tr><th>指標</th><th>全部交易</th><th>多單</th><th>空單</th></tr>`;
    const body = SUMMARY_ROWS.map((row) => {
      const allVal = formatCell(report!.all, row.key, row.fmt);
      const cls = row.key === 'totalNetProfitTwd' ? pnlClass(report!.all.totalNetProfitTwd) : '';
      return `<tr>
        <td>${row.label}</td>
        <td class="owl-tabnum ${cls}">${allVal}</td>
        <td class="owl-tabnum">${formatCell(report!.long, row.key, row.fmt)}</td>
        <td class="owl-tabnum">${formatCell(report!.short, row.key, row.fmt)}</td>
      </tr>`;
    }).join('');
    return `<table class="owl-report-summary-table"><thead>${head}</thead><tbody>${body}</tbody></table>`;
  }

  function renderPeriodTable(rows: BacktestPerformanceReport['monthlyReturns'], title: string): string {
    const head = `<tr><th>期間</th><th>淨損益</th><th>交易</th><th>勝率</th><th>最大回撤</th><th>累計淨利</th></tr>`;
    const body = rows
      .map(
        (r) => `<tr>
        <td>${escapeHtml(r.period)}</td>
        <td class="owl-tabnum ${pnlClass(r.netProfitTwd)}">${formatTwd(r.netProfitTwd)}</td>
        <td class="owl-tabnum">${r.trades}</td>
        <td class="owl-tabnum">${formatPercent(r.winRatePercent)}</td>
        <td class="owl-tabnum">${formatTwd(r.maxDrawdownTwd)}</td>
        <td class="owl-tabnum ${pnlClass(r.cumulativeNetProfitTwd)}">${formatTwd(r.cumulativeNetProfitTwd)}</td>
      </tr>`,
      )
      .join('');
    return `<h3 class="owl-modal__section-title">${title}</h3><div class="owl-optimizer-table-wrap"><table class="owl-optimizer-table owl-report-table"><thead>${head}</thead><tbody>${body || '<tr><td colspan="6" class="owl-muted">無資料</td></tr>'}</tbody></table></div>`;
  }

  function renderTrades(): string {
    if (!report) return '';
    const head = `<tr><th>#</th><th>方向</th><th>進場</th><th>進場價</th><th>出場</th><th>出場價</th><th>口數</th><th>淨損益</th><th>累計</th><th>K</th></tr>`;
    const body = report.tradeList
      .map(
        (t) => `<tr>
        <td class="owl-tabnum">${t.tradeNumber}</td>
        <td>${t.direction}</td>
        <td>${escapeHtml(formatUtcToTaipei(t.entryTimeUtc))}</td>
        <td class="owl-tabnum">${t.entryPrice}</td>
        <td>${escapeHtml(formatUtcToTaipei(t.exitTimeUtc))}</td>
        <td class="owl-tabnum">${t.exitPrice}</td>
        <td class="owl-tabnum">${t.quantity}</td>
        <td class="owl-tabnum ${pnlClass(t.netProfitTwd)}">${formatTwd(t.netProfitTwd)}</td>
        <td class="owl-tabnum ${pnlClass(t.cumulativeNetProfitTwd)}">${formatTwd(t.cumulativeNetProfitTwd)}</td>
        <td class="owl-tabnum">${t.barsHeld}</td>
      </tr>`,
      )
      .join('');
    return `<div class="owl-report-trades-toolbar">
      <button type="button" class="oac-btn oac-btn--secondary" data-export-csv>匯出 CSV</button>
    </div>
    <div class="owl-optimizer-table-wrap owl-report-trades-table"><table class="owl-optimizer-table owl-report-table"><thead>${head}</thead><tbody>${body}</tbody></table></div>`;
  }

  function renderHeaderStrip(): string {
    if (!report || !entry) return '';
    const h = report.header;
    const range =
      h.startDateTaipei && h.endDateTaipei ? `${h.startDateTaipei} — ${h.endDateTaipei}` : 'K 棒數模式';
    return `<div class="owl-report-meta">
      <span>${escapeHtml(h.instrumentId)} · ${escapeHtml(h.barType)} · ${escapeHtml(h.session)}</span>
      <span>${escapeHtml(range)}</span>
      <span>點值 ${formatTwd(h.pointValueTwd)} · 手續費／口 ${formatTwd(h.commissionPerUnit)} · 滑價／口 ${formatTwd(h.slippagePerUnit)}</span>
      <span class="owl-muted">台北 · ${escapeHtml(formatUtcToTaipei(h.generatedAtUtc))}</span>
    </div>`;
  }

  function render(): void {
    if (!visible) {
      overlay.hidden = true;
      return;
    }
    overlay.hidden = false;
    const tabBtn = (id: TabId, label: string) =>
      `<button type="button" class="owl-modal__tab ${activeTab === id ? 'is-active' : ''}" data-tab="${id}">${label}</button>`;
    const svg =
      report && activeTab === 'equity'
        ? renderEquitySvg(report.equityCurve, 1040, 360)
        : '';

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-backtest-report-dialog" role="dialog" aria-modal="true">
        <header class="owl-modal__header">
          <div>
            <h2 class="owl-modal__title">策略績效報表 · ${escapeHtml(entry?.displayName ?? entry?.strategyId ?? '')}</h2>
            ${renderHeaderStrip()}
          </div>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
        </header>
        <nav class="owl-modal__tabs">${tabBtn('summary', '績效總覽')}${tabBtn('equity', '權益曲線')}${tabBtn('periods', '週期報酬')}${tabBtn('trades', '交易明細')}</nav>
        <div class="owl-modal__body owl-backtest-report-body">
          ${loading ? `<p class="owl-muted">載入報表中…</p>` : statusMsg ? `<p class="owl-error">${escapeHtml(statusMsg)}</p>` : ''}
          <section class="owl-modal__panel" data-tab-panel="summary"${activeTab === 'summary' ? '' : ' hidden'}>${renderSummaryTable()}</section>
          <section class="owl-modal__panel" data-tab-panel="equity"${activeTab === 'equity' ? '' : ' hidden'}><div class="owl-report-equity-chart">${svg}</div></section>
          <section class="owl-modal__panel" data-tab-panel="periods"${activeTab === 'periods' ? '' : ' hidden'}>
            ${report ? renderPeriodTable(report.annualReturns, '年度報酬') + renderPeriodTable(report.monthlyReturns, '月度報酬') : ''}
          </section>
          <section class="owl-modal__panel" data-tab-panel="trades"${activeTab === 'trades' ? '' : ' hidden'}>${renderTrades()}</section>
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>關閉</button>
        </footer>
      </div>`;

    overlay.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
    overlay.querySelectorAll('[data-tab]').forEach((btn) => {
      btn.addEventListener('click', () => {
        activeTab = (btn as HTMLElement).dataset.tab as TabId;
        render();
      });
    });
    overlay.querySelector('[data-export-csv]')?.addEventListener('click', () => {
      if (!report) return;
      const blob = new Blob([`\uFEFF${tradesToCsv(report.tradeList)}`], { type: 'text/csv;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `backtest-${entry?.id ?? 'report'}.csv`;
      a.click();
      URL.revokeObjectURL(url);
    });
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  async function open(target: ChartStrategyEntry, cached?: BacktestPerformanceReport | null): Promise<void> {
    bringModalToFront(overlay);
    entry = target;
    visible = true;
    activeTab = 'summary';
    statusMsg = '';
    report = cached ?? null;
    loading = !report;
    render();
    try {
      if (!report) {
        const payload = await getJson<{ report: BacktestPerformanceReport }>(
          `/api/chart/strategies/${encodeURIComponent(target.id)}/report`,
        );
        report = payload.report;
      }
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
    }
    loading = false;
    render();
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