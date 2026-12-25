// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { mountChartTradeControls } from './chartTradeControlsMount';

describe('mountChartTradeControls', () => {
  it('mounts inside .owl-chart-center when present, not on #chart-workspace', () => {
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
    expect(workspace.contains(controls)).toBe(true);
    expect(workspace.firstElementChild).toBe(row);
    expect(center.firstElementChild).toBe(controls);
  });

  it('falls back to chart root only when .owl-chart-center is missing', () => {
    const workspace = document.createElement('div');
    workspace.id = 'chart-workspace';
    const controls = document.createElement('div');
    const target = mountChartTradeControls(workspace, controls);
    expect(target).toBe('chart-workspace');
    expect(workspace.firstElementChild).toBe(controls);
  });
});