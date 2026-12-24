// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));

describe('strategyOptimizerModal', () => {
  it('shell css hides owl-modal with display none', () => {
    const css = readFileSync(resolve(__dirname, 'shell.css'), 'utf8');
    expect(css).toMatch(/\.owl-modal\[hidden\][\s\S]*display:\s*none\s*!important/i);
  });

  it('optimization modal module exports mount function', async () => {
    const mod = await import('./strategyOptimizerModal');
    expect(typeof mod.mountStrategyOptimizerModal).toBe('function');
  });
});