using System.Security.Cryptography;
using Sozvon.Core.Foundation;

namespace Sozvon.Core.Engine;

/// <summary>
/// Copying the engine code that ships with the app into the data folder, on every launch, as the Mac's EngineSync
/// (Engine.swift): a new app brings its engine with it, and the data folder follows by the version stamp. The
/// environment (.venv, the models) is setup.ps1's: a changed uv.lock makes the venv NeedsUpdate, which the app's
/// background update then installs.
/// </summary>
public static class EngineSync
{
    /// <summary>The version of the engine code in the data folder, written only after a complete copy.</summary>
    public const string Stamp = ".engine-version";

    /// <summary>The version of the shipped engine, computed by the build (the Mac's build.sh does the same).</summary>
    public const string VersionFile = "ENGINE_VERSION";

    public const string PyannoteTar = "pyannote-models-v1.tar.gz";
    public const string DefaultVocab = "vocab.default.json";

    /// <summary>
    /// Not code: these names in the data folder belong to the install and the user, never touched. The Mac's list, plus
    /// the Windows install's own state (the GPU marker files, the app's settings, the locks folder).
    /// </summary>
    public static readonly IReadOnlySet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".venv", "models", "profiles", "voices", "hf-cache", "vocab.json", ".env", Stamp, ".venv-lock", ".installed",
        ".no-diarization", ".no-echo-model", ".mcp-token", ".lock", "vocab.json.lock", "index.db", "index.db.lock",
        ".gpu.json", ".gpu-installing", "settings.json", "locks", "Logs",
    };

    /// <summary>
    /// In the shipped engine but not copied: the archive setup.ps1 is given, the default dictionary (vocab.json only on the
    /// first install), and the developer's own files when the engine is a repository checkout (as build.sh leaves them out).
    /// </summary>
    public static readonly IReadOnlySet<string> Skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PyannoteTar, DefaultVocab, "tests", "__pycache__", ".pytest_cache", ".ruff_cache", ".DS_Store",
    };

    /// <summary>Modules of installs from before contract 1, in &lt;data&gt;\scripts. Can go in 0.3.0, as on the Mac.</summary>
    public static readonly IReadOnlyList<string> ObsoleteScripts =
        ["voiceid.py", "transcribe.py", "diarize.py", "enginedir.py", "llm.py", "langid.py", "asr_onnx.py"];

    /// <summary>A file or folder of the shipped engine that is not code: skipped by the copy and by the version hash.</summary>
    public static bool IsLeftOut(string name) =>
        Skipped.Contains(name) || Protected.Contains(name) || name.Equals(VersionFile, StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("cli-home-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("index.db", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith('.') && name.EndsWith(".sync-tmp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The shipped engine's version: ENGINE_VERSION when the build wrote one, otherwise the same hash computed here (a
    /// build from the repository): the first 16 hex characters of SHA-256 over the copied files' contents in path order.
    /// </summary>
    public static string Version(string source)
    {
        var file = Path.Combine(source, VersionFile);
        if (SharedFile.ReadText(file)?.Trim() is { Length: > 0 } written) return written;
        return Hash(source);
    }

    /// <summary>build.sh's hash: sha256 over all files' contents, concatenated in ordinal path order.</summary>
    public static string Hash(string source)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in CodeFiles(source).OrderBy(p => p.Relative, StringComparer.Ordinal))
        {
            sha.AppendData(File.ReadAllBytes(path.Full));
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset())[..16];
    }

    private static IEnumerable<(string Full, string Relative)> CodeFiles(string folder, string relative = ".")
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (IsLeftOut(entry.Name)) continue;
            var path = relative + "/" + entry.Name;
            if (entry is DirectoryInfo dir)
            {
                foreach (var file in CodeFiles(dir.FullName, path)) yield return file;
            }
            else
            {
                yield return (entry.FullName, path);
            }
        }
    }

    /// <summary>
    /// Copies the engine code into the data folder unless the stamp already says this version. Each top-level item is
    /// copied alongside and then swapped in, so a failure leaves the old one whole; the stamp is written only after every
    /// item went through, otherwise the next launch tries again. vocab.default.json becomes vocab.json when there is none.
    /// A file held open (an engine run left over, an antivirus) fails its item for this launch: true only when all went in.
    /// </summary>
    public static bool Sync(string source, string data, string version)
    {
        Directory.CreateDirectory(data);
        CopyDefaultVocabulary(source, data);
        var stamp = Path.Combine(data, Stamp);
        if (SharedFile.ReadText(stamp)?.Trim() == version) return true;
        var ok = true;
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            if (IsLeftOut(entry.Name)) continue;
            if (!Replace(entry, Path.Combine(data, entry.Name), data)) ok = false;
        }
        if (!ok) return false;
        foreach (var name in ObsoleteScripts)
        {
            TryDelete(Path.Combine(data, "scripts", name));
        }
        try
        {
            AtomicFile.Write(stamp, System.Text.Encoding.UTF8.GetBytes(version));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// "No dictionary yet, put the default one": a copy that refuses to overwrite, so a vocab.json the engine writes at
    /// the same moment wins (the Mac takes the engine's dictionary lock for the same reason).
    /// </summary>
    private static void CopyDefaultVocabulary(string source, string data)
    {
        var from = Path.Combine(source, DefaultVocab);
        var to = Path.Combine(data, "vocab.json");
        if (File.Exists(to) || !File.Exists(from)) return;
        try
        {
            File.Copy(from, to, overwrite: false);
        }
        catch (IOException)
        {
            // Written by the engine in the meantime, or unwritable: the next launch looks again.
        }
    }

    private static bool Replace(FileSystemInfo from, string to, string data)
    {
        var temp = Path.Combine(data, "." + from.Name + ".sync-tmp");
        var old = Path.Combine(data, "." + from.Name + ".sync-old");
        try
        {
            Remove(temp);
            Remove(old);
            if (from is DirectoryInfo dir)
            {
                CopyFolder(dir, temp);
                if (Directory.Exists(to))
                {
                    // Windows can't swap folders in one step: the old one moves aside, the new one in, the old one goes.
                    BusyRetry.Run(() => Directory.Move(to, old));
                    try
                    {
                        BusyRetry.Run(() => Directory.Move(temp, to));
                    }
                    catch
                    {
                        BusyRetry.Run(() => Directory.Move(old, to));
                        throw;
                    }
                    Remove(old);
                }
                else
                {
                    if (File.Exists(to)) BusyRetry.Run(() => File.Delete(to));
                    BusyRetry.Run(() => Directory.Move(temp, to));
                }
            }
            else
            {
                File.Copy(from.FullName, temp, overwrite: true);
                if (Directory.Exists(to)) BusyRetry.Run(() => Directory.Delete(to, recursive: true));
                BusyRetry.Run(() => File.Move(temp, to, overwrite: true));
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            return false;
        }
    }

    private static void CopyFolder(DirectoryInfo from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in from.EnumerateFileSystemInfos())
        {
            if (entry.Name.Equals("__pycache__", StringComparison.OrdinalIgnoreCase)
                || entry.Name.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo dir) CopyFolder(dir, target);
            else File.Copy(entry.FullName, target, overwrite: true);
        }
    }

    private static void Remove(string path)
    {
        if (Directory.Exists(path)) BusyRetry.Run(() => Directory.Delete(path, recursive: true));
        else if (File.Exists(path)) BusyRetry.Run(() => File.Delete(path));
    }

    private static void TryDelete(string path)
    {
        try
        {
            Remove(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover the next sync removes.
        }
    }
}
