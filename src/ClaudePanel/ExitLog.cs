namespace ClaudePanel;

/// <summary>
/// Panelin açılış ve kapanış satırları (logs\remote-YYYYMMDD.log). 05.12.2026'da panel 19:10'da iz bırakmadan kapandı,
/// neden bulunamadı; bundan sonra her kapanış nedeniyle yazılır. Kapanış satırı HİÇ yoksa süreç dışarıdan
/// zorla öldürülmüştür (görev yöneticisi, taskkill /F, güç kesilmesi): bu da bir bilgidir.
/// Hata satırına yalnız hata türü ve iletinin ilk satırı girer (yığın izi, gizli bilgi yok).
/// </summary>
public static class ExitLog
{
    static int _closed;
    static string? _reason;

    /// <summary>Açılışta bir kez: açılış satırı + yakalanmayan hata ve süreç çıkışı olayları.</summary>
    public static void Install(string version)
    {
        RemoteLog.Info($"Panel açıldı: sürüm {version}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.IsTerminating) Closing($"yakalanmayan hata: {Describe(e.ExceptionObject)}", warn: true);
            else RemoteLog.Warn($"Yakalanmayan hata (süreç sürüyor): {Describe(e.ExceptionObject)}");
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Closing(null);
    }

    /// <summary>Kapanmanın nedenini önceden söyler (/api/quit, tepsiden kapat, Windows oturumu kapanıyor).</summary>
    public static void Reason(string reason) => Volatile.Write(ref _reason, reason);

    /// <summary>Kapanış satırını bir kez yazar; sonraki çağrılar yok sayılır.</summary>
    public static void Closing(string? reason, bool warn = false)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;
        var text = $"Panel kapanıyor: {reason ?? Volatile.Read(ref _reason) ?? "neden bildirilmedi"}";
        if (warn) RemoteLog.Warn(text); else RemoteLog.Info(text);
    }

    /// <summary>Hata türü + iletinin ilk satırı, en çok 300 karakter.</summary>
    public static string Describe(object? error)
    {
        if (error is not Exception ex) return "bilinmeyen hata nesnesi";
        var first = (ex.Message ?? "").Split('\n')[0].Trim();
        var text = $"{ex.GetType().FullName}: {first}";
        return text.Length <= 300 ? text : text[..300];
    }
}
