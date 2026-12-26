import { getJson, sendJson } from './settingsApi';
import type { SessionDto } from './symbolSettingsPage';

export type SymbolDictionaryEntryDto = {
  symbolRoot?: string | null;
  displayName?: string | null;
  assetClass?: string | null;
  exchange?: string | null;
  currency?: string | null;
  priceScaleDenominator?: number;
  minMovement?: number;
  bigPointValue?: number;
  sessionTimeZone?: string | null;
  sessions?: SessionDto[] | null;
  contractCodePrefix?: string | null;
  monthCodeScheme?: string | null;
  yearFormat?: string | null;
};

const MONTH_SCHEME_OPTIONS: { value: string; label: string }[] = [
  { value: 'auto', label: '自動' },
  { value: 'cme_f_to_z', label: 'F–Z（國際期貨 FGH..VXZ）' },
  { value: 'taifex_a_to_l', label: 'A–L（期交所／富邦）' },
  { value: 'numeric', label: '1–12（數字月份）' },
];

const YEAR_FORMAT_OPTIONS: { value: string; label: string }[] = [
  { value: 'auto', label: '自動（2027 / 27 / 7）' },
  { value: 'four_digit', label: '4 碼（2027）' },
  { value: 'two_digit', label: '2 碼（27）' },
  { value: 'one_digit', label: '1 碼（7）' },
];

function renderSelectOptions(
  options: { value: string; label: string }[],
  selected: string | null | undefined,
): string {
  const sel = (selected ?? 'auto').toLowerCase();
  return options
    .map((o) => `<option value="${escapeAttr(o.value)}" ${o.value === sel ? 'selected' : ''}>${escapeHtml(o.label)}</option>`)
    .join('');
}

type DictionaryListResponse = { entries?: SymbolDictionaryEntryDto[] };

export async function fetchSymbolDictionary(): Promise<SymbolDictionaryEntryDto[]> {
  const payload = await getJson<DictionaryListResponse>('/api/symbol-dictionary');
  return [...(payload.entries ?? [])].sort((a, b) =>
    (a.symbolRoot ?? '').localeCompare(b.symbolRoot ?? '', undefined, { sensitivity: 'base' }),
  );
}

export async function saveDictionaryEntry(root: string, body: SymbolDictionaryEntryDto): Promise<SymbolDictionaryEntryDto> {
  return sendJson<SymbolDictionaryEntryDto>(
    `/api/symbol-dictionary/${encodeURIComponent(root)}`,
    'PUT',
    { ...body, symbolRoot: root },
  );
}

export async function deleteDictionaryEntry(root: string): Promise<void> {
  await sendJson(`/api/symbol-dictionary/${encodeURIComponent(root)}`, 'DELETE');
}

export type SymbolListImportRow = {
  symbolName: string;
  dataSource?: string | null;
  symbolRoot?: string | null;
  displayName?: string | null;
  executionSymbol?: string | null;
};

export async function importSymbolList(rows: SymbolListImportRow[], defaultDataSource = 'custom'): Promise<{ imported?: number }> {
  return sendJson<{ imported?: number }>('/api/symbols/import-list', 'POST', {
    defaultDataSource,
    rows,
  });
}

const CSV_COLUMNS = ['SymbolName', 'DataSource', 'SymbolRoot', 'DisplayName', 'ExecutionSymbol'] as const;

