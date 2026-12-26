import { describe, expect, it } from 'vitest';
import { createEventLog } from './symbolSettingsEventLog';

describe('symbolSettingsEventLog', () => {
  it('REQ_QmLog_AC01_pushAndRender', () => {
    const log = createEventLog(2);
    log.push('ok');
    log.push('fail', false);
    log.push('dropped');
    expect(log.lines).toHaveLength(2);
    expect(log.renderHtml()).toContain('fail');
  });
});