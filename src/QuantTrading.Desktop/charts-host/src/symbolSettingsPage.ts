import { getJson, sendJson } from './settingsApi';
import {
  SYMBOL_SEARCH_SOURCE_OPTIONS,
  buildSymbolSearchQueryParams,
  formatSymbolSearchHitSecondary,
  mappedSourceBadgeLabels,
  type SymbolSearchSource,
  type SymbolSearchMatch,
} from './symbolSettingsSearch';
import {
  MAPPING_SAVED_MESSAGE,
  PRESET_APPLIED_SAVED_MESSAGE,
  addDataSourceRow,
  applyPresetAndNormalize,
  resolveActiveSymbolCode,
  saveMappingAndNormalize,
} from './symbolSettingsSourceMappingActions';
import {
  applyTaiwanFuturesPreset,
  emptySourceMappingDraft,
  fetchSourceMapping,
  normalizeSourceMapping,
  reorderDataSources,
  saveSourceMapping,
  type SourceMappingDto,
} from './symbolSettingsSourceMapping';
import {
  readSourceMappingFromDom,
  renderSourceMappingPanel,
  type SourceMappingPanelStatus,
} from './symbolSettingsSourceMappingUi';

export type { SymbolSearchMatch } from './symbolSettingsSearch';

export function resolveQuoteManagerStorageSource(mapping: SourceMappingDto): { sourceId: string; label: string } {
  const enabled = [...(mapping.dataSources ?? [])]
    .filter((d) => d.enabled !== false)
    .sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0));
  const primary = enabled[0];
  if (primary?.sourceType === 'BrokerFubon') {
    return { sourceId: 'fubon', label: '富邦 API · fubon' };
  }

  if (primary?.sourceType === 'LocalTaifexRpt') {
    return { sourceId: 'taifex', label: '期交所 · taifex' };
  }

  if (primary?.sourceType === 'LocalSymbol') {
    return { sourceId: 'custom', label: '自訂 · custom' };
  }

  if ((mapping.externalCodes ?? []).some((e) => (e.sourceId ?? '').toLowerCase() === 'fubon')) {
    return { sourceId: 'fubon', label: '富邦 API · fubon' };
  }

  return { sourceId: 'custom', label: '自訂 · custom' };
}

export function resolveQuoteManagerStorageCode(
  mapping: SourceMappingDto,
  symbolCode: string,
  sourceId: string,
): string {
  const sid = sourceId.trim().toLowerCase();
  const enabled = [...(mapping.dataSources ?? [])]
    .filter((d) => d.enabled !== false)
    .sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0));
  const match = enabled.find((d) => {
    if (sid === 'fubon') {
      return d.sourceType === 'BrokerFubon';
    }

    if (sid === 'taifex') {
      return d.sourceType === 'LocalTaifexRpt';
    }

    return d.sourceType === 'LocalSymbol';
  });
  const code = match?.symbolCode?.trim() || symbolCode.trim();
  return code.toUpperCase();
}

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

type SettingsTab = 'spec' | 'sessions' | 'continuous' | 'taifex-data' | 'source-mapping';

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
      contractMonths: Array.from({ length: 12 }, (_, i) => i + 1),
      contractCodePrefix: 'TXF',
      rolloverRuleType: 'NthWeekdayOfMonth',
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
  };
}

function cloneSymbol(dto: SymbolDto): SymbolDto {
  return JSON.parse(JSON.stringify(dto)) as SymbolDto;
}

