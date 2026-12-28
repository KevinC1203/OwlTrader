import { deleteApi, getJson, sendJson } from './settingsApi';

export type SymbolMappingRow = {
  chartSymbol: string;
  mode: string;
  orderSymbol?: string | null;
};

export type SymbolMappingBrokerBlock = {
  profileId: string;
  displayName: string;
  clientId: string;
  mappings: SymbolMappingRow[];
};

export type SymbolMappingExportDto = {
  version: number;
  clientId: string;
  mappings: SymbolMappingRow[];
};

export async function fetchSymbolMappingsCatalog(): Promise<SymbolMappingBrokerBlock[]> {
  const payload = await getJson<{ brokers: SymbolMappingBrokerBlock[] }>('/api/symbol-mappings');
  return payload.brokers ?? [];
}

export async function replaceSymbolMappings(
  clientId: string,
  rows: SymbolMappingRow[],
): Promise<SymbolMappingRow[]> {
  const payload = await sendJson<{ mappings: SymbolMappingRow[] }>(
    `/api/symbol-mappings/${encodeURIComponent(clientId)}`,
    'PUT',
    rows,
  );
  return payload.mappings ?? [];
}

export async function clearSymbolMappings(clientId: string): Promise<void> {
  await deleteApi(`/api/symbol-mappings/${encodeURIComponent(clientId)}`);
}

export async function exportSymbolMappings(clientId: string): Promise<SymbolMappingExportDto> {
  return getJson<SymbolMappingExportDto>(`/api/symbol-mappings/${encodeURIComponent(clientId)}/export`);
}

export async function importSymbolMappings(
  clientId: string,
  payload: SymbolMappingExportDto,
): Promise<SymbolMappingRow[]> {
  const result = await sendJson<{ mappings: SymbolMappingRow[] }>(
    `/api/symbol-mappings/${encodeURIComponent(clientId)}/import`,
    'POST',
    payload,
  );
  return result.mappings ?? [];
}