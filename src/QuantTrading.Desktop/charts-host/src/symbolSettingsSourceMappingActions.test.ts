// @vitest-environment happy-dom
import { describe, expect, it, vi, beforeEach } from 'vitest';
import {
  PRESET_APPLIED_SAVED_MESSAGE,
  addDataSourceRow,
  applyPresetAndNormalize,
  resolveActiveSymbolCode,
  saveMappingAndNormalize,
} from './symbolSettingsSourceMappingActions';
import * as mappingApi from './symbolSettingsSourceMapping';

vi.mock('./symbolSettingsSourceMapping', async (importOriginal) => {
  const actual = await importOriginal<typeof mappingApi>();
  return {
    ...actual,
    applyTaiwanFuturesPreset: vi.fn(),
    saveSourceMapping: vi.fn(),
  };
});

describe('symbolSettingsSourceMappingActions', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('REQ_SourceMapping_UI05_ResolveActiveSymbolCode_PrefersDomThenDraftThenSelected', () => {
    expect(
      resolveActiveSymbolCode({
        draftSymbol: 'TX',
        selectedKey: 'MTX',
        isNew: false,
        domSymbol: 'mtx',
      }),
    ).toBe('MTX');
    expect(resolveActiveSymbolCode({ draftSymbol: 'MTX', selectedKey: 'TX', isNew: false })).toBe('MTX');
    expect(resolveActiveSymbolCode({ selectedKey: 'TMF', isNew: false })).toBe('TMF');
  });

  it('REQ_SourceMapping_UI06_AddDataSourceRow_UsesActiveSymbol', () => {
    const next = addDataSourceRow({ dataSources: [] }, 'MTX');
    expect(next.dataSources?.[0]?.symbolCode).toBe('MTX');
    expect(next.dataSources?.[0]?.sourceType).toBe('LocalTaifexRpt');
  });

  it('REQ_SourceMapping_UI07_ApplyPresetHandler_PersistsAndReturnsMapping', async () => {
    vi.mocked(mappingApi.applyTaiwanFuturesPreset).mockResolvedValue({
      mapping: {
        externalCodes: [{ sourceId: 'fubon', code: 'MXF' }],
        dataSources: [],
        executionMappings: [],
        mergeMode: 'MergeByPriority',
      },
    });
    const mapping = await applyPresetAndNormalize('MTX');
    expect(mapping.externalCodes?.[0]?.code).toBe('MXF');
    expect(PRESET_APPLIED_SAVED_MESSAGE).toBe('已套用台灣期貨預設對照並儲存');
  });

  it('REQ_SourceMapping_UI08_SaveMappingHandler_CallsApi', async () => {
    vi.mocked(mappingApi.saveSourceMapping).mockResolvedValue({
      mapping: { externalCodes: [], dataSources: [{ symbolCode: 'MTX' }], executionMappings: [] },
    });
    const body = { externalCodes: [], dataSources: [{ symbolCode: 'MTX' }], executionMappings: [] };
    const saved = await saveMappingAndNormalize('MTX', body);
    expect(saved.dataSources?.[0]?.symbolCode).toBe('MTX');
    expect(mappingApi.saveSourceMapping).toHaveBeenCalledWith('MTX', expect.any(Object));
  });
});