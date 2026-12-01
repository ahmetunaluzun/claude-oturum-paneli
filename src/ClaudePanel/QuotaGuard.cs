namespace ClaudePanel;

/// <summary>Panelden her Claude hesabı için kota korumasını açıp kapatır.</summary>
public static class QuotaGuard
{
    public const string OffFile = "quota-guard-kapali";

    public static bool IsOn(Account account) => !File.Exists(Path.Combine(account.Dir, OffFile));

    public static bool Set(Account account, bool on)
    {
        var path = Path.Combine(account.Dir, OffFile);
        try
        {
            if (on) File.Delete(path);
            else File.WriteAllText(path, "Claude Oturum Paneli: kota koruması bu hesapta kapalı" + Environment.NewLine);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
