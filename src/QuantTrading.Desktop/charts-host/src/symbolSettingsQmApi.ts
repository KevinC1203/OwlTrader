import { getJson, downloadApiFile, deleteApi } from './settingsApi';
import { resolveQuoteManagerStorageCode, resolveQuoteManagerStorageSource } from './symbolSettingsQuoteManager';
import type { SymbolDto } from './symbolSettingsPage';

export type SlotSummaryResponse = {
  sourceId?: string;
  symbolCode?: string;
  dataRangeLabel?: string;
};

export type DataSourcesStatusResponse = {
  customCount?: number;
  fubonCount?: number;
  taifexCount?: number;
  catalogRoot?: string;
};

export function slotCacheKey(sourceId: string, symbolCode: string): string {
  return `${sourceId.toLowerCase()}:${symbolCode.toUpperCase()}`;
}

export function slotQueryForSymbol(s: SymbolDto): { source: string; symbol: string } {
  const source = resolveQuoteManagerStorageSource(s).sourceId;
  const symbol = resolveQuoteManagerStorageCode(s);
  return { source, symbol };
}

export async function fetchSlotSummary(source: string, symbol: string): Promise<string> {
  const params = new URLSearchParams({ source, symbol });
  const payload = await getJson<SlotSummaryResponse>(`/api/marketdata/slot-summary?${params.toString()}`);
  return payload.dataRangeLabel ?? '—';
}

export async function fetchDataSourcesStatus(): Promise<DataSourcesStatusResponse> {
  return getJson<DataSourcesStatusResponse>('/api/marketdata/sources-status');
}

export async function exportSlotBars(source: string, symbol: string, resolution = '1m'): Promise<void> {
  const params = new URLSearchParams({ source, symbol, resolution });
  await downloadApiFile(`/api/marketdata/export?${params.toString()}`, `${symbol}_${resolution}.csv`);
}

export async function deleteSlotData(
  source: string,
  symbol: string,
  kind: string,
  resolution?: string | null,
): Promise<void> {
  const params = new URLSearchParams({ source, symbol, kind });
  if (resolution?.trim()) {
    params.set('resolution', resolution.trim());
  }
  await deleteApi(`/api/marketdata/data?${params.toString()}`);
}