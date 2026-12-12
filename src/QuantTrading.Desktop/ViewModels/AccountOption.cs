namespace QuantTrading.Desktop.ViewModels;

using QuantTrading.Domain;

public sealed class AccountOption
{
    public AccountOption(AccountId accountId, string displayName)
    {
        AccountId = accountId;
        DisplayName = displayName;
    }

    public AccountId AccountId { get; }

    public string DisplayName { get; }

    public override string ToString() => DisplayName;
}