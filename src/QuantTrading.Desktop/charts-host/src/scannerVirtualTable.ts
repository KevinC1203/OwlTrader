import type {
  ScannerColumnDto,
  ScannerRowSnapshotDto,
  ScannerStreamPatchDto,
} from './scannerApi';

export type ScannerFilterMode = 'all' | 'triggered' | 'working' | 'position' | 'faulted';

export type ScannerSortKey =
  | 'priority'
  | 'symbol'
  | 'bid1'
  | 'ask1'
  | 'lastPrice'
  | 'signalState'
  | 'positionQty'
  | 'workingOrderCount'
  | 'unrealizedPnL'
  | `custom:${string}`;

export type ScannerSortDirection = 'asc' | 'desc';

export interface ScannerVirtualTableOptions {
  viewportHeightPx?: number;
  rowHeightPx?: number;
  overscan?: number;
  onSelectSymbol?: (symbol: string) => void;
}

export interface ScannerVirtualTableHandle {
  setColumns(columns: ScannerColumnDto[]): void;
  setRows(rows: ScannerRowSnapshotDto[]): void;
  applyPatch(patch: ScannerRowSnapshotDto[] | ScannerStreamPatchDto): void;
  setFilter(filter: ScannerFilterMode): void;
  setSearch(query: string): void;
  setSort(key: ScannerSortKey | string, direction?: ScannerSortDirection): void;
  selectSymbol(symbol: string | null): void;
  destroy(): void;
}

interface NormalizedColumn {
  key: string;
  label: string;
  align: 'left' | 'center' | 'right';
}

const DEFAULT_VIEWPORT_HEIGHT_PX = 420;
const DEFAULT_ROW_HEIGHT_PX = 28;
const DEFAULT_OVERSCAN = 5;

const CORE_COLUMNS: ReadonlyArray<{
  key: ScannerSortKey;
  label: string;
  align: 'left' | 'right';
  numeric: boolean;
}> = [
  { key: 'symbol', label: '代號', align: 'left', numeric: false },
  { key: 'bid1', label: '買1(量)', align: 'right', numeric: true },
  { key: 'ask1', label: '賣1(量)', align: 'right', numeric: true },
  { key: 'lastPrice', label: '成交(量)', align: 'right', numeric: true },
];

const STATUS_COLUMNS: ReadonlyArray<{
  key: ScannerSortKey;
  label: string;
  align: 'left' | 'right';
  numeric: boolean;
}> = [
  { key: 'signalState', label: '訊號', align: 'left', numeric: false },
  { key: 'positionQty', label: '部位', align: 'right', numeric: true },
  { key: 'workingOrderCount', label: '掛單', align: 'right', numeric: true },
  { key: 'unrealizedPnL', label: '未實現損益', align: 'right', numeric: true },
];

const NUMERIC_SORT_KEYS = new Set<string>([
  'bid1',
  'ask1',
  'lastPrice',
  'positionQty',
  'workingOrderCount',
  'unrealizedPnL',
]);

function normalizeAlign(align?: string): 'left' | 'center' | 'right' {
  const lower = (align ?? 'right').toLowerCase();
  if (lower === 'left' || lower === 'center' || lower === 'right') {
    return lower;
  }
  return 'right';
}

function normalizeNumber(value: number): number {
  return Object.is(value, -0) ? 0 : value;
}

function formatNumber(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }
  return String(normalizeNumber(value));
}

function formatPriceWithQty(
  price: number | null | undefined,
  qty: number | null | undefined,
): string {
  if (price === null || price === undefined || !Number.isFinite(price)) {
    return '—';
  }
  const priceText = String(normalizeNumber(price));
  if (qty !== null && qty !== undefined && Number.isFinite(qty)) {
    return `${priceText} (${String(normalizeNumber(qty))})`;
  }
  return priceText;
}

function formatSignedValue(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return '—';
  }
  const normalized = normalizeNumber(value);
  if (normalized > 0) return `+${normalized}`;
  return String(normalized);
}

function signClass(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return 'owl-scanner-val--zero';
  }
  const normalized = normalizeNumber(value);
  if (normalized > 0) return 'owl-scanner-val--pos';
  if (normalized < 0) return 'owl-scanner-val--neg';
  return 'owl-scanner-val--zero';
}

