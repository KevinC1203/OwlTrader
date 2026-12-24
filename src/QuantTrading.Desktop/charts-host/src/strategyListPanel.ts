import { getJson, sendJson } from './settingsApi';
import { formatBacktestRanAtTaipei } from './chartStrategyMarkers';

export type ChartStrategyEntry = {
  id: string;
  displayName?: string | null;
  strategyId: string;
  strategyParameters: Record<string, string>;
  instrumentId: string;
  barType: string;
  session: string;
  liveTradingEnabled: boolean;
  accountId?: string | null;
  lotSize: number;
  startDateTaipei: string;
  endDateTaipei: string;
  initialCapital: string;
  accountCurrency: string;
  feeModelConfiguration: string;
  slippageModelConfiguration: string;
  fillModelConfiguration: string;
  dataManifestVersion: string;
  randomSeed?: number | null;
  lastBacktest?: {
    orders: number;
    fills: number;
    realizedPnL: number;
    totalFees: number;
    ranAtUtc?: string;
    warnings?: string[];
  } | null;
};

export type ChartStrategyDocument = {
  version: number;
  selectedEntryId?: string | null;
  entries: ChartStrategyEntry[];
};

export type RegisteredStrategy = {
  id: string;
  displayName: string;
  description: string;
};

export type TradePointDto = {
  kind: string;
  timeUtcSeconds: number;
  price: number;
  quantity: number;
  label: string;
  source: string;
};

export type StrategyListPanelCallbacks = {
  getAccountId: () => string | undefined;
  onSelect: (entry: ChartStrategyEntry | null) => void;
  onSignals: (points: TradePointDto[] | null) => void;
};

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function newEntryId(): string {
  return globalThis.crypto?.randomUUID?.().replaceAll('-', '') ?? `${Date.now()}${Math.random().toString(16).slice(2)}`;
}

function defaultEntry(instrument = 'TX'): ChartStrategyEntry {
  const id = newEntryId();
  return {
    id,
    displayName: `策略 ${id.slice(0, 6)}`,
    strategyId: 'limit-on-first-trade',
    strategyParameters: { limit: '20000' },
    instrumentId: instrument,
    barType: '1m',
    session: 'regular',
    liveTradingEnabled: false,
    accountId: null,
    lotSize: 1,
    startDateTaipei: '',
    endDateTaipei: '',
    initialCapital: '1000000',
    accountCurrency: 'TWD',
    feeModelConfiguration: 'fees=0',
    slippageModelConfiguration: 'slippage=0',
    fillModelConfiguration: 'slippage=1',
    dataManifestVersion: 'mvp',
    randomSeed: null,
  };
}

