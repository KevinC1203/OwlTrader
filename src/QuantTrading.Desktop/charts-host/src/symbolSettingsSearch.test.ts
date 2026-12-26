import { describe, expect, it } from 'vitest';
import {
  SYMBOL_SEARCH_SOURCE_OPTIONS,
  buildSymbolSearchQueryParams,
  formatSymbolSearchHitSecondary,
  formatSymbolSearchSourceLabel,
  mappedSourceBadgeLabels,
} from './symbolSettingsSearch';

describe('symbolSettingsSearch', () => {
  it('REQ_SymbolSettings_AC38_SourceOptions_IncludesAllBrokerLocal', () => {
    const values = SYMBOL_SEARCH_SOURCE_OPTIONS.map((o) => o.value);
    expect(values).toEqual(['all', 'broker', 'local']);
  });

  it('REQ_SymbolSettings_AC39_BuildQueryParams_IncludesSource', () => {
    expect(buildSymbolSearchQueryParams('tx', 'broker')).toBe('q=tx&source=broker');
    expect(buildSymbolSearchQueryParams('  ', 'local')).toBe('source=local');
    expect(buildSymbolSearchQueryParams('台指', 'all')).toBe('q=%E5%8F%B0%E6%8C%87&source=all');
  });

  it('REQ_SymbolSettings_AC40_SourceLabels_MapToTraditionalChinese', () => {
    expect(formatSymbolSearchSourceLabel('local', null)).toBe('本機');
    expect(formatSymbolSearchSourceLabel('broker', null)).toBe('富邦 API');
    expect(formatSymbolSearchSourceLabel('custom', null)).toBe('自訂');
    expect(formatSymbolSearchHitSecondary({
      symbol: 'TXFA6',
      name: '臺股期貨',
      exchange: 'TAIFEX',
      source: 'local',
    })).toContain('本機');
  });

  it('REQ_SourceMapping_UI12_MappedSourceBadges_ExtractLabels', () => {
    expect(
      mappedSourceBadgeLabels({ symbol: 'MTX', mappedSources: ['TAIFEX', '富邦'] }),
    ).toEqual(['TAIFEX', '富邦']);
  });
});