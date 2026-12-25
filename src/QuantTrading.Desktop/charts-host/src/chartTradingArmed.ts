import { showChartTradingToast } from './chartTradingToast';

export function isChartTradingArmed(): boolean {
  const checkbox = document.getElementById('chart-armed') as HTMLInputElement | null;
  if (checkbox) return checkbox.checked;
  return (globalThis as { __OWL_CHART_ARMED__?: boolean }).__OWL_CHART_ARMED__ === true;
}

export function requireChartTradingArmed(chartRoot: HTMLElement): boolean {
  if (isChartTradingArmed()) return true;
  showChartTradingToast(chartRoot, '請先勾選「啟用圖表下單」後再送出委託', 'error');
  return false;
}