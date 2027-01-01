import { describe, expect, it } from 'vitest';
import { formatAccountSelectorLabel } from './accountSelectorLabel';

describe('formatAccountSelectorLabel', () => {
  it('formats Fubon stock account as <profile> · <branch>-<account> (證券) without repeating accountId', () => {
    const label = formatAccountSelectorLabel({
      accountId: 'fubon-1-9809-1234567-stock',
      displayName: '富邦 (Fubon Neo) · 9809-1234567 (證券)',
      brokerProfileName: '富邦 (Fubon Neo)',
      fubonBranchNo: '9809',
      fubonAccountNumber: '1234567',
      fubonAccountType: 'stock',
    });

    expect(label).toBe('富邦 (Fubon Neo) · 9809-1234567 (證券)');
    expect(label).not.toContain('fubon-1-9809-1234567-stock');
  });

  it('formats Fubon futopt/F/future/option accounts as (期貨)', () => {
    for (const rawType of ['futopt', 'F', 'future', 'option']) {
      const label = formatAccountSelectorLabel({
        accountId: `fubon-1-F002000-7654321-${rawType}`,
        displayName: 'ignored',
        brokerProfileName: '富邦期貨',
        fubonBranchNo: 'F002000',
        fubonAccountNumber: '7654321',
        fubonAccountType: rawType,
      });

      expect(label).toBe('富邦期貨 · F002000-7654321 (期貨)');
    }
  });

  it('falls back to displayName for non-Fubon accounts without repeating accountId', () => {
    const label = formatAccountSelectorLabel({
      accountId: 'paper-1-acct',
      displayName: 'Paper Trader',
    });

    expect(label).toBe('Paper Trader');
    expect(label).not.toContain('paper-1-acct');
  });
});
