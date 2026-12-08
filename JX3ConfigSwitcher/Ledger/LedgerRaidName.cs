namespace JX3ConfigSwitcher.Ledger;

public static class LedgerRaidName
{
    public const string DefaultName = "未命名副本";

    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();
}
