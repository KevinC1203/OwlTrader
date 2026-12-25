import { describe, expect, it } from 'vitest';
import {
  effectiveDisplayName,
  formatChartLegendLine,
  formatToolbarBadgeLabel,
  formatToolbarBadgeTooltip,
  mergeDisplayNameHint,
} from './chartSymbolDisplay';

describe('chartSymbolDisplay formatting', () => {
  it('effectiveDisplayName omits empty or symbol-identical names', () => {
    expect(effectiveDisplayName('TX', '')).toBe('');
    expect(effectiveDisplayName('TX', 'TX')).toBe('');
    expect(effectiveDisplayName('tx', 'TX')).toBe('');
    expect(effectiveDisplayName('TX', '台指期貨')).toBe('台指期貨');
  });

  it('formatChartLegendLine deduplicates displayName and joins segments', () => {
    expect(
      formatChartLegendLine({
        symbol: 'TX',
        displayName: '台指期貨',
        interval: '1m',
        exchange: 'TAIFEX',
      }),
    ).toBe('TX · 台指期貨 · 1m · TAIFEX');
    expect(
      formatChartLegendLine({
        symbol: 'TX_CONT',
        displayName: '台指連續月',
        interval: '1m',
        exchange: 'TAIFEX',
      }),
    ).toBe('TX_CONT · 台指連續月 · 1m · TAIFEX');
    expect(
      formatChartLegendLine({
        symbol: '2330',
        displayName: '台積電',
        interval: '1m',
        exchange: 'TWSE',
      }),
    ).toBe('2330 · 台積電 · 1m · TWSE');
    expect(
      formatChartLegendLine({
        symbol: 'TX',
        displayName: 'TX',
        interval: '1m',
        exchange: 'TAIFEX',
      }),
    ).toBe('TX · 1m · TAIFEX');
  });

  it('formatToolbarBadgeLabel is compact; tooltip keeps displayName · exchange', () => {
    expect(formatToolbarBadgeLabel('臺股期貨', 'TAIFEX')).toBe('臺股期貨');
    expect(formatToolbarBadgeTooltip('臺股期貨', 'TAIFEX')).toBe('臺股期貨 · TAIFEX');
    expect(formatToolbarBadgeLabel('', 'TAIFEX')).toBe('TAIFEX');
    expect(formatToolbarBadgeTooltip('', 'TAIFEX')).toBe('TAIFEX');
    expect(formatToolbarBadgeLabel('台積電', 'TWSE')).toBe('台積電');
    expect(formatToolbarBadgeTooltip('台積電', 'TWSE')).toBe('台積電 · TWSE');
  });

  it('mergeDisplayNameHint prefers API name then local hint', () => {
    expect(mergeDisplayNameHint('台指期貨', '臨時名稱')).toBe('台指期貨');
    expect(mergeDisplayNameHint('', '商品頁名稱')).toBe('商品頁名稱');
  });
});