function stateSlug(signalState: string): string {
  const cleaned = signalState.toLowerCase().replace(/[^a-z0-9_-]/g, '');
  return cleaned || 'idle';
}

function priorityRank(row: ScannerRowSnapshotDto): number {
  const state = (row.signalState ?? '').toLowerCase();
  if (state === 'faulted') return 0;
  if (state === 'triggered') return 1;
  if (state === 'working' || row.workingOrderCount > 0) return 2;
  if (state === 'inposition' || row.positionQty !== 0) return 3;
  if (state === 'watching') return 4;
  return 5;
}

function matchesFilter(row: ScannerRowSnapshotDto, filter: ScannerFilterMode): boolean {
  const state = (row.signalState ?? '').toLowerCase();
  switch (filter) {
    case 'all':
      return true;
    case 'triggered':
      return state === 'triggered';
    case 'working':
      return row.workingOrderCount > 0 || state === 'working';
    case 'position':
      return row.positionQty !== 0 || state === 'inposition';
    case 'faulted':
      return state === 'faulted';
  }
}

function matchesSearch(row: ScannerRowSnapshotDto, normalizedQuery: string): boolean {
  if (!normalizedQuery) return true;
  if (row.symbol.toLowerCase().includes(normalizedQuery)) return true;
  if (row.nearLeg && row.nearLeg.toLowerCase().includes(normalizedQuery)) return true;
  if (row.farLeg && row.farLeg.toLowerCase().includes(normalizedQuery)) return true;
  if (row.signalState && row.signalState.toLowerCase().includes(normalizedQuery)) return true;
  if (row.signalReason && row.signalReason.toLowerCase().includes(normalizedQuery)) return true;
  if (row.customColumns) {
    for (const val of Object.values(row.customColumns)) {
      if (val && val.toLowerCase().includes(normalizedQuery)) return true;
    }
  }
  return false;
}

function compareNullableNumbers(
  a: number | null | undefined,
  b: number | null | undefined,
  dir: number,
): number {
  const aValid = a !== null && a !== undefined && Number.isFinite(a);
  const bValid = b !== null && b !== undefined && Number.isFinite(b);
  if (!aValid && !bValid) return 0;
  if (!aValid) return 1;
  if (!bValid) return -1;
  return (normalizeNumber(a) - normalizeNumber(b)) * dir;
}

function compareCustomValues(aRaw: string | undefined, bRaw: string | undefined, dir: number): number {
  const aText = (aRaw ?? '').trim();
  const bText = (bRaw ?? '').trim();
  if (!aText && !bText) return 0;
  if (!aText) return 1;
  if (!bText) return -1;
  const aNum = Number(aText);
  const bNum = Number(bText);
  if (Number.isFinite(aNum) && Number.isFinite(bNum)) {
    return (normalizeNumber(aNum) - normalizeNumber(bNum)) * dir;
  }
  return aText.localeCompare(bText, undefined, { numeric: true, sensitivity: 'base' }) * dir;
}

