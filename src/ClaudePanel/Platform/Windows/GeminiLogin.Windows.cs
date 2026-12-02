using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;

namespace ClaudePanel;

/// <summary>"Başka hesap ekle": açık etkileşimli agy pencerelerini kapatır (eski girişi bellekte tutup yeni girişi
/// engelliyorlar) ve yeni bir terminalde agy'yi açar. İşçi işlerinin agy süreçleri (python/uv altında) kapatılmaz.</summary>
public static class GeminiLogin
{
    static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
        { "pwsh.exe", "powershell.exe", "cmd.exe", "bash.exe", "WindowsTerminal.exe", "OpenConsole.exe", "explorer.exe", "conhost.exe" };

    public static int CloseInteractive()
    {
        var closed = 0;
        try
        {
            using var all = new ManagementObjectSearcher("SELECT ProcessId, Name FROM Win32_Process");
            var names = new Dictionary<int, string>();
            foreach (ManagementObject o in all.Get())
                names[Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture)] = o["Name"] as string ?? "";
            using var s = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process WHERE Name='agy.exe'");
            foreach (ManagementObject o in s.Get())
            {
                var pid = Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture);
                var parent = names.GetValueOrDefault(Convert.ToInt32(o["ParentProcessId"], CultureInfo.InvariantCulture));
                if (parent is not null && !Shells.Contains(parent)) continue; // işçi işi (python/uv) ya da panelin kendi yoklaması
                try { using var p = Process.GetProcessById(pid); p.Kill(entireProcessTree: true); closed++; }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { }
            }
        }
        catch (ManagementException ex) { RemoteLog.Info($"agy pencereleri okunamadı: {ex.Message}"); }
        return closed;
    }

    public static void OpenTerminal(string agy)
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe");
        var psi = File.Exists(wt) ? new ProcessStartInfo(wt) { ArgumentList = { "--title", "Gemini girişi", agy } }
            : new ProcessStartInfo("cmd.exe") { ArgumentList = { "/k", agy } };
        psi.UseShellExecute = false;
        try { Process.Start(psi); }
        catch (Win32Exception ex) { RemoteLog.Info($"Gemini giriş terminali açılamadı: {ex.Message}"); }
    }
}
