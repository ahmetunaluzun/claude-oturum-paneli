using System.Diagnostics;
using System.Text.Json;

namespace ClaudePanel;

/// <summary>
/// Proje başına varsayılan Claude hesabı (Accounts.cs). Yeni oturumda hesap seçilince ya da oturum öteki hesaba geçirilince
/// projenin kökü (ProjectRoots) o hesapla kaydedilir; hesap belirtilmeden açılan panel oturumları (planlı işler dahil) ve
/// arka plan oturumları bu hesapla başlar. Varsayılan hesap kayıt tutulmaz (kayıt yoksa varsayılan).
/// Dosya: &lt;veri klasörü&gt;/project-accounts.json, { "&lt;kök, küçük harf&gt;": "&lt;hesap kimliği&gt;" }.
/// </summary>
public static class ProjectAccounts
{
    static readonly string File_ = Path.Combine(Handoff.DataDir, "project-accounts.json");
    static readonly object Lock = new();

    static Dictionary<string, string> Load()
    {
        try
        {
            if (File.Exists(File_) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(File_)) is { } d)
                return new(d, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    static string Key(string cwd) => ProjectRoots.Of(cwd).TrimEnd('\\', '/').ToLowerInvariant();

    /// <summary>Projenin kayıtlı hesabı; kayıt yoksa ya da hesap artık yoksa null (varsayılan hesap).
    /// Projenin kendi kaydı yoksa üst klasörlerin kaydına bakılır (ör. "C:\AI Projeleri" şirket hesabına kayıtlıysa altındaki
    /// kayıtsız projeler de o hesapla açılır): commit/kütük işleri ve planlı işler seçilen hesaptan kişisele düşmesin
    /// (kullanıcı 06.12.2026). En yakın kayıt kazanır; projenin kendi kaydı her zaman üsttekinin önüne geçer.</summary>
    public static string? Of(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return null;
        lock (Lock) return Resolve(Load(), Key(cwd));
    }

    /// <summary>Saf arama (test edilebilir): anahtardan köke doğru ilk kayıt. Varsayılan hesaba ait ya da artık olmayan
    /// hesap kaydı "kayıt yok" sayılır, aramaya üst klasörle devam edilir.</summary>
    static string? Resolve(Dictionary<string, string> d, string key)
    {
        for (var k = key; !string.IsNullOrEmpty(k); k = Parent(k))
            if (d.TryGetValue(k, out var id))
            {
                if (Accounts.Find(id) is { IsDefault: false } a) return a.Id;
                if (Accounts.Find(id) is { IsDefault: true }) return null; // açıkça varsayılana bağlanmış: üste bakma
            }
        return null;
    }

    static string? Parent(string k)
    {
        var i = k.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']);
        if (i <= 0) return null;
        var p = k[..i];
        return p.EndsWith(':') ? null : p; // sürücü kökü ("c:") kayıt anahtarı olmaz
    }

    /// <summary>Tüm kayıtlar (arayüz: yeni oturum penceresinde seçili hesap).</summary>
    public static IReadOnlyDictionary<string, string> All()
    {
        lock (Lock) return Load();
    }

    /// <summary>Hesabın kayıtlı projesini kaldırır (proje varsayılan hesaba döner). Yol, kayıttaki kökle aynı olmalı
    /// (klasör silinmiş olsa da kaldırılabilir). Kayıt yoksa ya da başka hesaba aitse false.</summary>
    public static bool Remove(string accountId, string root)
    {
        lock (Lock)
        {
            var d = Load();
            var key = root.TrimEnd('\\', '/').ToLowerInvariant();
            if (!d.TryGetValue(key, out var id) || !id.Equals(accountId, StringComparison.OrdinalIgnoreCase)) return false;
            d.Remove(key);
            Save(d);
            RemoteLog.Info($"Proje hesaptan çıkarıldı ({accountId}): {root}");
            return true;
        }
    }

    public static void Set(string cwd, string accountId)
    {
        lock (Lock)
        {
            var d = Load();
            var key = Key(cwd);
            var before = d.GetValueOrDefault(key);
            if (Accounts.Find(accountId) is not { } a) return;
            if (!a.IsDefault) d[key] = a.Id;
            else
            {
                d.Remove(key);
                // üst klasör başka hesaba kayıtlıysa varsayılan seçimi açıkça yazılır, yoksa üst kayıt geri gelirdi
                if (Resolve(d, key) is not null) d[key] = a.Id;
            }
            if (d.GetValueOrDefault(key) == before) return;
            Save(d);
        }
    }

    static void Save(Dictionary<string, string> d)
    {
        try
        {
            Directory.CreateDirectory(Handoff.DataDir);
            var tmp = File_ + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(d));
            File.Move(tmp, File_, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RemoteLog.Info($"Proje hesabı kaydedilemedi: {ex.Message}");
        }
    }

    /// <summary>
    /// claude sürecini hesabın klasörüyle başlatır: ek hesapta CLAUDE_CONFIG_DIR verilir; varsayılan hesapta değişken
    /// panel başka hesaptan miras almışsa kaldırılır. Ortam bloğuna yalnız gerektiğinde dokunulur.
    /// </summary>
    public static void ApplyEnv(ProcessStartInfo psi, Account? account)
    {
        if (account is { IsDefault: false }) psi.Environment["CLAUDE_CONFIG_DIR"] = account.Dir;
        else if (Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is not null) psi.Environment.Remove("CLAUDE_CONFIG_DIR");
    }
}
