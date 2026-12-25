export type RuntimeLogCategory = 'system' | 'api' | 'strategy';

export type RuntimeLogLevel = 'debug' | 'info' | 'warn' | 'error';

export type RuntimeLogEntry = {
  id: number;
  timestampUtc: string;
  category: RuntimeLogCategory;
  level: RuntimeLogLevel;
  source: string;
  message: string;
  detail?: unknown;
};

export type RuntimeLogCategoryFilter = 'all' | RuntimeLogCategory;

export type RuntimeLogLevelFilter = 'all' | 'info' | 'warn' | 'error';

export type RuntimeLogViewState = {
  category: RuntimeLogCategoryFilter;
  level: RuntimeLogLevelFilter;
  query: string;
  autoScroll: boolean;
};