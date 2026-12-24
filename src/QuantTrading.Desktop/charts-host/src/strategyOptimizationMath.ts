export type OptimizerParamRow = {
  enabled: boolean;
  start: number;
  end: number;
  step: number;
};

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