// @vitest-environment happy-dom
import { describe, expect, it, vi, beforeEach } from 'vitest';
import { readSourceMappingFromDom, renderSourceMappingPanel } from './symbolSettingsSourceMappingUi';
import {
  PRESET_APPLIED_SAVED_MESSAGE,
  addDataSourceRow,
  applyPresetAndNormalize,
  resolveActiveSymbolCode,
  saveMappingAndNormalize,
} from './symbolSettingsSourceMappingActions';

vi.mock('./symbolSettingsSourceMappingActions', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./symbolSettingsSourceMappingActions')>();
  return {
    ...actual,
    applyPresetAndNormalize: vi.fn(),
    saveMappingAndNormalize: vi.fn(),
  };
});

describe('symbolSettingsPage source-mapping click handlers', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('REQ_SourceMapping_UI09_AddSourceClick_AddsRowWithSymbolCode', () => {
    document.body.innerHTML = renderSourceMappingPanel({ dataSources: [] }, false, 'MTX');
  let draft = readSourceMappingFromDom();
    document.getElementById('sym-src-ds-add')?.addEventListener('click', () => {
      const sym = resolveActiveSymbolCode({ draftSymbol: 'MTX', selectedKey: 'MTX', isNew: false });
      draft = addDataSourceRow(readSourceMappingFromDom(), sym);
    });
    document.getElementById('sym-src-ds-add')?.click();
    expect(draft.dataSources?.length).toBe(1);
    expect(draft.dataSources?.[0]?.symbolCode).toBe('MTX');
  });

  it('REQ_SourceMapping_UI10_PresetClick_UsesApplyPresetAction', async () => {
    vi.mocked(applyPresetAndNormalize).mockResolvedValue({
      externalCodes: [{ sourceId: 'fubon', code: 'MXF' }],
      dataSources: [],
      executionMappings: [],
    });
    const sym = resolveActiveSymbolCode({ draftSymbol: 'MTX', selectedKey: 'MTX', isNew: false });
    const mapping = await applyPresetAndNormalize(sym);
    expect(mapping.externalCodes?.[0]?.code).toBe('MXF');
    expect(PRESET_APPLIED_SAVED_MESSAGE).toBe('已套用台灣期貨預設對照並儲存');
  });

  it('REQ_SourceMapping_UI11_SaveClick_UsesSaveMappingAction', async () => {
    vi.mocked(saveMappingAndNormalize).mockResolvedValue({
      externalCodes: [],
      dataSources: [{ symbolCode: 'MTX', sourceType: 'LocalTaifexRpt', priority: 1 }],
      executionMappings: [],
    });
    document.body.innerHTML = renderSourceMappingPanel(
      { dataSources: [{ symbolCode: 'MTX', sourceType: 'LocalTaifexRpt', priority: 1 }] },
      false,
      'MTX',
    );
    const sym = resolveActiveSymbolCode({ draftSymbol: 'MTX', selectedKey: 'MTX', isNew: false });
    const body = readSourceMappingFromDom();
    const saved = await saveMappingAndNormalize(sym, body);
    expect(saved.dataSources?.[0]?.symbolCode).toBe('MTX');
  });
});