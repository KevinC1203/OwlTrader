/** Where chart trade toggle buttons are mounted (for layout tests). */
export type ChartTradeControlsMountTarget =
  | 'owl-nav__chart-toggles'
  | 'owl-chart-center'
  | 'chart-workspace';

const NAV_TOGGLES_ID = 'chart-trade-toggles';

/**
 * Mount trade toggles in the top nav beside 「啟用圖表下單」 (preferred), never over the chart toolbar.
 */
export function mountChartTradeControls(
  chartRoot: HTMLElement,
  controls: HTMLElement,
): ChartTradeControlsMountTarget {
  const navSlot = document.getElementById(NAV_TOGGLES_ID);
  if (navSlot) {
    navSlot.replaceChildren(controls);
    return 'owl-nav__chart-toggles';
  }

  const center = chartRoot.querySelector('.owl-chart-center');
  if (center instanceof HTMLElement) {
    center.prepend(controls);
    return 'owl-chart-center';
  }
  chartRoot.prepend(controls);
  return 'chart-workspace';
}