export function mountStrategyListPanel(
  host: HTMLElement,
  callbacks: StrategyListPanelCallbacks,
): { refresh: () => Promise<void>; destroy: () => void } {
  let strategyDoc: ChartStrategyDocument = { version: 1, entries: [] };
  let registered: RegisteredStrategy[] = [];
  let localInstruments: string[] = ['TX'];
  let selectedId: string | null = null;
  let editing: ChartStrategyEntry | null = null;
  let statusMsg = '';
  let statusKind: 'ok' | 'error' | 'muted' = 'muted';

  const root = document.createElement('div');
  root.className = 'owl-strategy-panel';
  host.append(root);

  async function loadBootstrap(): Promise<void> {
    const payload = await getJson<{
      registeredStrategies: RegisteredStrategy[];
      document: ChartStrategyDocument;
    }>('/api/chart/strategies');
    registered = payload.registeredStrategies ?? [];
    strategyDoc = payload.document ?? { version: 1, entries: [] };
    selectedId = strategyDoc.selectedEntryId ?? null;
    try {
      const local = await getJson<{ instruments: Array<{ instrumentId: string }> }>('/api/instruments/local');
      const ids = (local.instruments ?? []).map((i) => i.instrumentId).filter(Boolean);
      if (ids.length > 0) localInstruments = ids;
    } catch {
      // non-desktop host
    }
    if (selectedId) {
      editing = strategyDoc.entries.find((e) => e.id === selectedId) ?? null;
    }
  }

  async function persist(): Promise<void> {
    strategyDoc.selectedEntryId = selectedId;
    const saved = await sendJson<ChartStrategyDocument>('/api/chart/strategies', 'PUT', strategyDoc);
    strategyDoc = saved;
  }

  async function fetchSignals(entryId: string): Promise<void> {
    const payload = await getJson<{ tradePoints: TradePointDto[] }>(
      `/api/chart/strategies/${encodeURIComponent(entryId)}/signals`,
    );
    callbacks.onSignals(payload.tradePoints ?? []);
  }

  async function selectEntry(id: string | null): Promise<void> {
    selectedId = id;
    editing = id ? (strategyDoc.entries.find((e) => e.id === id) ?? null) : null;
    await persist();
    const entry = editing;
    callbacks.onSelect(entry);
    if (entry) {
      await fetchSignals(entry.id);
    } else {
      callbacks.onSignals(null);
    }
    render();
  }

  async function runBacktest(): Promise<void> {
    if (!editing) return;
    statusKind = 'muted';
    statusMsg = '回測執行中…';
    render();
    try {
      await persist();
      const result = await sendJson<{
        summary: ChartStrategyEntry['lastBacktest'];
        tradePoints: TradePointDto[];
      }>(`/api/chart/strategies/${encodeURIComponent(editing.id)}/backtest`, 'POST');
      editing.lastBacktest = result.summary ?? null;
      const idx = strategyDoc.entries.findIndex((e) => e.id === editing!.id);
      if (idx >= 0) strategyDoc.entries[idx] = { ...editing };
      callbacks.onSignals(result.tradePoints ?? []);
      statusKind = 'ok';
      statusMsg = '回測完成';
    } catch (err) {
      statusKind = 'error';
      statusMsg = err instanceof Error ? err.message : String(err);
    }
    render();
  }

  function removeEntry(id: string): void {
    strategyDoc.entries = strategyDoc.entries.filter((e) => e.id !== id);
    if (selectedId === id) void selectEntry(null);
    else void persist().then(() => render());
  }

  function renderList(): string {
    if (strategyDoc.entries.length === 0) {
      return `<div class="owl-strategy-panel__empty owl-muted">尚無策略，請點下方 ＋ 新增。</div>`;
    }
    return strategyDoc.entries
      .map((entry) => {
        const active = entry.id === selectedId;
        const title = escapeHtml(entry.displayName || entry.strategyId);
        const sub = escapeHtml(`${entry.instrumentId} · ${entry.barType} · ${entry.session}`);
        return `<button type="button" class="owl-strategy-panel__item ${active ? 'is-active' : ''}" data-id="${escapeHtml(entry.id)}">
          <span class="owl-strategy-panel__item-title">${title}</span>
          <span class="owl-strategy-panel__item-sub">${sub}</span>
        </button>`;
      })
      .join('');
  }

  function renderEditor(): string {
    if (!editing) {
      return `<div class="owl-strategy-panel__hint owl-muted">選擇列表中的策略以編輯參數，或新增一筆策略。</div>`;
    }
    const e = editing;
    const stratOptions = registered
      .map(
        (s) =>
          `<option value="${escapeHtml(s.id)}" ${s.id === e.strategyId ? 'selected' : ''}>${escapeHtml(s.displayName)}</option>`,
      )
      .join('');
    const instOptions = localInstruments
      .map(
        (id) =>
          `<option value="${escapeHtml(id)}" ${id === e.instrumentId ? 'selected' : ''}>${escapeHtml(id)}</option>`,
      )
      .join('');
    const limit = e.strategyParameters.limit ?? '20000';
    const accountId = e.accountId ?? callbacks.getAccountId() ?? '';
    const bt = e.lastBacktest;
    const ranAtLabel = bt?.ranAtUtc ? formatBacktestRanAtTaipei(bt.ranAtUtc) : '尚未執行回測';
    const btLine = bt
      ? `上次回測：成交 ${bt.fills} · 損益 ${bt.realizedPnL} · ${ranAtLabel}`
      : '尚未執行回測';

    return `
      <div class="owl-strategy-editor">
        <label class="owl-field"><span>顯示名稱</span><input data-f="displayName" value="${escapeHtml(e.displayName ?? '')}" /></label>
        <label class="owl-field"><span>策略</span><select data-f="strategyId">${stratOptions}</select></label>
        <label class="owl-field"><span>商品</span><select data-f="instrumentId">${instOptions}</select></label>
        <label class="owl-field"><span>週期</span>
          <select data-f="barType">
            <option value="1m" ${e.barType === '1m' ? 'selected' : ''}>1 分</option>
            <option value="1d" ${e.barType === '1d' ? 'selected' : ''}>日 K</option>
          </select>
        </label>
        <label class="owl-field"><span>盤別</span>
          <select data-f="session">
            <option value="regular" ${e.session === 'regular' ? 'selected' : ''}>日盤</option>
            <option value="afterhours" ${e.session === 'afterhours' ? 'selected' : ''}>夜盤</option>
            <option value="both" ${e.session === 'both' ? 'selected' : ''}>日夜</option>
          </select>
        </label>
        <label class="owl-field"><span>limit 參數</span><input data-f="limit" value="${escapeHtml(limit)}" /></label>
        <label class="owl-field"><span>開始日期</span><input data-f="startDateTaipei" type="date" value="${escapeHtml(e.startDateTaipei)}" /></label>
        <label class="owl-field"><span>結束日期</span><input data-f="endDateTaipei" type="date" value="${escapeHtml(e.endDateTaipei)}" /></label>
        <label class="owl-field"><span>初始資金</span><input data-f="initialCapital" value="${escapeHtml(e.initialCapital)}" /></label>
        <label class="owl-field"><span>口數</span><input data-f="lotSize" type="number" min="1" step="1" value="${e.lotSize}" /></label>
        <label class="owl-check"><input data-f="liveTradingEnabled" type="checkbox" ${e.liveTradingEnabled ? 'checked' : ''}/> 即時交易</label>
        <label class="owl-field"><span>帳號</span><input data-f="accountId" value="${escapeHtml(accountId)}" placeholder="綁定 AccountId" /></label>
        <div class="owl-strategy-editor__actions">
          <button type="button" class="oac-btn" data-act="save">儲存</button>
          <button type="button" class="oac-btn" data-act="backtest">執行回測</button>
          <button type="button" class="oac-btn" data-act="delete">刪除</button>
        </div>
        <div class="owl-muted owl-strategy-editor__bt">${escapeHtml(btLine)}</div>
      </div>`;
  }

  function bindEditor(): void {
    root.querySelectorAll<HTMLElement>('[data-f]').forEach((el) => {
      el.addEventListener('change', () => syncEditorFromDom());
      el.addEventListener('input', () => syncEditorFromDom());
    });
    root.querySelector('[data-act="save"]')?.addEventListener('click', () => void saveEditor());
    root.querySelector('[data-act="backtest"]')?.addEventListener('click', () => void runBacktest());
    root.querySelector('[data-act="delete"]')?.addEventListener('click', () => {
      if (editing && globalThis.confirm('刪除此策略？')) removeEntry(editing.id);
    });
  }

  function syncEditorFromDom(): void {
    if (!editing) return;
    const read = (name: string): string =>
      (root.querySelector(`[data-f="${name}"]`) as HTMLInputElement | HTMLSelectElement | null)?.value ?? '';
    editing.displayName = read('displayName') || editing.displayName;
    editing.strategyId = read('strategyId') || editing.strategyId;
    editing.instrumentId = read('instrumentId') || editing.instrumentId;
    editing.barType = read('barType') || editing.barType;
    editing.session = read('session') || editing.session;
    editing.strategyParameters = { ...editing.strategyParameters, limit: read('limit') };
    editing.startDateTaipei = read('startDateTaipei');
    editing.endDateTaipei = read('endDateTaipei');
    editing.initialCapital = read('initialCapital');
    editing.lotSize = Number(read('lotSize')) || 1;
    editing.liveTradingEnabled =
      (root.querySelector('[data-f="liveTradingEnabled"]') as HTMLInputElement | null)?.checked === true;
    editing.accountId = read('accountId') || null;
    const idx = strategyDoc.entries.findIndex((x) => x.id === editing!.id);
    if (idx >= 0) strategyDoc.entries[idx] = { ...editing };
  }

  async function saveEditor(): Promise<void> {
    syncEditorFromDom();
    try {
      await persist();
      if (editing && selectedId === editing.id) {
        callbacks.onSelect(editing);
        await fetchSignals(editing.id);
      }
      statusKind = 'ok';
      statusMsg = '已儲存';
    } catch (err) {
      statusKind = 'error';
      statusMsg = String(err);
    }
    render();
  }

  function render(): void {
    const statusClass = statusKind === 'ok' ? 'owl-ok' : statusKind === 'error' ? 'owl-error' : 'owl-muted';
    root.innerHTML = `
      <div class="owl-strategy-panel__list">${renderList()}</div>
      <div class="owl-strategy-panel__editor-wrap">${renderEditor()}</div>
      <div class="owl-strategy-panel__status ${statusClass}">${escapeHtml(statusMsg)}</div>
      <button type="button" class="owl-strategy-panel__add" title="新增策略" aria-label="新增策略">+</button>`;
    root.querySelectorAll<HTMLButtonElement>('.owl-strategy-panel__item').forEach((btn) => {
      btn.addEventListener('click', () => void selectEntry(btn.dataset.id ?? null));
    });
    root.querySelector('.owl-strategy-panel__add')?.addEventListener('click', () => {
      const entry = defaultEntry(localInstruments[0] ?? 'TX');
      strategyDoc.entries.push(entry);
      void selectEntry(entry.id);
    });
    bindEditor();
  }

  const api = {
    refresh: async () => {
      await loadBootstrap();
      render();
      if (selectedId && strategyDoc.entries.some((e) => e.id === selectedId)) {
        await fetchSignals(selectedId);
      }
    },
    destroy: () => root.remove(),
  };

  void loadBootstrap().then(() => {
    render();
    if (selectedId && strategyDoc.entries.some((e) => e.id === selectedId)) {
      editing = strategyDoc.entries.find((e) => e.id === selectedId) ?? null;
      callbacks.onSelect(editing);
      void fetchSignals(selectedId);
    }
  });

  return api;
}