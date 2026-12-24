import { bringModalToFront } from './modalStack';
import { getJson } from './settingsApi';
import type { ChartStrategyEntry } from './strategyListPanel';
import {
  formatPercent,
  formatRatio,
  formatTwd,
  optimizationMethodLabel,
  optimizationRowsToCsv,
  sortOptimizationRows,
  type OptimizationReportRow,
  type SortDir,
} from './strategyReportFormat';

export type OptimizationReportCache = {
  method: string;
  walkForwardEnabled: boolean;
  totalCombinations: number;
  evaluatedCombinations: number;
  elapsedMs: number;
  ranAtUtc?: string | null;
  results: OptimizationReportRow[];
  walkForward?: {
    windows: Array<{
      index: number;
      isStart: number;
      isEnd: number;
      oosStart: number;
      oosEnd: number;
      isNetProfit: number;
      oosNetProfit: number;
      oosTradeCount: number;
      oosWinRate: number;
      oosMaxDrawdown: number;
    }>;
    combinedOosNetProfit: number;
    combinedOosTrades: number;
    combinedOosMaxDrawdown: number;
    efficiencyRatio: number;
  } | null;
};

export type StrategyOptimizationReportModalOptions = {
  onApplyParameters: (entry: ChartStrategyEntry, parameters: Record<string, string>) => Promise<void>;
  onOpenBacktestReport: (
    entry: ChartStrategyEntry,
    parameters: Record<string, string>,
  ) => Promise<void>;
};

type SortKey = keyof OptimizationReportRow | 'params';

