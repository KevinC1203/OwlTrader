// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));

describe('shell layout', () => {
  it('uses a single top nav with account on the trailing edge and no duplicate chart toolbar row', () => {
    const html = readFileSync(resolve(__dirname, '../index.html'), 'utf8');
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');

    expect(html).not.toContain('owl-chart-toolbar');
    expect(html).not.toContain('id="chart-symbol"');
    expect(html).not.toContain('id="btn-chart-apply"');
    expect(html).toMatch(/class="owl-nav__trailing"[^>]*>[\s\S]*id="chart-account"/);
    expect(html).toMatch(/class="owl-nav__trailing"[^>]*>[\s\S]*id="chart-armed"/);
    expect(html).toMatch(/id="chart-trade-toggles"/);

    expect(css).toMatch(/\.owl-nav__trailing\s*\{[^}]*margin-left:\s*auto/s);
    expect(css).toMatch(/\.owl-nav__account select\s*\{[^}]*max-width:\s*min\(480px,\s*42vw\)/s);
    expect(html).toMatch(/class="oac-select owl-nav__account-select"[^>]*>[\s\S]*<select id="chart-account"[\s\S]*class="oac-chev owl-nav__account-chev"[\s\S]*<svg/s);
    expect(css).toMatch(/#shell\.oac-widget \.owl-nav__account select\s*\{[^}]*padding:\s*0 28px 0 10px/s);
    expect(css).toMatch(/\.owl-nav__account-select > \.owl-nav__account-chev/);
    expect(css).toMatch(/\.owl-nav__chart-toggles/);
    expect(css).not.toMatch(/\.owl-chart-toolbar\s*\{/);
    expect(css).toMatch(/#terminal \.oac-sym__ex\s*\{[^}]*display:\s*none !important/s);
    expect(css).toMatch(/\.owl-chart-topbar-meta\s*\{[^}]*max-width:\s*92px/s);
  });

  it('includes 策略中心 scanner workspace navigation button, page container, and virtual table horizontal scroll CSS', () => {
    const html = readFileSync(resolve(__dirname, '../index.html'), 'utf8');
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');

    expect(html).toContain('data-page="scanner"');
    expect(html).toContain('id="page-scanner"');
    expect(html).toContain('策略中心');
    expect(css).toMatch(/\.owl-scanner-vtable__header[^}]*min-width:\s*max-content/s);
    expect(css).toMatch(/\.owl-scanner-mode-badge--sim/);
    expect(css).toMatch(/\.owl-scanner-mode-badge--live/);
  });
});