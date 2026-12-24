import { getJson, sendJson } from './settingsApi';
import type { ChartStrategyEntry, ChartStrategyDocument, RegisteredStrategy } from './strategyListPanel';

export type StrategySettingsModalOptions = {
  registered: RegisteredStrategy[];
  localInstruments: string[];
  getAccountId: () => string | undefined;
  onSave: (entry: ChartStrategyEntry, doc: ChartStrategyDocument) => Promise<void>;
};

type ParameterDto = {
  name: string;
  displayName: string;
  kind: string;
  defaultValue: string;
  min?: number | null;
  max?: number | null;
  step?: number | null;
};

export function serializeStrategyEntryForApi(entry: ChartStrategyEntry): ChartStrategyEntry {
  return {
    ...entry,
    strategyParameters: { ...entry.strategyParameters },
    referenceSeries: entry.referenceSeries?.map((r) => ({ ...r })) ?? [],
  };
}

export function buildParameterFields(
  strategy: RegisteredStrategy & { parameters?: ParameterDto[] },
  values: Record<string, string>,
): Record<string, string> {
  const next = { ...values };
  for (const p of strategy.parameters ?? []) {
    if (next[p.name] === undefined) {
      next[p.name] = p.defaultValue ?? '';
    }
  }
  return next;
}

