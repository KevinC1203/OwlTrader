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
            NormalizeType(account.accountType));

    public static FubonNeoAccountKey? TryFromBinding(TradingAccountBinding binding)
    {
        if (string.IsNullOrWhiteSpace(binding.FubonBranchNo)
            || string.IsNullOrWhiteSpace(binding.FubonAccountNumber)
            || string.IsNullOrWhiteSpace(binding.FubonAccountType))
        {
            return null;
        }

        return new FubonNeoAccountKey(
            binding.FubonBranchNo.Trim(),
            binding.FubonAccountNumber.Trim(),
            NormalizeType(binding.FubonAccountType));
    }

    public static FubonNeoAccountKey FromPayload(string branchNo, string account, string accountType) =>
        new(
            branchNo.Trim(),
            account.Trim(),
            NormalizeType(accountType));

    private static string NormalizeType(string? t)
    {
        var val = t?.Trim() ?? string.Empty;
        if (string.Equals(val, "f", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "future", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "option", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "futopt", StringComparison.OrdinalIgnoreCase))
        {
            return "futopt";
        }

        if (string.Equals(val, "s", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "stock", StringComparison.OrdinalIgnoreCase))
        {
            return "stock";
        }

        return val.ToLowerInvariant();
    }

    public bool Matches(Account account) =>
        string.Equals(BranchNo, account.branchNo, StringComparison.Ordinal)
        && string.Equals(AccountNumber, account.account, StringComparison.Ordinal)
        && string.Equals(AccountType, account.accountType, StringComparison.OrdinalIgnoreCase);
}