import {
  DATA_SOURCE_TYPE_OPTIONS,
  EXECUTION_ADAPTER_OPTIONS,
  EXTERNAL_SOURCE_OPTIONS,
  MERGE_MODE_OPTIONS,
  type DataSourceDto,
  type ExecutionMappingDto,
  type ExternalCodeDto,
  type SourceMappingDto,
} from './symbolSettingsSourceMapping';

function escapeHtml(value: string): string {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function escapeAttr(value: string): string {
  return escapeHtml(value);
}

export type SourceMappingPanelStatus = {
  message: string;
  ok: boolean;
};

function renderSourceMappingStatus(status: SourceMappingPanelStatus | null | undefined): string {
  if (!status?.message?.trim()) {
    return '<span id="sym-src-msg" class="owl-muted"></span>';
  }
  const cls = status.ok ? 'owl-muted' : 'owl-error';
  return `<span id="sym-src-msg" class="${cls}">${escapeHtml(status.message)}</span>`;
}

export function renderSourceMappingPanel(
  mapping: SourceMappingDto,
  readOnly: boolean,
  symbol: string,
  status?: SourceMappingPanelStatus | null,
): string {
  const ro = readOnly ? 'disabled' : '';
  const ext = mapping.externalCodes ?? [];
  const data = mapping.dataSources ?? [];
  const exec = mapping.executionMappings ?? [];
  const merge = mapping.mergeMode ?? 'MergeByPriority';

  const extRows = ext
    .map(
      (row, i) => `
    <tr data-ext-idx="${i}">
      <td><select data-ext="sourceId" ${ro}>
        ${EXTERNAL_SOURCE_OPTIONS.map((o) => `<option value="${o.value}" ${(row.sourceId ?? 'taifex') === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('')}
        <option value="custom" ${row.sourceId && !EXTERNAL_SOURCE_OPTIONS.some((o) => o.value === row.sourceId) ? 'selected' : ''}>自訂</option>
      </select></td>
      <td><input type="text" data-ext="code" value="${escapeAttr(row.code ?? '')}" ${ro}/></td>
      <td><input type="text" data-ext="note" value="${escapeAttr(row.note ?? '')}" ${ro}/></td>
      <td>${readOnly ? '' : `<button type="button" class="oac-btn owl-btn-compact" data-ext-remove="${i}">刪除</button>`}</td>
    </tr>`,
    )
    .join('');

  const dataRows = data
    .map(
      (row, i) => `
    <tr data-ds-idx="${i}">
      <td class="owl-source-mapping__prio">${readOnly ? `${row.priority ?? i + 1}` : `<button type="button" class="oac-btn owl-btn-compact" data-ds-up="${i}" ${i === 0 ? 'disabled' : ''}>↑</button> <button type="button" class="oac-btn owl-btn-compact" data-ds-down="${i}" ${i === data.length - 1 ? 'disabled' : ''}>↓</button>`}</td>
      <td><select data-ds="sourceType" ${ro}>
        ${DATA_SOURCE_TYPE_OPTIONS.map((o) => `<option value="${o.value}" ${(row.sourceType ?? 'LocalTaifexRpt') === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('')}
      </select></td>
      <td><input type="text" data-ds="symbolCode" value="${escapeAttr(row.symbolCode ?? '')}" ${ro}/></td>
      <td><input type="checkbox" data-ds="enabled" ${row.enabled !== false ? 'checked' : ''} ${ro}/></td>
      <td>${readOnly ? '' : `<button type="button" class="oac-btn owl-btn-compact" data-ds-remove="${i}">刪除</button>`}</td>
    </tr>`,
    )
    .join('');

  const execRows = exec
    .map(
      (row, i) => `
    <tr data-exec-idx="${i}">
      <td><select data-exec="adapterId" ${ro}>
        ${EXECUTION_ADAPTER_OPTIONS.map((o) => `<option value="${o.value}" ${(row.adapterId ?? 'fubon') === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('')}
      </select></td>
      <td><input type="text" data-exec="symbolCode" value="${escapeAttr(row.symbolCode ?? '')}" ${ro}/></td>
      <td><input type="text" data-exec="exchange" value="${escapeAttr(row.exchange ?? 'TAIFEX')}" ${ro}/></td>
      <td>${readOnly ? '' : `<button type="button" class="oac-btn owl-btn-compact" data-exec-remove="${i}">刪除</button>`}</td>
    </tr>`,
    )
    .join('');

  return `
    <div class="owl-card owl-source-mapping">
      <h2>來源映射 · ${escapeHtml(symbol)}</h2>
      <p class="owl-muted">對照 TAIFEX／富邦／本機代碼，合併歷史資料並設定下單代碼。</p>
      <div class="owl-source-mapping__scroll">
      <h3 class="owl-source-mapping__sub">外部代碼對照</h3>
      <table class="owl-table owl-source-mapping-table">
        <thead><tr><th>來源</th><th>外部代碼</th><th>備註</th><th></th></tr></thead>
        <tbody id="sym-src-ext-body">${extRows || `<tr><td colspan="4" class="owl-muted">尚無對照</td></tr>`}</tbody>
      </table>
      <div class="owl-actions">${readOnly ? '' : '<button type="button" class="oac-btn" id="sym-src-ext-add">+ 新增對照</button>'}</div>

      <h3 class="owl-source-mapping__sub">歷史／行情資料來源合併</h3>
      <label class="owl-field owl-source-mapping__merge"><span>合併策略</span>
        <select id="sym-src-merge-mode" ${ro}>
          ${MERGE_MODE_OPTIONS.map((o) => `<option value="${o.value}" ${merge === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('')}
        </select>
      </label>
      <table class="owl-table owl-source-mapping-table">
        <thead><tr><th>優先序</th><th>資料來源</th><th>商品代碼</th><th>啟用</th><th></th></tr></thead>
        <tbody id="sym-src-ds-body">${dataRows || `<tr><td colspan="5" class="owl-muted">尚無來源</td></tr>`}</tbody>
      </table>
      <div class="owl-actions">${readOnly ? '' : '<button type="button" class="oac-btn" id="sym-src-ds-add">+ 新增來源</button>'}</div>

      <h3 class="owl-source-mapping__sub">下單執行對應</h3>
      <table class="owl-table owl-source-mapping-table">
        <thead><tr><th>券商 Adapter</th><th>下單代碼</th><th>交易所</th><th></th></tr></thead>
        <tbody id="sym-src-exec-body">${execRows || `<tr><td colspan="4" class="owl-muted">尚無對應</td></tr>`}</tbody>
      </table>
      <div class="owl-actions">${readOnly ? '' : '<button type="button" class="oac-btn" id="sym-src-exec-add">+ 新增對應</button>'}</div>
      </div>

      <div class="owl-actions owl-source-mapping__footer">
        <button type="button" class="oac-btn" id="sym-src-preset" ${!symbol || readOnly ? 'disabled' : ''}>套用台灣期貨預設對照</button>
        <button type="button" class="oac-btn" id="sym-src-save" ${!symbol || readOnly ? 'disabled' : ''}>儲存來源映射</button>
        ${renderSourceMappingStatus(status)}
      </div>
    </div>`;
}

export function readSourceMappingFromDom(): SourceMappingDto {
  const externalCodes: ExternalCodeDto[] = [];
  document.querySelectorAll<HTMLTableRowElement>('#sym-src-ext-body tr[data-ext-idx]').forEach((row) => {
    const sourceId = row.querySelector<HTMLSelectElement>('[data-ext="sourceId"]')?.value ?? 'custom';
    const code = row.querySelector<HTMLInputElement>('[data-ext="code"]')?.value ?? '';
    const note = row.querySelector<HTMLInputElement>('[data-ext="note"]')?.value ?? '';
    if (code.trim()) externalCodes.push({ sourceId, code, note });
  });

  const dataSources: DataSourceDto[] = [];
  document.querySelectorAll<HTMLTableRowElement>('#sym-src-ds-body tr[data-ds-idx]').forEach((row, i) => {
    dataSources.push({
      priority: i + 1,
      sourceType: row.querySelector<HTMLSelectElement>('[data-ds="sourceType"]')?.value ?? 'LocalSymbol',
      symbolCode: row.querySelector<HTMLInputElement>('[data-ds="symbolCode"]')?.value ?? '',
      enabled: row.querySelector<HTMLInputElement>('[data-ds="enabled"]')?.checked !== false,
    });
  });

  const executionMappings: ExecutionMappingDto[] = [];
  document.querySelectorAll<HTMLTableRowElement>('#sym-src-exec-body tr[data-exec-idx]').forEach((row) => {
    const symbolCode = row.querySelector<HTMLInputElement>('[data-exec="symbolCode"]')?.value ?? '';
    if (!symbolCode.trim()) return;
    executionMappings.push({
      adapterId: row.querySelector<HTMLSelectElement>('[data-exec="adapterId"]')?.value ?? 'fubon',
      symbolCode,
      exchange: row.querySelector<HTMLInputElement>('[data-exec="exchange"]')?.value ?? null,
    });
  });

  return {
    externalCodes,
    dataSources,
    executionMappings,
    mergeMode: (document.getElementById('sym-src-merge-mode') as HTMLSelectElement | null)?.value ?? 'MergeByPriority',
  };
}