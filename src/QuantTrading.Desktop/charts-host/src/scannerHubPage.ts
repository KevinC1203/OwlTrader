import { bringModalToFront } from './modalStack';
import {
  createScannerEntry,
  deleteScannerEntry,
  fetchScannerBootstrap,
  fetchScannerSnapshot,
  fetchScannerSymbolDetail,
  flattenScannerEntry,
  openScannerStream,
  startScannerEntry,
  stopScannerEntry,
  updateScannerEntry,
  type ScannerBootstrapDto,
  type ScannerColumnDto,
  type ScannerEntrySummaryDto,
  type ScannerKpiSummaryDto,
  type ScannerLogEntryDto,
  type ScannerRegisteredStrategyDto,
  type ScannerRowSnapshotDto,
  type ScannerRunnerSnapshotDto,
  type ScannerStrategyEntry,
  type ScannerStreamHandle,
  type ScannerStreamPatchDto,
  type ScannerStreamStatus,
  type ScannerSymbolDetailDto,
  type ScannerWsPoolHealthDto,
} from './scannerApi';
import { openScannerUniverseModal } from './scannerUniverseModal';
import {
  mountScannerVirtualTable,
  type ScannerFilterMode,
  type ScannerVirtualTableHandle,
} from './scannerVirtualTable';
import { mountStrategyScriptModal } from './strategyScriptModal';

export interface ScannerHubOptions {
  getAccountId: () => string | undefined;
  setStatus: (msg: string) => void;
}

const DEFAULT_KPI: ScannerKpiSummaryDto = {
  monitoredSymbols: 0,
  activeSignals: 0,
  workingOrders: 0,
  openPositions: 0,
  totalOpenLots: 0,
  faultedSymbols: 0,
  realizedPnL: 0,
  unrealizedPnL: 0,
  totalPnL: 0,
  totalQuotesProcessed: 0,
  totalTradesProcessed: 0,
  avgCallbackMicros: 0,
};

const DEFAULT_POOL_HEALTH: ScannerWsPoolHealthDto = {
  activeShards: 0,
  maxShards: 7,
  totalSubscriptions: 0,
  capacitySubscriptions: 2100,
  shards: [],
};

let activeTeardown: (() => void) | null = null;

export function teardownScannerHub(): void {
  if (activeTeardown) {
    const fn = activeTeardown;
    activeTeardown = null;
    fn();
  }
}

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function normalizeNumber(value: number): number {
  return Object.is(value, -0) ? 0 : value;
}

function formatSigned(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—';
  const n = normalizeNumber(value);
  if (n > 0) return `+${n.toLocaleString('en-US')}`;
  return n.toLocaleString('en-US');
}

function formatPrice(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—';
  return String(normalizeNumber(value));
}

function pnlSignClass(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return 'owl-scanner-val--zero';
  const n = normalizeNumber(value);
  if (n > 0) return 'owl-scanner-val--pos';
  if (n < 0) return 'owl-scanner-val--neg';
  return 'owl-scanner-val--zero';
}

function formatTimeMs(ms: number): string {
  if (!Number.isFinite(ms) || ms <= 0) return '—';
  const d = new Date(ms);
  const hh = String(d.getHours()).padStart(2, '0');
  const mm = String(d.getMinutes()).padStart(2, '0');
  const ss = String(d.getSeconds()).padStart(2, '0');
  return `${hh}:${mm}:${ss}`;
}

function isLiveMode(mode: string | undefined): boolean {
  return (mode ?? '').trim().toLowerCase() === 'live';
}

function isRunningState(state: string | undefined): boolean {
  const s = (state ?? '').trim().toLowerCase();
  return s === 'running' || s === 'starting';
}

function stateLabel(state: string | undefined): string {
  const s = (state ?? '').trim().toLowerCase();
  if (s === 'running') return '運行中';
  if (s === 'starting') return '啟動中';
  if (s === 'faulted') return '異常';
  return '已停止';
}

function streamStatusLabel(status: ScannerStreamStatus): string {
  switch (status) {
    case 'streaming':
      return '即時串流';
    case 'polling':
      return '輪詢更新';
    case 'connecting':
      return '連線中…';
    case 'closed':
      return '已斷線';
  }
}

function errorMessage(err: unknown): string {
  return err instanceof Error ? err.message : String(err);
}

export function resolveWsShardStatusLabel(pool: ScannerWsPoolHealthDto): string {
  const shards = pool.shards ?? [];
  if (shards.length === 0) {
    return '待機';
  }

  const states = shards.map((s) => (s.state ?? '').trim().toLowerCase());
  if (states.some((s) => s === 'faulted')) {
    return '異常';
  }
  if (states.some((s) => s === 'degraded' || s === 'reconnecting' || s === 'disconnected')) {
    return '降級';
  }
  if (states.every((s) => s === 'simulated')) {
    return '模擬';
  }
  if (states.every((s) => s === 'connected')) {
    return '正常';
  }
  return '降級';
}

function computeFilterCounts(rows: Map<string, ScannerRowSnapshotDto>): Record<ScannerFilterMode, number> {
  let triggered = 0;
  let working = 0;
  let position = 0;
  let faulted = 0;
  for (const row of rows.values()) {
    const state = (row.signalState ?? '').toLowerCase();
    if (state === 'triggered') triggered += 1;
    if (row.workingOrderCount > 0 || state === 'working') working += 1;
    if (row.positionQty !== 0 || state === 'inposition') position += 1;
    if (state === 'faulted') faulted += 1;
  }
  return {
    all: rows.size,
    triggered,
    working,
    position,
    faulted,
  };
}

