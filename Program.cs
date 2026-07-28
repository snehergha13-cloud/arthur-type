namespace ArthurType;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        using var tray = new TrayApp();
        Application.Run();
    }
}
