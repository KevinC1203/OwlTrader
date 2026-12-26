import type { SymbolDto } from './symbolSettingsPage';
import { resolveQuoteManagerStorageSource, symbolMatchesStorageCategory } from './symbolSettingsQuoteManager';

export const QM_CATEGORY_FILTER_OPTIONS = [
  { value: '', label: '全部' },
  { value: 'futures', label: '期貨' },
  { value: 'continuous', label: '連續期貨' },
  { value: 'stock', label: '股票' },
  { value: 'other', label: '其他' },
] as const;

export type QmCategoryFilter = (typeof QM_CATEGORY_FILTER_OPTIONS)[number]['value'];

export const QM_FIND_COLUMN_OPTIONS = [
  { value: 'all', label: '全部欄位' },
  { value: 'symbol', label: '代碼' },
  { value: 'root', label: '根代碼' },
  { value: 'description', label: '名稱' },
  { value: 'exchange', label: '交易所' },
] as const;

export type QmFindColumn = (typeof QM_FIND_COLUMN_OPTIONS)[number]['value'];

export type QmSortKey = 'symbol' | 'root' | 'description' | 'category' | 'exchange' | 'source' | 'dataRange' | 'execution';

export const QM_TREE_SOURCES = [
  { id: 'fubon', label: 'API 商品（富邦）' },
  { id: 'taifex', label: '期交所 RPT' },
  { id: 'custom', label: '自訂商品' },
] as const;

export const QM_TREE_CATEGORIES = [
  { id: 'futures', label: '期貨' },
  { id: 'continuous', label: '連續期貨' },
  { id: 'stock', label: '股票' },
  { id: 'other', label: '其他' },
] as const;

export type QmNavCounts = {
  total: number;
  bySource: Record<string, number>;
  bySourceCategory: Record<string, Partial<Record<QmCategoryFilter, number>>>;
};

export function symbolCategoryLabel(s: SymbolDto): string {
  if (s.isContinuous) {
    return '連續期貨';
  }
  const ac = (s.assetClass ?? 'Futures').toLowerCase();
  if (ac === 'stock') {
    return '股票';
  }
  if (ac === 'futures') {
    return '期貨';
  }
  return '其他';
}

export function matchesQmCategory(s: SymbolDto, filter: QmCategoryFilter): boolean {
  if (!filter) {
    return true;
  }
  if (filter === 'continuous') {
    return s.isContinuous === true;
  }
  if (filter === 'futures') {
    return !s.isContinuous && (s.assetClass ?? 'Futures') === 'Futures';
  }
  if (filter === 'stock') {
    return s.assetClass === 'Stock';
  }
  if (filter === 'other') {
    return s.assetClass !== 'Futures' && s.assetClass !== 'Stock' && !s.isContinuous;
  }
  return true;
}

export function matchesQmFind(s: SymbolDto, query: string, column: QmFindColumn): boolean {
  const q = query.trim().toLowerCase();
  if (!q) {
    return true;
  }
  const root = (s.symbolRoot ?? '').toLowerCase();
  const sym = (s.symbol ?? '').toLowerCase();
  const desc = (s.displayName ?? s.description ?? '').toLowerCase();
  const ex = (s.exchange ?? '').toLowerCase();
  switch (column) {
    case 'symbol':
      return sym.includes(q);
    case 'root':
      return root.includes(q);
    case 'description':
      return desc.includes(q);
    case 'exchange':
      return ex.includes(q);
    default:
      return sym.includes(q) || root.includes(q) || desc.includes(q) || ex.includes(q);
  }
}

export function compareQmRows(a: SymbolDto, b: SymbolDto, key: QmSortKey, dir: 'asc' | 'desc'): number {
  const mul = dir === 'asc' ? 1 : -1;
  const srcA = resolveQuoteManagerStorageSource(a).sourceId;
  const srcB = resolveQuoteManagerStorageSource(b).sourceId;
  const val = (s: SymbolDto, k: QmSortKey): string => {
    switch (k) {
      case 'symbol':
        return s.symbol ?? '';
      case 'root':
        return s.symbolRoot ?? '';
      case 'description':
        return s.displayName ?? '';
      case 'category':
        return symbolCategoryLabel(s);
      case 'exchange':
        return s.exchange ?? '';
      case 'source':
        return resolveQuoteManagerStorageSource(s).sourceId;
      case 'execution':
        return s.executionSymbol ?? '';
      default:
        return '';
    }
  };
  if (key === 'source') {
    return mul * srcA.localeCompare(srcB);
  }
  return mul * val(a, key).localeCompare(val(b, key), undefined, { sensitivity: 'base' });
}

