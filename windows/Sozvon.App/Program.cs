using Velopack;

namespace Sozvon.App;

/// <summary>
/// The entry point. Velopack first: an install, an update or an uninstall starts Sozvon.exe with its own arguments, does
/// its step and ends the process before any window; an ordinary launch goes on to WinUI at once.
/// </summary>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        VelopackApp.Build()
            // Uninstall: "open at sign-in" would point at an exe that is about to go.
            .OnBeforeUninstallFastCallback(_ => new Settings.SignInSetting(Environment.ProcessPath!).IsOn = false)
            .Run();
        XamlGeneratedProgram.XamlGeneratedMain();
    }
}
