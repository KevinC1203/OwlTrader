import type { SeriesMarker } from 'openalgo-charts';
import type { TradePointDto } from './strategyListPanel';

export function intervalToSeconds(interval: string): number {
  const key = interval.trim().toLowerCase();
  switch (key) {
    case '1m':
      return 60;
    case '3m':
      return 180;
    case '5m':
      return 300;
    case '15m':
      return 900;
    case '30m':
      return 1800;
    case '1h':
    case '60m':
      return 3600;
    case '2h':
      return 7200;
    case '4h':
      return 14_400;
    case '1d':
      return 86_400;
    case '1w':
      return 7 * 86_400;
    default:
      return 60;
  }
}

export function snapToBarOpen(timeUtcSeconds: number, intervalSeconds: number): number {
  if (!Number.isFinite(timeUtcSeconds) || intervalSeconds <= 0) return timeUtcSeconds;
  const aligned = timeUtcSeconds - (timeUtcSeconds % intervalSeconds);
  return aligned < 0 ? 0 : aligned;
}

export function alignTradePoints(points: TradePointDto[] | null | undefined, interval: string): TradePointDto[] {
  if (!points?.length) return [];
  const step = intervalToSeconds(interval);
  return [...points]
    .map((point) => ({
      ...point,
      timeUtcSeconds: snapToBarOpen(Number(point.timeUtcSeconds), step),
    }))
    .sort((a, b) => a.timeUtcSeconds - b.timeUtcSeconds || String(a.label).localeCompare(String(b.label)));
}

export function normalizeTradeKind(kind: unknown): string {
  if (typeof kind === 'string') return kind.replace(/[^a-z]/gi, '').toLowerCase();
  if (typeof kind === 'number' && Number.isFinite(kind)) {
    switch (kind) {
      case 0:
        return 'longentry';
      case 1:
        return 'shortentry';
      case 2:
        return 'longexit';
      case 3:
        return 'shortexit';
      default:
        return '';
    }
  }
  return '';
}

export function tradePointsToMarkers(points: TradePointDto[] | null | undefined, interval: string): SeriesMarker[] {
  if (!points?.length) return [];
  const up = '#3dd68c';
  const down = '#f07178';
  const exitColor = '#e6c07b';
  const aligned = alignTradePoints(points, interval);

  return aligned.map((point, index) => {
    const kind = normalizeTradeKind(point.kind);
    const time = Number(point.timeUtcSeconds);
    const text = String(point.label ?? '');
    const base = {
      time: Number.isFinite(time) ? time : 0,
      size: 'small' as const,
      id: `sig-${index}`,
    };

    if (kind === 'longentry') {
      return { ...base, position: 'belowBar' as const, shape: 'arrowUp' as const, color: up, text };
    }
    if (kind === 'shortentry') {
      return { ...base, position: 'aboveBar' as const, shape: 'arrowDown' as const, color: down, text };
    }
    if (kind === 'longexit') {
      return { ...base, position: 'aboveBar' as const, shape: 'labelDown' as const, color: exitColor, text };
    }
    if (kind === 'shortexit') {
      return { ...base, position: 'belowBar' as const, shape: 'labelUp' as const, color: exitColor, text };
    }
    return { ...base, position: 'inBar' as const, shape: 'circle' as const, color: exitColor, text: text || '?' };
  });
}

export function formatBacktestRanAtTaipei(iso: string | null | undefined): string {
  if (!iso) return '尚未執行回測';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  const formatted = date.toLocaleString('sv-SE', { timeZone: 'Asia/Taipei', hour12: false });
  return `${formatted.replaceAll('-', '/')} UTC+8`;
}