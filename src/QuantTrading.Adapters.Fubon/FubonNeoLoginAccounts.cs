namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

public static class FubonNeoLoginAccounts
{
    public static IReadOnlyList<Account> ExtractAccounts(LoginResponse login)
    {
        ArgumentNullException.ThrowIfNull(login);
        return login.data is { Count: > 0 } list
            ? list
            : [];
    }

    public static IReadOnlyList<FubonNeoDiscoveredAccountSummary> ToSummaries(
        IReadOnlyList<Account> accounts,
        string? labelPrefix = null)
    {
        var prefix = string.IsNullOrWhiteSpace(labelPrefix) ? string.Empty : labelPrefix.Trim() + " · ";
        return accounts
            .Select(
                a =>
                {
                    var branch = a.branchNo?.Trim() ?? string.Empty;
                    var acct = a.account?.Trim() ?? string.Empty;
                    var type = a.accountType?.Trim() ?? string.Empty;
                    var name = a.name?.Trim() ?? string.Empty;
                    var core = $"{branch}-{acct} ({type})";
                    var summary = string.IsNullOrEmpty(name)
                        ? $"{prefix}{core}"
                        : $"{name} · {core}";
                    return new FubonNeoDiscoveredAccountSummary(name, branch, acct, type, summary);
                })
            .ToList();
    }
}