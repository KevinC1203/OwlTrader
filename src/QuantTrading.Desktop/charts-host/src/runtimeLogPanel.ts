import { apiBase } from './settingsApi';
import type {
  RuntimeLogCategory,
  RuntimeLogCategoryFilter,
  RuntimeLogEntry,
  RuntimeLogLevel,
  RuntimeLogLevelFilter,
  RuntimeLogViewState,
} from './runtimeLogTypes';

export const CATEGORY_LABELS: Record<RuntimeLogCategory, string> = {
  system: '系統',
  api: 'API',
  strategy: '策略',
};

export const LEVEL_LABELS: Record<RuntimeLogLevel, string> = {
  debug: 'DEBUG',
  info: 'INFO',
  warn: 'WARN',
  error: 'ERROR',
};

export function formatLogTimeTaipei(timestampUtc: string): string {
  const date = new Date(timestampUtc);
  if (Number.isNaN(date.getTime())) {
    return timestampUtc;
  }
  const parts = new Intl.DateTimeFormat('zh-TW', {
    timeZone: 'Asia/Taipei',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    fractionalSecondDigits: 3,
    hour12: false,
  }).formatToParts(date);
  const pick = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((p) => p.type === type)?.value ?? '';
  return `${pick('hour')}:${pick('minute')}:${pick('second')}.${pick('fractionalSecond')}`;
}

export function matchesClientFilters(
  entry: RuntimeLogEntry,
  state: RuntimeLogViewState,
): boolean {
  if (state.category !== 'all' && entry.category !== state.category) {
    return false;
  }

  if (state.level === 'error' && entry.level !== 'error') {
    return false;
  }
  if (state.level === 'warn' && entry.level !== 'warn' && entry.level !== 'error') {
    return false;
  }
  if (state.level === 'info' && entry.level === 'debug') {
    return false;
  }

  const q = state.query.trim().toLowerCase();
  if (!q) {
    return true;
  }

  const detailText =
    entry.detail === undefined || entry.detail === null ? '' : JSON.stringify(entry.detail).toLowerCase();
  return (
    entry.message.toLowerCase().includes(q)
    || entry.source.toLowerCase().includes(q)
    || detailText.includes(q)
  );
}

export function levelBadgeClass(level: RuntimeLogLevel): string {
  switch (level) {
    case 'error':
      return 'owl-log-level owl-log-level--error';
    case 'warn':
      return 'owl-log-level owl-log-level--warn';
    case 'debug':
      return 'owl-log-level owl-log-level--debug';
    default:
      return 'owl-log-level owl-log-level--info';
  }
}

export function categoryBadgeClass(category: RuntimeLogCategory): string {
  return `owl-log-category owl-log-category--${category}`;
}

export type RuntimeLogPollResult = {
  entries: RuntimeLogEntry[];
  latestId: number;
};

export async function fetchRuntimeLogs(params: {
  sinceId?: number;
  category?: RuntimeLogCategoryFilter;
  level?: RuntimeLogLevelFilter;
  query?: string;
  limit?: number;
}): Promise<RuntimeLogPollResult> {
  const search = new URLSearchParams();
  search.set('category', params.category ?? 'all');
  search.set('level', params.level ?? 'all');
  search.set('sinceId', String(params.sinceId ?? 0));
  search.set('limit', String(params.limit ?? 500));
  if (params.query?.trim()) {
    search.set('q', params.query.trim());
  }

  const response = await fetch(`${apiBase()}/api/logs?${search.toString()}`);
  if (!response.ok) {
    throw new Error(`Log fetch failed (${response.status})`);
  }

  const json = (await response.json()) as { entries?: RuntimeLogEntry[]; latestId?: number };
  return {
    entries: json.entries ?? [],
    latestId: json.latestId ?? 0,
  };
}

export async function clearRuntimeLogs(category?: RuntimeLogCategoryFilter): Promise<void> {
  const suffix =
    category && category !== 'all' ? `?category=${encodeURIComponent(category)}` : '';
  const response = await fetch(`${apiBase()}/api/logs/clear${suffix}`, { method: 'POST' });
  if (!response.ok) {
    throw new Error(`Clear logs failed (${response.status})`);
  }
}

export function escapeLogHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

export function renderLogRowHtml(entry: RuntimeLogEntry, expanded: boolean): string {
  const detail =
    entry.detail === undefined || entry.detail === null
      ? ''
      : `<pre class="owl-log-detail" hidden>${escapeLogHtml(JSON.stringify(entry.detail, null, 2))}</pre>`;
  const hasDetail = detail.length > 0;
  return `<tr class="owl-log-row" data-log-id="${entry.id}" data-has-detail="${hasDetail ? '1' : '0'}">
    <td class="owl-log-time owl-tabnum">${escapeLogHtml(formatLogTimeTaipei(entry.timestampUtc))}</td>
    <td><span class="${categoryBadgeClass(entry.category)}">${escapeLogHtml(CATEGORY_LABELS[entry.category])}</span></td>
    <td><span class="${levelBadgeClass(entry.level)}">${escapeLogHtml(LEVEL_LABELS[entry.level])}</span></td>
    <td class="owl-log-source">${escapeLogHtml(entry.source)}</td>
    <td class="owl-log-message">${escapeLogHtml(entry.message)}${hasDetail ? ` <button type="button" class="oac-btn owl-log-detail-toggle" data-expanded="${expanded ? '1' : '0'}" aria-label="展開詳情">▸</button>` : ''}${detail}</td>
  </tr>`;
}

export function renderLogTableHtml(entries: RuntimeLogEntry[], expandedIds: ReadonlySet<number>): string {
  if (entries.length === 0) {
    return `<table class="owl-table owl-log-table"><tbody><tr><td colspan="5" class="owl-table-empty">尚無 Log 紀錄</td></tr></tbody></table>`;
  }

  const rows = entries.map((e) => renderLogRowHtml(e, expandedIds.has(e.id))).join('');
  return `<table class="owl-table owl-log-table"><thead><tr>
    <th>時間</th><th>類別</th><th>層級</th><th>來源</th><th>訊息</th>
  </tr></thead><tbody>${rows}</tbody></table>`;
}