export function mountScannerVirtualTable(
  container: HTMLElement,
  options: ScannerVirtualTableOptions = {},
): ScannerVirtualTableHandle {
  const viewportHeightPx = Math.max(80, Math.floor(options.viewportHeightPx ?? DEFAULT_VIEWPORT_HEIGHT_PX));
  const rowHeightPx = Math.max(16, Math.floor(options.rowHeightPx ?? DEFAULT_ROW_HEIGHT_PX));
  const overscan = Math.max(0, Math.floor(options.overscan ?? DEFAULT_OVERSCAN));

  let destroyed = false;
  let customColumns: NormalizedColumn[] = [];
  const rowsBySymbol = new Map<string, ScannerRowSnapshotDto>();
  let viewRows: ScannerRowSnapshotDto[] = [];
  let filterMode: ScannerFilterMode = 'all';
  let searchQuery = '';
  let sortKey: string = 'priority';
  let sortDirection: ScannerSortDirection = 'asc';
  let selectedSymbol: string | null = null;
  let lastRenderedStart = -1;
  let lastRenderedEnd = -1;

  container.innerHTML = '';

  const rootEl = document.createElement('div');
  rootEl.className = 'owl-scanner-vtable';
  rootEl.setAttribute('role', 'grid');
  rootEl.setAttribute('aria-label', '多標的掃描總表');

  const viewportEl = document.createElement('div');
  viewportEl.className = 'owl-scanner-vtable__viewport';
  viewportEl.style.height = `${viewportHeightPx}px`;
  viewportEl.style.overflowY = 'auto';
  viewportEl.style.overflowX = 'auto';
  viewportEl.style.position = 'relative';

  const headerEl = document.createElement('div');
  headerEl.className = 'owl-scanner-vtable__header';
  headerEl.setAttribute('role', 'row');
  headerEl.style.position = 'sticky';
  headerEl.style.top = '0';
  headerEl.style.zIndex = '2';
  headerEl.style.display = 'grid';
  headerEl.style.alignItems = 'center';

  const spacerEl = document.createElement('div');
  spacerEl.className = 'owl-scanner-vtable__spacer';
  spacerEl.style.position = 'relative';
  spacerEl.style.width = '100%';
  spacerEl.style.height = '0px';

  const windowEl = document.createElement('div');
  windowEl.className = 'owl-scanner-vtable__window';
  windowEl.setAttribute('role', 'rowgroup');
  windowEl.style.position = 'absolute';
  windowEl.style.top = '0';
  windowEl.style.left = '0';
  windowEl.style.right = '0';

  spacerEl.append(windowEl);
  viewportEl.append(headerEl, spacerEl);
  rootEl.append(viewportEl);
  container.append(rootEl);

  function gridTemplateColumns(): string {
    const core = ['minmax(140px, 1.4fr)', 'minmax(96px, 1fr)', 'minmax(96px, 1fr)', 'minmax(96px, 1fr)'];
    const dynamic = customColumns.map(() => 'minmax(88px, 0.9fr)');
    const status = ['minmax(112px, 1.1fr)', 'minmax(64px, 0.6fr)', 'minmax(64px, 0.6fr)', 'minmax(96px, 0.9fr)'];
    return [...core, ...dynamic, ...status].join(' ');
  }

  function resolveSortKey(rawKey: string): string {
    if (
      rawKey === 'priority' ||
      rawKey === 'symbol' ||
      rawKey === 'bid1' ||
      rawKey === 'ask1' ||
      rawKey === 'lastPrice' ||
      rawKey === 'signalState' ||
      rawKey === 'positionQty' ||
      rawKey === 'workingOrderCount' ||
      rawKey === 'unrealizedPnL' ||
      rawKey.startsWith('custom:')
    ) {
      return rawKey;
    }
    if (customColumns.some((col) => col.key === rawKey)) {
      return `custom:${rawKey}`;
    }
    return rawKey;
  }

  function renderHeader(): void {
    const template = gridTemplateColumns();
    headerEl.style.gridTemplateColumns = template;

    const frag = document.createDocumentFragment();
    const appendHeadCell = (key: string, label: string, align: 'left' | 'center' | 'right') => {
      const isSorted = sortKey === key;
      const indicator = isSorted ? (sortDirection === 'asc' ? ' ▲' : ' ▼') : '';
      const ariaSort = isSorted ? (sortDirection === 'asc' ? 'ascending' : 'descending') : 'none';

      const cell = document.createElement('div');
      cell.className = 'owl-scanner-cell owl-scanner-cell--head';
      cell.setAttribute('role', 'columnheader');
      cell.setAttribute('aria-sort', ariaSort);
      cell.style.textAlign = align;

      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'owl-scanner-sort-btn';
      btn.dataset.sortKey = key;
      btn.style.textAlign = align;
      btn.textContent = `${label}${indicator}`;

      cell.append(btn);
      frag.append(cell);
    };

    for (const col of CORE_COLUMNS) {
      appendHeadCell(col.key, col.label, col.align);
    }
    for (const col of customColumns) {
      appendHeadCell(`custom:${col.key}`, col.label, col.align);
    }
    for (const col of STATUS_COLUMNS) {
      appendHeadCell(col.key, col.label, col.align);
    }

    headerEl.replaceChildren(frag);
  }

  function compareRows(a: ScannerRowSnapshotDto, b: ScannerRowSnapshotDto): number {
    const dir = sortDirection === 'asc' ? 1 : -1;
    let cmp = 0;

    if (sortKey === 'priority') {
      cmp = (priorityRank(a) - priorityRank(b)) * dir;
    } else if (sortKey === 'symbol') {
      cmp = a.symbol.localeCompare(b.symbol) * dir;
    } else if (sortKey === 'bid1') {
      cmp = compareNullableNumbers(a.bid1, b.bid1, dir);
    } else if (sortKey === 'ask1') {
      cmp = compareNullableNumbers(a.ask1, b.ask1, dir);
    } else if (sortKey === 'lastPrice') {
      cmp = compareNullableNumbers(a.lastPrice, b.lastPrice, dir);
    } else if (sortKey === 'signalState') {
      cmp = (a.signalState ?? '').localeCompare(b.signalState ?? '') * dir;
    } else if (sortKey === 'positionQty') {
      cmp = compareNullableNumbers(a.positionQty, b.positionQty, dir);
    } else if (sortKey === 'workingOrderCount') {
      cmp = compareNullableNumbers(a.workingOrderCount, b.workingOrderCount, dir);
    } else if (sortKey === 'unrealizedPnL') {
      cmp = compareNullableNumbers(a.unrealizedPnL, b.unrealizedPnL, dir);
    } else if (sortKey.startsWith('custom:')) {
      const colKey = sortKey.slice('custom:'.length);
      cmp = compareCustomValues(a.customColumns?.[colKey], b.customColumns?.[colKey], dir);
    }

    if (cmp !== 0) return cmp;
    return a.symbol.localeCompare(b.symbol);
  }

  function recomputeView(): void {
    const normalizedQuery = searchQuery.trim().toLowerCase();
    const filtered: ScannerRowSnapshotDto[] = [];
    for (const row of rowsBySymbol.values()) {
      if (!matchesFilter(row, filterMode)) continue;
      if (!matchesSearch(row, normalizedQuery)) continue;
      filtered.push(row);
    }
    filtered.sort(compareRows);
    viewRows = filtered;
  }

  function createNumericCell(text: string, extraClass?: string): HTMLDivElement {
    const cell = document.createElement('div');
    cell.className = extraClass
      ? `owl-scanner-cell owl-scanner-num ${extraClass}`
      : 'owl-scanner-cell owl-scanner-num';
    cell.setAttribute('role', 'gridcell');
    cell.style.textAlign = 'right';
    cell.style.fontVariantNumeric = 'tabular-nums';
    cell.textContent = text;
    return cell;
  }

  function buildRowElement(row: ScannerRowSnapshotDto, template: string): HTMLDivElement {
    const isSelected = selectedSymbol !== null && row.symbol === selectedSymbol;
    const slug = stateSlug(row.signalState ?? 'Idle');
    const reason = (row.signalReason ?? '').trim();

    const rowEl = document.createElement('div');
    rowEl.className = isSelected ? 'owl-scanner-row is-selected' : 'owl-scanner-row';
    rowEl.setAttribute('role', 'row');
    rowEl.tabIndex = 0;
    rowEl.setAttribute('data-symbol', row.symbol);
    rowEl.setAttribute('aria-selected', isSelected ? 'true' : 'false');
    rowEl.style.display = 'grid';
    rowEl.style.gridTemplateColumns = template;
    rowEl.style.height = `${rowHeightPx}px`;
    rowEl.style.alignItems = 'center';

    const symbolCell = document.createElement('div');
    symbolCell.className = 'owl-scanner-cell owl-scanner-cell--symbol';
    symbolCell.setAttribute('role', 'gridcell');
    symbolCell.style.textAlign = 'left';
    symbolCell.title = row.symbol;
    const codeEl = document.createElement('code');
    codeEl.textContent = row.symbol;
    symbolCell.append(codeEl);

    rowEl.append(
      symbolCell,
      createNumericCell(formatPriceWithQty(row.bid1, row.bid1Qty)),
      createNumericCell(formatPriceWithQty(row.ask1, row.ask1Qty)),
      createNumericCell(formatPriceWithQty(row.lastPrice, row.lastQty)),
    );

    for (const col of customColumns) {
      const rawVal = row.customColumns?.[col.key];
      const text = rawVal === undefined || rawVal === null || rawVal === '' ? '—' : rawVal;
      const cell = document.createElement('div');
      cell.className = col.align === 'right' ? 'owl-scanner-cell owl-scanner-num' : 'owl-scanner-cell';
      cell.setAttribute('role', 'gridcell');
      cell.style.textAlign = col.align;
      if (col.align === 'right') {
        cell.style.fontVariantNumeric = 'tabular-nums';
      }
      cell.textContent = text;
      rowEl.append(cell);
    }

    const signalCell = document.createElement('div');
    signalCell.className = 'owl-scanner-cell owl-scanner-cell--signal';
    signalCell.setAttribute('role', 'gridcell');
    signalCell.style.textAlign = 'left';
    if (reason) {
      signalCell.title = reason;
    }
    const badgeEl = document.createElement('span');
    badgeEl.className = `owl-scanner-badge owl-scanner-badge--${slug}`;
    badgeEl.textContent = row.signalState || 'Idle';
    signalCell.append(badgeEl);
    if (reason) {
      const reasonEl = document.createElement('span');
      reasonEl.className = 'owl-scanner-reason';
      reasonEl.textContent = reason;
      signalCell.append(reasonEl);
    }

    rowEl.append(
      signalCell,
      createNumericCell(formatSignedValue(row.positionQty), signClass(row.positionQty)),
      createNumericCell(formatNumber(row.workingOrderCount)),
      createNumericCell(formatSignedValue(row.unrealizedPnL), signClass(row.unrealizedPnL)),
    );

    return rowEl;
  }

  function renderWindow(force: boolean): void {
    if (destroyed) return;
    const total = viewRows.length;
    const totalHeight = total * rowHeightPx;
    spacerEl.style.height = `${totalHeight}px`;

    if (total === 0) {
      lastRenderedStart = 0;
      lastRenderedEnd = 0;
      windowEl.style.transform = 'translateY(0px)';
      const emptyEl = document.createElement('div');
      emptyEl.className = 'owl-scanner-empty';
      emptyEl.textContent = '目前無符合條件的掃描標的';
      windowEl.replaceChildren(emptyEl);
      return;
    }

    const effectiveHeight = viewportEl.clientHeight > 0 ? viewportEl.clientHeight : viewportHeightPx;
    const maxScrollTop = Math.max(0, totalHeight - effectiveHeight);
    const scrollTop = Math.min(Math.max(0, viewportEl.scrollTop), maxScrollTop);
    const visibleCount = Math.ceil(effectiveHeight / rowHeightPx);
    const firstVisible = Math.floor(scrollTop / rowHeightPx);
    const startIdx = Math.max(0, firstVisible - overscan);
    const endIdx = Math.min(total, firstVisible + visibleCount + overscan);

    if (!force && startIdx === lastRenderedStart && endIdx === lastRenderedEnd) {
      return;
    }

    lastRenderedStart = startIdx;
    lastRenderedEnd = endIdx;
    windowEl.style.transform = `translateY(${startIdx * rowHeightPx}px)`;

    const template = gridTemplateColumns();
    const frag = document.createDocumentFragment();
    for (let i = startIdx; i < endIdx; i += 1) {
      frag.append(buildRowElement(viewRows[i], template));
    }
    windowEl.replaceChildren(frag);
  }

  function onScroll(): void {
    renderWindow(false);
  }

  function handleHeaderClick(event: Event): void {
    const target = event.target as HTMLElement | null;
    const btn = target?.closest<HTMLButtonElement>('.owl-scanner-sort-btn');
    if (!btn) return;
    const nextKey = btn.dataset.sortKey;
    if (!nextKey) return;

    if (sortKey === nextKey) {
      sortDirection = sortDirection === 'asc' ? 'desc' : 'asc';
    } else {
      sortKey = nextKey;
      sortDirection = NUMERIC_SORT_KEYS.has(nextKey) || nextKey.startsWith('custom:') ? 'desc' : 'asc';
    }
    renderHeader();
    recomputeView();
    renderWindow(true);
  }

  function activateRowElement(rowEl: HTMLElement | null): void {
    if (!rowEl) return;
    const symbol = rowEl.getAttribute('data-symbol');
    if (symbol === null) return;
    selectedSymbol = symbol;
    for (const el of windowEl.querySelectorAll<HTMLElement>('.owl-scanner-row')) {
      const match = el.getAttribute('data-symbol') === symbol;
      el.classList.toggle('is-selected', match);
      el.setAttribute('aria-selected', match ? 'true' : 'false');
    }
    options.onSelectSymbol?.(symbol);
  }

  function handleWindowClick(event: Event): void {
    const target = event.target as HTMLElement | null;
    activateRowElement(target?.closest<HTMLElement>('.owl-scanner-row') ?? null);
  }

  function handleWindowKeyDown(event: KeyboardEvent): void {
    if (event.key !== 'Enter' && event.key !== ' ') return;
    const target = event.target as HTMLElement | null;
    const rowEl = target?.closest<HTMLElement>('.owl-scanner-row') ?? null;
    if (!rowEl) return;
    event.preventDefault();
    activateRowElement(rowEl);
  }

  viewportEl.addEventListener('scroll', onScroll, { passive: true });
  headerEl.addEventListener('click', handleHeaderClick);
  windowEl.addEventListener('click', handleWindowClick);
  windowEl.addEventListener('keydown', handleWindowKeyDown);

  renderHeader();
  renderWindow(true);

  return {
    setColumns(columns: ScannerColumnDto[]): void {
      if (destroyed) return;
      customColumns = (columns ?? []).map((col) => ({
        key: col.key,
        label: col.label,
        align: normalizeAlign(col.align),
      }));
      renderHeader();
      renderWindow(true);
    },

    setRows(rows: ScannerRowSnapshotDto[]): void {
      if (destroyed) return;
      rowsBySymbol.clear();
      for (const row of rows ?? []) {
        rowsBySymbol.set(row.symbol, row);
      }
      recomputeView();
      renderWindow(true);
    },

    applyPatch(patch: ScannerRowSnapshotDto[] | ScannerStreamPatchDto): void {
      if (destroyed) return;
      const updatedRows = Array.isArray(patch) ? patch : (patch?.updatedRows ?? []);
      if (updatedRows.length === 0) return;
      for (const row of updatedRows) {
        rowsBySymbol.set(row.symbol, row);
      }
      recomputeView();
      renderWindow(true);
    },

    setFilter(filter: ScannerFilterMode): void {
      if (destroyed) return;
      filterMode = filter;
      viewportEl.scrollTop = 0;
      recomputeView();
      renderWindow(true);
    },

    setSearch(query: string): void {
      if (destroyed) return;
      searchQuery = query ?? '';
      viewportEl.scrollTop = 0;
      recomputeView();
      renderWindow(true);
    },

    setSort(key: ScannerSortKey | string, direction?: ScannerSortDirection): void {
      if (destroyed) return;
      const resolved = resolveSortKey(key);
      sortKey = resolved;
      if (direction) {
        sortDirection = direction;
      } else {
        sortDirection = NUMERIC_SORT_KEYS.has(resolved) || resolved.startsWith('custom:') ? 'desc' : 'asc';
      }
      renderHeader();
      recomputeView();
      renderWindow(true);
    },

    selectSymbol(symbol: string | null): void {
      if (destroyed) return;
      selectedSymbol = symbol;
      for (const el of windowEl.querySelectorAll<HTMLElement>('.owl-scanner-row')) {
        const match = selectedSymbol !== null && el.getAttribute('data-symbol') === selectedSymbol;
        el.classList.toggle('is-selected', match);
        el.setAttribute('aria-selected', match ? 'true' : 'false');
      }
    },

    destroy(): void {
      if (destroyed) return;
      destroyed = true;
      viewportEl.removeEventListener('scroll', onScroll);
      headerEl.removeEventListener('click', handleHeaderClick);
      windowEl.removeEventListener('click', handleWindowClick);
      windowEl.removeEventListener('keydown', handleWindowKeyDown);
      rowsBySymbol.clear();
      viewRows = [];
      container.innerHTML = '';
    },
  };
}
