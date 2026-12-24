namespace QuantTrading.Charts.Settings;

public interface IDesktopSecretStore
{
    void Set(string connectionRef, string field, string value);

    string? Get(string connectionRef, string field);

    bool Has(string connectionRef, string field);

    void Delete(string connectionRef, string field);
}
