using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ClaudePanel;

/// <summary>
/// Yapay zekâ işçilerinin (Codex, Gemini/agy) tarayıcı girişleri terminal açmadan: komut gizli süreçte yürür (LoginFlow), çıktıdaki giriş
/// adresi kişisel Chrome profilinde açılır; cihaz kodu panelde gösterilir (Codex), yetki kodu panelden süreç girdisine yazılır (agy).
/// Yalnız aşağıdaki sabit liste çalıştırılır; komut satırına kullanıcı girdisi girmez. Test: CLAUDE_PANEL_CODEX_EXE / CLAUDE_PANEL_AGY_EXE.
/// </summary>
public static class CliLogins
{
    public sealed record Spec(string Key, string Exe, string[] Args, string[] Hosts, Regex? DisplayCode);

    static string? OnPath(string baseName)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Trim().Length == 0) continue;
            foreach (var ext in OperatingSystem.IsWindows() ? new[] { ".cmd", ".exe" } : new[] { "" })
            {
                var f = Path.Combine(dir.Trim(), baseName + ext);
                if (File.Exists(f)) return f;
            }
        }
        return null;
    }

    /// <summary>tool: "codex" | "gemini"; bilinmeyen araç ya da kurulu olmayan komut için null.</summary>
    public static Spec? Get(string? tool)
    {
        switch (tool)
        {
            case "codex":
                var codex = Environment.GetEnvironmentVariable("CLAUDE_PANEL_CODEX_EXE") is { Length: > 0 } c ? (File.Exists(c) ? c : null) : OnPath("codex");
                // --device-auth: yerel geri çağrı portu gerekmez; adres + kod yazar
                return codex is null ? null : new("login:codex", codex, ["login", "--device-auth"], ["openai.com", "chatgpt.com"], new Regex(@"\b[A-Z0-9]{4}-[A-Z0-9]{4,6}\b"));
            case "gemini":
                var agy = Environment.GetEnvironmentVariable("CLAUDE_PANEL_AGY_EXE") is { Length: > 0 } a ? (File.Exists(a) ? a : null) : Workers.AgyPath();
                return agy is null ? null : new("login:gemini", agy, ["login", "--no-browser"], ["google.com", "googleusercontent.com"], null);
            default: return null;
        }
    }

    public static bool Start(Spec s, string? chromeProfile)
    {
        var psi = new ProcessStartInfo(s.Exe);
        foreach (var a in s.Args) psi.ArgumentList.Add(a);
        return LoginFlow.Start(s.Key, psi, s.Hosts, url => ChromeProfiles.Open(url, chromeProfile), s.DisplayCode);
    }
}