export async function renderSymbolSettingsPage(root: HTMLElement): Promise<void> {
  root.replaceChildren();
  root.className = 'owl-page owl-symbol-settings-host';
  root.innerHTML = `<div class="owl-symbol-settings"><div class="owl-muted">載入商品設定…</div></div>`;

  const shell = root.querySelector('.owl-symbol-settings');
  if (!shell) return;

  let symbols: SymbolDto[] = [];
  let selectedKey = '';
  let draft: SymbolDto = defaultSymbolDraft();
  let isNew = false;
  let activeTab: SettingsTab = 'spec';
  let filter = '';
  let brokerCatalog: BrokerCatalogStatus = { supported: false, connected: false };
  let brokerSpecNote = '';
  let apiSearchQuery = '';
  let apiSearchSource: SymbolSearchSource = 'all';
  let apiSearchResults: SymbolSearchMatch[] = [];
  let apiSearchHint = '';
  let apiSearchTimer: ReturnType<typeof setTimeout> | undefined;
  let sourceMappingDraft: SourceMappingDto = emptySourceMappingDraft();
  let sourceMappingStatus: SourceMappingPanelStatus | null = null;

  const clearSourceMappingStatus = (): void => {
    sourceMappingStatus = null;
  };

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

  const loadSelected = async (): Promise<void> => {
    clearSourceMappingStatus();
    if (isNew) {
      draft = defaultSymbolDraft();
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

  const setMessage = (el: HTMLElement | null, text: string, ok: boolean): void => {
    if (!el) return;
    el.textContent = text;
    el.className = ok ? 'owl-ok' : 'owl-error';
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
    const continuousConfig: ContinuousDto | null = check('sym-is-continuous')
      ? {
          rootSymbol: q('sym-cont-root') || null,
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
          backAdjustmentMode: q('sym-back-adj') || 'None',
        }
      : null;

    return {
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
    };
  };

  const paint = (): void => {
    const filtered = symbols.filter((s) => {
      const hay = `${s.symbol ?? ''} ${s.displayName ?? ''}`.toLowerCase();
      return hay.includes(filter.toLowerCase());
    });
    const readOnly = !isNew && draft.isBuiltIn === true;
    const symCode = draft.symbol ?? '';
    const cont = draft.continuousConfig ?? {};
    const ruleType = cont.rolloverRuleType ?? 'DaysBeforeExpiry';
    const monthsStr = (cont.contractMonths ?? []).join(', ');
    const qmSource = resolveQuoteManagerStorageSource(sourceMappingDraft);
    const qmCode = symCode ? resolveQuoteManagerStorageCode(sourceMappingDraft, symCode, qmSource.sourceId) : '';
    const showApiBackfill = Boolean(symCode) && !draft.isContinuous && qmSource.sourceId === 'fubon';

    shell!.innerHTML = `
      <aside class="owl-symbol-settings__sidebar">
        <label class="owl-field owl-symbol-settings__api-search"><span>商品搜尋</span>
          <input id="sym-api-search" type="search" placeholder="代碼或中文名稱…" value="${escapeAttr(apiSearchQuery)}" autocomplete="off" />
        </label>
        <label class="owl-field owl-symbol-settings__api-search"><span>搜尋來源</span>
          <select id="sym-api-search-source">
            ${SYMBOL_SEARCH_SOURCE_OPTIONS.map(
              (o) =>
                `<option value="${o.value}" ${apiSearchSource === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
            ).join('')}
          </select>
        </label>
        <ul id="sym-api-search-results" class="owl-symbol-settings__search-results" role="listbox"></ul>
        <div class="owl-symbol-settings__sidebar-head">
          <input id="sym-filter" type="search" placeholder="搜尋已設定商品…" value="${escapeAttr(filter)}" />
          <button type="button" class="oac-btn" id="sym-btn-new">新增</button>
        </div>
        <ul class="owl-symbol-settings__list" role="listbox">
          ${filtered
            .map((s) => {
              const key = s.symbol ?? '';
              const selected = !isNew && key === selectedKey;
              const badge = s.isContinuous ? '<span class="owl-symbol-settings__badge">連</span>' : '';
              const built = s.isBuiltIn ? '<span class="owl-symbol-settings__badge owl-symbol-settings__badge--built">內</span>' : '';
              return `<li><button type="button" class="owl-symbol-settings__item${selected ? ' is-selected' : ''}" data-sym="${escapeAttr(key)}">${escapeHtml(key)} ${badge}${built}<span class="owl-symbol-settings__item-sub">${escapeHtml(s.displayName ?? '')}</span></button></li>`;
            })
            .join('')}
          ${isNew ? '<li><button type="button" class="owl-symbol-settings__item is-selected" disabled>（新商品）</button></li>' : ''}
        </ul>
      </aside>
      <div class="owl-symbol-settings__main">
        <header class="owl-symbol-settings__toolbar">
          <nav class="owl-symbol-settings__tabs" role="tablist">
            <button type="button" class="oac-btn owl-symbol-settings__tab" data-tab="spec" aria-pressed="${activeTab === 'spec'}">規格設定</button>
            <button type="button" class="oac-btn owl-symbol-settings__tab" data-tab="sessions" aria-pressed="${activeTab === 'sessions'}">交易時段</button>
            <button type="button" class="oac-btn owl-symbol-settings__tab" data-tab="continuous" aria-pressed="${activeTab === 'continuous'}">連續期貨換倉</button>
            <button type="button" class="oac-btn owl-symbol-settings__tab" data-tab="taifex-data" aria-pressed="${activeTab === 'taifex-data'}">期交所成交</button>
            <button type="button" class="oac-btn owl-symbol-settings__tab" data-tab="source-mapping" aria-pressed="${activeTab === 'source-mapping'}">來源映射</button>
          </nav>
          <div class="owl-symbol-settings__toolbar-actions">
            ${readOnly ? '<span class="owl-muted">內建商品僅供參考，可「複製為自訂」後編輯</span>' : ''}
            <button type="button" class="oac-btn" id="sym-btn-clone" ${symCode ? '' : 'disabled'}>複製為自訂</button>
            <button type="button" class="oac-btn" id="sym-btn-save" ${readOnly ? 'disabled' : ''}>儲存</button>
            <button type="button" class="oac-btn" id="sym-btn-delete" ${readOnly || isNew ? 'disabled' : ''}>刪除</button>
          </div>
        </header>
        <div class="owl-symbol-settings__body">
          <section class="owl-symbol-settings__panel${activeTab === 'spec' ? '' : ' owl-hidden'}" data-panel="spec">
            <div class="owl-card">
              <h2>規格</h2>
              ${
                shouldShowBrokerAutofillButton(brokerCatalog) && !readOnly
                  ? `<div class="owl-actions">
                <button type="button" class="oac-btn" id="sym-btn-broker-spec">從券商 API 帶入規格</button>
                ${brokerSpecNote ? `<span class="owl-muted">來源：${escapeHtml(brokerSpecNote)}</span>` : ''}
              </div>`
                  : ''
              }
              <div class="owl-grid">
                <label class="owl-field"><span>商品代碼</span><input id="sym-code" type="text" value="${escapeAttr(symCode)}" ${readOnly || (!isNew && Boolean(symCode)) ? 'readonly' : ''} /></label>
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
              ${draft.tickSize !== undefined ? `<div class="owl-muted">Tick size（伺服器計算）：${draft.tickSize}</div>` : ''}
              ${draft.activeContract ? renderActiveContractBanner(draft.activeContract) : ''}
            </div>
            ${
              symCode && !isNew
                ? `<div class="owl-card owl-symbol-settings__data-actions">
              <h2>歷史資料（QuoteManager）</h2>
              <p class="owl-muted">來源別 <strong>${escapeHtml(qmSource.label)}</strong> · 儲存代碼 <code>${escapeHtml(qmCode)}</code></p>
              <label class="owl-field"><span>匯入檔案路徑（CSV / Parquet）</span>
                <input id="sym-manual-import-path" type="text" placeholder="/path/to/bars.csv" />
              </label>
              <div class="owl-actions">
                <button type="button" class="oac-btn" id="sym-btn-manual-import">手動匯入歷史資料</button>
                ${showApiBackfill ? '<button type="button" class="oac-btn" id="sym-btn-api-backfill">API 回補歷史資料</button>' : ''}
              </div>
            </div>`
                : ''
            }
          </section>
          <section class="owl-symbol-settings__panel${activeTab === 'sessions' ? '' : ' owl-hidden'}" data-panel="sessions">
            <div class="owl-card">
              <h2>交易時段</h2>
              <div class="owl-actions">
                <label class="owl-field"><span>套用範本</span>
                  <select id="sym-session-template" ${readOnly ? 'disabled' : ''}>
                    <option value="">— 選擇 —</option>
                    ${SESSION_TEMPLATES.map((t) => `<option value="${t.id}">${escapeHtml(t.label)}</option>`).join('')}
                  </select>
                </label>
                <button type="button" class="oac-btn" id="sym-session-apply" ${readOnly ? 'disabled' : ''}>套用範本</button>
                <button type="button" class="oac-btn" id="sym-session-add" ${readOnly ? 'disabled' : ''}>新增時段</button>
              </div>
              <div id="sym-sessions-host">${renderSessionsTable(draft.sessions ?? [], readOnly)}</div>
            </div>
          </section>
          <section class="owl-symbol-settings__panel${activeTab === 'continuous' ? '' : ' owl-hidden'}" data-panel="continuous">
            <div class="owl-card">
              <h2>連續期貨換倉</h2>
              <label class="owl-check"><input id="sym-is-continuous" type="checkbox" ${draft.isContinuous ? 'checked' : ''} ${readOnly ? 'disabled' : ''}/> 連續商品（合成契約）</label>
              <div id="sym-continuous-fields" class="${draft.isContinuous ? '' : 'owl-hidden'}">
                <div class="owl-actions">
                  <label class="owl-field"><span>連續範本</span>
                    <select id="sym-cont-preset" ${readOnly ? 'disabled' : ''}>
                      <option value="">— 選擇 —</option>
                      ${CONTINUOUS_PRESETS.map((p) => `<option value="${p.id}">${escapeHtml(p.label)}</option>`).join('')}
                    </select>
                  </label>
                  <button type="button" class="oac-btn" id="sym-cont-preset-apply" ${readOnly ? 'disabled' : ''}>套用</button>
                  <button type="button" class="oac-btn" id="sym-btn-preview" ${readOnly ? 'disabled' : ''}>預覽換倉</button>
                  <button type="button" class="oac-btn" id="sym-btn-download-cont" ${readOnly || !draft.isContinuous ? 'disabled' : ''}>下載各月合約並合成連續月</button>
                </div>
                <div id="sym-download-cont-fields" class="owl-grid${draft.isContinuous ? '' : ' owl-hidden'}">
                  <label class="owl-field"><span>回補起日 (台北)</span><input id="sym-dl-from" type="date" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>回補迄日 (台北)</span><input id="sym-dl-to" type="date" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>盤別</span>
                    <select id="sym-dl-session" ${readOnly ? 'disabled' : ''}>
                      ${CONTINUOUS_BACKFILL_SESSION_OPTIONS.map(
                        (o) => `<option value="${o.value}">${escapeHtml(o.label)}</option>`,
                      ).join('')}
                    </select>
                  </label>
                  <label class="owl-field"><span>K 線</span>
                    <select id="sym-dl-kind" ${readOnly ? 'disabled' : ''}>
                      <option value="1m">1 分</option>
                      <option value="1d">日線</option>
                    </select>
                  </label>
                </div>
                <div class="owl-grid">
                  <label class="owl-field"><span>根商品</span><input id="sym-cont-root" type="text" value="${escapeAttr(cont.rootSymbol ?? '')}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>券商代碼前綴</span><input id="sym-cont-prefix" type="text" value="${escapeAttr(cont.contractCodePrefix ?? '')}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>契約月份 (1–12)</span><input id="sym-cont-months" type="text" value="${escapeAttr(monthsStr)}" placeholder="3, 6, 9, 12" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>換倉規則</span>
                    <select id="sym-roll-type" ${readOnly ? 'disabled' : ''}>
                      ${['NthWeekdayOfMonth', 'DaysBeforeExpiry', 'FixedDayOfMonth'].map((k) => `<option value="${k}" ${ruleType === k ? 'selected' : ''}>${k}</option>`).join('')}
                    </select>
                  </label>
                  <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>第 N 個星期</span><input id="sym-nth-n" type="number" value="${cont.nthWeekday?.nth ?? 3}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>星期幾</span>
                    <select id="sym-nth-weekday" ${readOnly ? 'disabled' : ''}>
                      ${WEEKDAYS.map((w) => `<option value="${w}" ${(cont.nthWeekday?.weekday ?? 'Wednesday') === w ? 'selected' : ''}>${w}</option>`).join('')}
                    </select>
                  </label>
                  <label class="owl-field sym-roll-nth${ruleType === 'NthWeekdayOfMonth' ? '' : ' owl-hidden'}"><span>交易日偏移</span><input id="sym-nth-offset" type="number" value="${cont.nthWeekday?.tradingDayOffset ?? 0}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field sym-roll-days${ruleType === 'DaysBeforeExpiry' ? '' : ' owl-hidden'}"><span>到期前交易日</span><input id="sym-days-before" type="number" value="${cont.daysBeforeExpiry?.tradingDaysBeforeExpiry ?? 2}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-check sym-roll-days${ruleType === 'DaysBeforeExpiry' ? '' : ' owl-hidden'}"><input id="sym-days-calendar" type="checkbox" ${cont.daysBeforeExpiry?.useCalendarDays ? 'checked' : ''} ${readOnly ? 'disabled' : ''}/> 使用曆日</label>
                  <label class="owl-field sym-roll-fixed${ruleType === 'FixedDayOfMonth' ? '' : ' owl-hidden'}"><span>每月幾號</span><input id="sym-fixed-dom" type="number" value="${cont.fixedDayOfMonth?.dayOfMonth ?? 1}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field sym-roll-fixed${ruleType === 'FixedDayOfMonth' ? '' : ' owl-hidden'}"><span>交易日偏移</span><input id="sym-fixed-offset" type="number" value="${cont.fixedDayOfMonth?.tradingDayOffset ?? 0}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>換倉時間</span><input id="sym-roll-time" type="time" value="${escapeAttr((cont.rolloverTime ?? '13:30').slice(0, 5))}" ${readOnly ? 'readonly' : ''} /></label>
                  <label class="owl-field"><span>回補調整</span>
                    <select id="sym-back-adj" ${readOnly ? 'disabled' : ''}>
                      ${['None', 'Difference', 'Ratio'].map((m) => `<option value="${m}" ${(cont.backAdjustmentMode ?? 'None') === m ? 'selected' : ''}>${m}</option>`).join('')}
                    </select>
                  </label>
                </div>
                <div id="sym-preview-host" class="owl-muted"></div>
              </div>
            </div>
          </section>
          <section class="owl-symbol-settings__panel${activeTab === 'source-mapping' ? '' : ' owl-hidden'}" data-panel="source-mapping">
            ${symCode && !isNew ? renderSourceMappingPanel(sourceMappingDraft, isNew || !symCode, symCode, sourceMappingStatus) : '<div class="owl-card"><p class="owl-muted">請先選擇或儲存商品，再設定來源映射。</p></div>'}
          </section>
          <section class="owl-symbol-settings__panel${activeTab === 'taifex-data' ? '' : ' owl-hidden'}" data-panel="taifex-data">
            <div class="owl-card">
              <h2>期交所前 30 交易日成交 RPT</h2>
              <p class="owl-muted">自期交所下載 Daily ZIP、解析 Big5 RPT，並寫入本機 tick 與 1 分 K 線（可供圖表與回測使用）。</p>
              <div class="owl-grid">
                <label class="owl-field"><span>商品篩選</span>
                  <select id="sym-taifex-product">
                    <option value="">全部</option>
                    ${['TX', 'MTX', 'TMF', 'TE', 'TF'].map((p) => `<option value="${p}">${p}</option>`).join('')}
                  </select>
                </label>
                <label class="owl-check"><input id="sym-taifex-redownload" type="checkbox" /> 重新下載已匯入日期</label>
                <label class="owl-field"><span>本機資料夾（選填）</span>
                  <input id="sym-taifex-local-folder" type="text" placeholder="手動下載的 ZIP／RPT 資料夾路徑" />
                </label>
              </div>
              <div class="owl-actions">
                <button type="button" class="oac-btn" id="sym-btn-taifex-download">下載並匯入</button>
              </div>
            </div>
          </section>
          <div id="sym-msg" class="owl-muted"></div>
        </div>
      </div>`;

    bindUi();
  };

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

  const activeSymbolCode = (): string =>
    resolveActiveSymbolCode({
      draftSymbol: draft.symbol,
      selectedKey,
      isNew,
      domSymbol: collectFromDom().symbol,
    });

  function bindUi(): void {
    const msg = document.getElementById('sym-msg');
    document.getElementById('sym-filter')?.addEventListener('input', (ev) => {
      filter = (ev.target as HTMLInputElement).value;
      paint();
    });

    document.getElementById('sym-api-search')?.addEventListener('input', (ev) => {
      apiSearchQuery = (ev.target as HTMLInputElement).value;
      if (apiSearchTimer) {
        clearTimeout(apiSearchTimer);
      }
      apiSearchTimer = setTimeout(() => {
        void runApiSymbolSearch(apiSearchQuery);
      }, 300);
    });

    document.getElementById('sym-api-search-source')?.addEventListener('change', (ev) => {
      apiSearchSource = (ev.target as HTMLSelectElement).value as SymbolSearchSource;
      void runApiSymbolSearch(apiSearchQuery);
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

    shell!.querySelectorAll<HTMLButtonElement>('.owl-symbol-settings__item[data-sym]').forEach((btn) => {
      btn.addEventListener('click', () => {
        draft = collectFromDom();
        selectedKey = btn.dataset.sym ?? '';
        isNew = false;
        void (async () => {
          await loadSelected();
          paint();
        })();
      });
    });

    document.querySelectorAll<HTMLButtonElement>('.owl-symbol-settings__tab').forEach((btn) => {
      btn.addEventListener('click', () => {
        if (activeTab === 'source-mapping') {
          sourceMappingDraft = readSourceMappingFromDom();
        } else if (!(draft.isBuiltIn && !isNew)) {
          draft = { ...draft, ...collectFromDom() };
        }
        activeTab = (btn.dataset.tab ?? 'spec') as SettingsTab;
        paint();
      });
    });

    document.getElementById('sym-btn-new')?.addEventListener('click', () => {
      isNew = true;
      selectedKey = '';
      draft = defaultSymbolDraft();
      brokerSpecNote = '';
      clearSourceMappingStatus();
      activeTab = 'spec';
      paint();
    });

    document.getElementById('sym-btn-clone')?.addEventListener('click', () => {
      const base = collectFromDom();
      isNew = true;
      selectedKey = '';
      draft = cloneSymbol(base);
      draft.symbol = '';
      draft.isBuiltIn = false;
      const suffix = '_C';
      const root = (base.symbol ?? 'SYM').replace(/_C\d*$/i, '');
      draft.displayName = `${base.displayName ?? root} (自訂)`;
      draft.continuousConfig = base.continuousConfig ? cloneSymbol({ continuousConfig: base.continuousConfig } as SymbolDto).continuousConfig : null;
      activeTab = 'spec';
      paint();
    });

    document.getElementById('sym-is-continuous')?.addEventListener('change', () => {
      const checked = (document.getElementById('sym-is-continuous') as HTMLInputElement).checked;
      document.getElementById('sym-continuous-fields')?.classList.toggle('owl-hidden', !checked);
      document.getElementById('sym-download-cont-fields')?.classList.toggle('owl-hidden', !checked);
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
    document.getElementById('sym-btn-save')?.addEventListener('click', () => void saveSymbol(msg));
    document.getElementById('sym-btn-delete')?.addEventListener('click', () => void deleteSymbol(msg));

    document.getElementById('sym-src-ext-add')?.addEventListener('click', () => {
      clearSourceMappingStatus();
      sourceMappingDraft = {
        ...readSourceMappingFromDom(),
        externalCodes: [...(readSourceMappingFromDom().externalCodes ?? []), { sourceId: 'taifex', code: '', note: '' }],
      };
      paint();
    });
    document.querySelectorAll<HTMLButtonElement>('[data-ext-remove]').forEach((btn) => {
      btn.addEventListener('click', () => {
        clearSourceMappingStatus();
        const idx = Number(btn.dataset.extRemove ?? '-1');
        const current = readSourceMappingFromDom();
        const list = [...(current.externalCodes ?? [])];
        if (idx >= 0) list.splice(idx, 1);
        sourceMappingDraft = { ...current, externalCodes: list };
        paint();
      });
    });
    document.getElementById('sym-src-ds-add')?.addEventListener('click', () => {
      clearSourceMappingStatus();
      const sym = activeSymbolCode();
      sourceMappingDraft = addDataSourceRow(readSourceMappingFromDom(), sym);
      paint();
    });
    document.querySelectorAll<HTMLButtonElement>('[data-ds-remove]').forEach((btn) => {
      btn.addEventListener('click', () => {
        clearSourceMappingStatus();
        const idx = Number(btn.dataset.dsRemove ?? '-1');
        const current = readSourceMappingFromDom();
        const list = [...(current.dataSources ?? [])];
        if (idx >= 0) list.splice(idx, 1);
        sourceMappingDraft = { ...current, dataSources: list.map((r, i) => ({ ...r, priority: i + 1 })) };
        paint();
      });
    });
    document.querySelectorAll<HTMLButtonElement>('[data-ds-up]').forEach((btn) => {
      btn.addEventListener('click', () => {
        clearSourceMappingStatus();
        const idx = Number(btn.dataset.dsUp ?? '-1');
        sourceMappingDraft = reorderDataSources(readSourceMappingFromDom(), idx, -1);
        paint();
      });
    });
    document.querySelectorAll<HTMLButtonElement>('[data-ds-down]').forEach((btn) => {
      btn.addEventListener('click', () => {
        clearSourceMappingStatus();
        const idx = Number(btn.dataset.dsDown ?? '-1');
        sourceMappingDraft = reorderDataSources(readSourceMappingFromDom(), idx, 1);
        paint();
      });
    });
    document.getElementById('sym-src-exec-add')?.addEventListener('click', () => {
      clearSourceMappingStatus();
      const current = readSourceMappingFromDom();
      const list = [...(current.executionMappings ?? [])];
      list.push({ adapterId: 'fubon', symbolCode: '', exchange: 'TAIFEX' });
      sourceMappingDraft = { ...current, executionMappings: list };
      paint();
    });
    document.querySelectorAll<HTMLButtonElement>('[data-exec-remove]').forEach((btn) => {
      btn.addEventListener('click', () => {
        clearSourceMappingStatus();
        const idx = Number(btn.dataset.execRemove ?? '-1');
        const current = readSourceMappingFromDom();
        const list = [...(current.executionMappings ?? [])];
        if (idx >= 0) list.splice(idx, 1);
        sourceMappingDraft = { ...current, executionMappings: list };
        paint();
      });
    });
    document.getElementById('sym-src-preset')?.addEventListener('click', () => {
      const sym = activeSymbolCode();
      if (!sym) return;
      void (async () => {
        try {
          sourceMappingDraft = await applyPresetAndNormalize(sym);
          sourceMappingStatus = { message: PRESET_APPLIED_SAVED_MESSAGE, ok: true };
          void runApiSymbolSearch(apiSearchQuery);
          paint();
        } catch (err) {
          sourceMappingStatus = { message: String(err), ok: false };
          paint();
        }
      })();
    });
    document.getElementById('sym-src-save')?.addEventListener('click', () => {
      const sym = activeSymbolCode();
      if (!sym) return;
      void (async () => {
        try {
          const body = readSourceMappingFromDom();
          sourceMappingDraft = await saveMappingAndNormalize(sym, body);
          sourceMappingStatus = { message: MAPPING_SAVED_MESSAGE, ok: true };
          void runApiSymbolSearch(apiSearchQuery);
          paint();
        } catch (err) {
          sourceMappingStatus = { message: String(err), ok: false };
          paint();
        }
      })();
    });

    if (apiSearchQuery.trim()) {
      void runApiSymbolSearch(apiSearchQuery);
    }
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

    const qm = resolveQuoteManagerStorageSource(sourceMappingDraft);
    const symbolCode = resolveQuoteManagerStorageCode(sourceMappingDraft, sym, qm.sourceId);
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

    const brokerId = resolveQuoteManagerStorageCode(sourceMappingDraft, sym, 'fubon');
    const today = new Date();
    const toTaipei = today.toISOString().slice(0, 10);
    const from = new Date(today);
    from.setDate(from.getDate() - 7);
    const fromTaipei = from.toISOString().slice(0, 10);
    setMessage(msg, 'API 回補中…', true);
    try {
      await sendJson('/api/marketdata/backfill', 'POST', {
        instrumentId: brokerId,
        kind: '1m',
        fromTaipei,
        toTaipei,
        session: 'both',
      });
      setMessage(msg, `已回補 ${brokerId}（fubon）`, true);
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