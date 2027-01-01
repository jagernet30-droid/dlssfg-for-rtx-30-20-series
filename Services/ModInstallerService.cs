using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using DlssfgFor3020Series.Models;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace DlssfgFor3020Series.Services;

public class ModInstallerService
{
    public static readonly string[] AllProxies =
    {
        "winmm.dll", "version.dll", "dbghelp.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll"
    };

    private readonly ToolVaultService _vault;

    public ModInstallerService(ToolVaultService vault)
    {
        _vault = vault;
    }

    public async Task InstallAsync(
        GameScanResult scan,
        InstallOptions options,
        TrackerState state,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var dir = scan.ResolvedDir;
        if (!Directory.Exists(dir))
            throw new DirectoryNotFoundException($"Game directory not found: {dir}");

        if (GameScanner.IsProcessRunning(scan.ExeName))
            throw new InvalidOperationException($"{scan.ExeName} is currently running. Close the game first.");

        var needOpti = options.Mode == "OptiWithSM86";
        var optiInfo = options.UseNightly ? state.OptiNightly : state.OptiStable;
        var sm86Info = state.Sm86;

        if (sm86Info == null || !File.Exists(_vault.GetToolPath(sm86Info)))
            throw new InvalidOperationException("dlssg_for_sm86 is not downloaded yet. Click Download Tools first.");

        if (needOpti && (optiInfo == null || !File.Exists(_vault.GetToolPath(optiInfo))))
            throw new InvalidOperationException("OptiScaler is not downloaded yet. Click Download Tools first.");

        var dllName = string.IsNullOrWhiteSpace(options.Proxy)
            ? (needOpti ? "winmm.dll" : "version.dll")
            : options.Proxy;

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            // Capture any existing user INI edits before cleaning
            var prevOptiIni = File.Exists(Path.Combine(dir, "OptiScaler.ini"))
                ? ReadExistingIniValues(File.ReadAllText(Path.Combine(dir, "OptiScaler.ini")))
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var tmp = Path.Combine(Path.GetTempPath(), $"dlssfg_{Guid.NewGuid():N}");
            var tmpSm86 = Path.Combine(tmp, "sm86");
            var tmpOpti = Path.Combine(tmp, "opti");
            Directory.CreateDirectory(tmpSm86);
            Directory.CreateDirectory(tmpOpti);

            try
            {
                // Stage & extract BOTH archives in temp before touching the game folder
                progress?.Report("Extracting dlssg_for_sm86…");
                ZipFile.ExtractToDirectory(_vault.GetToolPath(sm86Info), tmpSm86, true);
                var sRoot = FindExtractedRoot(tmpSm86, "dlssg_sm86.ini");
                var sm86Dll = Directory.EnumerateFiles(sRoot, "*.dll").FirstOrDefault()
                    ?? throw new InvalidOperationException("Could not find dlssg_for_sm86 DLL inside archive.");

                string oRoot = "";
                if (needOpti && optiInfo != null)
                {
                    progress?.Report("Extracting OptiScaler…");
                    ExtractSevenZip(_vault.GetToolPath(optiInfo), tmpOpti);
                    oRoot = FindExtractedRoot(tmpOpti, "OptiScaler.dll");
                    if (!File.Exists(Path.Combine(oRoot, "OptiScaler.dll")))
                        throw new InvalidOperationException("OptiScaler.dll was not found inside the OptiScaler archive.");
                }

                progress?.Report("Cleaning previous mod files…");
                CleanGameFolder(dir, state);

                // Copy shared dlssg_sm86 runtime folder & ini
                var runtimeSrc = Path.Combine(sRoot, "dlssg_sm86");
                if (Directory.Exists(runtimeSrc))
                    CopyDirectory(runtimeSrc, Path.Combine(dir, "dlssg_sm86"));

                var smIniDest = Path.Combine(dir, "dlssg_sm86.ini");
                File.Copy(Path.Combine(sRoot, "dlssg_sm86.ini"), smIniDest, true);

                var trackedFiles = new List<string> { dllName, "dlssg_sm86", "dlssg_sm86.ini", "dlssg_sm86.log" };

                if (needOpti && optiInfo != null)
                {
                    var optiSubDir = Path.Combine(oRoot, "OptiScaler");
                    if (Directory.Exists(optiSubDir))
                        CopyDirectory(optiSubDir, Path.Combine(dir, "OptiScaler"));

                    File.Copy(Path.Combine(oRoot, "OptiScaler.dll"), Path.Combine(dir, dllName), true);

                    var optiIniSrc = Path.Combine(oRoot, "OptiScaler.ini");
                    var optiIniDest = Path.Combine(dir, "OptiScaler.ini");
                    File.Copy(optiIniSrc, optiIniDest, true);

                    // Install SM86 as OptiScaler ASI plugin
                    var pluginsDir = Path.Combine(dir, "OptiScaler", "plugins");
                    Directory.CreateDirectory(pluginsDir);
                    File.Copy(sm86Dll, Path.Combine(pluginsDir, "dlssg_for_sm86.asi"), true);

                    progress?.Report("Configuring OptiScaler.ini…");
                    var iniText = File.ReadAllText(optiIniDest);

                    // Re-apply any custom non-managed keys from previous install
                    iniText = MergePreservedIniKeys(iniText, prevOptiIni);

                    // Apply verified SM86 + splash settings
                    iniText = SetIniKey(iniText, new[] { "DisableSplash" }, options.DisableSplash ? "true" : "false");
                    iniText = SetIniKey(iniText, new[] { "ShortcutKey", "OverlayKey", "MenuKey" }, "0x24");
                    iniText = SetIniKey(iniText, new[] { "LoadAsiPlugins", "EnableAsiPlugins" }, "true");
                    iniText = SetIniKey(iniText, new[] { "Dxgi", "SpoofHWSGpu" }, "true");
                    iniText = SetIniKey(iniText, new[] { "SpoofedVendorId" }, "0x10de");
                    iniText = SetIniKey(iniText, new[] { "SpoofedDeviceId" }, "0x2b80");
                    iniText = SetIniKey(iniText, new[] { "SpoofedGPUName" }, "NVIDIA GeForce RTX 5090");
                    iniText = SetIniKey(iniText, new[] { "SpoofHAGS" }, "true");
                    iniText = SetIniKey(iniText, new[] { "StreamlineSpoofing" }, "true");
                    if (options.SpoofVram12)
                        iniText = SetIniKey(iniText, new[] { "DxgiVRAM", "SpoofedVRAM" }, "12");

                    File.WriteAllText(optiIniDest, iniText, new UTF8Encoding(false));
                    trackedFiles.AddRange(new[] { "OptiScaler", "OptiScaler.ini", "OptiScaler.log" });
                }
                else
                {
                    // Standalone dlssg_for_sm86: use root version.dll or alternatives\<dllName>
                    var standaloneSrc = Path.Combine(sRoot, dllName);
                    if (!File.Exists(standaloneSrc))
                    {
                        var altPath = Path.Combine(sRoot, "alternatives", dllName);
                        if (File.Exists(altPath))
                            standaloneSrc = altPath;
                        else
                            standaloneSrc = sm86Dll;
                    }
                    File.Copy(standaloneSrc, Path.Combine(dir, dllName), true);
                }

                // Configure dlssg_sm86.ini
                progress?.Report("Configuring dlssg_sm86.ini…");
                var smIni = File.ReadAllText(smIniDest);
                smIni = Regex.Replace(smIni, @"(?ms)(\[Logging\][^\[]*?^[ \t]*);?[ \t]*(Level[ \t]*=[ \t]*)\d+", "${1}${2}2");
                var hudVal = options.DebugHud ? "1" : "0";
                smIni = Regex.Replace(smIni, @"(?ms)(\[Debug\][^\[]*?^[ \t]*);?[ \t]*(DebugHud[ \t]*=[ \t]*)\d+", $"${{1}}${{2}}{hudVal}");
                File.WriteAllText(smIniDest, smIni, new UTF8Encoding(false));

                if (options.PatchEngineIni)
                    ApplyUe5EngineIni(dir);

                state.Games[dir] = new TrackedGame
                {
                    Directory = dir,
                    DisplayName = scan.DisplayName,
                    ExeName = scan.ExeName,
                    Mode = options.Mode,
                    Proxy = dllName,
                    UseNightly = options.UseNightly,
                    SpoofVram12 = options.SpoofVram12,
                    DebugHud = options.DebugHud,
                    PatchEngineIni = options.PatchEngineIni,
                    DisableSplash = options.DisableSplash,
                    InstalledOptiTag = needOpti ? (optiInfo?.Tag ?? "") : "Standalone",
                    InstalledSm86Tag = sm86Info.Tag,
                    InstalledFiles = trackedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                };

                _vault.SaveTracker(state);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }, ct);
    }

    public void Uninstall(string dir, string exeName, TrackerState state)
    {
        if (GameScanner.IsProcessRunning(exeName))
            throw new InvalidOperationException($"{exeName} is currently running. Close the game first.");

        CleanGameFolder(dir, state);
        state.Games.Remove(dir);
        _vault.SaveTracker(state);
    }

    public void CleanGameFolder(string dir, TrackerState state)
    {
        if (!Directory.Exists(dir)) return;

        // Only delete proxy DLLs & files that WE installed (never touch foreign mod/loader DLLs)
        if (state.Games.TryGetValue(dir, out var tracked))
        {
            foreach (var rel in tracked.InstalledFiles)
                DeleteIfExists(Path.Combine(dir, rel));
        }

        string[] standardPaths =
        {
            "OptiScaler", "OptiScaler.ini", "OptiScaler.log",
            "dlssg_sm86", "dlssg_sm86.ini", "dlssg_sm86.log",
            Path.Combine("plugins", "dlssg_for_sm86.asi")
        };

        foreach (var rel in standardPaths)
            DeleteIfExists(Path.Combine(dir, rel));

        var pluginsDir = Path.Combine(dir, "plugins");
        if (Directory.Exists(pluginsDir) && !Directory.EnumerateFileSystemEntries(pluginsDir).Any())
            try { Directory.Delete(pluginsDir); } catch { }
    }

    private static void ExtractSevenZip(string archivePath, string destDir)
    {
        using var archive = SevenZipArchive.Open(archivePath);
        using var reader = archive.ExtractAllEntries();
        reader.WriteAllToDirectory(destDir, new ExtractionOptions
        {
            ExtractFullPath = true,
            Overwrite = true
        });
    }

    private static string FindExtractedRoot(string extractDir, string markerFile)
    {
        if (File.Exists(Path.Combine(extractDir, markerFile)))
            return extractDir;

        var sub = Directory.EnumerateDirectories(extractDir)
            .FirstOrDefault(d => File.Exists(Path.Combine(d, markerFile)));
        return sub ?? extractDir;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch { /* ignore locked logs */ }
    }

    private static readonly HashSet<string> ManagedOptiKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "DisableSplash", "ShortcutKey", "OverlayKey", "MenuKey", "LoadAsiPlugins", "EnableAsiPlugins",
        "Dxgi", "SpoofHWSGpu", "SpoofedVendorId", "SpoofedDeviceId", "SpoofedGPUName",
        "SpoofHAGS", "StreamlineSpoofing", "DxgiVRAM", "SpoofedVRAM"
    };

    private static Dictionary<string, string> ReadExistingIniValues(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"(?m)^[ \t]*([A-Za-z0-9_.-]+)[ \t]*=[ \t]*([^;\r\n]*)"))
        {
            var k = m.Groups[1].Value.Trim();
            var v = m.Groups[2].Value.Trim();
            if (!ManagedOptiKeys.Contains(k) && !v.Equals("auto", StringComparison.OrdinalIgnoreCase))
                map[k] = v;
        }
        return map;
    }

    private static string MergePreservedIniKeys(string freshIni, Dictionary<string, string> previousUserKeys)
    {
        foreach (var kv in previousUserKeys)
            freshIni = SetIniKey(freshIni, new[] { kv.Key }, kv.Value);
        return freshIni;
    }

    private static string SetIniKey(string text, string[] keys, string value)
    {
        foreach (var key in keys)
        {
            var pattern = $@"(?m)^[ \t]*;?[ \t]*({Regex.Escape(key)})[ \t]*=[ \t]*([^\r\n;]*)(.*)$";
            var match = Regex.Match(text, pattern);
            if (match.Success)
            {
                return Regex.Replace(text, pattern, m => $"{m.Groups[1].Value}={value}{m.Groups[3].Value}", RegexOptions.None, TimeSpan.FromSeconds(2));
            }
        }
        return text;
    }

    private static void ApplyUe5EngineIni(string binDir)
    {
        var parent1 = Directory.GetParent(binDir);
        var projRoot = parent1?.Parent?.FullName;
        if (string.IsNullOrEmpty(projRoot)) return;

        var savedDir = Path.Combine(projRoot, "Saved");
        if (!Directory.Exists(savedDir)) return;

        var cfgBase = Path.Combine(savedDir, "Config");
        var cfgDir = Directory.Exists(cfgBase)
            ? Directory.EnumerateDirectories(cfgBase).FirstOrDefault()
            : null;
        cfgDir ??= Path.Combine(cfgBase, "WindowsClient");
        Directory.CreateDirectory(cfgDir);

        var engIni = Path.Combine(cfgDir, "Engine.ini");
        var content = File.Exists(engIni) ? File.ReadAllText(engIni) : "";
        if (!content.Contains("r.Streamline.DLSSG.Enable", StringComparison.OrdinalIgnoreCase))
        {
            File.AppendAllText(engIni, "\r\n[SystemSettings]\r\nr.Streamline.DLSSG.Enable=1\r\n");
        }
    }
}