export function parseSymbolListCsv(text: string): SymbolListImportRow[] {
  const lines = text
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter((l) => l.length > 0);
  if (lines.length === 0) {
    return [];
  }
  const headerParts = splitCsvLine(lines[0]).map((h) => h.trim());
  const headerLower = headerParts.map((h) => h.toLowerCase());
  const hasHeader = headerLower.includes('symbolname');
  const dataLines = hasHeader ? lines.slice(1) : lines;
  const colIndex = (name: (typeof CSV_COLUMNS)[number]): number => {
    const idx = headerLower.indexOf(name.toLowerCase());
    if (idx >= 0) {
      return idx;
    }
    const fallback: Record<(typeof CSV_COLUMNS)[number], number> = {
      SymbolName: 0,
      DataSource: 1,
      SymbolRoot: 2,
      DisplayName: 3,
      ExecutionSymbol: 4,
    };
    return fallback[name];
  };
  return dataLines
    .map((line) => {
      const parts = splitCsvLine(line);
      const symbolName = (parts[colIndex('SymbolName')] ?? '').trim();
      if (!symbolName) {
        return null;
      }
      return {
        symbolName: symbolName.toUpperCase(),
        dataSource: (parts[colIndex('DataSource')] ?? '').trim() || null,
        symbolRoot: (parts[colIndex('SymbolRoot')] ?? '').trim().toUpperCase() || null,
        displayName: (parts[colIndex('DisplayName')] ?? '').trim() || null,
        executionSymbol: (parts[colIndex('ExecutionSymbol')] ?? '').trim().toUpperCase() || null,
      };
    })
    .filter((r): r is SymbolListImportRow => r !== null);
}

function splitCsvLine(line: string): string[] {
  const out: string[] = [];
  let cur = '';
  let inQuotes = false;
  for (let i = 0; i < line.length; i += 1) {
    const ch = line[i];
    if (inQuotes) {
      if (ch === '"' && line[i + 1] === '"') {
        cur += '"';
        i += 1;
      } else if (ch === '"') {
        inQuotes = false;
      } else {
        cur += ch;
      }
    } else if (ch === '"') {
      inQuotes = true;
    } else if (ch === ',') {
      out.push(cur);
      cur = '';
    } else {
      cur += ch;
    }
  }
  out.push(cur);
  return out;
}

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

export function renderDictionaryPanel(options: {
  entries: SymbolDictionaryEntryDto[];
  selectedRoot: string;
  draft: SymbolDictionaryEntryDto;
  isNew: boolean;
  statusMessage: string;
  statusOk: boolean;
}): string {
  const { entries, selectedRoot, draft, isNew, statusMessage, statusOk } = options;
  const root = draft.symbolRoot ?? selectedRoot;
  const list = entries
    .map((e) => {
      const r = e.symbolRoot ?? '';
      const sel = !isNew && r === selectedRoot;
      return `<li><button type="button" class="owl-dictionary__item${sel ? ' is-selected' : ''}" data-dict-root="${escapeAttr(r)}">
        <span class="owl-dictionary__root">${escapeHtml(r)}</span>
        <span class="owl-dictionary__name">${escapeHtml(e.displayName ?? '')}</span>
      </button></li>`;
    })
    .join('');
  const statusCls = statusMessage ? (statusOk ? 'owl-ok' : 'owl-error') : 'owl-muted';
  return `
    <div class="owl-dictionary">
      <aside class="owl-dictionary__sidebar">
        <div class="owl-dictionary__sidebar-head">
          <button type="button" class="oac-btn" id="sym-dict-new">新增根商品</button>
        </div>
        <ul class="owl-dictionary__list" role="listbox">${list || '<li class="owl-muted">尚無字典項目</li>'}</ul>
      </aside>
      <div class="owl-dictionary__editor owl-card">
        <h2>Symbol Dictionary</h2>
        <div class="owl-grid">
          <label class="owl-field"><span>Symbol Root</span><input id="sym-dict-root" type="text" value="${escapeAttr(root)}" ${!isNew && selectedRoot ? 'readonly' : ''} /></label>
          <label class="owl-field"><span>顯示名稱</span><input id="sym-dict-display" type="text" value="${escapeAttr(draft.displayName ?? '')}" /></label>
          <label class="owl-field"><span>交易所</span><input id="sym-dict-exchange" type="text" value="${escapeAttr(draft.exchange ?? 'TAIFEX')}" /></label>
          <label class="owl-field"><span>資產類別</span>
            <select id="sym-dict-asset">
              ${['Futures', 'Stock', 'Option'].map((a) => `<option value="${a}" ${(draft.assetClass ?? 'Futures') === a ? 'selected' : ''}>${a}</option>`).join('')}
            </select>
          </label>
          <label class="owl-field"><span>價格分母</span><input id="sym-dict-psd" type="number" min="1" value="${draft.priceScaleDenominator ?? 1}" /></label>
          <label class="owl-field"><span>最小跳動</span><input id="sym-dict-minmov" type="number" min="1" value="${draft.minMovement ?? 1}" /></label>
          <label class="owl-field"><span>單點價值</span><input id="sym-dict-bpv" type="number" step="any" value="${draft.bigPointValue ?? 0}" /></label>
          <label class="owl-field"><span>幣別</span><input id="sym-dict-currency" type="text" value="${escapeAttr(draft.currency ?? 'TWD')}" /></label>
          <label class="owl-field"><span>券商代碼前綴</span><input id="sym-dict-prefix" type="text" value="${escapeAttr(draft.contractCodePrefix ?? '')}" /></label>
          <label class="owl-field"><span>合約月份規則</span>
            <select id="sym-dict-month-scheme">${renderSelectOptions(MONTH_SCHEME_OPTIONS, draft.monthCodeScheme)}</select>
          </label>
          <label class="owl-field"><span>年份格式</span>
            <select id="sym-dict-year-format">${renderSelectOptions(YEAR_FORMAT_OPTIONS, draft.yearFormat)}</select>
          </label>
        </div>
        <div class="owl-actions">
          <button type="button" class="oac-btn" id="sym-dict-save">儲存字典</button>
          <button type="button" class="oac-btn" id="sym-dict-delete" ${!selectedRoot || isNew ? 'disabled' : ''}>刪除</button>
        </div>
        <div id="sym-dict-msg" class="${statusCls}">${escapeHtml(statusMessage)}</div>
      </div>
    </div>`;
}

