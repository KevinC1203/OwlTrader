import { getJson, sendJson } from './settingsApi';

export type SourceMappingDto = {
  externalCodes?: ExternalCodeDto[] | null;
  dataSources?: DataSourceDto[] | null;
  executionMappings?: ExecutionMappingDto[] | null;
  mergeMode?: string | null;
};

export type ExternalCodeDto = {
  sourceId?: string | null;
  code?: string | null;
  note?: string | null;
};

export type DataSourceDto = {
  priority?: number;
  sourceType?: string | null;
  symbolCode?: string | null;
  enabled?: boolean;
};

export type ExecutionMappingDto = {
  adapterId?: string | null;
  symbolCode?: string | null;
  exchange?: string | null;
};

export type SourceMappingResponse = {
  symbol?: string;
  mapping?: SourceMappingDto;
  hasStoredOverride?: boolean;
};

export const EXTERNAL_SOURCE_OPTIONS = [
  { value: 'taifex', label: 'TAIFEX' },
  { value: 'fubon', label: '富邦 API' },
  { value: 'custom', label: '自訂' },
] as const;

export const DATA_SOURCE_TYPE_OPTIONS = [
  { value: 'LocalTaifexRpt', label: '本機期交所 RPT' },
  { value: 'BrokerFubon', label: '富邦 API' },
  { value: 'LocalSymbol', label: '本機商品檔' },
] as const;

export const MERGE_MODE_OPTIONS = [
  { value: 'MergeByPriority', label: '依優先序合併去重' },
  { value: 'PrimaryWithFallback', label: '主來源優先、缺漏備援' },
] as const;

export const EXECUTION_ADAPTER_OPTIONS = [
  { value: 'fubon', label: 'Fubon Neo' },
  { value: 'custom', label: '自訂' },
] as const;

export function emptySourceMappingDraft(): SourceMappingDto {
  return {
    externalCodes: [],
    dataSources: [],
    executionMappings: [],
    mergeMode: 'MergeByPriority',
  };
}

export function normalizeSourceMapping(dto: SourceMappingDto | null | undefined): SourceMappingDto {
  const draft = emptySourceMappingDraft();
  if (!dto) return draft;
  return {
    externalCodes: [...(dto.externalCodes ?? [])],
    dataSources: [...(dto.dataSources ?? [])].sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0)),
    executionMappings: [...(dto.executionMappings ?? [])],
    mergeMode: dto.mergeMode ?? draft.mergeMode,
  };
}

export function reorderDataSources(draft: SourceMappingDto, index: number, direction: -1 | 1): SourceMappingDto {
  const list = [...(draft.dataSources ?? [])];
  const target = index + direction;
  if (target < 0 || target >= list.length) return draft;
  const tmp = list[index];
  list[index] = list[target];
  list[target] = tmp;
  return {
    ...draft,
    dataSources: list.map((row, i) => ({ ...row, priority: i + 1 })),
  };
}

export function buildSourceMappingPutPayload(draft: SourceMappingDto): SourceMappingDto {
  return {
    externalCodes: (draft.externalCodes ?? []).map((row) => ({
      sourceId: row.sourceId?.trim() || 'custom',
      code: row.code?.trim().toUpperCase() ?? '',
      note: row.note?.trim() || null,
    })),
    dataSources: (draft.dataSources ?? []).map((row, i) => ({
      priority: row.priority ?? i + 1,
      sourceType: row.sourceType ?? 'LocalSymbol',
      symbolCode: row.symbolCode?.trim().toUpperCase() ?? '',
      enabled: row.enabled !== false,
    })),
    executionMappings: (draft.executionMappings ?? []).map((row) => ({
      adapterId: row.adapterId?.trim().toLowerCase() || 'custom',
      symbolCode: row.symbolCode?.trim().toUpperCase() ?? '',
      exchange: row.exchange?.trim().toUpperCase() || null,
    })),
    mergeMode: draft.mergeMode ?? 'MergeByPriority',
  };
}

export async function fetchSourceMapping(symbol: string): Promise<SourceMappingResponse> {
  return getJson<SourceMappingResponse>(`/api/symbols/${encodeURIComponent(symbol)}/source-mapping`);
}

export async function saveSourceMapping(symbol: string, mapping: SourceMappingDto): Promise<SourceMappingResponse> {
  return sendJson<SourceMappingResponse>(
    `/api/symbols/${encodeURIComponent(symbol)}/source-mapping`,
    'PUT',
    buildSourceMappingPutPayload(mapping),
  );
}

export async function applyTaiwanFuturesPreset(symbol: string): Promise<SourceMappingResponse> {
  return sendJson<SourceMappingResponse>(
    `/api/symbols/${encodeURIComponent(symbol)}/source-mapping/apply-taiwan-presets`,
    'POST',
    {},
  );
}