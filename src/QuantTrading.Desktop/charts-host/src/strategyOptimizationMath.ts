export type OptimizerParamRow = {
  enabled: boolean;
  start: number;
  end: number;
  step: number;
};

/** UI-only defaults when strategy metadata has no Min/Max/Step (e.g. `[Param]`). */
export function defaultOptimizationRange(
  defaultValue: string,
  kind: string,
  min?: number | null,
  max?: number | null,
  step?: number | null,
): { start: number; end: number; step: number } {
  const num = Number(defaultValue);
  const hasLegacyBounds = min != null || max != null || step != null;
  if (hasLegacyBounds) {
    const stepVal = step != null && step > 0 ? step : 1;
    const start = min != null ? min : Number.isFinite(num) ? Math.max(kind === 'Int32' ? 1 : 0, num - stepVal * 2) : 0;
    const end = max != null ? max : Number.isFinite(num) ? num + stepVal * 4 : 10;
    return { start, end, step: stepVal };
  }

  if (kind === 'Int32' && Number.isFinite(num)) {
    const span = Math.max(4, Math.round(Math.abs(num) * 0.5));
    const rawStart = Math.round(num - span);
    const start = num > 0 ? Math.max(1, rawStart) : rawStart;
    const end = Math.round(num + span);
    return { start, end: Math.max(start, end), step: 1 };
  }

  if ((kind === 'Double' || kind === 'Decimal') && Number.isFinite(num)) {
    const mag = Math.max(0.25, Math.abs(num) * 0.5);
    const stepVal = Math.abs(num) >= 5 ? 0.5 : Math.abs(num) >= 1 ? 0.25 : 0.1;
    const rawStart = num - mag;
    const start = num > 0 ? Math.max(stepVal, Number(rawStart.toFixed(4))) : Number(rawStart.toFixed(4));
    return {
      start,
      end: Number((num + mag * 2).toFixed(4)),
      step: stepVal,
    };
  }

  return { start: 0, end: 10, step: 1 };
}

export function countValuesForRange(row: OptimizerParamRow): number {
  if (!row.enabled) return 1;
  const { start, end, step } = row;
  if (!Number.isFinite(start) || !Number.isFinite(end) || !Number.isFinite(step) || step <= 0) {
    return 1;
  }
  const lo = Math.min(start, end);
  const hi = Math.max(start, end);
  return Math.max(1, Math.floor((hi - lo) / step) + 1);
}

export function totalSimulationCount(rows: OptimizerParamRow[]): number {
  const enabled = rows.filter((r) => r.enabled);
  if (enabled.length === 0) return 1;
  return enabled.reduce((product, row) => product * countValuesForRange(row), 1);
}

export function formatSimulationCount(n: number): string {
  if (!Number.isFinite(n) || n < 0) return '0';
  if (n > 1e12) {
    const exp = Math.floor(Math.log10(n));
    const mantissa = n / 10 ** exp;
    return `${mantissa.toFixed(2)} × 10^${exp}`;
  }
  return Math.round(n).toLocaleString('en-US');
}