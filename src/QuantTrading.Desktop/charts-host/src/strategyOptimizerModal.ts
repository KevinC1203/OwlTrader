import { getJson, sendJson } from './settingsApi';
import type { ChartStrategyDocument, ChartStrategyEntry, RegisteredStrategy } from './strategyListPanel';
import { findParamValue } from './strategySettingsModal';
import {
  countValuesForRange,
  defaultOptimizationRange,
  formatSimulationCount,
  totalSimulationCount,
  type OptimizerParamRow,
} from './strategyOptimizationMath';
import { bringModalToFront } from './modalStack';
import type { OptimizationReportCache } from './strategyOptimizationReportModal';

export type StrategyOptimizerModalOptions = {
  registered: RegisteredStrategy[];
  onApplyParameters: (entry: ChartStrategyEntry, parameters: Record<string, string>) => Promise<void>;
  onRunBacktest: (entry: ChartStrategyEntry) => Promise<void>;
  onOpenOptimizationReport?: (
    entry: ChartStrategyEntry,
    cache: OptimizationReportCache | null,
  ) => Promise<void>;
};

type TabId = 'params' | 'criteria' | 'results';

type OptimizeResultRow = {
  rank: number;
  parameters: Record<string, string>;
  netProfit: number;
  tradeCount: number;
  winRate: number;
  profitFactor: number;
  maxDrawdown: number;
  sharpeRatio: number;
  returnOverMaxDrawdown: number;
};

type OptimizerPresetParamRange = {
  paramName: string;
  enabled: boolean;
  min: number;
  max: number;
  step: number;
};

type OptimizerParameterPreset = {
  presetName: string;
  strategyName: string;
  ranges: OptimizerPresetParamRange[];
};

type OptimizerPresetStore = {
  presets: OptimizerParameterPreset[];
};

type WalkForwardPayload = {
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
};

