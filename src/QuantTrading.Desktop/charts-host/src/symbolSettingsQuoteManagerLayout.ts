import type { SymbolDto } from './symbolSettingsPage';
import { STORAGE_SOURCE_FILTER_OPTIONS, resolveQuoteManagerStorageSource, symbolMatchesStorageCategory } from './symbolSettingsQuoteManager';

export const QM_CATEGORY_FILTER_OPTIONS = [
  { value: '', label: '全部' },
  { value: 'futures', label: '期貨' },
  { value: 'continuous', label: '連續期貨' },
  { value: 'stock', label: '股票' },
  { value: 'other', label: '其他' },
] as const;

export type QmCategoryFilter = (typeof QM_CATEGORY_FILTER_OPTIONS)[number]['value'];

export const QM_FIND_COLUMN_OPTIONS = [
  { value: 'all', label: '全部' },
  { value: 'symbol', label: 'Symbol' },
  { value: 'root', label: 'Root' },
  { value: 'description', label: 'Description' },
  { value: 'exchange', label: 'Exchange' },
] as const;

export type QmFindColumn = (typeof QM_FIND_COLUMN_OPTIONS)[number]['value'];

export type QmSortKey = 'symbol' | 'root' | 'description' | 'category' | 'exchange' | 'source' | 'dataRange' | 'execution';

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

export function renderQmFilterPane(opts: {
  sourceFilter: string;
  categoryFilter: QmCategoryFilter;
  findQuery: string;
  findColumn: QmFindColumn;
}): string {
  return `<aside class="owl-qm__filters" aria-label="篩選">
    <label class="owl-field"><span>Data Source</span>
      <select id="qm-filter-source">
        ${STORAGE_SOURCE_FILTER_OPTIONS.map(
          (o) =>
            `<option value="${o.value}" ${opts.sourceFilter === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
        ).join('')}
      </select>
    </label>
    <label class="owl-field"><span>Category</span>
      <select id="qm-filter-category">
        ${QM_CATEGORY_FILTER_OPTIONS.map(
          (o) =>
            `<option value="${o.value}" ${opts.categoryFilter === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
        ).join('')}
      </select>
    </label>
    <label class="owl-field"><span>Find in</span>
      <select id="qm-find-column">
        ${QM_FIND_COLUMN_OPTIONS.map(
          (o) => `<option value="${o.value}" ${opts.findColumn === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`,
        ).join('')}
      </select>
    </label>
    <label class="owl-field"><span>Find</span>
      <input id="qm-find-query" type="search" value="${escapeAttr(opts.findQuery)}" placeholder="搜尋…" />
    </label>
  </aside>`;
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
      return `<tr class="owl-qm__row${selected ? ' is-selected' : ''}" data-sym="${escapeAttr(key)}" tabindex="0">
        <td>${escapeHtml(key)}</td>
        <td>${escapeHtml(s.symbolRoot ?? '')}</td>
        <td>${escapeHtml(s.displayName ?? s.description ?? '')}</td>
        <td>${escapeHtml(symbolCategoryLabel(s))}</td>
        <td>${escapeHtml(s.exchange ?? '')}</td>
        <td>${escapeHtml(src)}</td>
        <td class="owl-qm__range" data-slot-range="${escapeAttr(key)}">${escapeHtml(row.dataRange)}</td>
        <td>${escapeHtml(s.executionSymbol ?? '')}</td>
      </tr>`;
    })
    .join('');
  return `<div class="owl-qm__table-scroll">
    <table class="owl-table owl-qm__table">
      <thead><tr>
        ${th('symbol', 'Symbol')}
        ${th('root', 'Root')}
        ${th('description', 'Description')}
        ${th('category', 'Category')}
        ${th('exchange', 'Exchange')}
        ${th('source', 'Data Source')}
        ${th('dataRange', 'Data Range')}
        ${th('execution', 'Execution')}
      </tr></thead>
      <tbody>${body || '<tr><td colspan="8" class="owl-muted">無符合商品</td></tr>'}</tbody>
    </table>
  </div>`;
}

export function renderQmEventLog(collapsed: boolean, logHtml: string): string {
  return `<footer class="owl-qm__log${collapsed ? ' owl-qm__log--collapsed' : ''}">
    <button type="button" class="owl-qm__log-toggle" id="qm-log-toggle" aria-expanded="${collapsed ? 'false' : 'true'}">事件紀錄</button>
    <div class="owl-qm__log-body" id="qm-log-body">${logHtml}</div>
  </footer>`;
}

export function renderQmToolbar(selected: boolean): string {
  const dis = selected ? '' : 'disabled';
  return `<header class="owl-qm__toolbar" role="toolbar">
    <div class="owl-qm__toolbar-group"><span class="owl-qm__toolbar-label">商品</span>
      <button type="button" class="oac-btn" id="qm-btn-add-symbol">新增商品</button>
      <button type="button" class="oac-btn" id="qm-btn-add-custom-futures">新增連續期貨</button>
      <button type="button" class="oac-btn" id="qm-btn-edit" ${dis}>編輯商品</button>
      <button type="button" class="oac-btn" id="qm-btn-delete" ${dis}>刪除商品</button>
    </div>
    <div class="owl-qm__toolbar-group"><span class="owl-qm__toolbar-label">資料</span>
      <button type="button" class="oac-btn" id="qm-btn-import" ${dis}>匯入資料</button>
      <button type="button" class="oac-btn" id="qm-btn-api-backfill" ${dis}>API 回補</button>
      <button type="button" class="oac-btn" id="qm-btn-export" ${dis}>匯出資料</button>
      <button type="button" class="oac-btn" id="qm-btn-delete-data" ${dis}>刪除資料</button>
      <button type="button" class="oac-btn" id="qm-btn-import-list">匯入清單</button>
    </div>
    <div class="owl-qm__toolbar-group"><span class="owl-qm__toolbar-label">工具</span>
      <button type="button" class="oac-btn" id="qm-btn-dictionary">Symbol Dictionary</button>
      <button type="button" class="oac-btn" id="qm-btn-session-templates">Session Templates</button>
      <button type="button" class="oac-btn" id="qm-btn-taifex-rpt">期交所 RPT</button>
      <button type="button" class="oac-btn" id="qm-btn-data-sources">Data Sources</button>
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
      <nav class="owl-qm__edit-tabs">${tab('settings', 'Settings')}${tab('sessions', 'Sessions')}${tab('custom-futures', 'Custom Futures')}</nav>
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