export type QmTableRow = {
  symbol: SymbolDto;
  dataRange: string;
};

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

function sortIndicator(active: boolean, dir: 'asc' | 'desc'): string {
  if (!active) {
    return '';
  }
  return dir === 'asc' ? ' ▲' : ' ▼';
}

export function computeQmNavCounts(symbols: SymbolDto[]): QmNavCounts {
  const bySource: Record<string, number> = { fubon: 0, taifex: 0, custom: 0 };
  const bySourceCategory: QmNavCounts['bySourceCategory'] = {};
  for (const s of symbols) {
    const src = resolveQuoteManagerStorageSource(s).sourceId;
    bySource[src] = (bySource[src] ?? 0) + 1;
    if (!bySourceCategory[src]) {
      bySourceCategory[src] = {};
    }
    for (const cat of QM_TREE_CATEGORIES) {
      if (matchesQmCategory(s, cat.id)) {
        bySourceCategory[src]![cat.id] = (bySourceCategory[src]![cat.id] ?? 0) + 1;
      }
    }
  }
  return { total: symbols.length, bySource, bySourceCategory };
}

export function dataSourceBadgeLabel(sourceId: string): string {
  switch (sourceId) {
    case 'fubon':
      return '富邦 API';
    case 'taifex':
      return '期交所 RPT';
    default:
      return '自訂';
  }
}

export function dataSourceBadgeClass(sourceId: string): string {
  switch (sourceId) {
    case 'fubon':
      return 'owl-qm__badge owl-qm__badge--source-fubon';
    case 'taifex':
      return 'owl-qm__badge owl-qm__badge--source-taifex';
    default:
      return 'owl-qm__badge owl-qm__badge--source-custom';
  }
}

export function categoryBadgeClass(label: string): string {
  if (label === '連續期貨') {
    return 'owl-qm__badge owl-qm__badge--cat-continuous';
  }
  if (label === '股票') {
    return 'owl-qm__badge owl-qm__badge--cat-stock';
  }
  if (label === '期貨') {
    return 'owl-qm__badge owl-qm__badge--cat-futures';
  }
  return 'owl-qm__badge owl-qm__badge--cat-other';
}

export function filterAndSortQmRows(
  symbols: SymbolDto[],
  opts: {
    sourceFilter: string;
    categoryFilter: QmCategoryFilter;
    findQuery: string;
    findColumn: QmFindColumn;
    sortKey: QmSortKey;
    sortDir: 'asc' | 'desc';
  },
): SymbolDto[] {
  const rows = symbols.filter((s) => {
    if (opts.sourceFilter && !symbolMatchesStorageCategory(s, opts.sourceFilter as '')) {
      return false;
    }
    if (!matchesQmCategory(s, opts.categoryFilter)) {
      return false;
    }
    return matchesQmFind(s, opts.findQuery, opts.findColumn);
  });
  return [...rows].sort((a, b) => {
    if (opts.sortKey === 'dataRange') {
      return 0;
    }
    return compareQmRows(a, b, opts.sortKey, opts.sortDir);
  });
}

function navNodeActive(
  sourceFilter: string,
  categoryFilter: QmCategoryFilter,
  source: string | null,
  category: QmCategoryFilter | null,
): boolean {
  if (!source && !category) {
    return !sourceFilter && !categoryFilter;
  }
  if (source && !category) {
    return sourceFilter === source && !categoryFilter;
  }
  if (source && category) {
    return sourceFilter === source && categoryFilter === category;
  }
  return false;
}

function countBadge(count: number, muted: boolean): string {
  const cls = muted ? 'owl-qm__nav-count owl-qm__nav-count--muted' : 'owl-qm__nav-count';
  return `<span class="${cls}">${count}</span>`;
}

