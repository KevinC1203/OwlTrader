import { describe, expect, it } from 'vitest';
import {
  resolveEffectiveStorageSourceId,
  resolveQuoteManagerStorageSource,
} from './symbolSettingsQuoteManager';

describe('symbolSettingsQuoteManager storage source', () => {
  it('REQ_QuoteManager_AC18_uses_explicit_storageSourceId', () => {
    expect(resolveEffectiveStorageSourceId({ symbol: 'MTX', storageSourceId: 'taifex' }, null)).toBe('taifex');
  });

  it('REQ_QuoteManager_AC18_falls_back_to_mapping_primary_taifex', () => {
    const mapping = {
      dataSources: [
        { priority: 1, sourceType: 'LocalTaifexRpt', symbolCode: 'MTX', enabled: true },
        { priority: 2, sourceType: 'BrokerFubon', symbolCode: 'MXF', enabled: true },
      ],
    };
    expect(resolveEffectiveStorageSourceId({ symbol: 'MTX' }, mapping)).toBe('taifex');
    expect(resolveQuoteManagerStorageSource({ symbol: 'MTX' }, mapping).sourceId).toBe('taifex');
  });
});