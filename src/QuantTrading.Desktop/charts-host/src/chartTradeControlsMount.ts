/** Where chart trade toggle buttons are mounted (for layout tests). */
export type ChartTradeControlsMountTarget = 'owl-chart-center' | 'chart-workspace';

/**
 * Mount trade toggle buttons inside the chart column, never on #chart-workspace
 * when .owl-chart-center exists (prepend() returns void, so avoid `??` fallback).
 */
export function mountChartTradeControls(
  chartRoot: HTMLElement,
  controls: HTMLElement,
): ChartTradeControlsMountTarget {
  const center = chartRoot.querySelector('.owl-chart-center');
  if (center instanceof HTMLElement) {
    center.prepend(controls);
    return 'owl-chart-center';
  }
  chartRoot.prepend(controls);
  return 'chart-workspace';
}