export function renderQmNavTree(opts: {
  counts: QmNavCounts;
  sourceFilter: string;
  categoryFilter: QmCategoryFilter;
  expandedSources: readonly string[];
}): string {
  const allActive = navNodeActive(opts.sourceFilter, opts.categoryFilter, null, null);
  const items: string[] = [
    `<li><button type="button" class="owl-qm__nav-item${allActive ? ' is-active' : ''}" data-qm-nav="all">
      <span class="owl-qm__nav-label">全部商品</span>${countBadge(opts.counts.total, false)}
    </button></li>`,
  ];

  for (const src of QM_TREE_SOURCES) {
    const expanded = opts.expandedSources.includes(src.id) || opts.sourceFilter === src.id;
    const srcCount = opts.counts.bySource[src.id] ?? 0;
    const srcActive = navNodeActive(opts.sourceFilter, opts.categoryFilter, src.id, null);
    items.push(
      `<li><button type="button" class="owl-qm__nav-item owl-qm__nav-item--source${srcActive ? ' is-active' : ''}" data-qm-nav="source" data-source="${escapeAttr(src.id)}">
        <span class="owl-qm__nav-label">${escapeHtml(src.label)}</span>${countBadge(srcCount, srcCount === 0)}
      </button></li>`,
    );
    if (expanded) {
      for (const cat of QM_TREE_CATEGORIES) {
        const catCount = opts.counts.bySourceCategory[src.id]?.[cat.id] ?? 0;
        const hidden = catCount === 0 ? ' owl-qm__nav-item--empty' : '';
        const catActive = navNodeActive(opts.sourceFilter, opts.categoryFilter, src.id, cat.id);
        items.push(
          `<li><button type="button" class="owl-qm__nav-item owl-qm__nav-item--child${hidden}${catActive ? ' is-active' : ''}" data-qm-nav="category" data-source="${escapeAttr(src.id)}" data-category="${cat.id}">
            <span class="owl-qm__nav-label">${escapeHtml(cat.label)}</span>${countBadge(catCount, catCount === 0)}
          </button></li>`,
        );
      }
    }
  }

  return `<aside class="owl-qm__nav" aria-label="資料來源與分類">
    <ul class="owl-qm__nav-list" role="tree">${items.join('')}</ul>
  </aside>`;
}

function filterBreadcrumb(sourceFilter: string, categoryFilter: QmCategoryFilter): string {
  if (!sourceFilter && !categoryFilter) {
    return '全部商品';
  }
  const srcLabel = QM_TREE_SOURCES.find((s) => s.id === sourceFilter)?.label ?? '';
  const catLabel = QM_TREE_CATEGORIES.find((c) => c.id === categoryFilter)?.label ?? '';
  if (srcLabel && catLabel) {
    return `${srcLabel} · ${catLabel}`;
  }
  return srcLabel || catLabel || '全部商品';
}

