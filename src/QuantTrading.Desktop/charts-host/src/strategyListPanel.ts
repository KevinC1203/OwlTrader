import { getJson, sendJson } from './settingsApi';
import { formatBacktestRanAtTaipei } from './chartStrategyMarkers';
import { mountStrategySettingsModal } from './strategySettingsModal';
import { mountStrategyOptimizerModal } from './strategyOptimizerModal';
import { mountStrategyBacktestReportModal } from './strategyBacktestReportModal';
import { mountStrategyPortfolioReportModal } from './strategyPortfolioReportModal';
import { mountStrategyOptimizationReportModal } from './strategyOptimizationReportModal';
import { mountStrategyScriptModal } from './strategyScriptModal';
import type { BacktestPerformanceReport } from './strategyReportFormat';

export type ChartReferenceDataConfig = {
  instrumentId: string;
  barType: string;
  session: string;
};

export type ChartStrategyEntry = {
  id: string;
  displayName?: string | null;
  strategyId: string;
  strategyParameters: Record<string, string>;
  instrumentId: string;
  barType: string;
  session: string;
  dataLoadMode: string;
  maxLoadedBars?: number | null;
  maxBarsBack: number;
  referenceSeries?: ChartReferenceDataConfig[];
  liveTradingEnabled: boolean;
  accountId?: string | null;
  lotSize: number;
  startDateTaipei: string;
  endDateTaipei: string;
  initialCapital: string;
  accountCurrency: string;
  commissionPerUnit: number;
  slippagePerUnit: number;
  pointValueTwd?: number;
  feeModelConfiguration: string;
  slippageModelConfiguration: string;
  fillModelConfiguration: string;
  dataManifestVersion: string;
  randomSeed?: number | null;
  continuousRolloverEnabled?: boolean;
  rolloverDaysBeforeSettlement?: number;
  executionInstrumentId?: string | null;
  quantityMultiplier?: number;
  executionMode?: string;
  virtualPositionManagementEnabled?: boolean;
  virtualPosition?: { netQuantity: number; avgEntryPrice: number } | null;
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
  isScript?: boolean;
  parameters?: Array<{
    name: string;
    displayName: string;
    kind: string;
    defaultValue: string;
  }>;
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

export function defaultChartStrategyEntry(instrument = 'TX'): ChartStrategyEntry {
  const id = newEntryId();
  return {
    id,
    displayName: `策略 ${id.slice(0, 6)}`,
    strategyId: 'sma-cross',
    strategyParameters: { FastLength: '10', SlowLength: '30' },
    instrumentId: instrument,
    barType: '5m',
    session: 'regular',
    dataLoadMode: 'dateRange',
    maxLoadedBars: null,
    maxBarsBack: 50,
    referenceSeries: [],
    liveTradingEnabled: false,
    accountId: null,
    lotSize: 1,
    startDateTaipei: '',
    endDateTaipei: '',
    initialCapital: '1000000',
    accountCurrency: 'TWD',
    commissionPerUnit: 50,
    slippagePerUnit: 200,
    pointValueTwd: 200,
    feeModelConfiguration: 'fees=0',
    slippageModelConfiguration: 'slippage=0',
    fillModelConfiguration: 'slippage=1',
    dataManifestVersion: 'mvp',
    randomSeed: null,
    continuousRolloverEnabled: true,
    rolloverDaysBeforeSettlement: 0,
    executionInstrumentId: null,
    quantityMultiplier: 1,
    executionMode: 'aa',
    virtualPositionManagementEnabled: true,
    virtualPosition: { netQuantity: 0, avgEntryPrice: 0 },
  };
}

export function mountStrategyListPanel(
  host: HTMLElement,
  callbacks: StrategyListPanelCallbacks,
): { refresh: () => Promise<void>; destroy: () => void } {
  let strategyDoc: ChartStrategyDocument = { version: 2, entries: [] };
  let registered: RegisteredStrategy[] = [];
  let localInstruments: string[] = ['TX'];
  let selectedId: string | null = null;
  let statusMsg = '';
  let statusKind: 'ok' | 'error' | 'muted' = 'muted';

  const root = document.createElement('div');
  root.className = 'owl-strategy-panel';
  host.append(root);

  const scriptModal = mountStrategyScriptModal(document.body, {
    onCatalogRefresh: async () => {
      await loadBootstrap();
      render();
    },
  });

  let lastBacktestReport: BacktestPerformanceReport | null = null;

  const backtestReportModal = mountStrategyBacktestReportModal(document.body, {
    onRunBacktest: async (entry) => runBacktest(entry),
  });

  const portfolioReportModal = mountStrategyPortfolioReportModal(document.body);

  const optimizationReportModal = mountStrategyOptimizationReportModal(document.body, {
    onApplyParameters: async (entry, parameters) => {
      const idx = strategyDoc.entries.findIndex((e) => e.id === entry.id);
      if (idx >= 0) {
        strategyDoc.entries[idx] = { ...strategyDoc.entries[idx], strategyParameters: { ...parameters } };
        await persist();
      }
    },
    onOpenBacktestReport: async (entry, parameters) => {
      const idx = strategyDoc.entries.findIndex((e) => e.id === entry.id);
      if (idx >= 0) {
        strategyDoc.entries[idx] = {
          ...strategyDoc.entries[idx],
          strategyParameters: { ...parameters },
        };
        await persist();
        const updated = strategyDoc.entries[idx];
        await runBacktest(updated);
        return;
      }
      await backtestReportModal.open(entry, lastBacktestReport);
    },
  });

  const optimizerModal = mountStrategyOptimizerModal(document.body, {
    registered,
    onApplyParameters: async (entry, parameters) => {
      const idx = strategyDoc.entries.findIndex((e) => e.id === entry.id);
      if (idx >= 0) {
        strategyDoc.entries[idx] = { ...strategyDoc.entries[idx], strategyParameters: { ...parameters } };
        await persist();
      }
    },
    onRunBacktest: async (entry) => runBacktest(entry),
    onOpenOptimizationReport: async (entry, cache) => optimizationReportModal.open(entry, cache ?? null),
  });

  const modal = mountStrategySettingsModal(document.body, {
    registered,
    localInstruments,
    getAccountId: callbacks.getAccountId,
    onOpenScriptEditor: () => scriptModal.open(),
    onSave: async (entry, doc) => {
      strategyDoc = doc;
      const saved = await sendJson<ChartStrategyDocument>('/api/chart/strategies', 'PUT', strategyDoc);
      strategyDoc = saved;
      selectedId = entry.id;
      await selectEntry(entry.id);
    },
  });

  async function loadBootstrap(): Promise<void> {
    const payload = await getJson<{
      registeredStrategies: RegisteredStrategy[];
      document: ChartStrategyDocument;
    }>('/api/chart/strategies');
    registered.length = 0;
    registered.push(...(payload.registeredStrategies ?? []));
    strategyDoc = payload.document ?? { version: 2, entries: [] };
    selectedId = strategyDoc.selectedEntryId ?? null;
    try {
      const local = await getJson<{ instruments: Array<{ instrumentId: string }> }>('/api/instruments/local');
      const ids = (local.instruments ?? []).map((i) => i.instrumentId).filter(Boolean);
      if (ids.length > 0) localInstruments = ids;
    } catch {
      // non-desktop host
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
    await persist();
    const entry = id ? (strategyDoc.entries.find((e) => e.id === id) ?? null) : null;
    callbacks.onSelect(entry);
    if (entry) await fetchSignals(entry.id);
    else callbacks.onSignals(null);
    render();
  }

  async function runBacktest(entry: ChartStrategyEntry): Promise<void> {
    statusKind = 'muted';
    statusMsg = '回測執行中…';
    render();
    try {
      await persist();
      const result = await sendJson<{
        summary: ChartStrategyEntry['lastBacktest'];
        tradePoints: TradePointDto[];
        report?: BacktestPerformanceReport;
      }>(`/api/chart/strategies/${encodeURIComponent(entry.id)}/backtest`, 'POST');
      lastBacktestReport = result.report ?? null;
      const idx = strategyDoc.entries.findIndex((e) => e.id === entry.id);
      if (idx >= 0) strategyDoc.entries[idx] = { ...strategyDoc.entries[idx], lastBacktest: result.summary ?? null };
      callbacks.onSignals(result.tradePoints ?? []);
      statusKind = 'ok';
      statusMsg = '回測完成';
      if (result.report) {
        void backtestReportModal.open(entry, result.report);
      }
    } catch (err) {
      statusKind = 'error';
      statusMsg = err instanceof Error ? err.message : String(err);
    }
    render();
  }

  function renderList(): string {
    if (strategyDoc.entries.length === 0) {
      return `<div class="owl-strategy-panel__empty owl-muted">尚無策略，請點下方 ＋ 新增。</div>`;
    }
    return strategyDoc.entries
      .map((entry) => {
        const active = entry.id === selectedId;
        const title = escapeHtml(entry.displayName || entry.strategyId);
        const refN = entry.referenceSeries?.length ?? 0;
        const badges = [
          refN > 0 ? `Data2+${refN}` : '',
          entry.executionMode === 'aa' ? 'AA' : '',
          entry.virtualPositionManagementEnabled ? '虛擬部位' : '',
        ].filter(Boolean);
        const bt = entry.lastBacktest;
        const ranAt = bt?.ranAtUtc ? formatBacktestRanAtTaipei(bt.ranAtUtc) : '尚未回測';
        const sub = escapeHtml(`${entry.instrumentId} · ${entry.barType} · ${entry.session}`);
        const badgeHtml = badges.map((b) => `<span class="owl-badge">${escapeHtml(b)}</span>`).join('');
        return `<button type="button" class="owl-strategy-panel__item ${active ? 'is-active' : ''}" data-id="${escapeHtml(entry.id)}">
          <span class="owl-strategy-panel__item-title">${title}</span>
          <span class="owl-strategy-panel__item-sub">${sub} ${badgeHtml}</span>
          <span class="owl-strategy-panel__item-bt owl-muted">${escapeHtml(ranAt)}</span>
        </button>`;
      })
      .join('');
  }

  function renderActions(): string {
    const entry = selectedId ? strategyDoc.entries.find((e) => e.id === selectedId) : null;
    if (!entry) {
      return `<div class="owl-strategy-panel__hint owl-muted">選擇策略後可開啟策略設定或執行回測。</div>`;
    }
    return `<div class="owl-strategy-panel__actions">
      <button type="button" class="oac-btn" data-act="settings">策略設定</button>
      <button type="button" class="oac-btn" data-act="optimize">最佳化</button>
      <button type="button" class="oac-btn" data-act="script">撰寫策略</button>
      <button type="button" class="oac-btn" data-act="backtest">執行回測</button>
      <button type="button" class="oac-btn" data-act="backtest-report">回測報表</button>
      <button type="button" class="oac-btn" data-act="portfolio-report">投資組合報告</button>
      <button type="button" class="oac-btn" data-act="optimization-report">最佳化報表</button>
      <button type="button" class="oac-btn" data-act="delete">刪除</button>
    </div>`;
  }

  function render(): void {
    const statusClass = statusKind === 'ok' ? 'owl-ok' : statusKind === 'error' ? 'owl-error' : 'owl-muted';
    root.innerHTML = `
      <div class="owl-strategy-panel__list">${renderList()}</div>
      ${renderActions()}
      <div class="owl-strategy-panel__status ${statusClass}">${escapeHtml(statusMsg)}</div>
      <button type="button" class="owl-strategy-panel__add" title="新增策略" aria-label="新增策略">+</button>`;

    root.querySelectorAll<HTMLButtonElement>('.owl-strategy-panel__item').forEach((btn) => {
      btn.addEventListener('click', () => void selectEntry(btn.dataset.id ?? null));
    });
    root.querySelector('[data-act="settings"]')?.addEventListener('click', () => {
      const entry = strategyDoc.entries.find((e) => e.id === selectedId);
      if (entry) {
        modal.open(entry, strategyDoc);
      }
    });
    root.querySelector('[data-act="optimize"]')?.addEventListener('click', () => {
      const entry = strategyDoc.entries.find((e) => e.id === selectedId);
      if (entry) optimizerModal.open(entry);
    });
    root.querySelector('[data-act="script"]')?.addEventListener('click', () => scriptModal.open());
    root.querySelector('[data-act="backtest"]')?.addEventListener('click', () => {
      const entry = strategyDoc.entries.find((e) => e.id === selectedId);
      if (entry) void runBacktest(entry);
    });
    root.querySelector('[data-act="backtest-report"]')?.addEventListener('click', () => {
      const entry = strategyDoc.entries.find((e) => e.id === selectedId);
      if (entry) void backtestReportModal.open(entry, lastBacktestReport);
    });
    root.querySelector('[data-act="portfolio-report"]')?.addEventListener('click', () => {
      const selected = selectedId ? strategyDoc.entries.filter((e) => e.id === selectedId) : [];
      const legs = selected.length > 0 ? selected : strategyDoc.entries;
      if (legs.length === 0) {
        statusKind = 'error';
        statusMsg = '請先新增至少一個策略項目。';
        render();
        return;
      }
      portfolioReportModal.open(legs);
    });
    root.querySelector('[data-act="optimization-report"]')?.addEventListener('click', () => {
      const entry = strategyDoc.entries.find((e) => e.id === selectedId);
      if (entry) void optimizationReportModal.open(entry);
    });
    root.querySelector('[data-act="delete"]')?.addEventListener('click', () => {
      if (selectedId && globalThis.confirm('刪除此策略？')) {
        strategyDoc.entries = strategyDoc.entries.filter((e) => e.id !== selectedId);
        void selectEntry(null);
      }
    });
    root.querySelector('.owl-strategy-panel__add')?.addEventListener('click', () => {
      const entry = defaultChartStrategyEntry(localInstruments[0] ?? 'TX');
      strategyDoc.entries.push(entry);
      modal.open(entry, strategyDoc);
    });
  }

  const api = {
    refresh: async () => {
      await loadBootstrap();
      render();
      if (selectedId && strategyDoc.entries.some((e) => e.id === selectedId)) {
        await fetchSignals(selectedId);
      }
    },
    destroy: () => {
      modal.destroy();
      optimizerModal.destroy();
      backtestReportModal.destroy();
      portfolioReportModal.destroy();
      optimizationReportModal.destroy();
      scriptModal.destroy();
      root.remove();
    },
  };

  void loadBootstrap().then(() => {
    render();
    if (selectedId && strategyDoc.entries.some((e) => e.id === selectedId)) {
      void fetchSignals(selectedId);
    }
  });

  return api;
}