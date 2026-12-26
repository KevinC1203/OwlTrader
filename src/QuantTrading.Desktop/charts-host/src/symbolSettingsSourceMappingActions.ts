import {
  applyTaiwanFuturesPreset,
  normalizeSourceMapping,
  saveSourceMapping,
  type SourceMappingDto,
} from './symbolSettingsSourceMapping';

export const PRESET_APPLIED_SAVED_MESSAGE = '已套用台灣期貨預設對照並儲存';
export const MAPPING_SAVED_MESSAGE = '來源映射已儲存，商品搜尋與圖表將使用新對照。';

export function resolveActiveSymbolCode(options: {
  draftSymbol?: string | null;
  selectedKey?: string;
  isNew?: boolean;
  domSymbol?: string | null;
}): string {
  const fromDom = options.domSymbol?.trim().toUpperCase() ?? '';
  if (fromDom) {
    return fromDom;
  }
  const fromDraft = options.draftSymbol?.trim().toUpperCase() ?? '';
  if (fromDraft) {
    return fromDraft;
  }
  if (options.isNew) {
    return '';
  }
  return options.selectedKey?.trim().toUpperCase() ?? '';
}

export function addDataSourceRow(draft: SourceMappingDto, symbolCode: string): SourceMappingDto {
  const list = [...(draft.dataSources ?? [])];
  list.push({
    priority: list.length + 1,
    sourceType: 'LocalTaifexRpt',
    symbolCode: symbolCode.trim().toUpperCase(),
    enabled: true,
  });
  return { ...draft, dataSources: list };
}

export async function applyPresetAndNormalize(symbol: string): Promise<SourceMappingDto> {
  const result = await applyTaiwanFuturesPreset(symbol);
  return normalizeSourceMapping(result.mapping);
}

export async function saveMappingAndNormalize(
  symbol: string,
  mapping: SourceMappingDto,
): Promise<SourceMappingDto> {
  const result = await saveSourceMapping(symbol, mapping);
  return normalizeSourceMapping(result.mapping ?? mapping);
}