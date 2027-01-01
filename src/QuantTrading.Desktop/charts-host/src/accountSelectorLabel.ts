export type RuntimeAccountItem = {
  accountId: string;
  displayName: string;
  brokerProfileName?: string | null;
  fubonBranchNo?: string | null;
  fubonAccountNumber?: string | null;
  fubonAccountType?: string | null;
};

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