export function renderQmFindBar(opts: {
  findQuery: string;
  findColumn: QmFindColumn;
  visibleCount: number;
  totalCount: number;
  sourceFilter: string;
  categoryFilter: QmCategoryFilter;
}): string {
  const crumb = filterBreadcrumb(opts.sourceFilter, opts.categoryFilter);
  return `<div class="owl-qm__find" role="search">
    <input id="qm-find-query" type="search" class="owl-qm__find-input" value="${escapeAttr(opts.findQuery)}" placeholder="搜尋代碼、根代碼、名稱…" autocomplete="off" />
    <select id="qm-find-column" class="owl-qm__find-scope" aria-label="搜尋欄位">
      ${QM_FIND_COLUMN_OPTIONS.map(
        (o) =>
          `<option value="${o.value}" ${opts.findColumn === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
      ).join('')}
    </select>
    <span class="owl-qm__find-meta owl-muted">${escapeHtml(crumb)} · 顯示 ${opts.visibleCount} / ${opts.totalCount} 筆</span>
  </div>`;
}

export function renderQmWorkspace(opts: {
  rows: QmTableRow[];
  selectedSymbol: string;
  sortKey: QmSortKey;
  sortDir: 'asc' | 'desc';
  nav: Parameters<typeof renderQmNavTree>[0];
  find: Parameters<typeof renderQmFindBar>[0];
}): string {
  return `<div class="owl-qm__workspace">
    ${renderQmNavTree(opts.nav)}
    <div class="owl-qm__center">
      ${renderQmFindBar(opts.find)}
      <div class="owl-qm__table-wrap">${renderQmTable({ rows: opts.rows, selectedSymbol: opts.selectedSymbol, sortKey: opts.sortKey, sortDir: opts.sortDir })}</div>
    </div>
  </div>`;
}

export function renderQmTable(opts: {
  rows: QmTableRow[];
  selectedSymbol: string;
  sortKey: QmSortKey;
  sortDir: 'asc' | 'desc';
}): string {
  const th = (key: QmSortKey, label: string) =>
    `<th><button type="button" class="owl-qm__sort" data-sort="${key}">${escapeHtml(label)}${sortIndicator(opts.sortKey === key, opts.sortDir)}</button></th>`;
  const body = opts.rows
    .map((row) => {
      const s = row.symbol;
      const key = s.symbol ?? '';
      const selected = key === opts.selectedSymbol;
      const src = resolveQuoteManagerStorageSource(s).sourceId;
      const catLabel = symbolCategoryLabel(s);
      return `<tr class="owl-qm__row${selected ? ' is-selected' : ''}" data-sym="${escapeAttr(key)}" tabindex="0">
        <td class="owl-qm__cell-code"><code>${escapeHtml(key)}</code></td>
        <td>${escapeHtml(s.symbolRoot ?? '')}</td>
        <td class="owl-qm__cell-desc">${escapeHtml(s.displayName ?? s.description ?? '')}</td>
        <td><span class="${categoryBadgeClass(catLabel)}">${escapeHtml(catLabel)}</span></td>
        <td>${escapeHtml(s.exchange ?? '')}</td>
        <td><span class="${dataSourceBadgeClass(src)}">${escapeHtml(dataSourceBadgeLabel(src))}</span></td>
        <td class="owl-qm__range" data-slot-range="${escapeAttr(key)}">${escapeHtml(row.dataRange)}</td>
        <td>${escapeHtml(s.executionSymbol ?? '')}</td>
      </tr>`;
    })
    .join('');
  return `<table class="owl-table owl-qm__table">
      <thead><tr>
        ${th('symbol', '代碼')}
        ${th('root', '根代碼')}
        ${th('description', '名稱')}
        ${th('category', '類別')}
        ${th('exchange', '交易所')}
        ${th('source', '資料來源')}
        ${th('dataRange', '資料區間')}
        ${th('execution', '執行代碼')}
      </tr></thead>
      <tbody>${body || '<tr><td colspan="8" class="owl-muted">無符合商品</td></tr>'}</tbody>
    </table>`;
}

export function renderQmEventLog(collapsed: boolean, logHtml: string): string {
  return `<footer class="owl-qm__log${collapsed ? ' owl-qm__log--collapsed' : ''}">
    <button type="button" class="owl-qm__log-toggle" id="qm-log-toggle" aria-expanded="${collapsed ? 'false' : 'true'}">事件紀錄</button>
    <div class="owl-qm__log-body" id="qm-log-body">${logHtml}</div>
  </footer>`;
}

function dropdownMenu(items: string): string {
  return `<div class="owl-qm__dropdown-menu" role="menu" hidden>${items}</div>`;
}

export function renderQmToolbar(selected: boolean): string {
  const dis = selected ? '' : 'disabled';
  const zoneMuted = selected ? '' : ' owl-qm__toolbar-zone--disabled';
  const moreMenu = dropdownMenu(`
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-export-data" ${dis}>匯出 CSV</button>
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-delete-data" ${dis}>刪除本機資料</button>
      <hr class="owl-qm__menu-sep" />
      <button type="button" class="owl-qm__menu-item owl-qm__menu-item--danger" role="menuitem" id="qm-btn-delete" ${dis}>刪除商品</button>`);
  const toolsMenu = dropdownMenu(`
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-dictionary">Symbol Dictionary（根代碼字典）</button>
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-session-templates">Session Templates（交易時段範本）</button>
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-taifex-rpt">期交所 RPT 下載</button>
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-data-sources">Data Sources（資料來源狀態）</button>
      <hr class="owl-qm__menu-sep" />
      <button type="button" class="owl-qm__menu-item" role="menuitem" id="qm-btn-import-list">批次匯入商品清單 (CSV)</button>`);

  return `<header class="owl-qm__toolbar" role="toolbar">
    <div class="owl-qm__toolbar-zone owl-qm__toolbar-zone--left">
      <button type="button" class="oac-btn oac-btn--primary" id="qm-btn-add-symbol">+ 新增商品</button>
      <button type="button" class="oac-btn oac-btn--secondary" id="qm-btn-add-custom-futures">+ 新增連續期貨</button>
    </div>
  <div class="owl-qm__toolbar-zone owl-qm__toolbar-zone--center${zoneMuted}">
      <span class="owl-qm__toolbar-divider" aria-hidden="true"></span>
      <button type="button" class="oac-btn oac-btn--secondary" id="qm-btn-edit" ${dis}>編輯</button>
      <button type="button" class="oac-btn oac-btn--secondary" id="qm-btn-import-data" ${dis}>匯入資料</button>
      <button type="button" class="oac-btn oac-btn--secondary" id="qm-btn-api-backfill" ${dis}>API 回補</button>
      <div class="owl-qm__dropdown">
        <button type="button" class="oac-btn oac-btn--secondary owl-qm__dropdown-trigger" id="qm-btn-more-data" aria-expanded="false" ${dis}>更多資料操作 ▾</button>
        ${moreMenu}
      </div>
    </div>
    <div class="owl-qm__toolbar-zone owl-qm__toolbar-zone--right">
      <div class="owl-qm__dropdown">
        <button type="button" class="oac-btn oac-btn--secondary owl-qm__dropdown-trigger" id="qm-btn-tools" aria-expanded="false">工具 ▾</button>
        ${toolsMenu}
      </div>
    </div>
  </header>`;
}

export type QmEditTab = 'settings' | 'sessions' | 'custom-futures';

export function renderQmEditDialogShell(opts: {
  title: string;
  editTab: QmEditTab;
  bodyHtml: string;
  readOnly: boolean;
}): string {
  const tab = (id: QmEditTab, label: string) =>
    `<button type="button" class="oac-btn owl-qm__edit-tab" data-edit-tab="${id}" aria-pressed="${opts.editTab === id}">${label}</button>`;
  return `<div class="owl-qm__modal" role="dialog" aria-modal="true" aria-label="${escapeAttr(opts.title)}">
    <div class="owl-qm__modal-backdrop" data-qm-close="1"></div>
    <div class="owl-qm__modal-panel">
      <header class="owl-qm__modal-head">
        <h2>${escapeHtml(opts.title)}</h2>
        <button type="button" class="oac-btn" id="qm-edit-close">關閉</button>
      </header>
      <nav class="owl-qm__edit-tabs">${tab('settings', '規格')}${tab('sessions', '交易時段')}${tab('custom-futures', '連續期貨')}</nav>
      <div class="owl-qm__modal-body">${opts.bodyHtml}</div>
      <footer class="owl-qm__modal-foot">
        <button type="button" class="oac-btn" id="qm-edit-clone" ${opts.readOnly ? 'disabled' : ''}>複製為自訂</button>
        <button type="button" class="oac-btn" id="qm-edit-save" ${opts.readOnly ? 'disabled' : ''}>儲存</button>
        <span id="sym-msg" class="owl-muted"></span>
      </footer>
    </div>
  </div>`;
}

export function renderQmSimpleModal(title: string, bodyHtml: string): string {
  return `<div class="owl-qm__modal" role="dialog" aria-modal="true">
    <div class="owl-qm__modal-backdrop" data-qm-close="1"></div>
    <div class="owl-qm__modal-panel owl-qm__modal-panel--wide">
      <header class="owl-qm__modal-head">
        <h2>${escapeHtml(title)}</h2>
        <button type="button" class="oac-btn" data-qm-close="1">關閉</button>
      </header>
      <div class="owl-qm__modal-body">${bodyHtml}</div>
    </div>
  </div>`;
}

// Backward-compatible alias for tests referencing old filter pane API.
export function renderQmFilterPane(opts: {
  sourceFilter: string;
  categoryFilter: QmCategoryFilter;
  findQuery: string;
  findColumn: QmFindColumn;
}): string {
  return renderQmFindBar({
    findQuery: opts.findQuery,
    findColumn: opts.findColumn,
    visibleCount: 0,
    totalCount: 0,
    sourceFilter: opts.sourceFilter,
    categoryFilter: opts.categoryFilter,
  });
}