export function mountStrategyOptimizationReportModal(
  host: HTMLElement,
  options: StrategyOptimizationReportModalOptions,
): {
  open: (entry: ChartStrategyEntry, cache?: OptimizationReportCache | null) => Promise<void>;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let entry: ChartStrategyEntry | null = null;
  let cache: OptimizationReportCache | null = null;
  let sortKey: SortKey = 'rank';
  let sortDir: SortDir = 'asc';
  let statusMsg = '';
  let loading = false;

  const overlay = document.createElement('div');
  overlay.className = 'owl-modal owl-strategy-modal owl-optimization-report-modal';
  overlay.hidden = true;
  host.append(overlay);

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  function sortIndicator(key: SortKey): string {
    if (sortKey !== key) return '';
    return sortDir === 'asc' ? ' ↑' : ' ↓';
  }

  function renderBarChart(rows: OptimizationReportRow[]): string {
    const top = rows.slice(0, Math.min(8, rows.length));
    if (top.length === 0) return '';
    const maxProfit = Math.max(...top.map((r) => Math.abs(r.netProfit)), 1);
    const maxDd = Math.max(...top.map((r) => r.maxDrawdown), 1);
  const bars = top
      .map((r) => {
        const pw = (Math.abs(r.netProfit) / maxProfit) * 100;
        const dw = (r.maxDrawdown / maxDd) * 100;
        const profitClass = r.netProfit >= 0 ? 'owl-opt-bar--profit' : 'owl-opt-bar--neg';
        return `<div class="owl-opt-bar-row">
          <span class="owl-opt-bar-label">#${r.rank}</span>
          <span class="owl-opt-bar-track"><span class="owl-opt-bar ${profitClass}" style="width:${pw.toFixed(1)}%"></span></span>
          <span class="owl-opt-bar-track"><span class="owl-opt-bar owl-opt-bar--dd" style="width:${dw.toFixed(1)}%"></span></span>
        </div>`;
      })
      .join('');
    return `<h3 class="owl-modal__section-title">淨利 vs 最大回撤（前 ${top.length} 名）</h3><div class="owl-opt-bar-chart">${bars}</div>`;
  }

  function renderTable(): string {
    if (!cache) return '';
    const rows = sortOptimizationRows(cache.results, sortKey, sortDir);
    const th = (key: SortKey, label: string) =>
      `<th><button type="button" class="owl-report-sort" data-sort="${key}">${label}${sortIndicator(key)}</button></th>`;

    const body = rows
      .map((r) => {
        const paramStr = Object.entries(r.parameters)
          .map(([k, v]) => `${k}=${v}`)
          .join(', ');
        return `<tr>
          <td class="owl-tabnum">${r.rank}</td>
          <td class="owl-opt-params-cell">${escapeHtml(paramStr)}</td>
          <td class="owl-tabnum ${r.netProfit >= 0 ? 'owl-pnl--pos' : 'owl-pnl--neg'}">${formatTwd(r.netProfit)}</td>
          <td class="owl-tabnum">${r.tradeCount}</td>
          <td class="owl-tabnum">${formatPercent(r.winRate * 100)}</td>
          <td class="owl-tabnum">${formatRatio(r.profitFactor)}</td>
          <td class="owl-tabnum">${formatTwd(r.maxDrawdown)}</td>
          <td class="owl-tabnum">${formatRatio(r.returnOverMaxDrawdown)}</td>
          <td class="owl-tabnum">${formatRatio(r.sharpeRatio)}</td>
          <td class="owl-report-actions">
            <button type="button" class="oac-btn oac-btn--secondary oac-btn--compact" data-apply-rank="${r.rank}">套用參數</button>
            <button type="button" class="oac-btn oac-btn--ghost oac-btn--compact" data-bt-rank="${r.rank}">回測報表</button>
          </td>
        </tr>`;
      })
      .join('');

    return `<div class="owl-report-toolbar">
      <button type="button" class="oac-btn oac-btn--secondary" data-export-csv>匯出 CSV</button>
    </div>
    <div class="owl-optimizer-table-wrap owl-optimization-report-table">
      <table class="owl-optimizer-table owl-report-table">
        <thead><tr>
          ${th('rank', '排名')}
          ${th('params', '參數組合')}
          ${th('netProfit', '淨利')}
          ${th('tradeCount', '交易次數')}
          <th><button type="button" class="owl-report-sort" data-sort="winRate">勝率${sortIndicator('winRate')}</button></th>
          ${th('profitFactor', '獲利因子')}
          ${th('maxDrawdown', '最大回撤')}
          ${th('returnOverMaxDrawdown', '報酬回撤比')}
          ${th('sharpeRatio', '夏普值')}
          <th>操作</th>
        </tr></thead>
        <tbody>${body || '<tr><td colspan="11" class="owl-muted">尚無最佳化結果</td></tr>'}</tbody>
      </table>
    </div>`;
  }

  function renderWalkForward(): string {
    const wf = cache?.walkForward;
    if (!wf || wf.windows.length === 0) return '';
    const rows = wf.windows
      .map(
        (w) => `<tr>
        <td>${w.index}</td>
        <td class="owl-tabnum">${w.isStart}–${w.isEnd}</td>
        <td class="owl-tabnum">${w.oosStart}–${w.oosEnd}</td>
        <td class="owl-tabnum">${formatTwd(w.isNetProfit)}</td>
        <td class="owl-tabnum">${formatTwd(w.oosNetProfit)}</td>
        <td class="owl-tabnum">${w.oosTradeCount}</td>
        <td class="owl-tabnum">${formatPercent(w.oosWinRate * 100)}</td>
      </tr>`,
      )
      .join('');
    return `<h3 class="owl-modal__section-title">Walk-Forward IS／OOS 視窗</h3>
      <div class="owl-optimizer-table-wrap"><table class="owl-optimizer-table"><thead><tr><th>#</th><th>IS</th><th>OOS</th><th>IS 淨利</th><th>OOS 淨利</th><th>OOS 交易</th><th>OOS 勝率</th></tr></thead><tbody>${rows}</tbody></table></div>`;
  }

  function renderSummary(): string {
    if (!cache) return '';
    const best = cache.results[0];
    const wf = cache.walkForward;
    return `<div class="owl-opt-report-summary">
      <span>方法 <strong>${optimizationMethodLabel(cache.method, cache.walkForwardEnabled)}</strong></span>
      <span>評估 <strong class="owl-tabnum">${cache.evaluatedCombinations}</strong>／${cache.totalCombinations}</span>
      <span>耗時 <strong class="owl-tabnum">${cache.elapsedMs}</strong> ms</span>
      ${best ? `<span>最佳淨利 <strong class="owl-tabnum ${best.netProfit >= 0 ? 'owl-pnl--pos' : 'owl-pnl--neg'}">${formatTwd(best.netProfit)}</strong></span>` : ''}
      ${wf ? `<span>OOS 淨利 <strong class="owl-tabnum">${formatTwd(wf.combinedOosNetProfit)}</strong> · WFE <strong>${formatPercent(wf.efficiencyRatio * 100)}</strong></span>` : ''}
    </div>`;
  }

  function render(): void {
    if (!visible) {
      overlay.hidden = true;
      return;
    }
    overlay.hidden = false;
    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-optimization-report-dialog" role="dialog" aria-modal="true">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">最佳化報表 · ${escapeHtml(entry?.displayName ?? entry?.strategyId ?? '')}</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
        </header>
        ${renderSummary()}
        <div class="owl-modal__body owl-optimization-report-body">
          ${loading ? `<p class="owl-muted">載入中…</p>` : statusMsg ? `<p class="owl-error">${escapeHtml(statusMsg)}</p>` : ''}
          ${renderTable()}
          ${renderWalkForward()}
          ${cache ? renderBarChart(sortOptimizationRows(cache.results, 'netProfit', 'desc')) : ''}
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>關閉</button>
        </footer>
      </div>`;

    overlay.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
    overlay.querySelectorAll('[data-sort]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const key = (btn as HTMLElement).dataset.sort as SortKey;
        if (sortKey === key) sortDir = sortDir === 'asc' ? 'desc' : 'asc';
        else {
          sortKey = key;
          sortDir = 'asc';
        }
        render();
      });
    });
    overlay.querySelector('[data-export-csv]')?.addEventListener('click', () => {
      if (!cache) return;
      const blob = new Blob([`\uFEFF${optimizationRowsToCsv(cache.results)}`], { type: 'text/csv;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `optimization-${entry?.id ?? 'report'}.csv`;
      a.click();
      URL.revokeObjectURL(url);
    });
    overlay.querySelectorAll('[data-apply-rank]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const rank = Number((btn as HTMLElement).dataset.applyRank);
        const row = cache?.results.find((r) => r.rank === rank);
        if (row && entry) void options.onApplyParameters(entry, row.parameters);
      });
    });
    overlay.querySelectorAll('[data-bt-rank]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const rank = Number((btn as HTMLElement).dataset.btRank);
        const row = cache?.results.find((r) => r.rank === rank);
        if (entry && row) void options.onOpenBacktestReport(entry, row.parameters);
      });
    });
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  async function open(target: ChartStrategyEntry, initial?: OptimizationReportCache | null): Promise<void> {
    bringModalToFront(overlay);
    entry = target;
    visible = true;
    statusMsg = '';
    cache = initial ?? null;
    loading = !cache;
    render();
    try {
      if (!cache) {
        const payload = await getJson<{ report: OptimizationReportCache }>(
          `/api/chart/strategies/${encodeURIComponent(target.id)}/optimization/report`,
        );
        cache = payload.report;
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