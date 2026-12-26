import { getJson, sendJson } from './settingsApi';
import { createEventLog } from './symbolSettingsEventLog';
import {
  deleteSlotData,
  exportSlotBars,
  fetchDataSourcesStatus,
  fetchSlotSummary,
  slotCacheKey,
  slotQueryForSymbol,
} from './symbolSettingsQmApi';
import {
  computeQmNavCounts,
  filterAndSortQmRows,
  renderQmEditDialogShell,
  renderQmEventLog,
  renderQmSimpleModal,
  renderQmToolbar,
  renderQmWorkspace,
  type QmCategoryFilter,
  type QmEditTab,
  type QmFindColumn,
  type QmSortKey,
} from './symbolSettingsQuoteManagerLayout';
import { bindQmDropdowns } from './symbolSettingsQmDropdown';
import {
  SYMBOL_SEARCH_SOURCE_OPTIONS,
  buildSymbolSearchQueryParams,
  formatSymbolSearchHitSecondary,
  mappedSourceBadgeLabels,
  type SymbolSearchSource,
  type SymbolSearchMatch,
} from './symbolSettingsSearch';
import {
  fetchSymbolDictionary,
  importSymbolList,
  parseSymbolListCsv,
  readDictionaryFromDom,
  renderDictionaryPanel,
  renderSymbolListImportPanel,
  saveDictionaryEntry,
  deleteDictionaryEntry,
  type SymbolDictionaryEntryDto,
} from './symbolSettingsDictionary';
import {
  STORAGE_SOURCE_EDIT_OPTIONS,
  renderLegacyMappingReadOnly,
  resolveEffectiveStorageSourceId,
  resolveQuoteManagerApiSymbolCode,
  resolveQuoteManagerStorageCode,
  resolveQuoteManagerStorageSource,
  symbolMatchesStorageCategory,
  type StorageSourceFilter,
} from './symbolSettingsQuoteManager';
import {
  bindCustomFuturesCopyButton,
  bindCustomFuturesLivePreview,
  defaultNewContinuousConfig,
  readContractMonthLettersFromDom,
  renderCustomFuturesSection,
  updateCustomFuturesEncodedPreview,
  validateCustomFuturesSymbolRoot,
  clampInt,
} from './symbolSettingsCustomFutures';
import { emptySourceMappingDraft, fetchSourceMapping, normalizeSourceMapping, type SourceMappingDto } from './symbolSettingsSourceMapping';

export type { SymbolSearchMatch } from './symbolSettingsSearch';
export {
  resolveQuoteManagerApiSymbolCode,
  resolveQuoteManagerStorageCode,
  resolveQuoteManagerStorageSource,
} from './symbolSettingsQuoteManager';

export function formatContinuousBackfillSummaryMessage(summary: {
  segmentsSucceeded?: number;
  segmentsRequested?: number;
  stitchedBarCount?: number | null;
  totalRowsWritten?: number;
  segments?: Array<{ instrumentId?: string | null; session?: string | null; succeeded?: boolean }>;
}): string {
  const ok = summary.segmentsSucceeded ?? 0;
  const total = summary.segmentsRequested ?? 0;
  const stitched = summary.stitchedBarCount ?? summary.totalRowsWritten ?? 0;
  const segs = summary.segments ?? [];
  const contractIds = new Set(
    segs.filter((s) => s.succeeded && s.instrumentId).map((s) => s.instrumentId as string),
  );
  const contracts = contractIds.size;
  const bySession = segs.reduce<Record<string, number>>((acc, row) => {
    const key = row.session ?? 'regular';
    if (row.succeeded) {
      acc[key] = (acc[key] ?? 0) + 1;
    }
    return acc;
  }, {});
  const sessionNote =
    Object.keys(bySession).length > 1
      ? `（日盤 ${bySession.regular ?? 0}、夜盤 ${bySession.afterhours ?? 0} 盤別區段成功）`
      : '';
  return `完成：${contracts} 個月份合約（${ok}/${total} 盤別區段）已回補，合成約 ${stitched} 根 K 線${sessionNote}`;
}

export const CONTINUOUS_BACKFILL_SESSION_OPTIONS = [
  { value: 'both', label: '全盤' },
  { value: 'regular', label: '日盤' },
  { value: 'afterhours', label: '夜盤' },
] as const;

export type SessionDto = {
  openDay: string;
  openTime: string;
  closeDay: string;
  closeTime: string;
  sessionEnd: boolean;
  label?: string | null;
};

export type ContinuousDto = {
  rootSymbol?: string | null;
  contractMonths?: number[] | null;
  contractCodePrefix?: string | null;
  rolloverRuleType?: string | null;
  nthWeekday?: { nth: number; weekday: string; tradingDayOffset: number } | null;
  daysBeforeExpiry?: { tradingDaysBeforeExpiry: number; useCalendarDays: boolean } | null;
  fixedDayOfMonth?: { dayOfMonth: number; tradingDayOffset: number } | null;
  rolloverTime?: string | null;
  backAdjustmentMode?: string | null;
  rolloverMode?: string | null;
  contractRankNearest?: number;
  contractMonthLetters?: string[] | null;
  tradingDaysPriorToExpiration?: number;
  offsetMonthsPrior?: number;
  daysOfHigher?: number;
  eventMetric?: string | null;
};

export type SymbolDto = {
  symbol?: string | null;
  displayName?: string | null;
  description?: string | null;
  assetClass?: string | null;
  exchange?: string | null;
  priceScaleDenominator?: number;
  minMovement?: number;
  tickSize?: number;
  bigPointValue?: number;
  currency?: string | null;
  sessionTimeZone?: string | null;
  sessions?: SessionDto[] | null;
  isContinuous?: boolean;
  continuousConfig?: ContinuousDto | null;
  isBuiltIn?: boolean;
  activeContract?: ActiveContractDto | null;
  storageSourceId?: string | null;
  symbolRoot?: string | null;
  executionSymbol?: string | null;
  symbolDictionaryInherited?: boolean;
  customFuturesSymbolCode?: string | null;
  customFuturesStitchWarnings?: string[] | null;
  sourceMapping?: SourceMappingDto | null;
};

export type ActiveContractDto = {
  continuousSymbol?: string;
  rootSymbol?: string;
  canonicalContractId?: string;
  brokerMarketDataSymbol?: string | null;
  expiryYyyyMm?: string;
  lastTradingDay?: string;
  rolloverTradingDay?: string;
  rolloverTime?: string;
  nextExpiryYyyyMm?: string | null;
  effectiveFrom?: string;
  outrightInstrumentId?: string;
};

export type RolloverScheduleEntryDto = {
  rolloverTradingDay: string;
  rolloverTime: string;
  fromExpiryYyyyMm: string;
  toExpiryYyyyMm: string;
  toCanonicalContractId: string;
  toBrokerMarketDataSymbol?: string | null;
};

type SymbolListResponse = { symbols: SymbolDto[] };

export type BrokerCatalogStatus = {
  supported?: boolean;
  connected?: boolean;
  source?: string | null;
};

/** Max API search hits rendered in the 商品設定 dropdown (list scrolls). */
export const SYMBOL_API_SEARCH_DISPLAY_LIMIT = 50;

export function sliceApiSearchMatchesForDisplay(matches: SymbolSearchMatch[]): SymbolSearchMatch[] {
  return matches.slice(0, SYMBOL_API_SEARCH_DISPLAY_LIMIT);
}

export type BrokerSpecPatch = {
  displayName?: string | null;
  description?: string | null;
  assetClass?: string | null;
  exchange?: string | null;
  priceScaleDenominator?: number | null;
  minMovement?: number | null;
  bigPointValue?: number | null;
  currency?: string | null;
  settlementOrExpiry?: string | null;
};

export type BrokerSpecResponse = {
  supported?: boolean;
  found?: boolean;
  source?: string | null;
  resolvedSymbol?: string | null;
  requestedSymbol?: string | null;
  omitDisplayName?: boolean;
  spec?: BrokerSpecPatch | null;
};

type SymbolSearchResponse = {
  supported?: boolean;
  connected?: boolean;
  source?: string | null;
  searchSource?: string | null;
  brokerDisconnectedHint?: string | null;
  matches?: SymbolSearchMatch[];
};

export function shouldShowBrokerAutofillButton(status: BrokerCatalogStatus | null | undefined): boolean {
  return status?.supported === true;
}

export function formatBrokerSpecProvenance(source: string | null | undefined, resolvedSymbol: string | null | undefined): string {
  const src = source?.trim() || '券商';
  if (resolvedSymbol?.trim()) {
    return `${src} · ${resolvedSymbol.trim()}`;
  }
  return src;
}

export function mergeBrokerSpecIntoDraft(
  draft: SymbolDto,
  spec: BrokerSpecPatch | null | undefined,
  options: { preserveExisting?: boolean; preserveDisplayName?: boolean } = {},
): SymbolDto {
  if (!spec) {
    return { ...draft };
  }
  const preserve = options.preserveExisting ?? false;
  const preserveDisplayName = options.preserveDisplayName ?? false;
  const pickStr = (current: string | null | undefined, incoming: string | null | undefined) => {
    if (preserve && (current?.trim()?.length ?? 0) > 0) {
      return current;
    }
    return incoming ?? current;
  };
  const pickNum = (current: number | undefined, incoming: number | null | undefined) => {
    if (preserve && current !== undefined && Number.isFinite(current) && current > 0) {
      return current;
    }
    return incoming ?? current;
  };
  return {
    ...draft,
    displayName: preserveDisplayName
      ? draft.displayName
      : pickStr(draft.displayName, spec.displayName ?? undefined),
    description: pickStr(draft.description, spec.description),
    assetClass: pickStr(draft.assetClass, spec.assetClass),
    exchange: pickStr(draft.exchange, spec.exchange),
    priceScaleDenominator: pickNum(draft.priceScaleDenominator, spec.priceScaleDenominator ?? undefined),
    minMovement: pickNum(draft.minMovement, spec.minMovement ?? undefined),
    bigPointValue: pickNum(draft.bigPointValue, spec.bigPointValue ?? undefined),
    currency: pickStr(draft.currency, spec.currency),
  };
}

