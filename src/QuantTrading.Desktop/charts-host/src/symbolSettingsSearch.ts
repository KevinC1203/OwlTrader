export type SymbolSearchMatch = {
  symbol?: string | null;
  name?: string | null;
  exchange?: string | null;
  assetClass?: string | null;
  source?: string | null;
  sourceLabel?: string | null;
  resolvedSymbol?: string | null;
  mappedSources?: string[] | null;
};

export const SYMBOL_SEARCH_SOURCE_OPTIONS = [
  { value: 'all', label: '全部' },
  { value: 'broker', label: '富邦 API' },
  { value: 'local', label: '本機資料' },
] as const;

export type SymbolSearchSource = (typeof SYMBOL_SEARCH_SOURCE_OPTIONS)[number]['value'];

export function buildSymbolSearchQueryParams(query: string, source: SymbolSearchSource): string {
  const params = new URLSearchParams();
  const trimmed = query.trim();
  if (trimmed) {
    params.set('q', trimmed);
  }
  params.set('source', source);
  return params.toString();
}

export function formatSymbolSearchSourceLabel(
  source?: string | null,
  sourceLabel?: string | null,
): string {
  if (sourceLabel?.trim()) {
    return sourceLabel.trim();
  }
  switch ((source ?? '').toLowerCase()) {
    case 'local':
    case 'local-catalog':
      return '本機';
    case 'fubon':
    case 'broker':
      return '富邦 API';
    case 'taifex':
      return '期交所';
    case 'custom':
    case 'symbol-settings':
      return '自訂';
    case 'built-in':
    case 'registry':
      return '內建';
    default:
      return source?.trim() || '';
  }
}

export function formatSymbolSearchHitSecondary(row: SymbolSearchMatch): string {
  const name = row.name ?? '';
  const ex = row.exchange ?? '';
  const tag = formatSymbolSearchSourceLabel(row.source, row.sourceLabel);
  const parts = [name, ex, tag].filter((p) => p.length > 0);
  return parts.join(' · ');
}

export function mappedSourceBadgeLabels(row: SymbolSearchMatch): string[] {
  const labels = row.mappedSources ?? [];
  return labels.filter((label) => (label?.trim().length ?? 0) > 0).map((label) => label.trim());
}