// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import {
  EMPTY_ACCOUNT_OPTION_LABEL,
  formatAccountSelectorLabel,
  populateAccountSelect,
  type RuntimeAccountItem,
} from './accountSelectorLabel';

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

describe('populateAccountSelect', () => {
  const sampleAccounts: RuntimeAccountItem[] = [
    {
      accountId: 'fubon-1-9809-1234567-stock',
      displayName: 'ignored',
      brokerProfileName: '富邦 (Fubon Neo)',
      fubonBranchNo: '9809',
      fubonAccountNumber: '1234567',
      fubonAccountType: 'stock',
    },
    {
      accountId: 'fubon-1-F002000-7654321-futopt',
      displayName: 'ignored',
      brokerProfileName: '富邦 (Fubon Neo)',
      fubonBranchNo: 'F002000',
      fubonAccountNumber: '7654321',
      fubonAccountType: 'futopt',
    },
    {
      accountId: 'paper-1-acct',
      displayName: 'Paper Trader',
    },
  ];

  it('populates all accounts and selects the matching preferredAccountId', () => {
    const select = document.createElement('select');
    const selected = populateAccountSelect(select, sampleAccounts, 'fubon-1-F002000-7654321-futopt');

    expect(select.disabled).toBe(false);
    expect(select.options).toHaveLength(3);
    expect(selected).toBe('fubon-1-F002000-7654321-futopt');
    expect(select.value).toBe('fubon-1-F002000-7654321-futopt');
    expect(select.title).toBe('富邦 (Fubon Neo) · F002000-7654321 (期貨)');
  });

  it('falls back to the first available account when preferredAccountId is stale', () => {
    const select = document.createElement('select');
    const selected = populateAccountSelect(select, sampleAccounts, 'fubon-1-default-stale');

    expect(selected).toBe('fubon-1-9809-1234567-stock');
    expect(select.value).toBe('fubon-1-9809-1234567-stock');
    expect(select.selectedIndex).toBe(0);
    expect(select.title).toBe('富邦 (Fubon Neo) · 9809-1234567 (證券)');
  });

  it('shows a disabled placeholder when empty and re-enables once accounts arrive', () => {
    const select = document.createElement('select');
    const emptySelected = populateAccountSelect(select, [], 'paper-1-acct');

    expect(emptySelected).toBe('');
    expect(select.disabled).toBe(true);
    expect(select.options).toHaveLength(1);
    expect(select.options[0]?.textContent).toBe(EMPTY_ACCOUNT_OPTION_LABEL);
    expect(select.title).toBe(EMPTY_ACCOUNT_OPTION_LABEL);

    const recovered = populateAccountSelect(select, sampleAccounts, null);
    expect(select.disabled).toBe(false);
    expect(recovered).toBe('fubon-1-9809-1234567-stock');
    expect(select.options).toHaveLength(3);
  });
});

