import { describe, expect, it } from 'vitest';
import { darkTheme } from 'openalgo-charts';
import {
  CHART_BUY_SELL_COLORS,
  buildChartPlaceOrderBody,
  normalizedTimeInForce,
} from './chartOrderEntryModel';

describe('chartOrderEntryModel', () => {
  it('REQ011_AC01_BuySellColors_MatchOpenAlgoDarkThemeBuySellButtons', () => {
    expect(CHART_BUY_SELL_COLORS.buy).toBe(darkTheme.buy);
    expect(CHART_BUY_SELL_COLORS.sell).toBe(darkTheme.sell);
  });

  it('REQ002_AC02_NormalizedTif_MarketAndRangeMarket_DisablesRod', () => {
    expect(normalizedTimeInForce('MARKET', 'DAY')).toBe('IOC');
    expect(normalizedTimeInForce('RANGE_MARKET', 'DAY')).toBe('IOC');
    expect(normalizedTimeInForce('LIMIT', 'DAY')).toBe('DAY');
  });

  const base = {
    symbol: 'TX-202612',
    exchange: 'TAIFEX',
    accountId: 'acct-1',
    side: 'BUY' as const,
    sessionOverride: 'Auto',
    futOptOrderType: 'Auto',
    qty: 2,
    price: 21000,
  };

  it('REQ011_AC03_PlaceBody_LimitRod', () => {
    const body = buildChartPlaceOrderBody({
      ...base,
      type: 'LIMIT',
      timeInForce: 'DAY',
    });
    expect(body).toMatchObject({
      type: 'LIMIT',
      timeInForce: 'DAY',
      price: 21000,
      side: 'BUY',
      qty: 2,
    });
  });

  it('REQ002_AC04_PlaceBody_MarketIoc', () => {
    const body = buildChartPlaceOrderBody({
      ...base,
      type: 'MARKET',
      timeInForce: 'IOC',
      price: undefined,
    });
    expect(body.type).toBe('MARKET');
    expect(body.timeInForce).toBe('IOC');
    expect(body.price).toBeUndefined();
  });

  it('REQ011_AC05_PlaceBody_RangeMarketIoc', () => {
    const body = buildChartPlaceOrderBody({
      ...base,
      type: 'RANGE_MARKET',
      timeInForce: 'IOC',
      price: undefined,
    });
    expect(body.type).toBe('RANGE_MARKET');
    expect(body.timeInForce).toBe('IOC');
    expect(body.price).toBeUndefined();
  });

  it('REQ011_AC06_PlaceBody_LimitFok', () => {
    const body = buildChartPlaceOrderBody({
      ...base,
      type: 'LIMIT',
      timeInForce: 'FOK',
    });
    expect(body.timeInForce).toBe('FOK');
  });

  it('REQ002_AC07_PlaceBody_MarketCoercesRodToIoc', () => {
    const body = buildChartPlaceOrderBody({
      ...base,
      type: 'MARKET',
      timeInForce: 'DAY',
      price: undefined,
    });
    expect(body.timeInForce).toBe('IOC');
  });
});