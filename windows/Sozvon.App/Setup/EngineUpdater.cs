using Sozvon.Core.Engine;

namespace Sozvon.App.Setup;

/// <summary>
/// The background engine update, as the Mac's ProcessingController.updateEngineIfNeeded and EngineInstaller(.background):
/// after an app update the venv no longer matches uv.lock, and setup.ps1 in the data folder brings it up to date while
/// the app keeps recording. The transcription queue is held: the run in progress finishes on the engine it started with,
/// nothing new starts until the update is over. The MCP server is stopped first (Windows refuses to replace a .pyd its
/// Python has loaded) and started again afterwards, on the new server.py. A failed update is said once and tried again on
/// the next launch: the venv stays NeedsUpdate until an update goes through.
/// </summary>
internal sealed class EngineUpdater(EngineLayout layout, CallProcessor processor, McpServer mcp, Func<EngineStateKind> engine)
{
    private static readonly TimeSpan McpStopWait = TimeSpan.FromSeconds(15);

    private int _running;

    /// <summary>An update is running (the tray says «Обновляю движок…»).</summary>
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>The current step of the running update (the "==> " lines of setup.ps1), for the tray; "" otherwise.</summary>
    public string Phase { get; private set; } = "";

    /// <summary>Started, a step went by, or finished; raised on a background thread.</summary>
    public event Action? Changed;

    /// <summary>Finished: true when the engine is up to date. Raised on a background thread.</summary>
    public event Action<bool>? Finished;

    /// <summary>Holds the queue right away when an update is due, so calls restored at launch wait for it; false: nothing to do.</summary>
    public bool Begin()
    {
        var log = SetupLog.PathIn(layout.Data);
        if (!SetupFlow.UpdatesInBackground(SetupProgress.Load(layout.Data), engine(), SetupLog.IsBeingWritten(log))) return false;
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return false;
        if (!processor.BeginEngineUpdate())
        {
            Volatile.Write(ref _running, 0);
            return false;
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>The update itself, after <see cref="Begin"/>: waits for the running call, stops the server, runs setup.ps1.</summary>
    public async Task RunAsync()
    {
        var ok = false;
        try
        {
            await processor.WaitForRunningAsync().ConfigureAwait(false);
            await mcp.StopAsync(McpStopWait).ConfigureAwait(false);
            // The data folder's own setup.ps1: EngineSync has just put the new one there, and run from there it copies nothing.
            var installer = new EngineInstaller(new SetupContext(layout.Data, layout.Data));
            installer.LineReceived += line =>
            {
                if (line.StartsWith(SetupLog.PhasePrefix, StringComparison.Ordinal))
                {
                    Phase = line[SetupLog.PhasePrefix.Length..].Trim();
                    Changed?.Invoke();
                }
            };
            var code = await installer.RunAsync(gpu: false).ConfigureAwait(false);
            ok = code == 0 && engine() != EngineStateKind.NeedsUpdate;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ok = false;
        }
        finally
        {
            Phase = "";
            Volatile.Write(ref _running, 0);
            _ = mcp.RestartAsync();
            processor.EndEngineUpdate();
            Changed?.Invoke();
            Finished?.Invoke(ok);
        }
    }
}