export function mountStrategySettingsModal(
  host: HTMLElement,
  options: StrategySettingsModalOptions,
): {
  open: (entry: ChartStrategyEntry, doc: ChartStrategyDocument) => void;
  close: () => void;
  destroy: () => void;
} {
  let visible = false;
  let activeEntry: ChartStrategyEntry | null = null;
  let activeDoc: ChartStrategyDocument | null = null;
  let activeTab: 'strategy' | 'data' | 'cost' | 'execution' = 'strategy';
  let compileErrors: string[] = [];
  let scriptSource = '';

  const overlay = document.createElement('div');
  overlay.className = 'owl-strategy-modal';
  overlay.hidden = true;
  host.append(overlay);

  function escapeHtml(v: string): string {
    return v.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
  }

  function selectedStrategy(): (RegisteredStrategy & { parameters?: ParameterDto[] }) | undefined {
    if (!activeEntry) return undefined;
    return options.registered.find((s) => s.id === activeEntry!.strategyId) as
      | (RegisteredStrategy & { parameters?: ParameterDto[] })
      | undefined;
  }

  function renderTabs(): string {
    const tabs = [
      ['strategy', '策略與參數'],
      ['data', '資料設定'],
      ['cost', '成本設定'],
      ['execution', '下單與部位'],
    ] as const;
    return tabs
      .map(
        ([id, label]) =>
          `<button type="button" class="owl-strategy-modal__tab ${activeTab === id ? 'is-active' : ''}" data-tab="${id}">${label}</button>`,
      )
      .join('');
  }

  function renderParameterInputs(): string {
    const strat = selectedStrategy();
    if (!activeEntry || !strat) return '';
    const params = buildParameterFields(strat, activeEntry.strategyParameters);
    activeEntry.strategyParameters = params;
    return (strat.parameters ?? [])
      .map((p) => {
        const val = params[p.name] ?? '';
        const inputType = p.kind === 'Boolean' ? 'checkbox' : p.kind === 'Int32' ? 'number' : 'text';
        if (p.kind === 'Boolean') {
          const checked = val === 'true' || val === '1';
          return `<label class="owl-check"><input data-param="${escapeHtml(p.name)}" type="checkbox" ${checked ? 'checked' : ''}/> ${escapeHtml(p.displayName)}</label>`;
        }
        return `<label class="owl-field"><span>${escapeHtml(p.displayName)}</span><input data-param="${escapeHtml(p.name)}" type="${inputType}" value="${escapeHtml(val)}" /></label>`;
      })
      .join('');
  }

  function render(): void {
    if (!visible || !activeEntry) {
      overlay.hidden = true;
      return;
    }

    const e = activeEntry;
    const instOpts = options.localInstruments
      .map((id) => `<option value="${escapeHtml(id)}" ${id === e.instrumentId ? 'selected' : ''}>${escapeHtml(id)}</option>`)
      .join('');
    const stratOpts = options.registered
      .map(
        (s) =>
          `<option value="${escapeHtml(s.id)}" ${s.id === e.strategyId ? 'selected' : ''}>${escapeHtml(s.displayName)}</option>`,
      )
      .join('');
    const refRows = (e.referenceSeries ?? [])
      .map(
        (r, idx) => `<div class="owl-ref-row" data-idx="${idx}">
          <input data-ref="instrumentId" value="${escapeHtml(r.instrumentId)}" placeholder="商品"/>
          <select data-ref="barType"><option ${r.barType === '1m' ? 'selected' : ''}>1m</option><option ${r.barType === '5m' ? 'selected' : ''}>5m</option><option ${r.barType === '15m' ? 'selected' : ''}>15m</option></select>
          <button type="button" data-ref-remove="${idx}">移除</button>
        </div>`,
      )
      .join('');

    overlay.hidden = false;
    overlay.innerHTML = `
      <div class="owl-strategy-modal__dialog" role="dialog" aria-modal="true">
        <header class="owl-strategy-modal__header">
          <h2>策略設定</h2>
          <button type="button" class="owl-strategy-modal__close" data-close>×</button>
        </header>
        <nav class="owl-strategy-modal__tabs">${renderTabs()}</nav>
        <div class="owl-strategy-modal__body">
          ${activeTab === 'strategy' ? `
            <label class="owl-field"><span>顯示名稱</span><input data-f="displayName" value="${escapeHtml(e.displayName ?? '')}"/></label>
            <label class="owl-field"><span>策略</span><select data-f="strategyId">${stratOpts}</select></label>
            <h3>參數</h3>
            ${renderParameterInputs()}
            <h3>匯入／貼上 .cs</h3>
            <textarea class="owl-strategy-modal__script" data-script rows="8" placeholder="貼上 StrategyBase 策略程式…">${escapeHtml(scriptSource)}</textarea>
            <button type="button" class="oac-btn" data-compile>編譯驗證</button>
            <pre class="owl-strategy-modal__errors">${compileErrors.map(escapeHtml).join('\n')}</pre>
          ` : ''}
          ${activeTab === 'data' ? `
            <h3>主商品 Data1</h3>
            <label class="owl-field"><span>商品</span><select data-f="instrumentId">${instOpts}</select></label>
            <label class="owl-field"><span>週期</span>
              <select data-f="barType">
                ${['1m', '5m', '15m', '1h', '1d'].map((v) => `<option value="${v}" ${e.barType === v ? 'selected' : ''}>${v}</option>`).join('')}
              </select>
            </label>
            <label class="owl-field"><span>資料模式</span>
              <select data-f="dataLoadMode">
                <option value="dateRange" ${e.dataLoadMode === 'dateRange' ? 'selected' : ''}>日期區間</option>
                <option value="barCount" ${e.dataLoadMode === 'barCount' ? 'selected' : ''}>載入 K 棒數</option>
              </select>
            </label>
            <label class="owl-field"><span>開始日期</span><input data-f="startDateTaipei" type="date" value="${escapeHtml(e.startDateTaipei)}"/></label>
            <label class="owl-field"><span>結束日期</span><input data-f="endDateTaipei" type="date" value="${escapeHtml(e.endDateTaipei)}"/></label>
            <label class="owl-field"><span>載入 K 棒數</span><input data-f="maxLoadedBars" type="number" min="50" value="${e.maxLoadedBars ?? ''}"/></label>
            <label class="owl-field"><span>盤別</span>
              <select data-f="session">
                <option value="regular" ${e.session === 'regular' ? 'selected' : ''}>日盤</option>
                <option value="afterhours" ${e.session === 'afterhours' ? 'selected' : ''}>夜盤</option>
                <option value="all" ${e.session === 'all' ? 'selected' : ''}>全盤</option>
              </select>
            </label>
            <label class="owl-field"><span>MaxBarsBack</span><input data-f="maxBarsBack" type="number" min="1" value="${e.maxBarsBack}"/></label>
            <p class="owl-muted owl-strategy-modal__hint">MaxBarsBack 不可大於載入的 K 棒總數（回測時伺服器驗證）。</p>
            <h3>參考商品 Data2+</h3>
            <div class="owl-ref-list">${refRows}</div>
            <button type="button" class="oac-btn" data-ref-add>＋ 新增參考商品</button>
          ` : ''}
          ${activeTab === 'cost' ? `
            <label class="owl-field"><span>每口手續費 (TWD)</span><input data-f="commissionPerUnit" type="number" value="${e.commissionPerUnit}"/></label>
            <label class="owl-field"><span>每口滑價 (TWD)</span><input data-f="slippagePerUnit" type="number" value="${e.slippagePerUnit}"/></label>
            <label class="owl-field"><span>初始資金</span><input data-f="initialCapital" value="${escapeHtml(e.initialCapital)}"/></label>
            <label class="owl-field"><span>每筆口數</span><input data-f="lotSize" type="number" min="1" value="${e.lotSize}"/></label>
            <label class="owl-field"><span>點值 (TWD)</span><input data-f="pointValueTwd" type="number" value="${e.pointValueTwd ?? 200}"/></label>
          ` : ''}
          ${activeTab === 'execution' ? `
            <label class="owl-check"><input data-f="liveTradingEnabled" type="checkbox" ${e.liveTradingEnabled ? 'checked' : ''}/> 啟用即時交易</label>
            <label class="owl-field"><span>帳號</span><input data-f="accountId" value="${escapeHtml(e.accountId ?? options.getAccountId() ?? '')}"/></label>
            <label class="owl-check"><input data-f="continuousRolloverEnabled" type="checkbox" ${e.continuousRolloverEnabled ? 'checked' : ''}/> 連續月自動換月</label>
            <label class="owl-field"><span>結算日前 N 交易日換月</span><input data-f="rolloverDaysBeforeSettlement" type="number" min="0" value="${e.rolloverDaysBeforeSettlement ?? 0}"/></label>
            <label class="owl-field"><span>目標下單商品</span><input data-f="executionInstrumentId" value="${escapeHtml(e.executionInstrumentId ?? '')}" placeholder="MXF / TMF"/></label>
            <label class="owl-field"><span>口數倍率</span><input data-f="quantityMultiplier" type="number" step="0.1" value="${e.quantityMultiplier ?? 1}"/></label>
            <label class="owl-field"><span>多策略模式</span>
              <select data-f="executionMode">
                <option value="aa" ${e.executionMode === 'aa' ? 'selected' : ''}>AA 非同步模式（推薦）</option>
                <option value="sync" ${e.executionMode === 'sync' ? 'selected' : ''}>同步模式</option>
              </select>
            </label>
            <label class="owl-check"><input data-f="virtualPositionManagementEnabled" type="checkbox" ${e.virtualPositionManagementEnabled ? 'checked' : ''}/> 虛擬部位管理</label>
            <p class="owl-muted">虛擬部位：淨口 ${e.virtualPosition?.netQuantity ?? 0} · 均價 ${e.virtualPosition?.avgEntryPrice ?? 0}</p>
          ` : ''}
        </div>
        <footer class="owl-strategy-modal__footer">
          <button type="button" class="oac-btn" data-save>儲存</button>
          <button type="button" class="oac-btn" data-close>取消</button>
        </footer>
      </div>`;

    bind();
  }

  function syncFromDom(): void {
    if (!activeEntry) return;
    const read = (name: string): string =>
      (overlay.querySelector(`[data-f="${name}"]`) as HTMLInputElement | HTMLSelectElement | null)?.value ?? '';
    activeEntry.displayName = read('displayName') || activeEntry.displayName;
    activeEntry.strategyId = read('strategyId') || activeEntry.strategyId;
    activeEntry.instrumentId = read('instrumentId') || activeEntry.instrumentId;
    activeEntry.barType = read('barType') || activeEntry.barType;
    activeEntry.dataLoadMode = read('dataLoadMode') || activeEntry.dataLoadMode;
    activeEntry.startDateTaipei = read('startDateTaipei');
    activeEntry.endDateTaipei = read('endDateTaipei');
    activeEntry.maxLoadedBars = Number(read('maxLoadedBars')) || null;
    activeEntry.session = read('session') || activeEntry.session;
    activeEntry.maxBarsBack = Number(read('maxBarsBack')) || activeEntry.maxBarsBack;
    activeEntry.commissionPerUnit = Number(read('commissionPerUnit')) || 0;
    activeEntry.slippagePerUnit = Number(read('slippagePerUnit')) || 0;
    activeEntry.initialCapital = read('initialCapital') || activeEntry.initialCapital;
    activeEntry.lotSize = Number(read('lotSize')) || 1;
    activeEntry.pointValueTwd = Number(read('pointValueTwd')) || 200;
    activeEntry.liveTradingEnabled =
      (overlay.querySelector('[data-f="liveTradingEnabled"]') as HTMLInputElement | null)?.checked === true;
    activeEntry.accountId = read('accountId') || null;
    activeEntry.continuousRolloverEnabled =
      (overlay.querySelector('[data-f="continuousRolloverEnabled"]') as HTMLInputElement | null)?.checked === true;
    activeEntry.rolloverDaysBeforeSettlement = Number(read('rolloverDaysBeforeSettlement')) || 0;
    activeEntry.executionInstrumentId = read('executionInstrumentId') || null;
    activeEntry.quantityMultiplier = Number(read('quantityMultiplier')) || 1;
    activeEntry.executionMode = read('executionMode') || 'aa';
    activeEntry.virtualPositionManagementEnabled =
      (overlay.querySelector('[data-f="virtualPositionManagementEnabled"]') as HTMLInputElement | null)?.checked === true;

    const params: Record<string, string> = { ...activeEntry.strategyParameters };
    overlay.querySelectorAll<HTMLInputElement>('[data-param]').forEach((el) => {
      const name = el.dataset.param;
      if (!name) return;
      params[name] = el.type === 'checkbox' ? (el.checked ? 'true' : 'false') : el.value;
    });
    activeEntry.strategyParameters = params;
    scriptSource = (overlay.querySelector('[data-script]') as HTMLTextAreaElement | null)?.value ?? scriptSource;
  }

  function bind(): void {
    overlay.querySelector('[data-close]')?.addEventListener('click', close);
    overlay.querySelectorAll('[data-tab]').forEach((btn) => {
      btn.addEventListener('click', () => {
        syncFromDom();
        activeTab = (btn as HTMLElement).dataset.tab as typeof activeTab;
        render();
      });
    });
    overlay.querySelector('[data-save]')?.addEventListener('click', () => void save());
    overlay.querySelector('[data-compile]')?.addEventListener('click', () => void compileScript());
    overlay.querySelector('[data-ref-add]')?.addEventListener('click', () => {
      syncFromDom();
      activeEntry!.referenceSeries = [...(activeEntry!.referenceSeries ?? []), { instrumentId: 'TX', barType: '1m', session: 'regular' }];
      render();
    });
    overlay.querySelectorAll('[data-ref-remove]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const idx = Number((btn as HTMLElement).dataset.refRemove);
        syncFromDom();
        activeEntry!.referenceSeries = (activeEntry!.referenceSeries ?? []).filter((_, i) => i !== idx);
        render();
      });
    });
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) close();
    });
  }

  async function compileScript(): Promise<void> {
    syncFromDom();
    const source = scriptSource.trim();
    if (!source) return;
    try {
      const result = await sendJson<{ success: boolean; diagnostics: Array<{ line: number; column: number; message: string }> }>(
        '/api/chart/strategies/scripts',
        'POST',
        { fileName: 'PastedStrategy.cs', source },
      );
      compileErrors = result.success
        ? ['編譯成功']
        : result.diagnostics.map((d) => `L${d.line}:${d.column} ${d.message}`);
    } catch (err) {
      compileErrors = [String(err)];
    }
    render();
  }

  async function save(): Promise<void> {
    if (!activeEntry || !activeDoc) return;
    syncFromDom();
    const idx = activeDoc.entries.findIndex((x) => x.id === activeEntry!.id);
    const serialized = serializeStrategyEntryForApi(activeEntry);
    if (idx >= 0) activeDoc.entries[idx] = serialized;
    else activeDoc.entries.push(serialized);
    await options.onSave(serialized, activeDoc);
    close();
  }

  function open(entry: ChartStrategyEntry, doc: ChartStrategyDocument): void {
    activeEntry = { ...entry, referenceSeries: [...(entry.referenceSeries ?? [])], strategyParameters: { ...entry.strategyParameters } };
    activeDoc = doc;
    visible = true;
    activeTab = 'strategy';
    compileErrors = [];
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