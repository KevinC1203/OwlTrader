import { describe, expect, it } from 'vitest';
import { STRATEGY_BASE_STARTER } from './strategyScriptModal';

describe('strategyScriptModal', () => {
  it('starter template includes Strategy and Parameter attributes', () => {
    expect(STRATEGY_BASE_STARTER).toContain('[Strategy(');
    expect(STRATEGY_BASE_STARTER).toContain('[Parameter(');
    expect(STRATEGY_BASE_STARTER).toContain('StrategyBase');
  });
});