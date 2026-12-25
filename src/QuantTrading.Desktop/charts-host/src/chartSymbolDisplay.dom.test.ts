// @vitest-environment happy-dom
import { describe, expect, it, afterEach } from 'vitest';
import { mountChartSymbolDisplay } from './chartSymbolDisplay';

describe('chartSymbolDisplay DOM', () => {
  let root: HTMLElement;

  afterEach(() => {
    root?.remove();
  });

  it('renders canvas legend and topbar meta with ellipsis-friendly title', () => {
    root = document.createElement('div');
    root.className = 'oac-widget';
    root.innerHTML = `
      <div class="oac-topbar">
        <div class="oac-sym">
          <input class="oac-sym__input" type="text" value="TX" />
          <span class="oac-sym__ex">TAIFEX</span>
        </div>
      </div>
      <div class="oac-chart"></div>
    `;
    document.body.append(root);

    const handle = mountChartSymbolDisplay(root, () => ({
      symbol: 'TX',
      displayName: '台指期貨',
      exchange: 'TAIFEX',
      interval: '1m',
    }));

    const legend = root.querySelector('.owl-chart-instrument-legend');
    expect(legend?.textContent).toBe('TX · 台指期貨 · 1m · TAIFEX');
    expect(legend?.getAttribute('title')).toBe('TX · 台指期貨 · 1m · TAIFEX');

    const meta = root.querySelector('.owl-chart-topbar-meta') as HTMLElement;
    expect(meta.textContent).toBe('台指期貨');
    expect(meta.title).toBe('台指期貨 · TAIFEX');
    expect(root.querySelector('.oac-sym__ex')?.hasAttribute('hidden')).toBe(true);

    const nativeEx = root.querySelector('.oac-sym__ex') as HTMLElement;
    nativeEx.removeAttribute('hidden');
    handle.update();
    expect(nativeEx.hasAttribute('hidden')).toBe(true);
    expect(meta.textContent).toBe('台指期貨');
    handle.destroy();
    expect(root.querySelector('.owl-chart-instrument-legend')).toBeNull();
    expect(root.querySelector('.owl-chart-topbar-meta')).toBeNull();
  });

  it('omits duplicate display segment in legend when name equals symbol', () => {
    root = document.createElement('div');
    root.className = 'oac-widget';
    root.innerHTML = `<div class="oac-sym"><input class="oac-sym__input" /></div><div class="oac-chart"></div>`;
    document.body.append(root);

    const handle = mountChartSymbolDisplay(root, () => ({
      symbol: 'TX',
      displayName: 'TX',
      exchange: 'TAIFEX',
      interval: '5m',
    }));

    expect(root.querySelector('.owl-chart-instrument-legend')?.textContent).toBe('TX · 5m · TAIFEX');
    handle.destroy();
  });

  it('updates legend on interval change while badge stays displayName-only', () => {
    root = document.createElement('div');
    root.className = 'oac-widget';
    root.innerHTML = `
      <div class="oac-sym"><input class="oac-sym__input" /><span class="oac-sym__ex">TAIFEX</span></div>
      <div class="oac-chart"></div>`;
    document.body.append(root);

    let interval = '1m';
    const handle = mountChartSymbolDisplay(root, () => ({
      symbol: 'TX',
      displayName: '臺股期貨',
      exchange: 'TAIFEX',
      interval,
    }));

    interval = '5m';
    handle.update();
    expect(root.querySelector('.owl-chart-instrument-legend')?.textContent).toBe('TX · 臺股期貨 · 5m · TAIFEX');
    const meta = root.querySelector('.owl-chart-topbar-meta') as HTMLElement;
    expect(meta.textContent).toBe('臺股期貨');
    expect(meta.title).toBe('臺股期貨 · TAIFEX');
    handle.destroy();
  });
});