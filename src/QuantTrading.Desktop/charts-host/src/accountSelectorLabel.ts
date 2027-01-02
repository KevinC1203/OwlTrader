export type RuntimeAccountItem = {
  accountId: string;
  displayName: string;
  brokerProfileName?: string | null;
  fubonBranchNo?: string | null;
  fubonAccountNumber?: string | null;
  fubonAccountType?: string | null;
};

export const EMPTY_ACCOUNT_OPTION_LABEL = '無可用帳號';

export function formatAccountSelectorLabel(account: RuntimeAccountItem): string {
  const branch = account.fubonBranchNo?.trim() ?? '';
  const number = account.fubonAccountNumber?.trim() ?? '';
  if (branch && number) {
    const rawType = (account.fubonAccountType ?? '').trim().toLowerCase();
    const typeLabel = rawType === 'stock' || rawType === 's' ? '證券' : '期貨';
    const core = `${branch}-${number} (${typeLabel})`;
    const profileName = account.brokerProfileName?.trim() ?? '';
    return profileName ? `${profileName} · ${core}` : core;
  }

  const displayName = account.displayName?.trim() ?? '';
  return displayName || account.accountId;
}

export function populateAccountSelect(
  select: HTMLSelectElement,
  accounts: readonly RuntimeAccountItem[],
  preferredAccountId?: string | null,
): string {
  const doc = select.ownerDocument;
  select.innerHTML = '';

  if (accounts.length === 0) {
    const placeholder = doc.createElement('option');
    placeholder.value = '';
    placeholder.textContent = EMPTY_ACCOUNT_OPTION_LABEL;
    placeholder.disabled = true;
    placeholder.selected = true;
    select.append(placeholder);
    select.disabled = true;
    select.title = EMPTY_ACCOUNT_OPTION_LABEL;
    return '';
  }

  select.disabled = false;
  for (const account of accounts) {
    const label = formatAccountSelectorLabel(account);
    const option = doc.createElement('option');
    option.value = account.accountId;
    option.textContent = label;
    option.title = label;
    select.append(option);
  }

  const resolved =
    preferredAccountId && accounts.some((a) => a.accountId === preferredAccountId)
      ? preferredAccountId
      : accounts[0].accountId;
  select.value = resolved;
  select.title = select.options[select.selectedIndex]?.text ?? '';
  return resolved;
}

