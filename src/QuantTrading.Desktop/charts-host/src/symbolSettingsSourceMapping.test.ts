// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import {
  buildSourceMappingPutPayload,
  emptySourceMappingDraft,
  normalizeSourceMapping,
  reorderDataSources,
} from './symbolSettingsSourceMapping';
import {
  readSourceMappingFromDom,
  renderSourceMappingPanel,
  type SourceMappingPanelStatus,
} from './symbolSettingsSourceMappingUi';
import { MAPPING_SAVED_MESSAGE, PRESET_APPLIED_SAVED_MESSAGE } from './symbolSettingsSourceMappingActions';

describe('symbolSettingsSourceMapping', () => {
  it('REQ_SourceMapping_UI01_BuildPutPayload_NormalizesCodes', () => {
    const payload = buildSourceMappingPutPayload({
      externalCodes: [{ sourceId: 'fubon', code: 'mxf', note: '  ' }],
      dataSources: [{ priority: 2, sourceType: 'LocalTaifexRpt', symbolCode: 'mtx', enabled: true }],
      executionMappings: [{ adapterId: 'Fubon', symbolCode: 'mxf', exchange: 'taifex' }],
      mergeMode: 'MergeByPriority',
    });
    expect(payload.externalCodes?.[0]?.code).toBe('MXF');
    expect(payload.dataSources?.[0]?.symbolCode).toBe('MTX');
    expect(payload.executionMappings?.[0]?.adapterId).toBe('fubon');
  });

  it('REQ_SourceMapping_UI02_ReorderDataSources_UpdatesPriority', () => {
    const draft = normalizeSourceMapping({
      dataSources: [
        { priority: 1, sourceType: 'LocalTaifexRpt', symbolCode: 'MTX', enabled: true },
        { priority: 2, sourceType: 'BrokerFubon', symbolCode: 'MXF', enabled: true },
      ],
    });
    const moved = reorderDataSources(draft, 0, 1);
    expect(moved.dataSources?.[0]?.symbolCode).toBe('MXF');
    expect(moved.dataSources?.[1]?.symbolCode).toBe('MTX');
    expect(moved.dataSources?.[0]?.priority).toBe(1);
  });

  it('REQ_SourceMapping_UI03_RenderPanel_IncludesTaiwanPresetAndSave', () => {
    const html = renderSourceMappingPanel(emptySourceMappingDraft(), false, 'MTX');
    expect(html).toContain('來源映射');
    expect(html).toContain('套用台灣期貨預設對照');
    expect(html).toContain('儲存來源映射');
    expect(html).toContain('sym-src-save');
  });

  it('REQ_SourceMapping_UI13_StatusMessagePersistsAfterPaint', () => {
    const simulatePaint = (status: SourceMappingPanelStatus) => {
      document.body.innerHTML = renderSourceMappingPanel(emptySourceMappingDraft(), false, 'MTX', status);
    };
    simulatePaint({ message: MAPPING_SAVED_MESSAGE, ok: true });
    const saveMsg = document.getElementById('sym-src-msg');
    expect(saveMsg?.textContent?.trim().length ?? 0).toBeGreaterThan(0);
    expect(saveMsg?.textContent).toBe(MAPPING_SAVED_MESSAGE);

    simulatePaint({ message: PRESET_APPLIED_SAVED_MESSAGE, ok: true });
    const presetMsg = document.getElementById('sym-src-msg');
    expect(presetMsg?.textContent?.trim().length ?? 0).toBeGreaterThan(0);
    expect(presetMsg?.textContent).toBe(PRESET_APPLIED_SAVED_MESSAGE);
  });

  it('REQ_SourceMapping_UI04_ReadFromDom_RoundTrip', () => {
    document.body.innerHTML = renderSourceMappingPanel(
      {
        externalCodes: [{ sourceId: 'taifex', code: 'MTX', note: 'n' }],
        dataSources: [{ priority: 1, sourceType: 'LocalTaifexRpt', symbolCode: 'MTX', enabled: true }],
        executionMappings: [{ adapterId: 'fubon', symbolCode: 'MXF', exchange: 'TAIFEX' }],
        mergeMode: 'MergeByPriority',
      },
      false,
      'MTX',
    );
    const read = readSourceMappingFromDom();
    expect(read.externalCodes?.[0]?.code).toBe('MTX');
    expect(read.executionMappings?.[0]?.symbolCode).toBe('MXF');
  });
});