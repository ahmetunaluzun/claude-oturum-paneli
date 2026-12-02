using System.Runtime.InteropServices;
using System.Text.Json;

namespace ClaudePanel;

/// <summary>Yerel Antigravity CLI kimliklerini Windows kasasında yerel yedek yuvalarıyla yönetir.</summary>
public static class GeminiAccounts
{
    const string User = "antigravity";
    const uint Generic = 1, LocalMachine = 2;
    static string Target => Environment.GetEnvironmentVariable("CLAUDE_PANEL_AGY_CRED") is { Length: > 0 } t ? t : "gemini:antigravity";
    // Uydurma test ortamında (CLAUDE_PANEL_CLAUDE_DIR) ayrı hedef verilmediyse gerçek agy kimliğine dokunulmaz.
    public static bool Supported => OperatingSystem.IsWindows() &&
        (Environment.GetEnvironmentVariable("CLAUDE_PANEL_AGY_CRED") is { Length: > 0 } || Environment.GetEnvironmentVariable("CLAUDE_PANEL_CLAUDE_DIR") is not { Length: > 0 });

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CREDENTIAL
    {
        public uint Flags, Type; public string TargetName; public string? Comment; public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize; public IntPtr CredentialBlob; public uint Persist; public uint AttributeCount; public IntPtr Attributes; public string? TargetAlias; public string? UserName;
    }
    [DllImport("advapi32.dll", EntryPoint="CredReadW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint="CredWriteW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CredWrite(ref CREDENTIAL credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint="CredDeleteW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll", EntryPoint="CredEnumerateW", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CredEnumerate(string? filter, uint flags, out uint count, out IntPtr credentials);
    [DllImport("advapi32.dll", SetLastError=true)] static extern void CredFree(IntPtr buffer);

    static void Log() => RemoteLog.Info($"Windows kimlik kasası işlemi başarısız (Win32 {Marshal.GetLastWin32Error()}).");
    static byte[]? Read(string name)
    {
        if (!Supported) return null;
        if (!CredRead(name, Generic, 0, out var ptr)) { if (Marshal.GetLastWin32Error() != 1168) Log(); return null; }
        try { var c = Marshal.PtrToStructure<CREDENTIAL>(ptr); var b = new byte[c.CredentialBlobSize]; Marshal.Copy(c.CredentialBlob, b, 0, b.Length); return b; }
        finally { CredFree(ptr); }
    }
    static string? Email(byte[]? blob)
    {
        try { return blob is null ? null : JsonDocument.Parse(blob).RootElement.GetProperty("id_token_email").GetString(); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
    static bool Write(string name, byte[] blob)
    {
        var mem = Marshal.AllocHGlobal(blob.Length); Marshal.Copy(blob, 0, mem, blob.Length);
        try { var c = new CREDENTIAL { Type = Generic, TargetName = name, CredentialBlob = mem, CredentialBlobSize = (uint)blob.Length, Persist = LocalMachine, UserName = User };
            if (CredWrite(ref c, 0)) return true; Log(); return false; }
        finally { Marshal.FreeHGlobal(mem); }
    }
    static string Slot(string email) => $"{Target}|claudepanel|{email}";
    static bool Valid(string? email) => email is { Length: > 0 and <= 200 } && !email.Contains('|');
    public static string? Active() => Email(Read(Target));
    public static IReadOnlyList<string> Saved()
    {
        if (!Supported) return [];
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Active() is { } active) set.Add(active);
        var prefix = Target + "|claudepanel|";
        if (!CredEnumerate(prefix + "*", 0, out var count, out var ptr)) { if (Marshal.GetLastWin32Error() != 1168) Log(); return set.Order(StringComparer.OrdinalIgnoreCase).ToArray(); }
        try { for (var i = 0; i < count; i++) { var p = Marshal.ReadIntPtr(ptr, i * IntPtr.Size); var c = Marshal.PtrToStructure<CREDENTIAL>(p); var email = c.TargetName[prefix.Length..]; if (Valid(email)) set.Add(email); } }
        finally { CredFree(ptr); }
        return set.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static void SyncActive()
    {
        if (!Supported) return;
        var blob = Read(Target); var email = Email(blob);
        if (blob is not null && Valid(email)) Write(Slot(email!), blob);
    }
    public static bool Switch(string? email)
    {
        if (!Supported || !Valid(email)) return false;
        SyncActive(); var blob = Read(Slot(email!)); return blob is not null && Write(Target, blob);
    }
    public static bool BeginAdd()
    {
        if (!Supported) return false;
        SyncActive(); if (!CredDelete(Target, Generic, 0) && Marshal.GetLastWin32Error() != 1168) { Log(); return false; }
        // Açık agy eski girişi bellekte tutuyor ve yeni girişte "önce çıkış yap" diyor; panel kapatıp giriş terminalini kendisi açar.
        // Uydurma test ortamında kullanıcının süreçlerine ve ekranına dokunulmaz.
        if (Environment.GetEnvironmentVariable("CLAUDE_PANEL_CLAUDE_DIR") is not { Length: > 0 } && Workers.AgyPath() is { } agy)
        {
            var n = GeminiLogin.CloseInteractive();
            if (n > 0) RemoteLog.Info($"Gemini hesap ekleme: {n} açık agy kapatıldı.");
            GeminiLogin.OpenTerminal(agy);
        }
        return true;
    }
    public static bool Forget(string? email)
    {
        if (!Supported || !Valid(email) || string.Equals(Active(), email, StringComparison.OrdinalIgnoreCase)) return false;
        if (Read(Slot(email!)) is null) return false;
        if (CredDelete(Slot(email!), Generic, 0)) return true; Log(); return false;
    }
}