function openCreateScannerEntryModal(
  strategies: ScannerRegisteredStrategyDto[],
  defaultAccountId: string | undefined,
): Promise<Partial<ScannerStrategyEntry> | null> {
  return new Promise((resolve) => {
    let settled = false;
    const overlay = document.createElement('div');
    overlay.className = 'owl-modal owl-scanner-create-modal';

    const strategyOptions =
      strategies.length > 0
        ? strategies
            .map(
              (s) =>
                `<option value="${escapeHtml(s.id)}">${escapeHtml(s.displayName || s.id)} (${escapeHtml(s.id)})</option>`,
            )
            .join('')
        : '<option value="calendar-spread-scanner">跨月價差掃描 (calendar-spread-scanner)</option>';

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-scanner-create-dialog" role="dialog" aria-modal="true" aria-label="新增多標的掃描策略">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">新增多標的掃描策略</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close aria-label="關閉">×</button>
        </header>
        <div class="owl-modal__body owl-scanner-create-body">
          <label class="owl-field">
            <span>顯示名稱</span>
            <input class="owl-modal__input" type="text" data-field="displayName" value="跨月價差掃描" placeholder="例如：台指跨月價差掃描" />
          </label>
          <label class="owl-field">
            <span>策略腳本</span>
            <select class="owl-modal__input" data-field="strategyId">${strategyOptions}</select>
          </label>
          <div class="owl-scanner-universe-row">
            <label class="owl-field">
              <span>執行模式</span>
              <select class="owl-modal__input" data-field="executionMode">
                <option value="sim" selected>模擬 SIM（即時報價＋本地撮合）</option>
                <option value="live">實盤 LIVE（需啟用 ADR-009/REQ-014 核准旗標）</option>
              </select>
            </label>
            <label class="owl-field">
              <span>交易帳號</span>
              <input class="owl-modal__input" type="text" data-field="accountId" value="${escapeHtml(defaultAccountId ?? '')}" placeholder="留空使用右上角選定帳號" />
            </label>
          </div>
          <label class="owl-field">
            <span>初始商品根代碼篩選（逗號分隔，空白代表全部跨月價差）</span>
            <input class="owl-modal__input" type="text" data-field="productPrefixes" value="TX, MX" placeholder="TX, MX, MTX" />
          </label>
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>取消</button>
          <button type="button" class="oac-btn oac-btn--primary" data-create>建立策略</button>
        </footer>
      </div>`;

    document.body.append(overlay);
    bringModalToFront(overlay);

    function finish(result: Partial<ScannerStrategyEntry> | null): void {
      if (settled) return;
      settled = true;
      document.removeEventListener('keydown', onKeyDown);
      overlay.remove();
      resolve(result);
    }

    function onKeyDown(ev: KeyboardEvent): void {
      if (ev.key === 'Escape') {
        ev.preventDefault();
        finish(null);
      }
    }

    document.addEventListener('keydown', onKeyDown);
    overlay.querySelectorAll('[data-close]').forEach((btn) => btn.addEventListener('click', () => finish(null)));
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) finish(null);
    });

    overlay.querySelector('[data-create]')?.addEventListener('click', () => {
      const displayName =
        overlay.querySelector<HTMLInputElement>('[data-field="displayName"]')?.value.trim() || '跨月價差掃描';
      const strategyId =
        overlay.querySelector<HTMLSelectElement>('[data-field="strategyId"]')?.value || 'calendar-spread-scanner';
      const executionMode =
        overlay.querySelector<HTMLSelectElement>('[data-field="executionMode"]')?.value === 'live' ? 'live' : 'sim';
      const accountId = overlay.querySelector<HTMLInputElement>('[data-field="accountId"]')?.value.trim() || null;
      const prefixesRaw = overlay.querySelector<HTMLInputElement>('[data-field="productPrefixes"]')?.value ?? '';
      const productPrefixes = prefixesRaw
        .split(/[\s,;]+/)
        .map((s) => s.trim().toUpperCase())
        .filter(Boolean);

      const selectedStrat = strategies.find((s) => s.id === strategyId);
      const strategyParameters: Record<string, string> = {};
      for (const p of selectedStrat?.parameters ?? []) {
        strategyParameters[p.name] = p.defaultValue;
      }

      finish({
        displayName,
        strategyId,
        strategyKind: 'MultiSymbolScanner',
        executionMode,
        accountId,
        enabled: true,
        universeSource: 'taifex-all-calendar-spreads',
        universeFilter: {
          productPrefixes,
          explicitSymbols: [],
          minNearExpiry: null,
          maxFarExpiry: null,
          spreadsOnly: true,
        },
        subscribeBooks: true,
        subscribeTrades: true,
        timerIntervalMs: 1000,
        pointValueTwd: 200,
        feePerLotTwd: 50,
        strategyParameters,
        riskLimits: {
          maxWorkingOrders: 20,
          maxTotalOpenLots: 10,
          maxOrdersPerSecond: 5,
          maxDailyLossTwd: 50000,
        },
      });
    });
  });
}

function openScannerParamsModal(
  entry: ScannerStrategyEntry,
  strategy: ScannerRegisteredStrategyDto | undefined,
): Promise<Partial<ScannerStrategyEntry> | null> {
  return new Promise((resolve) => {
    let settled = false;
    const overlay = document.createElement('div');
    overlay.className = 'owl-modal owl-scanner-params-modal';

    const paramsSchema = strategy?.parameters ?? [];
    const paramsFieldsHtml =
      paramsSchema.length > 0
        ? paramsSchema
            .map((p) => {
              const currentVal = entry.strategyParameters?.[p.name] ?? p.defaultValue ?? '';
              const isBool = p.kind.toLowerCase() === 'bool' || p.kind.toLowerCase() === 'boolean';
              if (isBool) {
                const isChecked = currentVal.toLowerCase() === 'true';
                return `
                  <label class="owl-check">
                    <input type="checkbox" data-param-name="${escapeHtml(p.name)}" data-param-kind="bool" ${isChecked ? 'checked' : ''} />
                    <span>${escapeHtml(p.displayName || p.name)}</span>
                  </label>`;
              }
              const isNum = ['int', 'int32', 'int64', 'decimal', 'double', 'number'].includes(p.kind.toLowerCase());
              const minAttr = p.min !== null && p.min !== undefined ? `min="${p.min}"` : '';
              const maxAttr = p.max !== null && p.max !== undefined ? `max="${p.max}"` : '';
              const stepAttr = p.step !== null && p.step !== undefined ? `step="${p.step}"` : isNum ? 'step="any"' : '';
              return `
                <label class="owl-field">
                  <span>${escapeHtml(p.displayName || p.name)} <small class="owl-muted">(${escapeHtml(p.name)})</small></span>
                  <input class="owl-modal__input" type="${isNum ? 'number' : 'text'}" data-param-name="${escapeHtml(p.name)}" value="${escapeHtml(currentVal)}" ${minAttr} ${maxAttr} ${stepAttr} />
                </label>`;
            })
            .join('')
        : '<p class="owl-muted">此策略未宣告額外 [Parameter] 參數。</p>';

    const limits = entry.riskLimits ?? {
      maxWorkingOrders: 20,
      maxTotalOpenLots: 10,
      maxOrdersPerSecond: 5,
      maxDailyLossTwd: 50000,
    };

    overlay.innerHTML = `
      <div class="owl-modal__dialog owl-scanner-params-dialog" role="dialog" aria-modal="true" aria-label="策略參數與風控設定">
        <header class="owl-modal__header">
          <h2 class="owl-modal__title">策略參數與風控：${escapeHtml(entry.displayName || entry.strategyId)}</h2>
          <button type="button" class="owl-modal__close oac-btn oac-btn--ghost" data-close aria-label="關閉">×</button>
        </header>
        <div class="owl-modal__body owl-scanner-params-body">
          <label class="owl-field">
            <span>顯示名稱</span>
            <input class="owl-modal__input" type="text" data-field="displayName" value="${escapeHtml(entry.displayName ?? '')}" />
          </label>
          <fieldset class="owl-scanner-fieldset">
            <legend>策略參數</legend>
            <div class="owl-scanner-params-grid">${paramsFieldsHtml}</div>
          </fieldset>
          <fieldset class="owl-scanner-fieldset">
            <legend>風控與計價參數</legend>
            <div class="owl-scanner-params-grid">
              <label class="owl-field">
                <span>最大同時掛單數</span>
                <input class="owl-modal__input" type="number" min="1" step="1" data-field="maxWorkingOrders" value="${limits.maxWorkingOrders}" />
              </label>
              <label class="owl-field">
                <span>最大總持倉口數</span>
                <input class="owl-modal__input" type="number" min="1" step="1" data-field="maxTotalOpenLots" value="${limits.maxTotalOpenLots}" />
              </label>
              <label class="owl-field">
                <span>每秒最大下單次數</span>
                <input class="owl-modal__input" type="number" min="1" step="1" data-field="maxOrdersPerSecond" value="${limits.maxOrdersPerSecond}" />
              </label>
              <label class="owl-field">
                <span>單日最大虧損 (TWD)</span>
                <input class="owl-modal__input" type="number" min="0" step="100" data-field="maxDailyLossTwd" value="${limits.maxDailyLossTwd}" />
              </label>
              <label class="owl-field">
                <span>每點價值 (TWD)</span>
                <input class="owl-modal__input" type="number" min="1" step="1" data-field="pointValueTwd" value="${entry.pointValueTwd}" />
              </label>
              <label class="owl-field">
                <span>單口手續費 (TWD)</span>
                <input class="owl-modal__input" type="number" min="0" step="1" data-field="feePerLotTwd" value="${entry.feePerLotTwd}" />
              </label>
              <label class="owl-field">
                <span>Timer 間隔 (ms)</span>
                <input class="owl-modal__input" type="number" min="100" step="100" data-field="timerIntervalMs" value="${entry.timerIntervalMs}" />
              </label>
            </div>
          </fieldset>
        </div>
        <footer class="owl-modal__footer">
          <button type="button" class="oac-btn oac-btn--ghost" data-close>取消</button>
          <button type="button" class="oac-btn oac-btn--primary" data-save>儲存參數</button>
        </footer>
      </div>`;

    document.body.append(overlay);
    bringModalToFront(overlay);

    function finish(result: Partial<ScannerStrategyEntry> | null): void {
      if (settled) return;
      settled = true;
      document.removeEventListener('keydown', onKeyDown);
      overlay.remove();
      resolve(result);
    }

    function onKeyDown(ev: KeyboardEvent): void {
      if (ev.key === 'Escape') {
        ev.preventDefault();
        finish(null);
      }
    }

    document.addEventListener('keydown', onKeyDown);
    overlay.querySelectorAll('[data-close]').forEach((btn) => btn.addEventListener('click', () => finish(null)));
    overlay.addEventListener('click', (ev) => {
      if (ev.target === overlay) finish(null);
    });

    overlay.querySelector('[data-save]')?.addEventListener('click', () => {
      const nextParams: Record<string, string> = { ...(entry.strategyParameters ?? {}) };
      overlay.querySelectorAll<HTMLInputElement>('[data-param-name]').forEach((input) => {
        const name = input.dataset.paramName;
        if (!name) return;
        if (input.dataset.paramKind === 'bool') {
          nextParams[name] = input.checked ? 'true' : 'false';
        } else {
          nextParams[name] = input.value;
        }
      });

      const readNum = (field: string, fallback: number): number => {
        const raw = overlay.querySelector<HTMLInputElement>(`[data-field="${field}"]`)?.value ?? '';
        const n = Number(raw);
        return Number.isFinite(n) ? n : fallback;
      };

      const displayName =
        overlay.querySelector<HTMLInputElement>('[data-field="displayName"]')?.value.trim() || entry.displayName;

      finish({
        ...entry,
        displayName,
        strategyParameters: nextParams,
        timerIntervalMs: Math.max(100, Math.floor(readNum('timerIntervalMs', entry.timerIntervalMs))),
        pointValueTwd: Math.max(1, readNum('pointValueTwd', entry.pointValueTwd)),
        feePerLotTwd: Math.max(0, readNum('feePerLotTwd', entry.feePerLotTwd)),
        riskLimits: {
          maxWorkingOrders: Math.max(1, Math.floor(readNum('maxWorkingOrders', limits.maxWorkingOrders))),
          maxTotalOpenLots: Math.max(1, Math.floor(readNum('maxTotalOpenLots', limits.maxTotalOpenLots))),
          maxOrdersPerSecond: Math.max(1, Math.floor(readNum('maxOrdersPerSecond', limits.maxOrdersPerSecond))),
          maxDailyLossTwd: Math.max(0, readNum('maxDailyLossTwd', limits.maxDailyLossTwd)),
        },
      });
    });
  });
}

export async function renderScannerHub(
  root: HTMLElement,
  options: ScannerHubOptions,
): Promise<void> {
  teardownScannerHub();

  let disposed = false;
  let bootstrap: ScannerBootstrapDto | null = null;
  let selectedEntryId: string | null = null;
  let activeSnapshot: ScannerRunnerSnapshotDto | null = null;
  let activeStream: ScannerStreamHandle | null = null;
  let streamStatus: ScannerStreamStatus = 'closed';
  let tableHandle: ScannerVirtualTableHandle | null = null;
  let activeFilter: ScannerFilterMode = 'all';
  let searchQuery = '';
  let sortKey = 'priority';
  let bannerMessage: string | null = null;
  let bannerTone: 'error' | 'info' = 'error';
  let busyAction = false;
  let entryLoadSeq = 0;
  let detailLoadSeq = 0;
  let selectedSymbol: string | null = null;
  let selectedDetail: ScannerSymbolDetailDto | null = null;
  let detailLoading = false;
  let detailError: string | null = null;

  const currentRows = new Map<string, ScannerRowSnapshotDto>();

  const scriptModal = mountStrategyScriptModal(document.body, {
    onCatalogRefresh: async () => {
      if (disposed) return;
      await reloadBootstrap(selectedEntryId);
    },
  });

  function closeActiveStream(): void {
    if (activeStream) {
      activeStream.close();
      activeStream = null;
    }
    streamStatus = 'closed';
  }

  function destroyTable(): void {
    if (tableHandle) {
      tableHandle.destroy();
      tableHandle = null;
    }
  }

  activeTeardown = () => {
    disposed = true;
    closeActiveStream();
    destroyTable();
    scriptModal.destroy();
  };

  root.innerHTML = `
    <div class="owl-scanner-hub">
      <aside class="owl-scanner-sidebar">
        <div class="owl-scanner-sidebar__head">
          <h2 class="owl-scanner-sidebar__title">策略清單</h2>
          <div class="owl-scanner-sidebar__actions">
            <button type="button" class="oac-btn oac-btn--primary" data-action="add-strategy">＋ 新增策略</button>
            <button type="button" class="oac-btn oac-btn--secondary" data-action="add-script">＋ 新增腳本</button>
          </div>
        </div>
        <div class="owl-scanner-list" data-role="sidebar-list">
          <div class="owl-muted owl-scanner-sidebar__empty">載入策略清單中…</div>
        </div>
      </aside>
      <div class="owl-scanner-main">
        <div class="owl-scanner-banner" data-role="banner" hidden>
          <span class="owl-scanner-banner__text" data-role="banner-text"></span>
          <button type="button" class="oac-btn oac-btn--ghost owl-scanner-banner__close" data-action="dismiss-banner" aria-label="關閉通知">×</button>
        </div>
        <div class="owl-scanner-empty-workspace owl-muted" data-role="empty-workspace" hidden>
          尚未建立多標的掃描策略。請點擊左側「＋ 新增策略」開始。
        </div>
        <div class="owl-scanner-workspace" data-role="workspace" hidden>
          <header class="owl-scanner-header" data-role="header"></header>
          <section class="owl-scanner-kpi" data-role="kpi" aria-label="策略 KPI 狀態條"></section>
          <div class="owl-scanner-toolbar" data-role="toolbar">
            <div class="owl-scanner-filters" data-role="filters"></div>
            <div class="owl-scanner-toolbar__controls">
              <input type="search" class="owl-modal__input owl-scanner-search" data-role="search" placeholder="搜尋代號 / 商品 / 訊號…" />
              <select class="owl-modal__input owl-scanner-sort" data-role="sort" aria-label="排序方式"></select>
            </div>
          </div>
          <div class="owl-scanner-table-host" data-role="table-host"></div>
          <section class="owl-scanner-drawer" data-role="drawer" aria-label="標的五檔與委託詳情" hidden></section>
        </div>
      </div>
    </div>`;

  const sidebarListEl = root.querySelector<HTMLElement>('[data-role="sidebar-list"]')!;
  const bannerEl = root.querySelector<HTMLElement>('[data-role="banner"]')!;
  const bannerTextEl = root.querySelector<HTMLElement>('[data-role="banner-text"]')!;
  const emptyWorkspaceEl = root.querySelector<HTMLElement>('[data-role="empty-workspace"]')!;
  const workspaceEl = root.querySelector<HTMLElement>('[data-role="workspace"]')!;
  const headerEl = root.querySelector<HTMLElement>('[data-role="header"]')!;
  const kpiEl = root.querySelector<HTMLElement>('[data-role="kpi"]')!;
  const filtersEl = root.querySelector<HTMLElement>('[data-role="filters"]')!;
  const searchInput = root.querySelector<HTMLInputElement>('[data-role="search"]')!;
  const sortSelect = root.querySelector<HTMLSelectElement>('[data-role="sort"]')!;
  const tableHostEl = root.querySelector<HTMLElement>('[data-role="table-host"]')!;
  const drawerEl = root.querySelector<HTMLElement>('[data-role="drawer"]')!;

  function showBanner(message: string | null, tone: 'error' | 'info' = 'error'): void {
    bannerMessage = message;
    bannerTone = tone;
    if (!bannerMessage) {
      bannerEl.hidden = true;
      bannerTextEl.textContent = '';
      bannerEl.classList.remove('owl-scanner-banner--error', 'owl-scanner-banner--info');
      return;
    }
    bannerEl.hidden = false;
    bannerEl.classList.toggle('owl-scanner-banner--error', bannerTone === 'error');
    bannerEl.classList.toggle('owl-scanner-banner--info', bannerTone === 'info');
    bannerTextEl.textContent = bannerMessage;
  }

  function getEntryById(id: string | null): ScannerStrategyEntry | undefined {
    if (!id || !bootstrap) return undefined;
    return bootstrap.entries.find((e) => e.id === id);
  }

  function getSummaryById(id: string | null): ScannerEntrySummaryDto | undefined {
    if (!id || !bootstrap) return undefined;
    return bootstrap.entrySummaries.find((s) => s.entry.id === id);
  }

  function getStrategyById(strategyId: string | undefined): ScannerRegisteredStrategyDto | undefined {
    if (!strategyId || !bootstrap) return undefined;
    return bootstrap.registeredStrategies.find((s) => s.id === strategyId);
  }

  function renderSidebar(): void {
    if (!bootstrap) return;
    const summaries = bootstrap.entrySummaries ?? [];
    if (summaries.length === 0) {
      sidebarListEl.innerHTML = '<div class="owl-muted owl-scanner-sidebar__empty">尚無掃描策略</div>';
      return;
    }

    sidebarListEl.innerHTML = summaries
      .map((summary) => {
        const entry = summary.entry;
        const active = entry.id === selectedEntryId;
        const live = isLiveMode(entry.executionMode);
        const strat = getStrategyById(entry.strategyId);
        const title = entry.displayName || strat?.displayName || entry.strategyId;
        const modeClass = live ? 'owl-scanner-mode-badge--live' : 'owl-scanner-mode-badge--sim';
        const modeShort = live ? 'LIVE' : 'SIM';
        const stateSlug = (summary.state || 'stopped').toLowerCase();
        return `
          <button type="button" class="owl-scanner-list__item ${active ? 'is-active' : ''}" data-entry-id="${escapeHtml(entry.id)}">
            <div class="owl-scanner-list__top">
              <span class="owl-scanner-list__name">${escapeHtml(title)}</span>
              <span class="owl-scanner-mode-badge ${modeClass}">${modeShort}</span>
            </div>
            <div class="owl-scanner-list__meta">
              <span class="owl-scanner-state-dot owl-scanner-state-dot--${escapeHtml(stateSlug)}"></span>
              <span>${escapeHtml(stateLabel(summary.state))}</span>
              <span>· ${summary.monitoredSymbols} 檔</span>
            </div>
            <div class="owl-scanner-list__bottom">
              <span>持倉 ${summary.openPositions} 組</span>
              <span class="owl-scanner-num ${pnlSignClass(summary.totalPnL)}">${escapeHtml(formatSigned(summary.totalPnL))}</span>
            </div>
          </button>`;
      })
      .join('');

    sidebarListEl.querySelectorAll<HTMLButtonElement>('[data-entry-id]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const id = btn.dataset.entryId;
        if (id && id !== selectedEntryId) {
          void selectEntry(id);
        }
      });
    });
  }

  function renderHeader(): void {
    const entry = getEntryById(selectedEntryId);
    if (!entry) {
      headerEl.innerHTML = '';
      return;
    }

    const strat = getStrategyById(entry.strategyId);
    const title = entry.displayName || strat?.displayName || entry.strategyId;
    const state = activeSnapshot?.state ?? getSummaryById(entry.id)?.state ?? 'Stopped';
    const running = isRunningState(state);
    const live = isLiveMode(entry.executionMode);
    const effectiveAccount = entry.accountId || options.getAccountId() || '未指定';

    headerEl.innerHTML = `
      <div class="owl-scanner-header__identity">
        <h2 class="owl-scanner-header__title">${escapeHtml(title)}</h2>
        <span class="owl-scanner-mode-badge ${live ? 'owl-scanner-mode-badge--live' : 'owl-scanner-mode-badge--sim'}">
          ${live ? '實盤 LIVE' : '模擬 SIM'}
        </span>
        <span class="owl-scanner-state-pill owl-scanner-state-pill--${escapeHtml(state.toLowerCase())}">
          ${escapeHtml(stateLabel(state))}
        </span>
        <span class="owl-scanner-stream-pill owl-muted" data-role="stream-status">
          ${escapeHtml(streamStatusLabel(streamStatus))}
        </span>
      </div>
      <div class="owl-scanner-header__controls">
        <label class="owl-scanner-header__mode">
          <span class="owl-muted">模式</span>
          <select class="owl-modal__input owl-scanner-mode-select" data-role="mode-select" ${running || busyAction ? 'disabled' : ''}>
            <option value="sim" ${!live ? 'selected' : ''}>模擬 SIM</option>
            <option value="live" ${live ? 'selected' : ''}>實盤 LIVE</option>
          </select>
        </label>
        <span class="owl-scanner-header__account owl-muted">帳號：<strong>${escapeHtml(effectiveAccount)}</strong></span>
        <button type="button" class="oac-btn ${running ? 'oac-btn--secondary' : 'oac-btn--primary'}" data-action="toggle-run" ${busyAction ? 'disabled' : ''}>
          ${running ? '停止' : '啟動'}
        </button>
        <button type="button" class="oac-btn oac-btn--secondary" data-action="edit-params" ${busyAction ? 'disabled' : ''}>參數</button>
        <button type="button" class="oac-btn oac-btn--secondary" data-action="edit-universe" ${busyAction ? 'disabled' : ''}>標的池</button>
        <button type="button" class="oac-btn oac-btn--secondary" data-action="edit-script">編輯腳本</button>
        <button type="button" class="oac-btn owl-danger-btn" data-action="flatten" ${busyAction ? 'disabled' : ''}>全平</button>
        <button type="button" class="oac-btn oac-btn--ghost owl-danger-btn" data-action="delete-entry" ${running || busyAction ? 'disabled' : ''}>刪除</button>
      </div>`;

    headerEl.querySelector('[data-role="mode-select"]')?.addEventListener('change', (ev) => {
      const nextMode = (ev.target as HTMLSelectElement).value === 'live' ? 'live' : 'sim';
      void handleChangeExecutionMode(entry, nextMode);
    });
    headerEl.querySelector('[data-action="toggle-run"]')?.addEventListener('click', () => {
      void handleToggleRun(entry, running);
    });
    headerEl.querySelector('[data-action="edit-params"]')?.addEventListener('click', () => {
      void handleEditParams(entry);
    });
    headerEl.querySelector('[data-action="edit-universe"]')?.addEventListener('click', () => {
      void handleEditUniverse(entry);
    });
    headerEl.querySelector('[data-action="edit-script"]')?.addEventListener('click', () => {
      scriptModal.open({
        kind: 'multiSymbolScanner',
        fileName: strat?.sourceFile ?? undefined,
      });
    });
    headerEl.querySelector('[data-action="flatten"]')?.addEventListener('click', () => {
      void handleFlatten(entry);
    });
    headerEl.querySelector('[data-action="delete-entry"]')?.addEventListener('click', () => {
      void handleDeleteEntry(entry);
    });
  }

  function renderKpi(): void {
    const kpi = activeSnapshot?.kpi ?? DEFAULT_KPI;
    const pool = bootstrap?.poolHealth ?? DEFAULT_POOL_HEALTH;
    const shardStatus = resolveWsShardStatusLabel(pool);

    kpiEl.innerHTML = `
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">監控標的</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">${kpi.monitoredSymbols} 檔</strong>
      </div>
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">WS 分片</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">${pool.activeShards}/${pool.maxShards} ${shardStatus} (${pool.totalSubscriptions}/${pool.capacitySubscriptions})</strong>
      </div>
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">訊號</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">${kpi.activeSignals}</strong>
      </div>
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">掛單</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">${kpi.workingOrders}</strong>
      </div>
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">持倉</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">${kpi.openPositions} 組 (${kpi.totalOpenLots} 口)</strong>
      </div>
      <div class="owl-scanner-kpi__item">
        <span class="owl-scanner-kpi__label">已實現 / 未實現損益</span>
        <strong class="owl-scanner-kpi__value owl-scanner-num">
          <span class="${pnlSignClass(kpi.realizedPnL)}">${escapeHtml(formatSigned(kpi.realizedPnL))}</span>
          <span class="owl-muted"> / </span>
          <span class="${pnlSignClass(kpi.unrealizedPnL)}">${escapeHtml(formatSigned(kpi.unrealizedPnL))}</span>
        </strong>
      </div>`;
  }

  function renderFilterPills(): void {
    const counts = computeFilterCounts(currentRows);
    const defs: Array<{ mode: ScannerFilterMode; label: string }> = [
      { mode: 'all', label: `全部 (${counts.all})` },
      { mode: 'triggered', label: `訊號中 (${counts.triggered})` },
      { mode: 'working', label: `有掛單 (${counts.working})` },
      { mode: 'position', label: `有持倉 (${counts.position})` },
      { mode: 'faulted', label: `異常 (${counts.faulted})` },
    ];

    filtersEl.innerHTML = defs
      .map(
        (d) =>
          `<button type="button" class="oac-btn owl-scanner-filter-btn ${activeFilter === d.mode ? 'is-active' : ''}" data-filter="${d.mode}">${escapeHtml(d.label)}</button>`,
      )
      .join('');

    filtersEl.querySelectorAll<HTMLButtonElement>('[data-filter]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const next = (btn.dataset.filter ?? 'all') as ScannerFilterMode;
        activeFilter = next;
        tableHandle?.setFilter(next);
        renderFilterPills();
      });
    });
  }

  function renderSortOptions(columns: ScannerColumnDto[]): boolean {
    const baseOptions: Array<{ value: string; label: string }> = [
      { value: 'priority', label: '排序：優先顯示訊號與持倉' },
      { value: 'symbol', label: '排序：標的代號' },
      { value: 'unrealizedPnL', label: '排序：未實現損益' },
      { value: 'positionQty', label: '排序：持倉部位' },
      { value: 'workingOrderCount', label: '排序：掛單數' },
      { value: 'bid1', label: '排序：買1 價' },
      { value: 'ask1', label: '排序：賣1 價' },
      { value: 'lastPrice', label: '排序：成交價' },
    ];
    for (const col of columns) {
      baseOptions.push({ value: `custom:${col.key}`, label: `排序：${col.label}` });
    }
    let sortKeyReset = false;
    if (!baseOptions.some((o) => o.value === sortKey)) {
      sortKey = 'priority';
      sortKeyReset = true;
    }
    sortSelect.innerHTML = baseOptions
      .map(
        (o) =>
          `<option value="${escapeHtml(o.value)}" ${o.value === sortKey ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
      )
      .join('');
    return sortKeyReset;
  }

  function renderDrawer(): void {
    if (!selectedSymbol) {
      drawerEl.hidden = true;
      drawerEl.innerHTML = '';
      return;
    }

    drawerEl.hidden = false;
    const detail = selectedDetail;
    const headerLegs =
      detail?.nearLeg && detail?.farLeg ? ` (${detail.nearLeg} / ${detail.farLeg})` : '';

    let bodyHtml = '';
    if (detailLoading && !detail) {
      bodyHtml = '<div class="owl-muted owl-scanner-drawer__loading">載入五檔盤口與委託詳情…</div>';
    } else if (detailError && !detail) {
      bodyHtml = `<div class="owl-error owl-scanner-drawer__loading">${escapeHtml(detailError)}</div>`;
    } else if (detail) {
      const depthRows = Array.from({ length: 5 }, (_, i) => {
        const bid = detail.bids[i];
        const ask = detail.asks[i];
        return `
          <tr>
            <td class="owl-scanner-num">${bid ? escapeHtml(formatPrice(bid.size)) : '—'}</td>
            <td class="owl-scanner-num owl-scanner-depth__bid">${bid ? escapeHtml(formatPrice(bid.price)) : '—'}</td>
            <td class="owl-scanner-num owl-scanner-depth__ask">${ask ? escapeHtml(formatPrice(ask.price)) : '—'}</td>
            <td class="owl-scanner-num">${ask ? escapeHtml(formatPrice(ask.size)) : '—'}</td>
          </tr>`;
      }).join('');

      const ordersHtml =
        detail.workingOrders.length > 0
          ? `<table class="owl-scanner-mini-table">
              <thead><tr><th>委託</th><th>方向</th><th>限價</th><th>成交/量</th><th>TIF</th><th>狀態</th></tr></thead>
              <tbody>
                ${detail.workingOrders
                  .map(
                    (o) => `
                    <tr>
                      <td><code>${escapeHtml(o.clientOrderId || o.orderId)}</code></td>
                      <td>${escapeHtml(o.side)}</td>
                      <td class="owl-scanner-num">${escapeHtml(formatPrice(o.limitPrice))}</td>
                      <td class="owl-scanner-num">${o.filledQuantity}/${o.quantity}</td>
                      <td>${escapeHtml(o.timeInForce)}</td>
                      <td>${escapeHtml(o.status)}</td>
                    </tr>`,
                  )
                  .join('')}
              </tbody>
            </table>`
          : '<div class="owl-muted">無有效掛單</div>';

      const fillsHtml =
        detail.recentFills.length > 0
          ? `<table class="owl-scanner-mini-table">
              <thead><tr><th>成交編號</th><th>方向</th><th>成交價</th><th>口數</th><th>時間</th></tr></thead>
              <tbody>
                ${detail.recentFills
                  .map(
                    (f) => `
                    <tr>
                      <td><code>${escapeHtml(f.fillId)}</code></td>
                      <td>${escapeHtml(f.side)}</td>
                      <td class="owl-scanner-num">${escapeHtml(formatPrice(f.price))}</td>
                      <td class="owl-scanner-num">${f.quantity}</td>
                      <td class="owl-scanner-num">${escapeHtml(formatTimeMs(f.timestampMs))}</td>
                    </tr>`,
                  )
                  .join('')}
              </tbody>
            </table>`
          : '<div class="owl-muted">尚無成交紀錄</div>';

      const logs: ScannerLogEntryDto[] = detail.events ?? [];
      const logsHtml =
        logs.length > 0
          ? `<ul class="owl-scanner-log-list">
              ${logs
                .map(
                  (log) => `
                  <li class="owl-scanner-log-item">
                    <span class="owl-scanner-num owl-muted">${escapeHtml(formatTimeMs(log.timestampMs))}</span>
                    <span class="owl-scanner-log-level owl-scanner-log-level--${escapeHtml(log.level.toLowerCase())}">${escapeHtml(log.level)}</span>
                    <span>${escapeHtml(log.message)}</span>
                  </li>`,
                )
                .join('')}
            </ul>`
          : '<div class="owl-muted">尚無該檔觸發日誌</div>';

      bodyHtml = `
        <div class="owl-scanner-drawer__grid">
          <div class="owl-scanner-drawer__panel">
            <h3>即時五檔盤口 <small class="owl-muted">成交 ${escapeHtml(formatPrice(detail.lastPrice))} (${escapeHtml(formatPrice(detail.lastQty))})</small></h3>
            <table class="owl-scanner-depth-table">
              <thead><tr><th>買量</th><th>買價</th><th>賣價</th><th>賣量</th></tr></thead>
              <tbody>${depthRows}</tbody>
            </table>
          </div>
          <div class="owl-scanner-drawer__panel">
            <h3>該檔委託 / 成交</h3>
            <div class="owl-scanner-drawer__subblock">
              <div class="owl-scanner-drawer__subtitle">有效委託</div>
              ${ordersHtml}
            </div>
            <div class="owl-scanner-drawer__subblock">
              <div class="owl-scanner-drawer__subtitle">近期成交</div>
              ${fillsHtml}
            </div>
          </div>
          <div class="owl-scanner-drawer__panel">
            <h3>策略觸發日誌</h3>
            ${logsHtml}
          </div>
        </div>`;
    }

    const posSummary = detail
      ? `部位 ${formatSigned(detail.position.netQuantity)} · 均價 ${formatPrice(detail.position.avgEntryPrice)} · 未實現 ${formatSigned(detail.position.unrealizedPnL)}`
      : '';

    drawerEl.innerHTML = `
      <div class="owl-scanner-drawer__header">
        <div class="owl-scanner-drawer__title">
          <code>${escapeHtml(selectedSymbol)}</code>
          <span class="owl-muted">${escapeHtml(headerLegs)}</span>
          ${posSummary ? `<span class="owl-scanner-drawer__pos owl-scanner-num">${escapeHtml(posSummary)}</span>` : ''}
        </div>
        <div class="owl-scanner-drawer__actions">
          <button type="button" class="oac-btn oac-btn--ghost" data-action="refresh-drawer">重新整理</button>
          <button type="button" class="oac-btn oac-btn--ghost" data-action="close-drawer">收合 ✕</button>
        </div>
      </div>
      ${bodyHtml}`;

    drawerEl.querySelector('[data-action="refresh-drawer"]')?.addEventListener('click', () => {
      if (selectedSymbol) void loadSymbolDetail(selectedSymbol);
    });
    drawerEl.querySelector('[data-action="close-drawer"]')?.addEventListener('click', () => {
      selectedSymbol = null;
      selectedDetail = null;
      detailError = null;
      tableHandle?.selectSymbol(null);
      renderDrawer();
    });
  }

  async function loadSymbolDetail(symbol: string): Promise<void> {
    if (!selectedEntryId || disposed) return;
    const entryId = selectedEntryId;
    const seq = ++detailLoadSeq;
    const symbolChanged = selectedSymbol !== symbol;
    selectedSymbol = symbol;
    detailLoading = true;
    detailError = null;
    if (symbolChanged) {
      selectedDetail = null;
      renderDrawer();
    } else if (!selectedDetail) {
      renderDrawer();
    }

    try {
      const detail = await fetchScannerSymbolDetail(entryId, symbol);
      if (disposed || seq !== detailLoadSeq || selectedEntryId !== entryId) return;
      selectedDetail = detail;
      detailError = null;
    } catch (err) {
      if (disposed || seq !== detailLoadSeq || selectedEntryId !== entryId) return;
      selectedDetail = null;
      detailError = errorMessage(err);
    } finally {
      if (!disposed && seq === detailLoadSeq) {
        detailLoading = false;
        renderDrawer();
      }
    }
  }

  function syncSummaryFromSnapshot(snap: ScannerRunnerSnapshotDto): void {
    const summary = getSummaryById(snap.entryId);
    if (!summary) return;
    summary.state = snap.state;
    summary.lastError = snap.lastError ?? null;
    summary.monitoredSymbols = snap.kpi.monitoredSymbols;
    summary.openPositions = snap.kpi.openPositions;
    summary.workingOrders = snap.kpi.workingOrders;
    summary.realizedPnL = snap.kpi.realizedPnL;
    summary.unrealizedPnL = snap.kpi.unrealizedPnL;
    summary.totalPnL = snap.kpi.totalPnL;
  }

  function applySnapshot(snapshot: ScannerRunnerSnapshotDto): void {
    activeSnapshot = snapshot;
    currentRows.clear();
    for (const row of snapshot.rows ?? []) {
      currentRows.set(row.symbol, row);
    }
    syncSummaryFromSnapshot(snapshot);
    if (snapshot.lastError) {
      showBanner(snapshot.lastError, 'error');
    }

    const isFirstMount = !tableHandle;
    if (!tableHandle) {
      tableHandle = mountScannerVirtualTable(tableHostEl, {
        viewportHeightPx: 420,
        rowHeightPx: 28,
        overscan: 5,
        onSelectSymbol: (sym) => {
          void loadSymbolDetail(sym);
        },
      });
    }

    const columns = snapshot.columns ?? [];
    const sortKeyReset = renderSortOptions(columns);
    tableHandle.setColumns(columns);
    if (isFirstMount) {
      tableHandle.setFilter(activeFilter);
      tableHandle.setSearch(searchQuery);
      tableHandle.setSort(sortKey);
    } else if (sortKeyReset) {
      tableHandle.setSort(sortKey);
    }
    tableHandle.setRows(snapshot.rows ?? []);
    if (selectedSymbol) {
      tableHandle.selectSymbol(selectedSymbol);
    }

    renderSidebar();
    renderHeader();
    renderKpi();
    renderFilterPills();
  }

  function applyStreamPatch(patch: ScannerStreamPatchDto): void {
    if (disposed || !selectedEntryId || patch.entryId !== selectedEntryId) return;
    const prevState = activeSnapshot?.state;
    if (activeSnapshot) {
      activeSnapshot.state = patch.state;
      activeSnapshot.lastError = patch.lastError ?? null;
      activeSnapshot.kpi = patch.kpi;
      activeSnapshot.capturedAtMs = patch.timestampMs;
    }

    let drawerNeedsRefresh = false;
    for (const row of patch.updatedRows ?? []) {
      currentRows.set(row.symbol, row);
      if (selectedSymbol && row.symbol === selectedSymbol) {
        drawerNeedsRefresh = true;
      }
    }

    if (activeSnapshot) {
      syncSummaryFromSnapshot(activeSnapshot);
    }
    if (patch.lastError) {
      showBanner(patch.lastError, 'error');
    }

    tableHandle?.applyPatch(patch);
    renderSidebar();
    if (prevState !== patch.state) {
      renderHeader();
    }
    renderKpi();
    renderFilterPills();

    if (drawerNeedsRefresh && selectedSymbol && !detailLoading) {
      void loadSymbolDetail(selectedSymbol);
    }
  }

  function openStreamForEntry(entryId: string): void {
    closeActiveStream();
    if (disposed) return;

    activeStream = openScannerStream(entryId, {
      onPatch: (patch) => applyStreamPatch(patch),
      onStatusChange: (status) => {
        streamStatus = status;
        const el = headerEl.querySelector<HTMLElement>('[data-role="stream-status"]');
        if (el) el.textContent = streamStatusLabel(status);
      },
    });
  }

  async function selectEntry(entryId: string): Promise<void> {
    if (disposed) return;
    const seq = ++entryLoadSeq;
    closeActiveStream();
    selectedEntryId = entryId;
    selectedSymbol = null;
    selectedDetail = null;
    detailError = null;
    showBanner(null);
    renderSidebar();
    renderDrawer();

    workspaceEl.hidden = false;
    emptyWorkspaceEl.hidden = true;

    try {
      const snapshot = await fetchScannerSnapshot(entryId);
      if (disposed || seq !== entryLoadSeq) return;
      applySnapshot(snapshot);
      openStreamForEntry(entryId);
    } catch (err) {
      if (disposed || seq !== entryLoadSeq) return;
      showBanner(errorMessage(err), 'error');
      renderHeader();
      renderKpi();
    }
  }

  async function reloadBootstrap(preferredEntryId?: string | null): Promise<void> {
    if (disposed) return;
    try {
      const next = await fetchScannerBootstrap();
      if (disposed) return;
      bootstrap = next;

      const entries = next.entries ?? [];
      if (entries.length === 0) {
        closeActiveStream();
        selectedEntryId = null;
        activeSnapshot = null;
        currentRows.clear();
        destroyTable();
        workspaceEl.hidden = true;
        emptyWorkspaceEl.hidden = false;
        renderSidebar();
        renderDrawer();
        return;
      }

      const targetId =
        (preferredEntryId && entries.some((e) => e.id === preferredEntryId) ? preferredEntryId : null) ??
        (next.selectedEntryId && entries.some((e) => e.id === next.selectedEntryId) ? next.selectedEntryId : null) ??
        entries[0].id;

      renderSidebar();
      await selectEntry(targetId);
    } catch (err) {
      if (disposed) return;
      showBanner(`載入策略中心失敗：${errorMessage(err)}`, 'error');
      sidebarListEl.innerHTML = `<div class="owl-error owl-scanner-sidebar__empty">${escapeHtml(errorMessage(err))}</div>`;
    }
  }

  async function refreshPoolHealthOnly(): Promise<void> {
    if (disposed) return;
    try {
      const next = await fetchScannerBootstrap();
      if (disposed) return;
      if (bootstrap) {
        bootstrap.poolHealth = next.poolHealth;
        bootstrap.liveCalendarSpreadOrdersEnabled = next.liveCalendarSpreadOrdersEnabled;
        bootstrap.entries = next.entries;
        bootstrap.entrySummaries = next.entrySummaries;
        bootstrap.registeredStrategies = next.registeredStrategies;
      } else {
        bootstrap = next;
      }
      renderSidebar();
      renderKpi();
    } catch {
      // Keep existing health state if refresh fails transiently.
    }
  }

  async function handleToggleRun(entry: ScannerStrategyEntry, currentlyRunning: boolean): Promise<void> {
    if (busyAction) return;
    showBanner(null);

    if (!currentlyRunning && isLiveMode(entry.executionMode)) {
      const accountLabel = entry.accountId || options.getAccountId() || '未指定帳號';
      const confirmed = globalThis.confirm(
        `確定要以「實盤 LIVE」模式啟動「${entry.displayName || entry.strategyId}」？\n帳號：${accountLabel}\n系統將透過真實經紀商送出跨月價差委託！`,
      );
      if (!confirmed) {
        return;
      }
    }

    busyAction = true;
    renderHeader();
    try {
      const snapshot = currentlyRunning
        ? await stopScannerEntry(entry.id)
        : await startScannerEntry(entry.id);
      if (disposed) return;
      applySnapshot(snapshot);
      await refreshPoolHealthOnly();
      options.setStatus(currentlyRunning ? `已停止策略 ${entry.displayName || entry.id}` : `已啟動策略 ${entry.displayName || entry.id}`);
    } catch (err) {
      if (disposed) return;
      const msg = errorMessage(err);
      showBanner(msg, 'error');
      options.setStatus(msg);
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  async function handleChangeExecutionMode(entry: ScannerStrategyEntry, nextMode: 'sim' | 'live'): Promise<void> {
    if (busyAction || entry.executionMode === nextMode) return;
    showBanner(null);
    busyAction = true;
    renderHeader();
    try {
      const updated = await updateScannerEntry(entry.id, {
        ...entry,
        executionMode: nextMode,
        accountId: entry.accountId || options.getAccountId() || null,
      });
      if (disposed) return;
      if (bootstrap) {
        const idx = bootstrap.entries.findIndex((e) => e.id === updated.id);
        if (idx >= 0) bootstrap.entries[idx] = updated;
        const summary = getSummaryById(updated.id);
        if (summary) summary.entry = updated;
      }
      if (activeSnapshot && activeSnapshot.entryId === updated.id) {
        activeSnapshot.executionMode = updated.executionMode;
      }
      renderSidebar();
      renderHeader();
      options.setStatus(`已切換「${updated.displayName || updated.id}」為 ${nextMode.toUpperCase()} 模式`);
    } catch (err) {
      if (disposed) return;
      showBanner(errorMessage(err), 'error');
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  async function handleEditParams(entry: ScannerStrategyEntry): Promise<void> {
    const strat = getStrategyById(entry.strategyId);
    const updatedPayload = await openScannerParamsModal(entry, strat);
    if (!updatedPayload || disposed) return;

    busyAction = true;
    renderHeader();
    try {
      await updateScannerEntry(entry.id, updatedPayload);
      if (disposed) return;
      showBanner(null);
      options.setStatus('策略參數已儲存');
      await reloadBootstrap(entry.id);
    } catch (err) {
      if (disposed) return;
      showBanner(errorMessage(err), 'error');
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  async function handleEditUniverse(entry: ScannerStrategyEntry): Promise<void> {
    const update = await openScannerUniverseModal(entry);
    if (!update || disposed) return;

    busyAction = true;
    renderHeader();
    try {
      await updateScannerEntry(entry.id, {
        ...entry,
        universeSource: update.universeSource,
        universeFilter: update.universeFilter,
        subscribeBooks: update.subscribeBooks,
        subscribeTrades: update.subscribeTrades,
      });
      if (disposed) return;
      showBanner(null);
      options.setStatus('標的池與訂閱設定已更新');
      await reloadBootstrap(entry.id);
    } catch (err) {
      if (disposed) return;
      showBanner(errorMessage(err), 'error');
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  async function handleFlatten(entry: ScannerStrategyEntry): Promise<void> {
    if (busyAction) return;
    if (!globalThis.confirm(`確定要撤銷「${entry.displayName || entry.strategyId}」所有掛單並全平持倉？`)) {
      return;
    }
    busyAction = true;
    renderHeader();
    try {
      const snapshot = await flattenScannerEntry(entry.id);
      if (disposed) return;
      applySnapshot(snapshot);
      await refreshPoolHealthOnly();
      showBanner('已送出策略全平指令', 'info');
      options.setStatus(`已執行全平：${entry.displayName || entry.id}`);
    } catch (err) {
      if (disposed) return;
      const msg = errorMessage(err);
      showBanner(msg, 'error');
      options.setStatus(msg);
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  async function handleDeleteEntry(entry: ScannerStrategyEntry): Promise<void> {
    if (busyAction) return;
    if (!globalThis.confirm(`確定刪除策略實例「${entry.displayName || entry.strategyId}」？`)) {
      return;
    }
    busyAction = true;
    renderHeader();
    try {
      closeActiveStream();
      await deleteScannerEntry(entry.id);
      if (disposed) return;
      showBanner(null);
      options.setStatus(`已刪除策略 ${entry.displayName || entry.id}`);
      await reloadBootstrap(null);
    } catch (err) {
      if (disposed) return;
      showBanner(errorMessage(err), 'error');
    } finally {
      if (!disposed) {
        busyAction = false;
        renderHeader();
      }
    }
  }

  root.querySelector('[data-action="add-strategy"]')?.addEventListener('click', () => {
    void openCreateScannerEntryModal(bootstrap?.registeredStrategies ?? [], options.getAccountId()).then(
      async (draft) => {
        if (!draft || disposed) return;
        try {
          const created = await createScannerEntry(draft);
          if (disposed) return;
          showBanner(null);
          options.setStatus(`已建立策略 ${created.displayName || created.id}`);
          await reloadBootstrap(created.id);
        } catch (err) {
          if (disposed) return;
          showBanner(errorMessage(err), 'error');
        }
      },
    );
  });

  root.querySelector('[data-action="add-script"]')?.addEventListener('click', () => {
    scriptModal.open({ kind: 'multiSymbolScanner', createNew: true });
  });

  root.querySelector('[data-action="dismiss-banner"]')?.addEventListener('click', () => {
    showBanner(null);
  });

  searchInput.addEventListener('input', () => {
    searchQuery = searchInput.value;
    tableHandle?.setSearch(searchQuery);
  });

  sortSelect.addEventListener('change', () => {
    sortKey = sortSelect.value || 'priority';
    tableHandle?.setSort(sortKey);
  });

  await reloadBootstrap();
}
