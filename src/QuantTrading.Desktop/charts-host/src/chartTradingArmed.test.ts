// @vitest-environment happy-dom
import { describe, expect, it, beforeEach } from 'vitest';
import { isChartTradingArmed, requireChartTradingArmed } from './chartTradingArmed';

describe('chartTradingArmed', () => {
  beforeEach(() => {
    document.body.innerHTML = '<div id="chart-workspace"></div><input type="checkbox" id="chart-armed" />';
  });

  it('requires arming before chart order actions', () => {
    const root = document.getElementById('chart-workspace')!;
    expect(requireChartTradingArmed(root)).toBe(false);
    (document.getElementById('chart-armed') as HTMLInputElement).checked = true;
    expect(isChartTradingArmed()).toBe(true);
    expect(requireChartTradingArmed(root)).toBe(true);
  });
});