using Microsoft.Win32;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>Ce exista in registry, fara a citi identitati (nume, e-mail, tokenuri).</summary>
public sealed record AccountsRegistryInfo(bool RootKeyExists, bool AccountsKeyExists, int AccountSubkeys, int AccountsWithUserFolder);

public interface IAccountsRegistryReader
{
    /// <summary>Poate arunca exceptii (acces refuzat etc.); apelantul le trateaza ca neconcludente.</summary>
    AccountsRegistryInfo Read();
}

/// <summary>
/// Indiciu local: HKCU\Software\Microsoft\OneDrive\Accounts\* cu valoarea UserFolder setata.
/// Atesta ca exista un cont adaugat, NU ca sesiunea este autentificata sau sincronizeaza.
/// </summary>
public sealed class OneDriveConfigProbe : IOneDriveConfigProbe
{
    private readonly IAccountsRegistryReader _reader;

    public OneDriveConfigProbe(IAccountsRegistryReader reader) => _reader = reader;

    public ConfigState Check()
    {
        AccountsRegistryInfo info;
        try { info = _reader.Read(); }
        catch (Exception) { return ConfigState.Unknown; }

        if (!info.RootKeyExists) return ConfigState.Unknown;            // structura neasteptata
        if (!info.AccountsKeyExists || info.AccountSubkeys == 0) return ConfigState.Missing;
        return info.AccountsWithUserFolder > 0 ? ConfigState.Detected : ConfigState.Unknown;
    }
}

public sealed class RegistryAccountsReader : IAccountsRegistryReader
{
    public AccountsRegistryInfo Read()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive");
        if (root is null) return new AccountsRegistryInfo(false, false, 0, 0);

        using var accounts = root.OpenSubKey("Accounts");
        if (accounts is null) return new AccountsRegistryInfo(true, false, 0, 0);

        var names = accounts.GetSubKeyNames();
        var withFolder = 0;
        foreach (var name in names)
        {
            using var account = accounts.OpenSubKey(name);
            // Se verifica doar existenta valorii; continutul (care poate include numele utilizatorului) nu este pastrat.
            if (account?.GetValue("UserFolder") is string { Length: > 0 }) withFolder++;
        }

        return new AccountsRegistryInfo(true, true, names.Length, withFolder);
    }
}