export function mountStrategyOptimizerModal(
  host: HTMLElement,
  options: StrategyOptimizerModalOptions,
): {
  open: (entry: ChartStrategyEntry) => void;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let activeEntry: ChartStrategyEntry | null = null;
  let activeTab: TabId = 'params';
  let method: 'exhaustive' | 'genetic' = 'exhaustive';
  let walkForwardEnabled = false;
  let loading = false;
  let elapsedMs = 0;
  let paramRows: Array<OptimizerParamRow & { name: string; displayName: string; current: string }> = [];
  let results: OptimizeResultRow[] = [];
  let walkForward: WalkForwardPayload | null = null;
  let lastOptimizationCache: OptimizationReportCache | null = null;
  let evaluatedCombinations = 0;
  let totalCombinations = 0;
  let statusMsg = '';
  let allPresets: OptimizerParameterPreset[] = [];
  let selectedPresetName = '';

  const overlay = document.createElement('div');
  overlay.className = 'owl-modal owl-strategy-modal owl-optimizer-modal';
  overlay.hidden = true;
  host.append(overlay);

  let genetic = { populationSize: 30, generations: 20, mutationRate: 0.15 };
  let liveCountsBound = false;
  let walkForwardCfg = { inSampleSize: 200, outOfSampleSize: 50, unit: 'bars', anchored: false };
  let criteria = { objective: 'netProfit', minTrades: 0, topN: 10 };

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  function rebuildParamRows(): void {
    if (!activeEntry) return;
    const strat = options.registered.find((s) => s.id === activeEntry!.strategyId);
    paramRows = (strat?.parameters ?? [])
      .filter((p) => p.kind === 'Int32' || p.kind === 'Decimal' || p.kind === 'Double')
      .map((p, idx) => {
        const current = findParamValue(activeEntry!.strategyParameters, p.name) ?? p.defaultValue ?? '0';
        const range = defaultOptimizationRange(current, p.kind, p.min, p.max, p.step);
        return {
          name: p.name,
          displayName: p.displayName,
          current,
          enabled: idx < 2,
          start: range.start,
          end: range.end,
          step: range.step,
        };
      });
  }

  function syncParamRowsFromInputs(): void {
    if (!overlay.isConnected) return;
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-enabled]').forEach((el) => {
      const idx = Number(el.dataset.optEnabled);
      if (paramRows[idx]) paramRows[idx].enabled = el.checked;
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-start]').forEach((el) => {
      const idx = Number(el.dataset.optStart);
      if (paramRows[idx]) paramRows[idx].start = Number(el.value);
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-end]').forEach((el) => {
      const idx = Number(el.dataset.optEnd);
      if (paramRows[idx]) paramRows[idx].end = Number(el.value);
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-step]').forEach((el) => {
      const idx = Number(el.dataset.optStep);
      if (paramRows[idx]) paramRows[idx].step = Number(el.value);
    });
  }

  function presetsForActiveStrategy(): OptimizerParameterPreset[] {
    if (!activeEntry) return [];
    const id = activeEntry.strategyId;
    const display = activeEntry.displayName ?? '';
    return allPresets.filter(
      (p) =>
        p.strategyName === id ||
        (display.length > 0 && p.strategyName === display) ||
        p.strategyName.localeCompare(id, undefined, { sensitivity: 'accent' }) === 0,
    );
  }

  async function loadOptimizerPresets(): Promise<void> {
    try {
      const store = await getJson<OptimizerPresetStore>('/api/strategies/optimizer/presets');
      allPresets = store.presets ?? [];
      const matches = presetsForActiveStrategy();
      if (selectedPresetName && !matches.some((p) => p.presetName === selectedPresetName)) {
        selectedPresetName = '';
      }
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
    }
  }

  function applyPreset(preset: OptimizerParameterPreset): void {
    for (const range of preset.ranges) {
      const row = paramRows.find((r) => r.name === range.paramName);
      if (!row) continue;
      row.enabled = range.enabled;
      row.start = Number(range.min);
      row.end = Number(range.max);
      row.step = Number(range.step);
    }
    selectedPresetName = preset.presetName;
    render();
  }

  async function savePresetFromRows(): Promise<void> {
    if (!activeEntry) return;
    syncParamRowsFromInputs();
    const name = globalThis.prompt('預設檔名稱');
    if (!name?.trim()) return;
    try {
      await sendJson<OptimizerPresetStore>('/api/strategies/optimizer/presets', 'POST', {
        presetName: name.trim(),
        strategyName: activeEntry.strategyId,
        ranges: paramRows.map((r) => ({
          paramName: r.name,
          enabled: r.enabled,
          min: r.start,
          max: r.end,
          step: r.step,
        })),
      });
      selectedPresetName = name.trim();
      await loadOptimizerPresets();
      statusMsg = `已儲存預設檔「${name.trim()}」`;
      render();
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
      render();
    }
  }

  async function deleteSelectedPreset(): Promise<void> {
    if (!selectedPresetName) return;
    if (!globalThis.confirm(`刪除預設檔「${selectedPresetName}」？`)) return;
    try {
      await sendJson<OptimizerPresetStore>(
        `/api/strategies/optimizer/presets/${encodeURIComponent(selectedPresetName)}`,
        'DELETE',
      );
      selectedPresetName = '';
      await loadOptimizerPresets();
      statusMsg = '已刪除預設檔';
      render();
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
      render();
    }
  }

  function renderPresetBar(): string {
    const matches = presetsForActiveStrategy();
    const options = matches
      .map(
        (p) =>
          `<option value="${escapeHtml(p.presetName)}" ${p.presetName === selectedPresetName ? 'selected' : ''}>${escapeHtml(p.presetName)}</option>`,
      )
      .join('');
    return `<section class="owl-optimizer-preset-bar">
      <span class="owl-optimizer-preset-bar__title">參數預設檔</span>
      <select class="owl-modal__input owl-optimizer-preset-select" data-preset-select>
        <option value="">— 選擇預設檔 —</option>
        ${options}
      </select>
      <button type="button" class="oac-btn oac-btn--secondary oac-btn--compact" data-preset-apply ${selectedPresetName ? '' : 'disabled'}>套用</button>
      <button type="button" class="oac-btn oac-btn--secondary oac-btn--compact" data-preset-save>儲存預設</button>
      <button type="button" class="oac-btn oac-btn--ghost oac-btn--compact" data-preset-delete ${selectedPresetName ? '' : 'disabled'}>刪除</button>
    </section>`;
  }

  function refreshOptimizerCounts(): void {
    syncParamRowsFromInputs();
    paramRows.forEach((row, idx) => {
      const cell = overlay.querySelector(`[data-opt-count="${idx}"]`);
      if (cell) cell.textContent = String(countValuesForRange(row));
    });
    const totalEl = overlay.querySelector('[data-opt-sim-total]');
    if (totalEl) totalEl.textContent = formatSimulationCount(totalSimulationCount(paramRows));
  }

  function renderParamTable(): string {
    const simCount = formatSimulationCount(totalSimulationCount(paramRows));
    const header = `<tr>
      <th><input type="checkbox" data-opt-select-all ${paramRows.every((r) => r.enabled) ? 'checked' : ''}/></th>
      <th>策略名稱</th><th>參數名稱</th><th>現值</th><th>起始值</th><th>結束值</th><th>遞增值</th><th>計算次數</th>
    </tr>`;
    const rows = paramRows
      .map((r, idx) => {
        const count = countValuesForRange(r);
        return `<tr>
          <td><input type="checkbox" data-opt-enabled="${idx}" ${r.enabled ? 'checked' : ''}/></td>
          <td>${escapeHtml(activeEntry?.displayName ?? activeEntry?.strategyId ?? '')}</td>
          <td>${escapeHtml(r.displayName)}</td>
          <td class="owl-tabnum">${escapeHtml(r.current)}</td>
          <td><input class="owl-modal__input owl-tabnum" type="number" data-opt-start="${idx}" value="${r.start}"/></td>
          <td><input class="owl-modal__input owl-tabnum" type="number" data-opt-end="${idx}" value="${r.end}"/></td>
          <td><input class="owl-modal__input owl-tabnum" type="number" data-opt-step="${idx}" value="${r.step}" step="any"/></td>
          <td class="owl-tabnum" data-opt-count="${idx}">${count}</td>
        </tr>`;
      })
      .join('');
    return `<div class="owl-optimizer-param-panel">
      <div class="owl-optimizer-table-wrap">
        <table class="owl-optimizer-table"><thead>${header}</thead><tbody>${rows || '<tr><td colspan="8" class="owl-muted">此策略沒有可最佳化的數值參數。</td></tr>'}</tbody></table>
      </div>
      <div class="owl-optimizer-table-footer">模擬次數: <strong class="owl-tabnum" data-opt-sim-total>${simCount}</strong></div>
    </div>`;
  }

  function renderResults(): string {
    if (results.length === 0) {
      return `<p class="owl-muted">尚未執行最佳化。</p>`;
    }
    const head = `<tr><th>排名</th><th>參數</th><th>淨利</th><th>交易</th><th>勝率</th><th>獲利因子</th><th>最大回撤</th><th>夏普</th><th></th></tr>`;
    const body = results
      .map((r) => {
        const paramStr = Object.entries(r.parameters)
          .map(([k, v]) => `${k}=${v}`)
          .join(', ');
        return `<tr>
          <td class="owl-tabnum">${r.rank}</td>
          <td>${escapeHtml(paramStr)}</td>
          <td class="owl-tabnum">${r.netProfit.toFixed(0)}</td>
          <td class="owl-tabnum">${r.tradeCount}</td>
          <td class="owl-tabnum">${(r.winRate * 100).toFixed(1)}%</td>
          <td class="owl-tabnum">${Number.isFinite(r.profitFactor) ? r.profitFactor.toFixed(2) : '∞'}</td>
          <td class="owl-tabnum">${r.maxDrawdown.toFixed(0)}</td>
          <td class="owl-tabnum">${r.sharpeRatio.toFixed(2)}</td>
          <td><button type="button" class="oac-btn oac-btn--secondary oac-btn--compact" data-apply-rank="${r.rank}">套用參數</button></td>
        </tr>`;
      })
      .join('');
    let wf = '';
    if (walkForward) {
      const wfRows = walkForward.windows
        .map(
          (w) =>
            `<tr><td>${w.index}</td><td>${w.isStart}–${w.isEnd}</td><td>${w.oosStart}–${w.oosEnd}</td>
            <td class="owl-tabnum">${w.isNetProfit.toFixed(0)}</td><td class="owl-tabnum">${w.oosNetProfit.toFixed(0)}</td>
            <td class="owl-tabnum">${w.oosTradeCount}</td><td class="owl-tabnum">${(w.oosWinRate * 100).toFixed(1)}%</td></tr>`,
        )
        .join('');
      wf = `<h3 class="owl-modal__section-title">Walk-Forward IS／OOS 視窗</h3>
        <div class="owl-optimizer-table-wrap"><table class="owl-optimizer-table"><thead><tr><th>#</th><th>IS bars</th><th>OOS bars</th><th>IS 淨利</th><th>OOS 淨利</th><th>OOS 交易</th><th>OOS 勝率</th></tr></thead><tbody>${wfRows}</tbody></table></div>
        <p class="owl-muted">合計 OOS 淨利 ${walkForward.combinedOosNetProfit.toFixed(0)} · 交易 ${walkForward.combinedOosTrades} · WFE ${(walkForward.efficiencyRatio * 100).toFixed(1)}%</p>`;
    }
    return `<div class="owl-optimizer-table-wrap owl-optimizer-results-table"><table class="owl-optimizer-table"><thead>${head}</thead><tbody>${body}</tbody></table></div>${wf}`;
  }

  function render(): void {
    if (!visible || !activeEntry) {
      overlay.hidden = true;
      return;
    }
    overlay.hidden = false;
    const tabBtn = (id: TabId, label: string) =>
      `<button type="button" class="owl-modal__tab ${activeTab === id ? 'is-active' : ''}" data-tab="${id}">${label}</button>`;

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-optimizer-dialog" role="dialog" aria-modal="true">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">策略最佳化 · ${escapeHtml(activeEntry.displayName ?? activeEntry.strategyId)}</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close>×</button>
        </header>
        ${renderPresetBar()}
        <section class="owl-optimizer-method">
          <label class="owl-check"><input type="radio" name="opt-method" value="exhaustive" ${method === 'exhaustive' ? 'checked' : ''}/> 窮舉（Exhaustive）</label>
          <label class="owl-check"><input type="radio" name="opt-method" value="genetic" ${method === 'genetic' ? 'checked' : ''}/> 基因演算法（Genetic）</label>
          ${method === 'genetic' ? `<span class="owl-optimizer-inline">
            <label>族群 <input class="owl-modal__input owl-tabnum" type="number" data-gen-pop value="${genetic.populationSize}" min="4"/></label>
            <label>世代 <input class="owl-modal__input owl-tabnum" type="number" data-gen-gen value="${genetic.generations}" min="1"/></label>
            <label>突變率 <input class="owl-modal__input owl-tabnum" type="number" data-gen-mut step="0.01" value="${genetic.mutationRate}"/></label>
          </span>` : ''}
          <label class="owl-check owl-optimizer-wf"><input type="checkbox" data-wf-enabled ${walkForwardEnabled ? 'checked' : ''}/> Walk Forward</label>
          ${walkForwardEnabled ? `<span class="owl-optimizer-inline">
            <label>IS <input class="owl-modal__input owl-tabnum" type="number" data-wf-is value="${walkForwardCfg.inSampleSize}"/></label>
            <label>OOS <input class="owl-modal__input owl-tabnum" type="number" data-wf-oos value="${walkForwardCfg.outOfSampleSize}"/></label>
            <select class="owl-modal__input" data-wf-unit>
              <option value="bars" ${walkForwardCfg.unit === 'bars' ? 'selected' : ''}>Bars</option>
              <option value="days" ${walkForwardCfg.unit === 'days' ? 'selected' : ''}>Days</option>
              <option value="percent" ${walkForwardCfg.unit === 'percent' ? 'selected' : ''}>Percent</option>
            </select>
            <label class="owl-check"><input type="checkbox" data-wf-anchored ${walkForwardCfg.anchored ? 'checked' : ''}/> Anchored</label>
          </span>` : ''}
        </section>
        <nav class="owl-modal__tabs">${tabBtn('params', '可最佳化參數')}${tabBtn('criteria', '最佳化條件')}${tabBtn('results', '最佳化結果')}</nav>
        <div class="owl-modal__body">
          <section class="owl-modal__panel" data-tab-panel="params"${activeTab === 'params' ? '' : ' hidden'}>${renderParamTable()}</section>
          <section class="owl-modal__panel" data-tab-panel="criteria"${activeTab === 'criteria' ? '' : ' hidden'}>
            <label class="owl-field"><span>最佳化目標</span>
              <select class="owl-modal__input" data-criteria-objective>
                <option value="netProfit" ${criteria.objective === 'netProfit' ? 'selected' : ''}>淨利</option>
                <option value="sharpeRatio" ${criteria.objective === 'sharpeRatio' ? 'selected' : ''}>夏普比率</option>
                <option value="profitFactor" ${criteria.objective === 'profitFactor' ? 'selected' : ''}>獲利因子</option>
                <option value="returnOverMaxDrawdown" ${criteria.objective === 'returnOverMaxDrawdown' ? 'selected' : ''}>淨利÷最大回撤</option>
                <option value="winRate" ${criteria.objective === 'winRate' ? 'selected' : ''}>勝率</option>
              </select>
            </label>
            <label class="owl-field"><span>最少交易次數</span><input class="owl-modal__input" type="number" data-criteria-min-trades value="${criteria.minTrades}" min="0"/></label>
            <label class="owl-field"><span>回傳前 N 名</span><input class="owl-modal__input" type="number" data-criteria-topn value="${criteria.topN}" min="1"/></label>
          </section>
          <section class="owl-modal__panel" data-tab-panel="results"${activeTab === 'results' ? '' : ' hidden'}>${renderResults()}</section>
        </div>
        <footer class="owl-modal__footer">
          <span class="owl-muted">${loading ? '最佳化進行中…' : statusMsg}${elapsedMs ? ` · ${elapsedMs}ms` : ''}</span>
          <button type="button" class="oac-btn oac-btn--secondary" data-open-opt-report ${results.length === 0 ? 'disabled' : ''}>開啟最佳化報表</button>
          <button type="button" class="oac-btn oac-btn--primary" data-run ${loading ? 'disabled' : ''}>開始最佳化</button>
          <button type="button" class="oac-btn oac-btn--ghost" data-close>關閉</button>
        </footer>
      </div>`;
    bind();
  }

  function syncFromDom(): void {
    const m = overlay.querySelector<HTMLInputElement>('input[name="opt-method"]:checked')?.value;
    if (m === 'genetic' || m === 'exhaustive') method = m;
    walkForwardEnabled = overlay.querySelector<HTMLInputElement>('[data-wf-enabled]')?.checked === true;
    genetic = {
      populationSize: Number(overlay.querySelector<HTMLInputElement>('[data-gen-pop]')?.value) || genetic.populationSize,
      generations: Number(overlay.querySelector<HTMLInputElement>('[data-gen-gen]')?.value) || genetic.generations,
      mutationRate: Number(overlay.querySelector<HTMLInputElement>('[data-gen-mut]')?.value) || genetic.mutationRate,
    };
    walkForwardCfg = {
      inSampleSize: Number(overlay.querySelector<HTMLInputElement>('[data-wf-is]')?.value) || walkForwardCfg.inSampleSize,
      outOfSampleSize: Number(overlay.querySelector<HTMLInputElement>('[data-wf-oos]')?.value) || walkForwardCfg.outOfSampleSize,
      unit: overlay.querySelector<HTMLSelectElement>('[data-wf-unit]')?.value ?? walkForwardCfg.unit,
      anchored: overlay.querySelector<HTMLInputElement>('[data-wf-anchored]')?.checked === true,
    };
    criteria = {
      objective: overlay.querySelector<HTMLSelectElement>('[data-criteria-objective]')?.value ?? criteria.objective,
      minTrades: Number(overlay.querySelector<HTMLInputElement>('[data-criteria-min-trades]')?.value) || 0,
      topN: Number(overlay.querySelector<HTMLInputElement>('[data-criteria-topn]')?.value) || 10,
    };
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-enabled]').forEach((el) => {
      const idx = Number(el.dataset.optEnabled);
      if (paramRows[idx]) paramRows[idx].enabled = el.checked;
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-start]').forEach((el) => {
      const idx = Number(el.dataset.optStart);
      if (paramRows[idx]) paramRows[idx].start = Number(el.value);
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-end]').forEach((el) => {
      const idx = Number(el.dataset.optEnd);
      if (paramRows[idx]) paramRows[idx].end = Number(el.value);
    });
    overlay.querySelectorAll<HTMLInputElement>('[data-opt-step]').forEach((el) => {
      const idx = Number(el.dataset.optStep);
      if (paramRows[idx]) paramRows[idx].step = Number(el.value);
    });
  }

  async function runOptimization(): Promise<void> {
    if (!activeEntry || loading) return;
    syncFromDom();
    loading = true;
    statusMsg = '';
    render();
    const t0 = performance.now();
    try {
      const payload = await sendJson<{
        elapsedMs: number;
        totalCombinations: number;
        evaluatedCombinations: number;
        results: OptimizeResultRow[];
        walkForward: WalkForwardPayload | null;
      }>(`/api/chart/strategies/${encodeURIComponent(activeEntry.id)}/optimize`, 'POST', {
        method,
        genetic: { ...genetic, crossoverRate: 0.8, elitismCount: 2 },
        walkForward: { enabled: walkForwardEnabled, ...walkForwardCfg },
        parameterRanges: paramRows.map((r) => ({
          name: r.name,
          enabled: r.enabled,
          start: String(r.start),
          end: String(r.end),
          step: String(r.step),
        })),
        objective: criteria.objective,
        minTrades: criteria.minTrades,
        topN: criteria.topN,
      });
      results = payload.results ?? [];
      walkForward = payload.walkForward ?? null;
      elapsedMs = payload.elapsedMs ?? Math.round(performance.now() - t0);
      evaluatedCombinations = payload.evaluatedCombinations ?? results.length;
      totalCombinations = payload.totalCombinations ?? results.length;
      const wfMethod = walkForwardEnabled;
      lastOptimizationCache = {
        method: wfMethod ? 'walkForward' : method,
        walkForwardEnabled: wfMethod,
        totalCombinations,
        evaluatedCombinations,
        elapsedMs,
        ranAtUtc: new Date().toISOString(),
        results: results.map((r) => ({ ...r, totalFees: 0 })),
        walkForward: walkForward
          ? {
              windows: walkForward.windows,
              combinedOosNetProfit: walkForward.combinedOosNetProfit,
              combinedOosTrades: walkForward.combinedOosTrades,
              combinedOosMaxDrawdown: walkForward.combinedOosMaxDrawdown,
              efficiencyRatio: walkForward.efficiencyRatio,
            }
          : null,
      };
      statusMsg = `完成 ${results.length} 筆結果`;
      activeTab = 'results';
    } catch (err) {
      statusMsg = err instanceof Error ? err.message : String(err);
    }
    loading = false;
    render();
  }

  function bind(): void {
    if (!liveCountsBound) {
      liveCountsBound = true;
      overlay.addEventListener('input', (ev) => {
        const target = ev.target as HTMLElement;
        if (target.matches('[data-opt-start], [data-opt-end], [data-opt-step]')) {
          refreshOptimizerCounts();
        }
      });
      overlay.addEventListener('change', (ev) => {
        const target = ev.target as HTMLElement;
        if (target.matches('[data-opt-enabled]')) {
          refreshOptimizerCounts();
        }
        if (target.matches('[data-opt-select-all]')) {
          const checked = (target as HTMLInputElement).checked;
          paramRows.forEach((r) => {
            r.enabled = checked;
          });
          overlay.querySelectorAll<HTMLInputElement>('[data-opt-enabled]').forEach((el) => {
            el.checked = checked;
          });
          refreshOptimizerCounts();
        }
      });
    }

    overlay.querySelectorAll('[data-close]').forEach((el) => el.addEventListener('click', close));
    overlay.querySelector<HTMLSelectElement>('[data-preset-select]')?.addEventListener('change', (ev) => {
      selectedPresetName = (ev.target as HTMLSelectElement).value;
      render();
    });
    overlay.querySelector('[data-preset-apply]')?.addEventListener('click', () => {
      const preset = presetsForActiveStrategy().find((p) => p.presetName === selectedPresetName);
      if (preset) applyPreset(preset);
    });
    overlay.querySelector('[data-preset-save]')?.addEventListener('click', () => void savePresetFromRows());
    overlay.querySelector('[data-preset-delete]')?.addEventListener('click', () => void deleteSelectedPreset());
    overlay.querySelector('[data-run]')?.addEventListener('click', () => void runOptimization());
    overlay.querySelector('[data-open-opt-report]')?.addEventListener('click', () => {
      if (!activeEntry || !lastOptimizationCache || !options.onOpenOptimizationReport) return;
      void options.onOpenOptimizationReport(activeEntry, lastOptimizationCache);
    });
    overlay.querySelectorAll('[data-tab]').forEach((btn) => {
      btn.addEventListener('click', () => {
        syncFromDom();
        activeTab = (btn as HTMLElement).dataset.tab as TabId;
        render();
      });
    });
    overlay.querySelectorAll('input[name="opt-method"], [data-wf-enabled]').forEach((el) => {
      el.addEventListener('change', () => {
        syncFromDom();
        render();
      });
    });
    overlay.querySelectorAll('[data-apply-rank]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const rank = Number((btn as HTMLElement).dataset.applyRank);
        const row = results.find((r) => r.rank === rank);
        if (!row || !activeEntry) return;
        void options.onApplyParameters(activeEntry, row.parameters).then(() => options.onRunBacktest(activeEntry!));
      });
    });
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  function open(entry: ChartStrategyEntry): void {
    bringModalToFront(overlay);
    activeEntry = entry;
    visible = true;
    activeTab = 'params';
    results = [];
    walkForward = null;
    statusMsg = '';
    elapsedMs = 0;
    selectedPresetName = '';
    rebuildParamRows();
    render();
    void loadOptimizerPresets().then(() => render());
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