// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { mountChartTradeControls } from './chartTradeControlsMount';

describe('mountChartTradeControls', () => {
  it('prefers the top-nav slot beside 啟用圖表下單', () => {
    document.body.innerHTML = `
      <div id="chart-trade-toggles" class="owl-nav__chart-toggles"></div>
      <div id="chart-workspace"></div>`;
    const workspace = document.getElementById('chart-workspace')!;
    const controls = document.createElement('div');
    controls.className = 'owl-chart-trade-controls';

    const target = mountChartTradeControls(workspace, controls);

    expect(target).toBe('owl-nav__chart-toggles');
    const navSlot = document.getElementById('chart-trade-toggles')!;
    expect(navSlot.contains(controls)).toBe(true);
    expect(workspace.contains(controls)).toBe(false);
  });

  it('mounts inside .owl-chart-center when nav slot is absent', () => {
    document.body.innerHTML = '';
    const workspace = document.createElement('div');
    workspace.id = 'chart-workspace';
    const row = document.createElement('div');
    row.className = 'owl-chart-row';
    const center = document.createElement('div');
    center.className = 'owl-chart-center';
    const terminal = document.createElement('div');
    terminal.id = 'terminal';
    center.append(terminal);
    row.append(center);
    workspace.append(row);

    const controls = document.createElement('div');
    controls.className = 'owl-chart-trade-controls';

    const target = mountChartTradeControls(workspace, controls);

    expect(target).toBe('owl-chart-center');
    expect(center.contains(controls)).toBe(true);
    expect(workspace.firstElementChild).toBe(row);
    expect(center.firstElementChild).toBe(controls);
  });

  it('falls back to chart root only when nav slot and center are missing', () => {
    const workspace = document.createElement('div');
    workspace.id = 'chart-workspace';
    const controls = document.createElement('div');
    const target = mountChartTradeControls(workspace, controls);
    expect(target).toBe('chart-workspace');
    expect(workspace.firstElementChild).toBe(controls);
  });
});