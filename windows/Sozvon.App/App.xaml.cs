using Microsoft.UI.Xaml;
using Sozvon.App.Capsule;
using Sozvon.App.Recording;
using Sozvon.Core.Engine;

namespace Sozvon.App;

public partial class App : Application
{
    private CapsuleWindow? _capsule;
    private CapsuleDemo? _demo;
    private RecordingController? _recording;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Setup.SetupLauncher.TryShow())
        {
            return;
        }
        Shell.AppHost.Start();
        // The shape is still being chosen; --capsule-style shows the other variants.
        _capsule = new CapsuleWindow(CapsuleStyle.Named(Argument("--capsule-style")));
        _capsule.PlaceDefault();
        var demoState = Argument("--capsule-state");
        if (demoState.Length > 0 || Environment.GetCommandLineArgs().Contains("--capsule-demo"))
        {
            Shell.AppHost.Current!.AttachDemo(_capsule);
            _capsule.ShowWithoutFocus();
            if (Environment.GetCommandLineArgs().Contains("--capsule-hover-cycle"))
            {
                // For looking at the hover transition frame by frame: the pointer "enters" and "leaves" every 1.5 s.
                var hovered = false;
                var cycle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                cycle.Tick += (_, _) => _capsule.SetHovered(hovered = !hovered);
                cycle.Start();
            }
            else if (Environment.GetCommandLineArgs().Contains("--capsule-hover"))
            {
                _capsule.ShowAsHovered();
            }
            _demo = new CapsuleDemo(_capsule);
            _demo.Start(demoState);
            return;
        }
        // The engine code of this app into the data folder first: the recorder, the server and the runs use it from there.
        Shell.AppHost.SyncEngineCode();
        var layout = Layout();
        _recording = new RecordingController(_capsule, layout, Shell.AppHost.Current!.Settings, Shell.AppHost.Current.EngineSettings);
        Shell.AppHost.Current!.Attach(_capsule, _recording);
        // Before the queue comes back, as on the Mac: the calls of the last run wait for the update.
        var updating = Shell.AppHost.Current.BeginEngineUpdate();
        _recording.Start();
        if (updating)
        {
            Shell.AppHost.Current.RunEngineUpdate();
        }
        // Setup closed halfway continues on its step; a missing engine or model opens it too (SetupFlow).
        if (Sozvon.Core.Engine.SetupFlow.OpensAtStart(Sozvon.Core.Engine.SetupProgress.Load(layout.Data), Shell.AppHost.Current.EngineState()))
        {
            Shell.AppHost.Current.OpenSetup();
        }
    }

    /// <summary>The default folders, or the ones given for a run outside the normal install.</summary>
    private static EngineLayout Layout() => Shell.AppPaths.Layout;

    private static string Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : "";
    }
}
