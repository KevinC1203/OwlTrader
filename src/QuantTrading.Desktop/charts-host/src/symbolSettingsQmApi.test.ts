import { describe, expect, it, vi } from 'vitest';
import { deleteSlotData, slotCacheKey, slotQueryForSymbol } from './symbolSettingsQmApi';
import * as settingsApi from './settingsApi';

describe('symbolSettingsQmApi', () => {
  it('REQ_QuoteManager_AC12_slotCacheKey_normalizes_case', () => {
    expect(slotCacheKey('Fubon', 'txfa7')).toBe('fubon:TXFA7');
  });

  it('REQ_QuoteManager_AC12_slotQueryForSymbol_uses_storage_fields', () => {
    expect(
      slotQueryForSymbol({
        symbol: 'TX_CONT',
        storageSourceId: 'custom',
        symbolRoot: 'TX',
      }),
    ).toEqual({ source: 'custom', symbol: 'TX_CONT' });
  });

  it('REQ_QuoteManager_AC12_deleteSlotData_includes_resolution', async () => {
    const spy = vi.spyOn(settingsApi, 'deleteApi').mockResolvedValue(undefined);
    await deleteSlotData('custom', 'TXFA7', 'bar', '1m');
    expect(spy).toHaveBeenCalledWith('/api/marketdata/data?source=custom&symbol=TXFA7&kind=bar&resolution=1m');
    spy.mockRestore();
  });
});