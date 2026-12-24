import { describe, expect, it } from 'vitest';
import { countValuesForRange, formatSimulationCount, totalSimulationCount } from './strategyOptimizationMath';

describe('strategyOptimizationMath', () => {
  it('computes per-row step counts and product simulation count', () => {
    expect(countValuesForRange({ enabled: false, start: 1, end: 10, step: 1 })).toBe(1);
    expect(countValuesForRange({ enabled: true, start: 1, end: 10, step: 3 })).toBe(4);
    expect(
      totalSimulationCount([
        { enabled: true, start: 1, end: 3, step: 1 },
        { enabled: true, start: 10, end: 12, step: 1 },
        { enabled: false, start: 0, end: 1, step: 1 },
      ]),
    ).toBe(9);
  });

  it('scales to many parameter rows without overflow in JS number', () => {
    const rows = Array.from({ length: 50 }, () => ({ enabled: true, start: 1, end: 2, step: 1 }));
    expect(totalSimulationCount(rows)).toBe(Math.pow(2, 50));
  });

  it('formats large simulation counts with locale or scientific notation', () => {
    expect(formatSimulationCount(5_942_595)).toBe('5,942,595');
    expect(formatSimulationCount(5.942595005035401e46)).toMatch(/× 10\^46$/);
  });
});