namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using QuantTrading.Domain;

/// <summary>Fubon Neo routing identity (branch + account + type), distinct from core <see cref="AccountId"/>.</summary>
public readonly record struct FubonNeoAccountKey(string BranchNo, string AccountNumber, string AccountType)
{
    public static FubonNeoAccountKey FromSdkAccount(Account account) =>
        new(
            account.branchNo?.Trim() ?? string.Empty,
            account.account?.Trim() ?? string.Empty,
            account.accountType?.Trim() ?? string.Empty);

    public static FubonNeoAccountKey? TryFromBinding(TradingAccountBinding binding)
    {
        if (string.IsNullOrWhiteSpace(binding.FubonBranchNo)
            || string.IsNullOrWhiteSpace(binding.FubonAccountNumber)
            || string.IsNullOrWhiteSpace(binding.FubonAccountType))
        {
            return null;
        }

        var type = binding.FubonAccountType.Trim();
        if (string.Equals(type, "futopt", StringComparison.OrdinalIgnoreCase))
        {
            type = "F";
        }

        return new FubonNeoAccountKey(
            binding.FubonBranchNo.Trim(),
            binding.FubonAccountNumber.Trim(),
            type);
    }

    public bool Matches(Account account) =>
        string.Equals(BranchNo, account.branchNo, StringComparison.Ordinal)
        && string.Equals(AccountNumber, account.account, StringComparison.Ordinal)
        && string.Equals(AccountType, account.accountType, StringComparison.OrdinalIgnoreCase);
}