type PreviewRolloverResponse = {
  activeContract: ActiveContractDto;
  upcomingRollovers: RolloverScheduleEntryDto[];
};

type QmOverlay = null | 'edit' | 'dictionary' | 'import-list' | 'session-templates' | 'taifex' | 'data-sources';

const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'] as const;

const SESSION_TEMPLATES: { id: string; label: string; sessions: SessionDto[] }[] = [
  {
    id: 'taifex-day-night',
    label: '台期日＋夜盤',
    sessions: [
      { openDay: 'Monday', openTime: '08:45', closeDay: 'Monday', closeTime: '13:45', sessionEnd: true, label: '日盤' },
      { openDay: 'Monday', openTime: '15:00', closeDay: 'Tuesday', closeTime: '05:00', sessionEnd: false, label: '夜盤' },
    ],
  },
  {
    id: 'taifex-day-only',
    label: '台期日盤',
    sessions: [
      { openDay: 'Monday', openTime: '08:45', closeDay: 'Monday', closeTime: '13:45', sessionEnd: true, label: '日盤' },
    ],
  },
  {
    id: 'twse-cash',
    label: '台股現股',
    sessions: [
      { openDay: 'Monday', openTime: '09:00', closeDay: 'Monday', closeTime: '13:30', sessionEnd: true, label: '現股' },
    ],
  },
  {
    id: 'cme-es',
    label: 'CME ES',
    sessions: [
      { openDay: 'Sunday', openTime: '17:00', closeDay: 'Monday', closeTime: '16:00', sessionEnd: true, label: 'CME' },
    ],
  },
];

const CONTINUOUS_PRESETS: { id: string; label: string; apply: (base: ContinuousDto | null) => ContinuousDto }[] = [
  {
    id: 'taifex-tx',
    label: '台指連續 (TX)',
    apply: () => ({
      rootSymbol: 'TX',
      contractMonths: [3, 6, 9, 12],
      contractMonthLetters: ['H', 'M', 'U', 'Z'],
      contractCodePrefix: 'TXF',
      rolloverRuleType: 'NthWeekdayOfMonth',
      rolloverMode: 'Legacy',
      contractRankNearest: 1,
      nthWeekday: { nth: 3, weekday: 'Wednesday', tradingDayOffset: -1 },
      rolloverTime: '13:30',
      backAdjustmentMode: 'None',
    }),
  },
  {
    id: 'cme-es',
    label: 'ES 季月',
    apply: () => ({
      rootSymbol: 'ES',
      contractMonths: [3, 6, 9, 12],
      rolloverRuleType: 'DaysBeforeExpiry',
      rolloverMode: 'Legacy',
      contractRankNearest: 1,
      contractMonthLetters: ['H', 'M', 'U', 'Z'],
      daysBeforeExpiry: { tradingDaysBeforeExpiry: 8, useCalendarDays: false },
      rolloverTime: '16:00',
      backAdjustmentMode: 'None',
    }),
  },
];

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function escapeAttr(value: string): string {
  return escapeHtml(value);
}

function defaultSymbolDraft(): SymbolDto {
  return {
    symbol: '',
    displayName: '',
    description: '',
    assetClass: 'Futures',
    exchange: 'TAIFEX',
    priceScaleDenominator: 1,
    minMovement: 1,
    bigPointValue: 200,
    currency: 'TWD',
    sessionTimeZone: 'Asia/Taipei',
    sessions: [...SESSION_TEMPLATES[0].sessions],
    isContinuous: false,
    continuousConfig: null,
    isBuiltIn: false,
    storageSourceId: 'custom',
    symbolRoot: '',
    executionSymbol: '',
  };
}

function cloneSymbol(dto: SymbolDto): SymbolDto {
  return JSON.parse(JSON.stringify(dto)) as SymbolDto;
}

