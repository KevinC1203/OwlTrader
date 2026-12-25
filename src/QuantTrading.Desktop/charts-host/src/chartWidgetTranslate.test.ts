import { describe, expect, it } from 'vitest';
import { owlChartWidgetTranslator } from './chartWidgetTranslate';

describe('owlChartWidgetTranslator', () => {
  it('translates order context-menu keys', () => {
    const t = owlChartWidgetTranslator();
    expect(t('Buy market', 'Buy market', {})).toBe('買進市價');
    expect(t('Trade', 'Trade', {})).toBe('交易');
    expect(t('Order entry is locked by the host', 'Order entry is locked by the host', {})).toBe(
      '主機已鎖定下單',
    );
    expect(t('Unknown key', 'Fallback', {})).toBe('Fallback');
  });

  it('keeps {price} placeholder for limit/stop rows', () => {
    const t = owlChartWidgetTranslator();
    expect(t('Sell limit at {price}', 'Sell limit at {price}', { price: 41160 })).toBe(
      '賣出限價 {price}',
    );
    expect(t('Buy stop at {price}', 'Buy stop at {price}', { price: 41200 })).toBe(
      '買進停損 {price}',
    );
  });
});