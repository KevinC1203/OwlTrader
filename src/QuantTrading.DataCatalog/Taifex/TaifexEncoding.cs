namespace QuantTrading.DataCatalog.Taifex;

using System.Text;

public static class TaifexEncoding
{
    private static bool _registered;

    private static readonly object Gate = new();

    public static Encoding Big5
    {
        get
        {
            EnsureRegistered();
            return Encoding.GetEncoding(950);
        }
    }

    public static void EnsureRegistered()
    {
        if (_registered)
        {
            return;
        }

        lock (Gate)
        {
            if (_registered)
            {
                return;
            }

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _registered = true;
        }
    }
}