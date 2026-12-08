using Sozvon.Core.Engine;

namespace Sozvon.Core.Tests;

/// <summary>The engine code that ships with the app goes into the data folder, as the Mac's EngineSyncTests.</summary>
public sealed class EngineSyncTests : TempFolders
{
    private string Source => Path.Combine(Root, "engine");

    private void Ship(string relative, string text) => WriteText(Path.Combine(Source, relative), text);

    private string InData(string relative) => File.ReadAllText(Path.Combine(Data, relative));

    private void ShipEngine(string version = "v2")
    {
        Ship("ENGINE_VERSION", version);
        Ship("server.py", "server " + version);
        Ship("uv.lock", "lock " + version);
        Ship(@"bin\process_call.py", "run " + version);
        Ship(@"sozvon_engine\pipeline\run.py", "pipeline " + version);
        Ship(EngineSync.DefaultVocab, "{\"default\": true}");
        Ship(EngineSync.PyannoteTar, "archive");
        Ship(@"tests\test_run.py", "test");
        Ship(@"sozvon_engine\__pycache__\run.cpython-312.pyc", "compiled");
    }

    [Fact]
    public void CopiesTheCodeAndStampsTheVersion()
    {
        ShipEngine();
        Assert.True(EngineSync.Sync(Source, Data, EngineSync.Version(Source)));
        Assert.Equal("server v2", InData("server.py"));
        Assert.Equal("pipeline v2", InData(@"sozvon_engine\pipeline\run.py"));
        Assert.Equal("v2", InData(EngineSync.Stamp));
        Assert.Equal("{\"default\": true}", InData("vocab.json"));
        // Not code: never copied.
        Assert.False(File.Exists(Path.Combine(Data, EngineSync.PyannoteTar)));
        Assert.False(File.Exists(Path.Combine(Data, EngineSync.DefaultVocab)));
        Assert.False(Directory.Exists(Path.Combine(Data, "tests")));
        Assert.False(Directory.Exists(Path.Combine(Data, "sozvon_engine", "__pycache__")));
    }

    [Fact]
    public void FoldersAreReplacedWholeAndTheInstallIsNeverTouched()
    {
        ShipEngine("v1");
        Ship(@"sozvon_engine\old_module.py", "gone in v2");
        Assert.True(EngineSync.Sync(Source, Data, "v1"));
        foreach (var name in new[] { @".venv\Scripts\python.exe", @"models\turbo\model.bin", @"profiles\acme.json", @"voices\anna.npy",
                     ".env", "vocab.json", ".venv-lock", ".installed", ".mcp-token", ".gpu.json", "settings.json" })
        {
            WriteText(Path.Combine(Data, name), "mine");
        }

        File.Delete(Path.Combine(Source, "sozvon_engine", "old_module.py"));
        ShipEngine("v2");
        // A shipped name that is the install's own never overwrites it.
        Ship(".env", "shipped by mistake");
        Assert.True(EngineSync.Sync(Source, Data, "v2"));

        Assert.False(File.Exists(Path.Combine(Data, "sozvon_engine", "old_module.py")));
        Assert.Equal("pipeline v2", InData(@"sozvon_engine\pipeline\run.py"));
        foreach (var name in new[] { @".venv\Scripts\python.exe", @"models\turbo\model.bin", @"profiles\acme.json", @"voices\anna.npy",
                     ".env", "vocab.json", ".venv-lock", ".installed", ".mcp-token", ".gpu.json", "settings.json" })
        {
            Assert.Equal("mine", InData(name));
        }
        Assert.Empty(Directory.GetFileSystemEntries(Data, "*.sync-*"));
    }

    [Fact]
    public void TheSameVersionCopiesNothing()
    {
        ShipEngine();
        Assert.True(EngineSync.Sync(Source, Data, "v2"));
        WriteText(Path.Combine(Data, "server.py"), "edited by hand");
        Assert.True(EngineSync.Sync(Source, Data, "v2"));
        Assert.Equal("edited by hand", InData("server.py"));
    }

    [Fact]
    public void AHeldFileLeavesTheOldCodeAndNoStampSoTheNextLaunchTriesAgain()
    {
        ShipEngine("v1");
        Assert.True(EngineSync.Sync(Source, Data, "v1"));
        ShipEngine("v2");
        // An engine run left over holds a module open without sharing: its folder can't be moved aside.
        using (new FileStream(Path.Combine(Data, "sozvon_engine", "pipeline", "run.py"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(EngineSync.Sync(Source, Data, "v2"));
        }
        Assert.Equal("pipeline v1", InData(@"sozvon_engine\pipeline\run.py"));
        Assert.Equal("v1", InData(EngineSync.Stamp));
        Assert.Empty(Directory.GetFileSystemEntries(Data, "*.sync-tmp"));

        Assert.True(EngineSync.Sync(Source, Data, "v2"));
        Assert.Equal("pipeline v2", InData(@"sozvon_engine\pipeline\run.py"));
        Assert.Equal("v2", InData(EngineSync.Stamp));
    }

    [Fact]
    public void AnExistingDictionaryStays()
    {
        ShipEngine();
        WriteText(Path.Combine(Data, "vocab.json"), "{\"mine\": true}");
        EngineSync.Sync(Source, Data, "v2");
        Assert.Equal("{\"mine\": true}", InData("vocab.json"));
    }

    [Fact]
    public void ObsoleteScriptsOfOldInstallsGo()
    {
        ShipEngine();
        WriteText(Path.Combine(Data, "scripts", "diarize.py"), "old");
        WriteText(Path.Combine(Data, "scripts", "mine.py"), "kept");
        Assert.True(EngineSync.Sync(Source, Data, "v2"));
        Assert.False(File.Exists(Path.Combine(Data, "scripts", "diarize.py")));
        Assert.True(File.Exists(Path.Combine(Data, "scripts", "mine.py")));
    }

    [Fact]
    public void WithoutAVersionFileTheCodeIsHashedAndOnlyCodeCounts()
    {
        ShipEngine();
        File.Delete(Path.Combine(Source, EngineSync.VersionFile));
        var first = EngineSync.Version(Source);
        Assert.Matches("^[0-9a-f]{16}$", first);
        // Tests, caches, logs and the developer's venv don't change the version.
        Ship(@"tests\test_more.py", "x");
        Ship(@".venv\Lib\site.py", "x");
        Ship("engine.log", "x");
        Ship(@"sozvon_engine\__pycache__\x.pyc", "x");
        Assert.Equal(first, EngineSync.Version(Source));
        Ship(@"sozvon_engine\pipeline\run.py", "pipeline v3");
        Assert.NotEqual(first, EngineSync.Version(Source));
    }

    [Fact]
    public void TheBackgroundUpdateIsOnlyForAFinishedSetupWithAStaleVenv()
    {
        var done = new SetupProgress(Done: true, Step: null);
        Assert.True(SetupFlow.UpdatesInBackground(done, EngineStateKind.NeedsUpdate, installRunning: false));
        Assert.False(SetupFlow.UpdatesInBackground(done, EngineStateKind.NeedsUpdate, installRunning: true));
        Assert.False(SetupFlow.UpdatesInBackground(done, EngineStateKind.Ready, installRunning: false));
        Assert.False(SetupFlow.UpdatesInBackground(done, EngineStateKind.ModelMissing, installRunning: false));
        // A first download that was stopped: the wizard's, not a background update.
        Assert.False(SetupFlow.UpdatesInBackground(new SetupProgress(Done: false, Step: 4), EngineStateKind.NeedsUpdate, installRunning: false));
    }
}
