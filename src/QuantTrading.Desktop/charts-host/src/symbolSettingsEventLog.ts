export type EventLogLine = { at: string; message: string; ok?: boolean };

export function createEventLog(capacity = 80): {
  lines: EventLogLine[];
  push(message: string, ok?: boolean): void;
  renderHtml(): string;
} {
  const lines: EventLogLine[] = [];
  return {
    lines,
    push(message: string, ok = true) {
      const at = new Date().toLocaleTimeString('zh-TW', { hour12: false });
      lines.unshift({ at, message, ok });
      if (lines.length > capacity) {
        lines.length = capacity;
      }
    },
    renderHtml() {
      if (lines.length === 0) {
        return '<span class="owl-qm-log__empty owl-muted">（尚無事件）</span>';
      }
      return lines
        .map(
          (l) =>
            `<div class="owl-qm-log__line${l.ok === false ? ' owl-qm-log__line--err' : ''}"><span class="owl-qm-log__time">${l.at}</span> ${escapeHtml(l.message)}</div>`,
        )
        .join('');
    },
  };
}

function escapeHtml(s: string): string {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}