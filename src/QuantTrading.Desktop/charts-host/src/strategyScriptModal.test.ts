import { describe, expect, it } from 'vitest';
import { STRATEGY_BASE_STARTER, STRATEGY_SCRIPT_TEMPLATES } from './strategyScriptModal';

describe('strategyScriptModal', () => {
  it('starter template uses Param DSL without optimization bounds in code', () => {
    expect(STRATEGY_BASE_STARTER).toContain('[Param]');
    expect(STRATEGY_BASE_STARTER).not.toContain('Min =');
    expect(STRATEGY_BASE_STARTER).toContain('StrategyBase');
    expect(STRATEGY_BASE_STARTER).toContain('EMA(Close');
  });

  it('ships two script templates', () => {
    expect(STRATEGY_SCRIPT_TEMPLATES).toHaveLength(2);
    expect(STRATEGY_SCRIPT_TEMPLATES[0]?.label).toContain('均線交叉');
    expect(STRATEGY_SCRIPT_TEMPLATES[1]?.source).toContain('SetStopLoss');
  });
});