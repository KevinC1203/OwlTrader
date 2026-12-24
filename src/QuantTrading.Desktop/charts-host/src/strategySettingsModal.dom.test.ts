// @vitest-environment happy-dom
import { describe, expect, it, vi } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { defaultChartStrategyEntry, type ChartStrategyDocument } from './strategyListPanel';
import { mountStrategySettingsModal } from './strategySettingsModal';

const __dirname = dirname(fileURLToPath(import.meta.url));

describe('strategySettingsModal DOM', () => {
  it('closed modal uses display:none so overlay does not block clicks', () => {
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');
    expect(css).toMatch(/\.owl-strategy-modal\[hidden\]\s*\{[^}]*display:\s*none\s*!important/i);
  });

  it('switching tabs does not clear fields on other tabs before save', async () => {
    const host = document.createElement('div');
    document.body.append(host);
    const saved: unknown[] = [];
    const modal = mountStrategySettingsModal(host, {
      registered: [
        {
          id: 'sma-cross',
          displayName: 'SMA',
          description: '',
          parameters: [
            { name: 'FastLength', displayName: 'Fast', kind: 'Int32', defaultValue: '10' },
            { name: 'SlowLength', displayName: 'Slow', kind: 'Int32', defaultValue: '30' },
          ],
        },
      ],
      localInstruments: ['TX'],
      getAccountId: () => 'paper',
      onSave: async (entry) => {
        saved.push(entry);
      },
    });

    const entry = defaultChartStrategyEntry('TX');
    entry.startDateTaipei = '2026-01-01';
    entry.endDateTaipei = '2026-01-31';
    entry.continuousRolloverEnabled = true;
    entry.virtualPositionManagementEnabled = true;
    entry.strategyParameters = { FastLength: '5', SlowLength: '15' };
    const doc: ChartStrategyDocument = { entries: [entry] };

    modal.open(entry, doc);

    const overlay = host.querySelector('.owl-strategy-modal') as HTMLElement;
    expect(overlay.hidden).toBe(false);

    const dataTab = overlay.querySelector('[data-tab="data"]') as HTMLElement;
    dataTab.click();
    const costTab = overlay.querySelector('[data-tab="cost"]') as HTMLElement;
    costTab.click();
    const execTab = overlay.querySelector('[data-tab="execution"]') as HTMLElement;
    execTab.click();
    const stratTab = overlay.querySelector('[data-tab="strategy"]') as HTMLElement;
    stratTab.click();

    await overlay.querySelector('[data-save]')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));

    expect(saved).toHaveLength(1);
    const out = saved[0] as typeof entry;
    expect(out.startDateTaipei).toBe('2026-01-01');
    expect(out.endDateTaipei).toBe('2026-01-31');
    expect(out.continuousRolloverEnabled).toBe(true);
    expect(out.virtualPositionManagementEnabled).toBe(true);
    expect(out.strategyParameters.FastLength).toBe('5');
    expect(out.strategyParameters.SlowLength).toBe('15');

    modal.destroy();
    host.remove();
  });
});