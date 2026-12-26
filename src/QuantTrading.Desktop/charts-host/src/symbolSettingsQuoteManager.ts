import type { SourceMappingDto } from './symbolSettingsSourceMapping';

export type QuoteManagerSymbolFields = {
  symbol?: string | null;
  storageSourceId?: string | null;
  symbolRoot?: string | null;
  executionSymbol?: string | null;
};

export const STORAGE_SOURCE_FILTER_OPTIONS = [
  { value: '', label: '全部' },
  { value: 'custom', label: '自訂' },
  { value: 'fubon', label: 'fubon (API)' },
  { value: 'taifex', label: 'taifex (期交所 RPT)' },
] as const;

export type StorageSourceFilter = (typeof STORAGE_SOURCE_FILTER_OPTIONS)[number]['value'];

export const STORAGE_SOURCE_EDIT_OPTIONS = [
  { value: 'custom', label: '自訂 · custom' },
  { value: 'fubon', label: '富邦 API · fubon' },
  { value: 'taifex', label: '期交所 RPT · taifex' },
] as const;

function normalizeSourceId(id: string | null | undefined): string {
  const v = (id ?? '').trim().toLowerCase();
  if (v === 'fubon' || v === 'taifex') {
    return v;
  }
  return 'custom';
}

export function storageSourceLabel(sourceId: string): string {
  const id = normalizeSourceId(sourceId);
  const row = STORAGE_SOURCE_EDIT_OPTIONS.find((o) => o.value === id);
  return row?.label ?? '自訂 · custom';
}

function resolveStorageSourceFromMapping(mapping: SourceMappingDto): string {
  const enabled = [...(mapping.dataSources ?? [])]
    .filter((d) => d.enabled !== false)
    .sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0));
  const primary = enabled[0];
  if (primary?.sourceType === 'BrokerFubon') {
    return 'fubon';
  }
  if (primary?.sourceType === 'LocalTaifexRpt') {
    return 'taifex';
  }
  if (primary?.sourceType === 'LocalSymbol') {
    return 'custom';
  }
  if ((mapping.externalCodes ?? []).some((e) => (e.sourceId ?? '').toLowerCase() === 'fubon')) {
    return 'fubon';
  }
  return 'custom';
}

function resolveStorageCodeFromMapping(
  mapping: SourceMappingDto,
  symbolCode: string,
  sourceId: string,
): string {
  const sid = normalizeSourceId(sourceId);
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
  if (match?.symbolCode?.trim()) {
    return match.symbolCode.trim().toUpperCase();
  }
  for (const ext of mapping.externalCodes ?? []) {
    if (normalizeSourceId(ext.sourceId) === sid && ext.code?.trim()) {
      return ext.code.trim().toUpperCase();
    }
  }
  return symbolCode.trim().toUpperCase();
}

export function resolveQuoteManagerStorageSource(
  symbol: QuoteManagerSymbolFields | null | undefined,
  mapping?: SourceMappingDto | null,
): { sourceId: string; label: string } {
  const explicit = symbol?.storageSourceId?.trim();
  if (explicit) {
    const sourceId = normalizeSourceId(explicit);
    return { sourceId, label: storageSourceLabel(sourceId) };
  }
  const sourceId = resolveStorageSourceFromMapping(mapping ?? {});
  return { sourceId, label: storageSourceLabel(sourceId) };
}

/** Mirrors server QuoteManagerEffectiveSource: explicit storageSourceId wins, else mapping primary slot. */
export function resolveEffectiveStorageSourceId(
  symbol: QuoteManagerSymbolFields | null | undefined,
  mapping?: SourceMappingDto | null,
): string {
  return resolveQuoteManagerStorageSource(symbol, mapping).sourceId;
}

export function resolveQuoteManagerStorageCode(
  symbol: QuoteManagerSymbolFields | null | undefined,
  mapping?: SourceMappingDto | null,
  sourceIdOverride?: string,
): string {
  const canonical = (symbol?.symbol ?? '').trim().toUpperCase();
  const sourceId = sourceIdOverride ?? resolveQuoteManagerStorageSource(symbol, mapping).sourceId;
  if (symbol?.storageSourceId?.trim()) {
    return canonical;
  }
  return resolveStorageCodeFromMapping(mapping ?? {}, canonical, sourceId);
}

export function resolveQuoteManagerApiSymbolCode(
  symbol: QuoteManagerSymbolFields | null | undefined,
  mapping?: SourceMappingDto | null,
): string {
  const execution = symbol?.executionSymbol?.trim();
  if (execution) {
    return execution.toUpperCase();
  }
  const exec = mapping?.executionMappings?.[0]?.symbolCode?.trim();
  if (exec) {
    return exec.toUpperCase();
  }
  const sourceId = resolveQuoteManagerStorageSource(symbol, mapping).sourceId;
  return resolveQuoteManagerStorageCode(symbol, mapping, sourceId);
}

export function symbolMatchesStorageCategory(
  symbol: QuoteManagerSymbolFields,
  category: StorageSourceFilter,
): boolean {
  if (!category) {
    return true;
  }
  const sid = resolveEffectiveStorageSourceId(symbol, null);
  return sid === category;
}

export function renderLegacyMappingReadOnly(mapping: SourceMappingDto | null | undefined): string {
  const data = mapping?.dataSources ?? [];
  const ext = mapping?.externalCodes ?? [];
  const exec = mapping?.executionMappings ?? [];
  if (data.length === 0 && ext.length === 0 && exec.length === 0) {
    return '';
  }
  const dsRows = data
    .map(
      (d, i) =>
        `<tr><td>${i + 1}</td><td>${escapeHtml(d.sourceType ?? '')}</td><td><code>${escapeHtml((d.symbolCode ?? '').toUpperCase())}</code></td><td>${d.enabled === false ? '否' : '是'}</td></tr>`,
    )
    .join('');
  const extRows = ext
    .map((e) => `<tr><td>${escapeHtml(e.sourceId ?? '')}</td><td><code>${escapeHtml((e.code ?? '').toUpperCase())}</code></td></tr>`)
    .join('');
  return `<details class="owl-legacy-mapping">
    <summary>舊版多來源對照（唯讀）</summary>
    ${
      dsRows
        ? `<p class="owl-muted owl-legacy-mapping__note">以下為遷移前的多來源設定，新商品請改用上方的來源類型與儲存代碼。</p>
    <table class="owl-table owl-legacy-mapping-table"><thead><tr><th>優先</th><th>類型</th><th>代碼</th><th>啟用</th></tr></thead><tbody>${dsRows}</tbody></table>`
        : ''
    }
    ${
      extRows
        ? `<table class="owl-table owl-legacy-mapping-table"><thead><tr><th>來源</th><th>代碼</th></tr></thead><tbody>${extRows}</tbody></table>`
        : ''
    }
  </details>`;
}

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}