export function renderSymbolListImportPanel(): string {
  return `<div class="owl-card owl-dictionary__bulk">
        <p class="owl-muted">欄位：SymbolName, DataSource, SymbolRoot, DisplayName, ExecutionSymbol（第一列可為標題）。</p>
        <label class="owl-field"><span>CSV 內容</span>
          <textarea id="sym-bulk-csv" rows="10" placeholder="SymbolName,DataSource,SymbolRoot,DisplayName,ExecutionSymbol&#10;TXFA7,fubon,TX,臺指期貨,TXFA7"></textarea>
        </label>
        <label class="owl-field"><span>預設資料來源</span>
          <select id="sym-bulk-default">
            <option value="custom">自訂 (custom)</option>
            <option value="fubon">富邦 API (fubon)</option>
            <option value="taifex">期交所 RPT (taifex)</option>
          </select>
        </label>
        <div class="owl-actions">
          <button type="button" class="oac-btn" id="sym-bulk-import">匯入</button>
        </div>
        <div id="sym-bulk-msg" class="owl-muted"></div>
      </div>`;
}

export function readDictionaryFromDom(): SymbolDictionaryEntryDto {
  const q = (id: string) => (document.getElementById(id) as HTMLInputElement | HTMLSelectElement | null)?.value ?? '';
  return {
    symbolRoot: q('sym-dict-root').trim().toUpperCase() || null,
    displayName: q('sym-dict-display') || null,
    assetClass: q('sym-dict-asset') || 'Futures',
    exchange: q('sym-dict-exchange').trim().toUpperCase() || 'TAIFEX',
    currency: q('sym-dict-currency').trim().toUpperCase() || 'TWD',
    priceScaleDenominator: Number(q('sym-dict-psd')) || 1,
    minMovement: Number(q('sym-dict-minmov')) || 1,
    bigPointValue: Number(q('sym-dict-bpv')) || 0,
    sessionTimeZone: 'Asia/Taipei',
    sessions: [],
    contractCodePrefix: q('sym-dict-prefix').trim().toUpperCase() || null,
    monthCodeScheme: q('sym-dict-month-scheme').trim().toLowerCase() || 'auto',
    yearFormat: q('sym-dict-year-format').trim().toLowerCase() || 'auto',
  };
}