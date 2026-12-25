export type ChartToastKind = 'info' | 'ok' | 'error';

let host: HTMLElement | null = null;
let hideTimer: ReturnType<typeof setTimeout> | undefined;

function ensureHost(chartRoot: HTMLElement): HTMLElement {
  if (host?.isConnected) return host;
  host = document.createElement('div');
  host.className = 'owl-chart-toast-host';
  host.setAttribute('aria-live', 'polite');
  chartRoot.append(host);
  return host;
}

export function showChartTradingToast(
  chartRoot: HTMLElement,
  message: string,
  kind: ChartToastKind = 'info',
): void {
  const el = ensureHost(chartRoot);
  el.className = `owl-chart-toast-host owl-chart-toast--${kind}`;
  el.textContent = message;
  if (hideTimer) clearTimeout(hideTimer);
  hideTimer = globalThis.setTimeout(() => {
    el.textContent = '';
    el.className = 'owl-chart-toast-host';
  }, 4500);
}

export function destroyChartTradingToast(): void {
  if (hideTimer) clearTimeout(hideTimer);
  hideTimer = undefined;
  host?.remove();
  host = null;
}