export async function renderSymbolSettingsPage(root: HTMLElement): Promise<void> {
  root.replaceChildren();
  root.className = 'owl-page owl-symbol-settings-host owl-qm-host';
  root.innerHTML = `<div class="owl-qm"><div class="owl-muted">載入商品設定…</div></div>`;

  const shell = root.querySelector('.owl-qm');
  if (!shell) return;

  const eventLog = createEventLog();
  let symbols: SymbolDto[] = [];
  let selectedKey = '';
  let draft: SymbolDto = defaultSymbolDraft();
  let isNew = false;
  let overlay: QmOverlay = null;
  let editTab: QmEditTab = 'settings';
  let qmSourceFilter: StorageSourceFilter = '';
  let qmCategoryFilter: QmCategoryFilter = '';
  let qmFindQuery = '';
  let qmFindColumn: QmFindColumn = 'all';
  let qmSortKey: QmSortKey = 'symbol';
  let qmSortDir: 'asc' | 'desc' = 'asc';
  let qmExpandedSources: string[] = ['fubon', 'taifex', 'custom'];
  let logCollapsed = false;
  let dropdownCleanup: (() => void) | null = null;
  const slotCache: Record<string, string> = {};
  let brokerCatalog: BrokerCatalogStatus = { supported: false, connected: false };
  let brokerSpecNote = '';
  let apiSearchQuery = '';
  let apiSearchSource: SymbolSearchSource = 'all';
  let apiSearchResults: SymbolSearchMatch[] = [];
  let apiSearchHint = '';
  let apiSearchTimer: ReturnType<typeof setTimeout> | undefined;
  let sourceMappingDraft: SourceMappingDto = emptySourceMappingDraft();
  let dictionaryEntries: SymbolDictionaryEntryDto[] = [];
  let dictionarySelectedRoot = '';
  let dictionaryDraft: SymbolDictionaryEntryDto = { symbolRoot: '', sessions: [] };
  let dictionaryIsNew = false;
  let dictionaryStatus = '';
  let dictionaryStatusOk = true;

  const reloadList = async (): Promise<void> => {
    const payload = await getJson<SymbolListResponse>('/api/symbols');
    symbols = payload.symbols ?? [];
    if (!selectedKey && symbols.length > 0) {
      selectedKey = symbols[0].symbol ?? '';
    }
    if (selectedKey && !symbols.some((s) => s.symbol === selectedKey) && !isNew) {
      selectedKey = symbols[0]?.symbol ?? '';
    }
  };

  const loadDictionary = async (): Promise<void> => {
    try {
      dictionaryEntries = await fetchSymbolDictionary();
      if (!dictionaryIsNew && dictionarySelectedRoot) {
        const hit = dictionaryEntries.find((e) => (e.symbolRoot ?? '') === dictionarySelectedRoot);
        if (hit) {
          dictionaryDraft = { ...hit };
        } else if (dictionaryEntries.length > 0) {
          dictionarySelectedRoot = dictionaryEntries[0].symbolRoot ?? '';
          dictionaryDraft = { ...dictionaryEntries[0] };
          dictionaryIsNew = false;
        }
      } else if (!dictionaryIsNew && dictionaryEntries.length > 0 && !dictionarySelectedRoot) {
        dictionarySelectedRoot = dictionaryEntries[0].symbolRoot ?? '';
        dictionaryDraft = { ...dictionaryEntries[0] };
      }
    } catch (err) {
      dictionaryEntries = [];
      dictionaryStatus = String(err);
      dictionaryStatusOk = false;
    }
  };

  const loadSelected = async (): Promise<void> => {
    if (isNew) {
      return;
    }
    if (!selectedKey) {
      draft = defaultSymbolDraft();
      return;
    }
    draft = await getJson<SymbolDto>(`/api/symbols/${encodeURIComponent(selectedKey)}`);
    sourceMappingDraft = normalizeSourceMapping(draft.sourceMapping);
    try {
      const mappingPayload = await fetchSourceMapping(selectedKey);
      sourceMappingDraft = normalizeSourceMapping(mappingPayload.mapping);
    } catch {
      sourceMappingDraft = normalizeSourceMapping(draft.sourceMapping);
    }
  };

  const loadBrokerCatalogStatus = async (): Promise<void> => {
    try {
      brokerCatalog = await getJson<BrokerCatalogStatus>('/api/symbols/broker-catalog/status');
    } catch {
      brokerCatalog = { supported: false, connected: false };
    }
  };

  const fetchBrokerSpec = async (symbol: string, exchange?: string | null): Promise<BrokerSpecResponse> => {
    const params = new URLSearchParams({ symbol });
    if (exchange?.trim()) {
      params.set('exchange', exchange.trim());
    }
    return getJson<BrokerSpecResponse>(`/api/symbols/broker-spec?${params.toString()}`);
  };

  const applyBrokerSpec = async (
    symbol: string,
    exchange: string | null | undefined,
    opts: { preserveExisting?: boolean; announce?: boolean } = {},
  ): Promise<void> => {
    const msg = document.getElementById('sym-msg');
    try {
      const result = await fetchBrokerSpec(symbol, exchange);
      if (!result.supported) {
        return;
      }
      if (!result.found || !result.spec) {
        if (opts.announce) {
          setMessage(msg, '券商端查無此商品規格', false);
        }
        return;
      }
      const preserveDisplayName = result.omitDisplayName === true || draft.isContinuous === true;
      draft = mergeBrokerSpecIntoDraft(draft, result.spec, {
        preserveExisting: opts.preserveExisting,
        preserveDisplayName,
      });
      brokerSpecNote = formatBrokerSpecProvenance(result.source, result.resolvedSymbol);
      if (opts.announce) {
        setMessage(msg, `已從 ${brokerSpecNote} 帶入規格`, true);
      }
      paint();
    } catch (err) {
      if (opts.announce) {
        setMessage(msg, String(err), false);
      }
    }
  };

  const runApiSymbolSearch = async (query: string): Promise<void> => {
    const host = document.getElementById('sym-api-search-results');
    if (!query.trim()) {
      apiSearchResults = [];
      host?.replaceChildren();
      return;
    }
    try {
      const qs = buildSymbolSearchQueryParams(query, apiSearchSource);
      const payload = await getJson<SymbolSearchResponse>(`/api/symbols/search?${qs}`);
      apiSearchHint = payload.brokerDisconnectedHint?.trim() ?? '';
      apiSearchResults = payload.matches ?? [];
      brokerCatalog = {
        supported: payload.supported ?? brokerCatalog.supported,
        connected: payload.connected ?? brokerCatalog.connected,
        source: payload.source ?? brokerCatalog.source,
      };
    } catch {
      apiSearchResults = [];
    }
    if (!host) return;
    if (apiSearchResults.length === 0) {
      const hint = apiSearchHint ? `<span class="owl-muted">${escapeHtml(apiSearchHint)}</span>` : '無符合項目';
      host.innerHTML = `<li class="owl-muted">${hint}</li>`;
      return;
    }
    host.innerHTML = sliceApiSearchMatchesForDisplay(apiSearchResults)
      .map((row) => {
        const code = row.symbol ?? '';
        const sub = formatSymbolSearchHitSecondary(row);
        const mapBadges = mappedSourceBadgeLabels(row)
          .map((label) => `<span class="owl-symbol-settings__badge owl-symbol-settings__badge--map">${escapeHtml(label)}</span>`)
          .join(' ');
        return `<li><button type="button" class="owl-symbol-settings__search-hit" data-search-sym="${escapeAttr(code)}">${escapeHtml(code)} ${mapBadges}<span class="owl-symbol-settings__item-sub">${escapeHtml(sub)}</span></button></li>`;
      })
      .join('');
    host.querySelectorAll<HTMLButtonElement>('[data-search-sym]').forEach((btn) => {
      btn.addEventListener('click', () => void onApiSearchPick(btn.dataset.searchSym ?? ''));
    });
  };

  const onApiSearchPick = async (symbol: string): Promise<void> => {
    const key = symbol.trim().toUpperCase();
    if (!key) return;
    const hit = apiSearchResults.find((m) => (m.symbol ?? '').toUpperCase() === key);
    apiSearchQuery = '';
    apiSearchResults = [];
    const existing = symbols.find((s) => (s.symbol ?? '').toUpperCase() === key);
    if (existing?.symbol) {
      selectedKey = existing.symbol;
      isNew = false;
      await loadSelected();
      const preserve = true;
      await applyBrokerSpec(key, draft.exchange, { preserveExisting: preserve, announce: false });
      paint();
      return;
    }
    isNew = true;
    selectedKey = '';
    draft = defaultSymbolDraft();
    draft.symbol = key;
    if (hit?.exchange) {
      draft.exchange = hit.exchange;
    }
    if (hit?.name) {
      draft.displayName = hit.name;
    }
    if (hit?.assetClass) {
      draft.assetClass = hit.assetClass.charAt(0).toUpperCase() + hit.assetClass.slice(1);
    }
    activeTab = 'spec';
    await applyBrokerSpec(key, draft.exchange, { preserveExisting: false, announce: false });
    paint();
  };

  const pushLog = (text: string, ok = true): void => {
    eventLog.push(text, ok);
    const body = document.getElementById('qm-log-body');
    if (body) {
      body.innerHTML = eventLog.renderHtml();
    }
  };

  const setMessage = (el: HTMLElement | null, text: string, ok: boolean): void => {
    if (!el) return;
    el.textContent = text;
    el.className = ok ? 'owl-ok' : 'owl-error';
    if (text.trim()) {
      pushLog(text, ok);
    }
  };

  const selectedListRow = (): SymbolDto | undefined =>
    symbols.find((s) => (s.symbol ?? '') === selectedKey);

  const openEdit = async (sym?: string, tab: QmEditTab = 'settings'): Promise<void> => {
    if (sym) {
      selectedKey = sym;
      isNew = false;
    }
    overlay = 'edit';
    editTab = tab;
    await loadSelected();
    paint();
  };

  const closeOverlay = (): void => {
    overlay = null;
    paint();
  };

  const hydrateSlotSummaries = async (rows: SymbolDto[]): Promise<void> => {
    await Promise.all(
      rows.map(async (s) => {
        const key = s.symbol ?? '';
        if (!key) return;
        const { source, symbol } = slotQueryForSymbol(s);
        const cacheKey = slotCacheKey(source, symbol);
        if (slotCache[cacheKey] !== undefined) {
          return;
        }
        try {
          slotCache[cacheKey] = await fetchSlotSummary(source, symbol);
        } catch {
          slotCache[cacheKey] = '—';
        }
        const cell = document.querySelector<HTMLElement>(`[data-slot-range="${key}"]`);
        if (cell) {
          cell.textContent = slotCache[cacheKey];
        }
      }),
    );
  };

  const collectFromDom = (): SymbolDto => {
    const q = (id: string) => (document.getElementById(id) as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement | null)?.value ?? '';
    const check = (id: string) => (document.getElementById(id) as HTMLInputElement | null)?.checked === true;
    const sessions = readSessionsTable();
    const monthsRaw = q('sym-cont-months').trim();
    const contractMonths = monthsRaw
      ? monthsRaw.split(/[,\s]+/).map((p) => Number(p.trim())).filter((n) => Number.isFinite(n) && n >= 1 && n <= 12)
      : [];
    const ruleType = q('sym-roll-type');
    const cfRoot =
      q('sym-cf-symbol-root').trim().toUpperCase() ||
      q('sym-symbol-root').trim().toUpperCase() ||
      q('sym-cont-root').trim().toUpperCase() ||
      null;
    const continuousConfig: ContinuousDto | null = check('sym-is-continuous')
      ? {
          rootSymbol: cfRoot,
          contractMonths: contractMonths.length > 0 ? contractMonths : null,
          contractCodePrefix: q('sym-cont-prefix') || null,
          rolloverRuleType: ruleType || null,
          nthWeekday:
            ruleType === 'NthWeekdayOfMonth'
              ? {
                  nth: Number(q('sym-nth-n')) || 3,
                  weekday: q('sym-nth-weekday') || 'Wednesday',
                  tradingDayOffset: Number(q('sym-nth-offset')) || 0,
                }
              : null,
          daysBeforeExpiry:
            ruleType === 'DaysBeforeExpiry'
              ? {
                  tradingDaysBeforeExpiry: Number(q('sym-days-before')) || 1,
                  useCalendarDays: check('sym-days-calendar'),
                }
              : null,
          fixedDayOfMonth:
            ruleType === 'FixedDayOfMonth'
              ? {
                  dayOfMonth: Number(q('sym-fixed-dom')) || 1,
                  tradingDayOffset: Number(q('sym-fixed-offset')) || 0,
                }
              : null,
          rolloverTime: q('sym-roll-time') || '13:30',
          backAdjustmentMode: q('sym-cf-back-adj') || 'None',
          rolloverMode: q('sym-cf-rollover-mode') || 'Legacy',
          contractRankNearest: clampInt(Number(q('sym-cf-rank')) || 1, 1, 99),
          contractMonthLetters: readContractMonthLettersFromDom(),
          tradingDaysPriorToExpiration: clampInt(Number(q('sym-cf-trading-days')) || 0, 0, 99),
          offsetMonthsPrior: clampInt(Number(q('sym-cf-offset-months')) || 0, 0, 9),
          daysOfHigher: clampInt(Number(q('sym-cf-days-higher')) || 1, 1, 9),
          eventMetric: q('sym-cf-event-metric') || 'Volume',
        }
      : null;

  const body: SymbolDto = {
      symbol: q('sym-code').trim().toUpperCase() || null,
      displayName: q('sym-display') || null,
      description: q('sym-desc') || null,
      assetClass: q('sym-asset') || 'Futures',
      exchange: q('sym-exchange').trim().toUpperCase() || null,
      priceScaleDenominator: Number(q('sym-psd')) || 1,
      minMovement: Number(q('sym-minmov')) || 1,
      bigPointValue: Number(q('sym-bpv')) || 0,
      currency: q('sym-currency').trim().toUpperCase() || 'TWD',
      sessionTimeZone: q('sym-tz') || 'Asia/Taipei',
      sessions,
      isContinuous: check('sym-is-continuous'),
      continuousConfig,
      isBuiltIn: draft.isBuiltIn,
      storageSourceId:
        q('sym-cf-storage-source').trim().toLowerCase() ||
        q('sym-storage-source').trim().toLowerCase() ||
        'custom',
      symbolRoot: cfRoot,
      executionSymbol: q('sym-execution-symbol').trim().toUpperCase() || null,
    };
    return body;
  };

  function buildEditPanelsHtml(
    readOnly: boolean,
    symCode: string,
    storageSourceValue: string,
    symbolRootValue: string,
    executionValue: string,
    legacyMappingHtml: string,
    qmSource: { label: string },
    qmCode: string,
    defaultApiCode: string,
    showDataActions: boolean,
    cont: ContinuousDto,
    ruleType: string,
    monthsStr: string,
  ): string {
    const hide = (tab: QmEditTab) => (editTab === tab ? '' : ' owl-hidden');
    return `
          <section class="owl-symbol-settings__panel${hide('settings')}" data-panel="settings">
            <div class="owl-card">
              <h2>QuoteManager 來源</h2>
              <div class="owl-grid">
                <label class="owl-field"><span>來源類型</span>
                  <select id="sym-storage-source" ${readOnly ? 'disabled' : ''}>
                    ${STORAGE_SOURCE_EDIT_OPTIONS.map(
                      (o) =>
                        `<option value="${o.value}" ${storageSourceValue === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
                    ).join('')}
                  </select>
                </label>
                <label class="owl-field"><span>Symbol Root</span><input id="sym-symbol-root" type="text" value="${escapeAttr(symbolRootValue)}" placeholder="TX, ES…" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>下單代碼 executionSymbol</span><input id="sym-execution-symbol" type="text" value="${escapeAttr(executionValue)}" ${readOnly ? 'readonly' : ''} /></label>
              </div>
              ${draft.symbolDictionaryInherited ? '<p class="owl-muted">部分規格由 Symbol Dictionary 繼承。</p>' : ''}
              ${legacyMappingHtml}
            </div>
            <div class="owl-card">
              <h2>商品規格</h2>
              ${
                shouldShowBrokerAutofillButton(brokerCatalog) && !readOnly
                  ? `<div class="owl-actions">
                <button type="button" class="oac-btn" id="sym-btn-broker-spec">從券商 API 帶入規格</button>
                ${brokerSpecNote ? `<span class="owl-muted">來源：${escapeHtml(brokerSpecNote)}</span>` : ''}
              </div>`
                  : ''
              }
              <div class="owl-grid">
                <label class="owl-field"><span>商品代碼</span><input id="sym-code" class="owl-symbol-code-input" type="text" value="${escapeAttr(symCode)}" ${readOnly || (!isNew && Boolean(symCode)) ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>顯示名稱</span><input id="sym-display" type="text" value="${escapeAttr(draft.displayName ?? '')}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>交易所</span><input id="sym-exchange" type="text" value="${escapeAttr(draft.exchange ?? '')}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>資產類別</span>
                  <select id="sym-asset" ${readOnly ? 'disabled' : ''}>
                    ${['Futures', 'Stock', 'Option'].map((a) => `<option value="${a}" ${(draft.assetClass ?? 'Futures') === a ? 'selected' : ''}>${a}</option>`).join('')}
                  </select>
                </label>
                <label class="owl-field"><span>價格分母</span><input id="sym-psd" type="number" min="1" value="${draft.priceScaleDenominator ?? 1}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>最小跳動</span><input id="sym-minmov" type="number" min="1" value="${draft.minMovement ?? 1}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>單點價值</span><input id="sym-bpv" type="number" step="any" value="${draft.bigPointValue ?? 0}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>幣別</span><input id="sym-currency" type="text" value="${escapeAttr(draft.currency ?? 'TWD')}" ${readOnly ? 'readonly' : ''} /></label>
                <label class="owl-field"><span>時區</span><input id="sym-tz" type="text" value="${escapeAttr(draft.sessionTimeZone ?? 'Asia/Taipei')}" ${readOnly ? 'readonly' : ''} /></label>
              </div>
              <label class="owl-field"><span>說明</span><textarea id="sym-desc" rows="3" ${readOnly ? 'readonly' : ''}>${escapeHtml(draft.description ?? '')}</textarea></label>
              ${draft.tickSize !== undefined ? `<div class="owl-muted">Tick size：${draft.tickSize}</div>` : ''}
              ${draft.activeContract ? renderActiveContractBanner(draft.activeContract) : ''}
            </div>
            ${
              showDataActions
                ? `<div class="owl-card owl-symbol-settings__data-actions">
              <p class="owl-muted">儲存代碼 <code>${escapeHtml(qmCode)}</code> · ${escapeHtml(qmSource.label)}</p>
              <label class="owl-field"><span>匯入檔案路徑</span><input id="sym-manual-import-path" type="text" placeholder="/path/to/bars.csv" /></label>
              <label class="owl-field"><span>API 回補代碼</span><input id="sym-api-symbol-code" type="text" value="${escapeAttr(defaultApiCode)}" /></label>
              <div class="owl-actions">
                <button type="button" class="oac-btn" id="sym-btn-manual-import">手動匯入</button>
                <button type="button" class="oac-btn" id="sym-btn-api-backfill">API 回補</button>
              </div>
            </div>`
                : ''
            }
          </section>
          <section class="owl-symbol-settings__panel${hide('sessions')}" data-panel="sessions">
            <div class="owl-card">
              <h2>交易時段</h2>
              <div class="owl-actions">
                <label class="owl-field"><span>套用範本</span>
                  <select id="sym-session-template" ${readOnly ? 'disabled' : ''}>
                    <option value="">— 選擇 —</option>
                    ${SESSION_TEMPLATES.map((t) => `<option value="${t.id}">${escapeHtml(t.label)}</option>`).join('')}
                  </select>
                </label>
                <button type="button" class="oac-btn" id="sym-session-apply" ${readOnly ? 'disabled' : ''}>套用</button>
                <button type="button" class="oac-btn" id="sym-session-add" ${readOnly ? 'disabled' : ''}>新增</button>
              </div>
              <div id="sym-sessions-host">${renderSessionsTable(draft.sessions ?? [], readOnly)}</div>
            </div>
          </section>
          <section class="owl-symbol-settings__panel${hide('custom-futures')}" data-panel="custom-futures">
            ${renderCustomFuturesSection({
              draft: { ...draft, storageSourceId: storageSourceValue, symbolRoot: symbolRootValue || cont.rootSymbol || '' },
              readOnly,
              storageSourceLabel: qmSource.label,
              encodedFromApi: draft.customFuturesSymbolCode,
              stitchWarnings: draft.customFuturesStitchWarnings,
              legacyRolloverHtml: renderLegacyRolloverFields(cont, ruleType, monthsStr, readOnly),
              downloadActionsHtml: renderContinuousDownloadActions(readOnly),
            })}
          </section>`;
  }

  const paint = (): void => {
    const readOnly = !isNew && draft.isBuiltIn === true;
    const symCode = draft.symbol ?? '';
    const cont = draft.continuousConfig ?? {};
    const ruleType = cont.rolloverRuleType ?? 'DaysBeforeExpiry';
    const monthsStr = (cont.contractMonths ?? []).join(', ');
    const qmSource = resolveQuoteManagerStorageSource(draft, sourceMappingDraft);
    const qmCode = symCode ? resolveQuoteManagerStorageCode(draft, sourceMappingDraft) : '';
    const defaultApiCode = symCode ? resolveQuoteManagerApiSymbolCode(draft, sourceMappingDraft) : '';
    const storageSourceValue = resolveEffectiveStorageSourceId(draft, sourceMappingDraft).toLowerCase();
    const symbolRootValue = draft.symbolRoot ?? '';
    const executionValue = draft.executionSymbol ?? '';
    const legacyMappingHtml = renderLegacyMappingReadOnly(sourceMappingDraft);
    const showDataActions = Boolean(symCode) && !isNew;

    const sorted = filterAndSortQmRows(symbols, {
      sourceFilter: qmSourceFilter,
      categoryFilter: qmCategoryFilter,
      findQuery: qmFindQuery,
      findColumn: qmFindColumn,
      sortKey: qmSortKey,
      sortDir: qmSortDir,
    });
    const tableRows = sorted.map((s) => {
      const slot = slotQueryForSymbol(s);
      const cacheKey = slotCacheKey(slot.source, slot.symbol);
      return { symbol: s, dataRange: slotCache[cacheKey] ?? '…' };
    });

    const editPanels = buildEditPanelsHtml(
      readOnly,
      symCode,
      storageSourceValue,
      symbolRootValue,
      executionValue,
      legacyMappingHtml,
      qmSource,
      qmCode,
      defaultApiCode,
      showDataActions,
      cont,
      ruleType,
      monthsStr,
    );

    let modalHtml = '';
    if (overlay === 'edit') {
      modalHtml = renderQmEditDialogShell({
        title: isNew
          ? draft.isContinuous
            ? '新增連續期貨'
            : '新增商品'
          : `編輯 ${symCode || selectedKey}`,
        editTab,
        bodyHtml: editPanels,
        readOnly,
      });
    } else if (overlay === 'dictionary') {
      modalHtml = renderQmSimpleModal(
        'Symbol Dictionary（根代碼字典）',
        renderDictionaryPanel({
          entries: dictionaryEntries,
          selectedRoot: dictionarySelectedRoot,
          draft: dictionaryDraft,
          isNew: dictionaryIsNew,
          statusMessage: dictionaryStatus,
          statusOk: dictionaryStatusOk,
        }),
      );
    } else if (overlay === 'import-list') {
      modalHtml = renderQmSimpleModal('批次匯入商品清單 (CSV)', renderSymbolListImportPanel());
    } else if (overlay === 'taifex') {
      modalHtml = renderQmSimpleModal(
        '期交所 RPT',
        `<div class="owl-card">
          <div class="owl-grid">
            <label class="owl-field"><span>商品篩選</span><select id="sym-taifex-product"><option value="">全部</option>${['TX', 'MTX', 'TMF', 'TE', 'TF'].map((p) => `<option value="${p}">${p}</option>`).join('')}</select></label>
            <label class="owl-check"><input id="sym-taifex-redownload" type="checkbox" /> 重新下載</label>
            <label class="owl-field"><span>本機資料夾</span><input id="sym-taifex-local-folder" type="text" /></label>
          </div>
          <button type="button" class="oac-btn" id="sym-btn-taifex-download">下載並匯入</button>
        </div>`,
      );
    } else if (overlay === 'data-sources') {
      modalHtml = renderQmSimpleModal('Data Sources（資料來源狀態）', `<pre id="qm-data-sources-body" class="owl-qm__pre">載入中…</pre>`);
    } else if (overlay === 'session-templates') {
      modalHtml = renderQmSimpleModal(
        'Session Templates（交易時段範本）',
        `<div id="qm-session-templates-host" class="owl-muted">載入中…</div>
         <label class="owl-field"><span>範本 JSON (PUT)</span><textarea id="qm-session-template-json" rows="6"></textarea></label>
         <label class="owl-field"><span>範本 ID</span><input id="qm-session-template-id" type="text" /></label>
         <button type="button" class="oac-btn" id="qm-session-template-save">儲存範本</button>`,
      );
    }

    const hasSelection = Boolean(selectedKey);
    const navCounts = computeQmNavCounts(symbols);
    shell!.innerHTML = `
      ${renderQmToolbar(hasSelection)}
      ${renderQmWorkspace({
        rows: tableRows,
        selectedSymbol: selectedKey,
        sortKey: qmSortKey,
        sortDir: qmSortDir,
        nav: {
          counts: navCounts,
          sourceFilter: qmSourceFilter,
          categoryFilter: qmCategoryFilter,
          expandedSources: qmExpandedSources,
        },
        find: {
          findQuery: qmFindQuery,
          findColumn: qmFindColumn,
          visibleCount: sorted.length,
          totalCount: symbols.length,
          sourceFilter: qmSourceFilter,
          categoryFilter: qmCategoryFilter,
        },
      })}
      ${renderQmEventLog(logCollapsed, eventLog.renderHtml())}
      ${modalHtml}`;

    bindUi();
    void hydrateSlotSummaries(sorted);
    if (overlay === 'data-sources') {
      void (async () => {
        try {
          const st = await fetchDataSourcesStatus();
          document.getElementById('qm-data-sources-body')!.textContent = JSON.stringify(st, null, 2);
        } catch (e) {
          document.getElementById('qm-data-sources-body')!.textContent = String(e);
        }
      })();
    }
    if (overlay === 'session-templates') {
      void (async () => {
        try {
          const payload = await getJson<{ templates?: Array<{ id?: string; label?: string }> }>('/api/session-templates');
          const list = (payload.templates ?? []).map((t) => `<li><code>${escapeHtml(t.id ?? '')}</code> ${escapeHtml(t.label ?? '')}</li>`).join('');
          document.getElementById('qm-session-templates-host')!.innerHTML = `<ul>${list || '<li>無範本</li>'}</ul>`;
        } catch (e) {
          document.getElementById('qm-session-templates-host')!.textContent = String(e);
        }
      })();
    }
  };

  function renderLegacyRolloverFields(
    cont: ContinuousDto,
    ruleType: string,
    monthsStr: string,
    readOnly: boolean,
  ): string {
    const ro = readOnly ? 'disabled' : '';
    const roText = readOnly ? 'readonly' : '';
    return `
      <div class="owl-actions">
        <label class="owl-field"><span>連續範本</span>
          <select id="sym-cont-preset" ${ro}>
            <option value="">— 選擇 —</option>
            ${CONTINUOUS_PRESETS.map((p) => `<option value="${p.id}">${escapeHtml(p.label)}</option>`).join('')}
          </select>
        </label>
        <button type="button" class="oac-btn" id="sym-cont-preset-apply" ${ro}>套用</button>
        <button type="button" class="oac-btn" id="sym-btn-preview" ${ro}>預覽換倉</button>
      </div>
      <div class="owl-grid">
        <label class="owl-field"><span>根商品 (rootSymbol)</span><input id="sym-cont-root" type="text" value="${escapeAttr(cont.rootSymbol ?? '')}" ${roText} /></label>
        <label class="owl-field"><span>券商代碼前綴</span><input id="sym-cont-prefix" type="text" value="${escapeAttr(cont.contractCodePrefix ?? '')}" ${roText} /></label>
        <label class="owl-field"><span>契約月份 (1–12)</span><input id="sym-cont-months" type="text" value="${escapeAttr(monthsStr)}" placeholder="3, 6, 9, 12" ${roText} /></label>
        <label class="owl-field"><span>換倉規則類型</span>
          <select id="sym-roll-type" ${ro}>
            ${[
              { v: 'NthWeekdayOfMonth', l: '每月第 N 個星期' },
              { v: 'DaysBeforeExpiry', l: '到期前交易日' },
              { v: 'FixedDayOfMonth', l: '每月固定日' },
            ]
              .map((o) => `<option value="${o.v}" ${ruleType === o.v ? 'selected' : ''}>${escapeHtml(o.l)}</option>`)
              .join('')}
          </select>
        </label>
        <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>第 N 個星期</span><input id="sym-nth-n" type="number" value="${cont.nthWeekday?.nth ?? 3}" ${roText} /></label>
        <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>星期幾</span>
          <select id="sym-nth-weekday" ${ro}>
            ${WEEKDAYS.map((w) => `<option value="${w}" ${(cont.nthWeekday?.weekday ?? 'Wednesday') === w ? 'selected' : ''}>${w}</option>`).join('')}
          </select>
        </label>
        <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>交易日偏移</span><input id="sym-nth-offset" type="number" value="${cont.nthWeekday?.tradingDayOffset ?? 0}" ${roText} /></label>
        <label class="owl-field sym-roll-days${ruleType === 'DaysBeforeExpiry' ? '' : ' owl-hidden'}"><span>到期前交易日</span><input id="sym-days-before" type="number" value="${cont.daysBeforeExpiry?.tradingDaysBeforeExpiry ?? 2}" ${roText} /></label>
        <label class="owl-check sym-roll-days${ruleType === 'DaysBeforeExpiry' ? '' : ' owl-hidden'}"><input id="sym-days-calendar" type="checkbox" ${cont.daysBeforeExpiry?.useCalendarDays ? 'checked' : ''} ${ro}/> 使用曆日</label>
        <label class="owl-field sym-roll-fixed${ruleType === 'FixedDayOfMonth' ? '' : ' owl-hidden'}"><span>每月幾號</span><input id="sym-fixed-dom" type="number" value="${cont.fixedDayOfMonth?.dayOfMonth ?? 1}" ${roText} /></label>
        <label class="owl-field sym-roll-fixed${ruleType === 'FixedDayOfMonth' ? '' : ' owl-hidden'}"><span>交易日偏移</span><input id="sym-fixed-offset" type="number" value="${cont.fixedDayOfMonth?.tradingDayOffset ?? 0}" ${roText} /></label>
        <label class="owl-field"><span>換倉時間</span><input id="sym-roll-time" type="time" value="${escapeAttr((cont.rolloverTime ?? '13:30').slice(0, 5))}" ${roText} /></label>
      </div>`;
  }

  function renderContinuousDownloadActions(readOnly: boolean): string {
    const ro = readOnly ? 'disabled' : '';
    return `
      <div class="owl-card owl-symbol-settings__data-actions owl-cf-download">
        <h3 class="owl-cf-sub">下載並合成連續月</h3>
        <div class="owl-actions">
          <button type="button" class="oac-btn" id="sym-btn-download-cont" ${ro || !draft.isContinuous ? 'disabled' : ''}>下載各月合約並合成</button>
        </div>
        <div id="sym-download-cont-fields" class="owl-grid">
          <label class="owl-field"><span>回補起日</span><input id="sym-dl-from" type="date" ${readOnly ? 'readonly' : ''} /></label>
          <label class="owl-field"><span>回補迄日</span><input id="sym-dl-to" type="date" ${readOnly ? 'readonly' : ''} /></label>
          <label class="owl-field"><span>盤別</span>
            <select id="sym-dl-session" ${ro}>
              ${CONTINUOUS_BACKFILL_SESSION_OPTIONS.map((o) => `<option value="${o.value}">${escapeHtml(o.label)}</option>`).join('')}
            </select>
          </label>
          <label class="owl-field"><span>K 線</span>
            <select id="sym-dl-kind" ${ro}>
              <option value="1m">1 分</option>
              <option value="1d">日線</option>
            </select>
          </label>
        </div>
      </div>`;
  }

  function renderActiveContractBanner(active: ActiveContractDto): string {
    const id = active.outrightInstrumentId ?? active.canonicalContractId ?? '';
    return `<div class="owl-continuous-inline">目前有效契約：<strong>${escapeHtml(id)}</strong> · 月份 ${escapeHtml(active.expiryYyyyMm ?? '')}</div>`;
  }

  function renderSessionsTable(sessions: SessionDto[], readOnly: boolean): string {
    if (sessions.length === 0) {
      return '<div class="owl-muted">尚無時段，請套用範本或新增。</div>';
    }
    const ro = readOnly ? 'disabled' : '';
    const rows = sessions
      .map(
        (s, i) => `
      <tr data-sess-idx="${i}">
        <td><input type="text" data-sess="label" value="${escapeAttr(s.label ?? '')}" ${ro}/></td>
        <td>
          <select data-sess="openDay" ${ro}>${WEEKDAYS.map((d) => `<option value="${d}" ${s.openDay === d ? 'selected' : ''}>${d}</option>`).join('')}</select>
        </td>
        <td><input type="time" data-sess="openTime" value="${escapeAttr(s.openTime?.slice(0, 5) ?? '00:00')}" ${ro}/></td>
        <td>
          <select data-sess="closeDay" ${ro}>${WEEKDAYS.map((d) => `<option value="${d}" ${s.closeDay === d ? 'selected' : ''}>${d}</option>`).join('')}</select>
        </td>
        <td><input type="time" data-sess="closeTime" value="${escapeAttr(s.closeTime?.slice(0, 5) ?? '00:00')}" ${ro}/></td>
        <td><input type="checkbox" data-sess="sessionEnd" ${s.sessionEnd ? 'checked' : ''} ${ro}/></td>
        <td>${readOnly ? '' : `<button type="button" class="oac-btn owl-btn-compact" data-sess-remove="${i}">移除</button>`}</td>
      </tr>`,
      )
      .join('');
    return `<table class="owl-table owl-symbol-sessions-table"><thead><tr><th>標籤</th><th>開盤日</th><th>開盤</th><th>收盤日</th><th>收盤</th><th>日結</th><th></th></tr></thead><tbody>${rows}</tbody></table>`;
  }

  function readSessionsTable(): SessionDto[] {
    const host = document.getElementById('sym-sessions-host');
    if (!host) return draft.sessions ?? [];
    const rows: SessionDto[] = [];
    host.querySelectorAll<HTMLTableRowElement>('tbody tr').forEach((tr) => {
      const get = (key: string) => {
        const el = tr.querySelector(`[data-sess="${key}"]`) as HTMLInputElement | HTMLSelectElement | null;
        if (el instanceof HTMLInputElement && el.type === 'checkbox') return el.checked;
        return el?.value ?? '';
      };
      rows.push({
        label: String(get('label')) || null,
        openDay: String(get('openDay')),
        openTime: String(get('openTime')),
        closeDay: String(get('closeDay')),
        closeTime: String(get('closeTime')),
        sessionEnd: get('sessionEnd') === true,
      });
    });
    return rows;
  }

  function bindUi(): void {
    dropdownCleanup?.();
    dropdownCleanup = bindQmDropdowns(shell!);

    const msg = document.getElementById('sym-msg');

    shell!.querySelectorAll<HTMLButtonElement>('.owl-qm__nav-item[data-qm-nav]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const nav = btn.dataset.qmNav;
        if (nav === 'all') {
          qmSourceFilter = '';
          qmCategoryFilter = '';
        } else if (nav === 'source') {
          const src = btn.dataset.source ?? '';
          qmSourceFilter = src as StorageSourceFilter;
          qmCategoryFilter = '';
          if (!qmExpandedSources.includes(src)) {
            qmExpandedSources = [...qmExpandedSources, src];
          }
        } else if (nav === 'category') {
          qmSourceFilter = (btn.dataset.source ?? '') as StorageSourceFilter;
          qmCategoryFilter = (btn.dataset.category ?? '') as QmCategoryFilter;
        }
        paint();
      });
    });

    document.getElementById('qm-find-query')?.addEventListener('input', (ev) => {
      qmFindQuery = (ev.target as HTMLInputElement).value;
      paint();
    });
    document.getElementById('qm-find-column')?.addEventListener('change', (ev) => {
      qmFindColumn = (ev.target as HTMLSelectElement).value as QmFindColumn;
      paint();
    });

    shell!.querySelectorAll<HTMLButtonElement>('.owl-qm__sort').forEach((btn) => {
      btn.addEventListener('click', () => {
        const key = (btn.dataset.sort ?? 'symbol') as QmSortKey;
        if (qmSortKey === key) {
          qmSortDir = qmSortDir === 'asc' ? 'desc' : 'asc';
        } else {
          qmSortKey = key;
          qmSortDir = 'asc';
        }
        paint();
      });
    });

    const selectRow = (sym: string): void => {
      selectedKey = sym;
      paint();
    };

    shell!.querySelectorAll<HTMLTableRowElement>('.owl-qm__row').forEach((row) => {
      const sym = row.dataset.sym ?? '';
      row.addEventListener('click', () => selectRow(sym));
      row.addEventListener('dblclick', () => {
        void openEdit(sym, 'settings');
      });
    });

    document.getElementById('qm-log-toggle')?.addEventListener('click', () => {
      logCollapsed = !logCollapsed;
      paint();
    });

    shell!.querySelectorAll<HTMLElement>('[data-qm-close]').forEach((el) => {
      el.addEventListener('click', () => closeOverlay());
    });
    document.getElementById('qm-edit-close')?.addEventListener('click', () => closeOverlay());

    document.querySelectorAll<HTMLButtonElement>('.owl-qm__edit-tab').forEach((btn) => {
      btn.addEventListener('click', () => {
        if (!(draft.isBuiltIn && !isNew)) {
          draft = { ...draft, ...collectFromDom() };
        }
        editTab = (btn.dataset.editTab ?? 'settings') as QmEditTab;
        paint();
      });
    });

    document.getElementById('qm-btn-add-symbol')?.addEventListener('click', () => {
      isNew = true;
      selectedKey = '';
      draft = defaultSymbolDraft();
      brokerSpecNote = '';
      void openEdit(undefined, 'settings');
    });

    document.getElementById('qm-btn-add-custom-futures')?.addEventListener('click', () => {
      isNew = true;
      selectedKey = '';
      draft = defaultSymbolDraft();
      draft.isContinuous = true;
      draft.continuousConfig = defaultNewContinuousConfig();
      draft.symbolRoot = draft.continuousConfig?.rootSymbol ?? 'TX';
      brokerSpecNote = '';
      void openEdit(undefined, 'custom-futures');
    });

    document.getElementById('qm-btn-edit')?.addEventListener('click', () => {
      if (!selectedKey) return;
      void openEdit(selectedKey, 'settings');
    });

    document.getElementById('qm-btn-delete')?.addEventListener('click', () => {
      void deleteSymbol(msg);
    });

    document.getElementById('qm-btn-import-data')?.addEventListener('click', () => {
      if (!selectedKey) return;
      void (async () => {
        await loadSelected();
        overlay = 'edit';
        editTab = 'settings';
        paint();
        const path = globalThis.prompt('本機 CSV / Parquet 檔案路徑');
        if (!path?.trim()) return;
        const input = document.getElementById('sym-manual-import-path') as HTMLInputElement | null;
        if (input) input.value = path.trim();
        await runManualImport(msg);
      })();
    });

    document.getElementById('qm-btn-api-backfill')?.addEventListener('click', () => {
      if (!selectedKey) return;
      void (async () => {
        await loadSelected();
        overlay = 'edit';
        editTab = 'settings';
        paint();
        await runApiBackfill(msg);
        const row = selectedListRow();
        if (row) {
          const slot = slotQueryForSymbol(row);
          delete slotCache[slotCacheKey(slot.source, slot.symbol)];
          paint();
        }
      })();
    });

    document.getElementById('qm-btn-export-data')?.addEventListener('click', () => {
      const row = selectedListRow();
      if (!row) return;
      void (async () => {
        const slot = slotQueryForSymbol(row);
        const resolution =
          globalThis.prompt('K 線解析度（例如 1m、5m、1d）', '1m')?.trim() || '1m';
        try {
          await exportSlotBars(slot.source, slot.symbol, resolution);
          pushLog(`已匯出 ${slot.symbol}（${slot.source} · ${resolution}）`, true);
        } catch (e) {
          pushLog(String(e), false);
        }
      })();
    });

    document.getElementById('qm-btn-delete-data')?.addEventListener('click', () => {
      const row = selectedListRow();
      if (!row) return;
      const kindRaw = globalThis.prompt('資料種類：bar 或 tick', 'bar')?.trim().toLowerCase();
      if (!kindRaw || (kindRaw !== 'bar' && kindRaw !== 'tick')) {
        pushLog('已取消：請輸入 bar 或 tick', false);
        return;
      }
      const resolution =
        kindRaw === 'tick'
          ? null
          : globalThis.prompt('K 線解析度（例如 1m、5m、1d；留空刪除該 slot 全部 K 線）', '1m')?.trim() ||
            null;
      const label =
        kindRaw === 'tick'
          ? 'tick'
          : resolution
            ? `${resolution} K 線`
            : '全部 K 線';
      if (!globalThis.confirm(`刪除 ${selectedKey}（${slotQueryForSymbol(row).source}）的 ${label}？`)) return;
      void (async () => {
        const slot = slotQueryForSymbol(row);
        try {
          await deleteSlotData(slot.source, slot.symbol, kindRaw, resolution);
          delete slotCache[slotCacheKey(slot.source, slot.symbol)];
          pushLog(`已刪除資料 ${slot.symbol}（${slot.source} · ${label}）`, true);
          paint();
        } catch (e) {
          pushLog(String(e), false);
        }
      })();
    });

    document.getElementById('qm-btn-import-list')?.addEventListener('click', () => {
      overlay = 'import-list';
      paint();
    });

    document.getElementById('qm-btn-dictionary')?.addEventListener('click', () => {
      void (async () => {
        overlay = 'dictionary';
        await loadDictionary();
        paint();
      })();
    });

    document.getElementById('qm-btn-session-templates')?.addEventListener('click', () => {
      overlay = 'session-templates';
      paint();
    });

    document.getElementById('qm-btn-taifex-rpt')?.addEventListener('click', () => {
      overlay = 'taifex';
      paint();
    });

    document.getElementById('qm-btn-data-sources')?.addEventListener('click', () => {
      overlay = 'data-sources';
      paint();
    });

    document.getElementById('qm-session-template-save')?.addEventListener('click', () => {
      void (async () => {
        const id = (document.getElementById('qm-session-template-id') as HTMLInputElement | null)?.value?.trim();
        const json = (document.getElementById('qm-session-template-json') as HTMLTextAreaElement | null)?.value ?? '';
        if (!id) {
          pushLog('請輸入範本 ID', false);
          return;
        }
        try {
          await sendJson(`/api/session-templates/${encodeURIComponent(id)}`, 'PUT', JSON.parse(json));
          pushLog(`已儲存 Session Template ${id}`, true);
        } catch (e) {
          pushLog(String(e), false);
        }
      })();
    });

    document.getElementById('sym-btn-broker-spec')?.addEventListener('click', () => {
      const body = collectFromDom();
      const sym = (body.symbol ?? selectedKey)?.trim();
      if (!sym) {
        setMessage(msg, '請先輸入商品代碼', false);
        return;
      }
      void applyBrokerSpec(sym, body.exchange, { preserveExisting: false, announce: true });
    });

    document.getElementById('qm-edit-clone')?.addEventListener('click', () => {
      const base = collectFromDom();
      isNew = true;
      selectedKey = '';
      draft = cloneSymbol(base);
      draft.symbol = '';
      draft.isBuiltIn = false;
      const root = (base.symbol ?? 'SYM').replace(/_C\d*$/i, '');
      draft.displayName = `${base.displayName ?? root} (自訂)`;
      draft.continuousConfig = base.continuousConfig
        ? cloneSymbol({ continuousConfig: base.continuousConfig } as SymbolDto).continuousConfig
        : null;
      editTab = 'settings';
      paint();
    });

    document.getElementById('qm-edit-save')?.addEventListener('click', () => void saveSymbol(msg));

    document.getElementById('sym-is-continuous')?.addEventListener('change', () => {
      const checked = (document.getElementById('sym-is-continuous') as HTMLInputElement).checked;
      draft.isContinuous = checked;
      if (checked && !draft.continuousConfig) {
        draft.continuousConfig = CONTINUOUS_PRESETS[0].apply(null);
        draft.symbolRoot = draft.continuousConfig.rootSymbol ?? draft.symbolRoot;
      }
      document.getElementById('sym-continuous-fields')?.classList.toggle('owl-hidden', !checked);
      paint();
    });

    bindCustomFuturesLivePreview(() => {
      if (!(draft.isBuiltIn && !isNew)) {
        draft = { ...draft, ...collectFromDom() };
      }
      updateCustomFuturesEncodedPreview(draft);
    });
    bindCustomFuturesCopyButton();

    document.getElementById('sym-cf-symbol-root')?.addEventListener('input', () => {
      const cf = (document.getElementById('sym-cf-symbol-root') as HTMLInputElement | null)?.value ?? '';
      const legacy = document.getElementById('sym-cont-root') as HTMLInputElement | null;
      if (legacy && cf) legacy.value = cf.toUpperCase();
    });

    document.getElementById('sym-roll-type')?.addEventListener('change', (ev) => {
      const v = (ev.target as HTMLSelectElement).value;
      document.querySelectorAll<HTMLElement>('.sym-roll-nth').forEach((el) => el.classList.toggle('owl-hidden', v !== 'NthWeekdayOfMonth'));
      document.querySelectorAll<HTMLElement>('.sym-roll-days').forEach((el) => el.classList.toggle('owl-hidden', v !== 'DaysBeforeExpiry'));
      document.querySelectorAll<HTMLElement>('.sym-roll-fixed').forEach((el) => el.classList.toggle('owl-hidden', v !== 'FixedDayOfMonth'));
    });

    document.getElementById('sym-session-apply')?.addEventListener('click', () => {
      const id = (document.getElementById('sym-session-template') as HTMLSelectElement).value;
      const tpl = SESSION_TEMPLATES.find((t) => t.id === id);
      if (!tpl) return;
      draft.sessions = tpl.sessions.map((s) => ({ ...s }));
      paint();
    });

    document.getElementById('sym-session-add')?.addEventListener('click', () => {
      const sessions = readSessionsTable();
      sessions.push({
        openDay: 'Monday',
        openTime: '09:00',
        closeDay: 'Monday',
        closeTime: '13:30',
        sessionEnd: true,
        label: '時段',
      });
      draft.sessions = sessions;
      paint();
    });

    document.getElementById('sym-sessions-host')?.querySelectorAll<HTMLButtonElement>('[data-sess-remove]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const idx = Number(btn.dataset.sessRemove ?? '-1');
        const sessions = readSessionsTable();
        if (idx >= 0) sessions.splice(idx, 1);
        draft.sessions = sessions;
        paint();
      });
    });

    document.getElementById('sym-cont-preset-apply')?.addEventListener('click', () => {
      const id = (document.getElementById('sym-cont-preset') as HTMLSelectElement).value;
      const preset = CONTINUOUS_PRESETS.find((p) => p.id === id);
      if (!preset) return;
      draft.continuousConfig = preset.apply(draft.continuousConfig ?? null);
      draft.isContinuous = true;
      paint();
    });

    document.getElementById('sym-btn-preview')?.addEventListener('click', () => void runPreview());
    document.getElementById('sym-btn-download-cont')?.addEventListener('click', () => void runDownloadContinuous(msg));
    document.getElementById('sym-btn-taifex-download')?.addEventListener('click', () => void runTaifexImport(msg));
    document.getElementById('sym-btn-manual-import')?.addEventListener('click', () => void runManualImport(msg));
    document.getElementById('sym-btn-api-backfill')?.addEventListener('click', () => void runApiBackfill(msg));

    shell!.querySelectorAll<HTMLButtonElement>('.owl-dictionary__item[data-dict-root]').forEach((btn) => {
      btn.addEventListener('click', () => {
        dictionarySelectedRoot = btn.dataset.dictRoot ?? '';
        dictionaryIsNew = false;
        const hit = dictionaryEntries.find((e) => (e.symbolRoot ?? '') === dictionarySelectedRoot);
        dictionaryDraft = hit ? { ...hit } : { symbolRoot: dictionarySelectedRoot, sessions: [] };
        dictionaryStatus = '';
        paint();
      });
    });
    document.getElementById('sym-dict-new')?.addEventListener('click', () => {
      dictionaryIsNew = true;
      dictionarySelectedRoot = '';
      dictionaryDraft = { symbolRoot: '', sessions: [] };
      dictionaryStatus = '';
      paint();
    });
    document.getElementById('sym-dict-save')?.addEventListener('click', () => {
      void (async () => {
        const body = readDictionaryFromDom();
        const root = (body.symbolRoot ?? '').trim().toUpperCase();
        if (!root) {
          dictionaryStatus = '請輸入 Symbol Root';
          dictionaryStatusOk = false;
          paint();
          return;
        }
        try {
          const saved = await saveDictionaryEntry(root, body);
          dictionaryIsNew = false;
          dictionarySelectedRoot = root;
          dictionaryDraft = { ...saved };
          dictionaryStatus = '已儲存字典';
          dictionaryStatusOk = true;
          pushLog(`已儲存字典 ${root}`, true);
          await loadDictionary();
          paint();
        } catch (err) {
          dictionaryStatus = String(err);
          dictionaryStatusOk = false;
          paint();
        }
      })();
    });
    document.getElementById('sym-dict-delete')?.addEventListener('click', () => {
      const root = dictionarySelectedRoot.trim().toUpperCase();
      if (!root || dictionaryIsNew) return;
      if (!globalThis.confirm(`刪除字典根商品 ${root}？`)) return;
      void (async () => {
        try {
          await deleteDictionaryEntry(root);
          dictionaryStatus = '已刪除';
          dictionaryStatusOk = true;
          pushLog(`已刪除字典 ${root}`, true);
          dictionarySelectedRoot = '';
          dictionaryIsNew = false;
          await loadDictionary();
          paint();
        } catch (err) {
          dictionaryStatus = String(err);
          dictionaryStatusOk = false;
          paint();
        }
      })();
    });
    document.getElementById('sym-bulk-import')?.addEventListener('click', () => {
      const bulkMsg = document.getElementById('sym-bulk-msg');
      void (async () => {
        const text = (document.getElementById('sym-bulk-csv') as HTMLTextAreaElement | null)?.value ?? '';
        const rows = parseSymbolListCsv(text);
        if (rows.length === 0) {
          if (bulkMsg) {
            bulkMsg.textContent = '請貼上至少一列 CSV';
            bulkMsg.className = 'owl-error';
          }
          return;
        }
        const defaultDataSource =
          (document.getElementById('sym-bulk-default') as HTMLSelectElement | null)?.value ?? 'custom';
        try {
          const result = await importSymbolList(rows, defaultDataSource);
          if (bulkMsg) {
            bulkMsg.textContent = `已匯入 ${result.imported ?? rows.length} 筆`;
            bulkMsg.className = 'owl-ok';
          }
          pushLog(`清單匯入 ${result.imported ?? rows.length} 筆`, true);
          await reloadList();
          overlay = null;
          paint();
        } catch (err) {
          if (bulkMsg) {
            bulkMsg.textContent = String(err);
            bulkMsg.className = 'owl-error';
          }
          pushLog(String(err), false);
        }
      })();
    });
  }
  async function runPreview(): Promise<void> {
    const host = document.getElementById('sym-preview-host');
    if (!host) return;
    host.className = 'owl-muted';
    host.textContent = '計算中…';
    try {
      const body = collectFromDom();
      const result = await sendJson<PreviewRolloverResponse>('/api/symbols/preview-rollover', 'POST', body);
      const active = result.activeContract;
      const schedule = result.upcomingRollovers ?? [];
      host.className = '';
      host.innerHTML = `
        <h3 class="owl-symbol-settings__preview-title">換倉預覽</h3>
        <div class="owl-continuous-inline">目前：<strong>${escapeHtml(active.outrightInstrumentId ?? active.canonicalContractId ?? '')}</strong> · ${escapeHtml(active.expiryYyyyMm ?? '')}</div>
        <table class="owl-table">
          <thead><tr><th>換倉日</th><th>時間</th><th>自</th><th>至</th><th>目標契約</th></tr></thead>
          <tbody>
            ${schedule
              .map(
                (r) => `<tr>
              <td>${escapeHtml(r.rolloverTradingDay)}</td>
              <td>${escapeHtml(r.rolloverTime)}</td>
              <td>${escapeHtml(r.fromExpiryYyyyMm)}</td>
              <td>${escapeHtml(r.toExpiryYyyyMm)}</td>
              <td>${escapeHtml(r.toBrokerMarketDataSymbol ?? r.toCanonicalContractId)}</td>
            </tr>`,
              )
              .join('')}
          </tbody>
        </table>`;
    } catch (err) {
      host.className = 'owl-error';
      host.textContent = String(err);
    }
  }

  async function runManualImport(msg: HTMLElement | null): Promise<void> {
    const sym = (draft.symbol ?? selectedKey)?.trim();
    if (!sym) {
      setMessage(msg, '請先選擇商品', false);
      return;
    }

    const filePath = (document.getElementById('sym-manual-import-path') as HTMLInputElement | null)?.value?.trim();
    if (!filePath) {
      setMessage(msg, '請輸入本機 CSV 或 Parquet 檔案路徑', false);
      return;
    }

    const body = collectFromDom();
    const qm = resolveQuoteManagerStorageSource(body, sourceMappingDraft);
    const symbolCode = resolveQuoteManagerStorageCode(body, sourceMappingDraft);
    setMessage(msg, '匯入中…', true);
    try {
      const result = await sendJson<{ succeeded?: boolean; message?: string }>('/api/marketdata/import', 'POST', {
        sourceId: qm.sourceId,
        symbolCode,
        filePath,
        resolution: '1m',
      });
      setMessage(msg, result.succeeded === false ? '匯入未完成' : `已匯入 ${symbolCode}（${qm.sourceId}）`, result.succeeded !== false);
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  async function runApiBackfill(msg: HTMLElement | null): Promise<void> {
    const sym = (draft.symbol ?? selectedKey)?.trim();
    if (!sym) {
      setMessage(msg, '請先選擇商品', false);
      return;
    }

    const body = collectFromDom();
    const qm = resolveQuoteManagerStorageSource(body, sourceMappingDraft);
    const storageSymbolCode = resolveQuoteManagerStorageCode(body, sourceMappingDraft);
    const apiSymbolInput = (document.getElementById('sym-api-symbol-code') as HTMLInputElement | null)?.value?.trim();
    const apiSymbolCode = (apiSymbolInput || resolveQuoteManagerApiSymbolCode(body, sourceMappingDraft)).toUpperCase();
    const today = new Date();
    const toTaipei = today.toISOString().slice(0, 10);
    const from = new Date(today);
    from.setDate(from.getDate() - 7);
    const fromTaipei = from.toISOString().slice(0, 10);
    setMessage(msg, 'API 回補中…', true);
    try {
      await sendJson('/api/marketdata/backfill', 'POST', {
        instrumentId: sym,
        kind: '1m',
        fromTaipei,
        toTaipei,
        session: 'both',
        apiSymbolCode,
        storageSourceId: qm.sourceId,
        storageSymbolCode,
      });
      setMessage(msg, `已回補 ${apiSymbolCode} → ${storageSymbolCode}（${qm.sourceId}）`, true);
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  async function runTaifexImport(msg: HTMLElement | null): Promise<void> {
    const product =
      (document.getElementById('sym-taifex-product') as HTMLSelectElement | null)?.value?.trim() || null;
    const redownload =
      (document.getElementById('sym-taifex-redownload') as HTMLInputElement | null)?.checked === true;
    const localFolder =
      (document.getElementById('sym-taifex-local-folder') as HTMLInputElement | null)?.value?.trim() || null;
    setMessage(msg, '下載並解析期交所成交資料中…', true);
    try {
      const summary = await sendJson<{
        succeeded?: boolean;
        message?: string;
        warnings?: string[];
      }>('/api/marketdata/taifex/previous-30-days', 'POST', {
        productFilter: product,
        redownloadExisting: redownload,
        localFolderPath: localFolder,
        maxTradingDays: 30,
      });
      const warn =
        summary.warnings && summary.warnings.length > 0
          ? `（${summary.warnings.slice(0, 3).join('；')}）`
          : '';
      const ok = summary.succeeded !== false;
      setMessage(msg, `${summary.message ?? '完成'}${warn}`, ok);
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  async function runDownloadContinuous(msg: HTMLElement | null): Promise<void> {
    const sym = (draft.symbol ?? selectedKey)?.trim();
    if (!sym) {
      setMessage(msg, '請先輸入並儲存商品代碼', false);
      return;
    }
    const fromTaipei = (document.getElementById('sym-dl-from') as HTMLInputElement | null)?.value;
    const toTaipei = (document.getElementById('sym-dl-to') as HTMLInputElement | null)?.value;
    const session = (document.getElementById('sym-dl-session') as HTMLSelectElement | null)?.value ?? 'both';
    const kind = (document.getElementById('sym-dl-kind') as HTMLSelectElement | null)?.value ?? '1m';
    if (!fromTaipei || !toTaipei) {
      setMessage(msg, '請選擇回補起迄日', false);
      return;
    }
    setMessage(msg, '下載各月合約中…', true);
    try {
      const summary = await sendJson<{
        segmentsSucceeded?: number;
        segmentsRequested?: number;
        stitchedBarCount?: number | null;
        totalRowsWritten?: number;
        segments?: Array<{
          instrumentId?: string | null;
          session?: string | null;
          succeeded?: boolean;
          rowsWritten?: number;
        }>;
      }>('/api/marketdata/backfill', 'POST', {
        instrumentId: sym,
        kind,
        fromTaipei,
        toTaipei,
        session,
        storageSourceId: resolveQuoteManagerStorageSource(collectFromDom(), sourceMappingDraft).sourceId,
        storageSymbolCode: resolveQuoteManagerStorageCode(collectFromDom(), sourceMappingDraft),
        apiSymbolCode: resolveQuoteManagerApiSymbolCode(collectFromDom(), sourceMappingDraft),
      });
      setMessage(msg, formatContinuousBackfillSummaryMessage(summary), true);
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  async function saveSymbol(msg: HTMLElement | null): Promise<void> {
    try {
      const body = collectFromDom();
      if (!body.symbol) throw new Error('請輸入商品代碼');
      if (body.isContinuous) {
        const rootCheck = validateCustomFuturesSymbolRoot(body.symbolRoot ?? body.continuousConfig?.rootSymbol);
        if (!rootCheck.ok) {
          throw new Error(rootCheck.message);
        }
      }
      if (isNew) {
        const saved = await sendJson<SymbolDto>('/api/symbols', 'POST', body);
        isNew = false;
        selectedKey = saved.symbol ?? body.symbol;
        setMessage(msg, '已建立商品', true);
      } else {
        const saved = await sendJson<SymbolDto>(`/api/symbols/${encodeURIComponent(selectedKey)}`, 'PUT', body);
        selectedKey = saved.symbol ?? selectedKey;
        setMessage(msg, '已儲存', true);
      }
      await reloadList();
      await loadSelected();
      overlay = 'edit';
      paint();
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  async function deleteSymbol(msg: HTMLElement | null): Promise<void> {
    if (!selectedKey || isNew) return;
    if (!globalThis.confirm(`刪除自訂商品 ${selectedKey}？`)) return;
    try {
      await sendJson(`/api/symbols/${encodeURIComponent(selectedKey)}`, 'DELETE');
      setMessage(msg, '已刪除', true);
      selectedKey = '';
      overlay = null;
      await reloadList();
      await loadSelected();
      paint();
    } catch (err) {
      setMessage(msg, String(err), false);
    }
  }

  try {
    await loadBrokerCatalogStatus();
    await reloadList();
    await loadSelected();
    if (isNew && (draft.symbol ?? '').trim()) {
      await applyBrokerSpec(draft.symbol!.trim(), draft.exchange, { preserveExisting: false, announce: false });
    }
    paint();
  } catch (err) {
    shell.innerHTML = `<div class="owl-error">${escapeHtml(String(err))}</div>`;
  }
}