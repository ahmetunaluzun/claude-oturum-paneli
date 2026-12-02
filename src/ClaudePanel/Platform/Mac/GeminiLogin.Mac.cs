namespace ClaudePanel;

/// <summary>macOS'ta Gemini hesap değiştirme yok (GeminiAccounts.Supported yalnız Windows); imza Windows ile aynı.</summary>
public static class GeminiLogin
{
    public static int CloseInteractive() => 0;
    public static void OpenTerminal(string agy) { }
}
