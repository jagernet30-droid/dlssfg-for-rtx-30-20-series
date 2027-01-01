using System.Diagnostics;
using System.IO;
using DlssfgFor3020Series.Models;

namespace DlssfgFor3020Series.Services;

public class GameScanner
{
    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content", "Paks", "Movies", "Saved", "Logs", "ShaderCache", "DirectXRedist",
        "__pycache__", ".git", "Redist", "_CommonRedist", "OptiScaler", "dlssg_sm86",
        "AntiCheatExpert", "EasyAntiCheat", "BattlEye", "CrashReport", "CEF", "WebView2"
    };

    private static readonly string[] IgnoredExeSubstrings =
    {
        "unins", "crashhandler", "crashreport", "prereq", "webhelper", "zf_game_browser",
        "qtwebengine", "vc_redist", "dxsetup", "launcher", "updater", "update", "setup",
        "sguard", "anticheat", "beclient", "easyanticheat", "7z", "cefprocess", "bootstrap"
    };

    private static readonly string[] LauncherFrameworkDlls =
    {
        "libcef.dll", "Qt5Core.dll", "Qt6Core.dll", "chrome_elf.dll"
    };

    private static readonly string[] GameProximityDlls =
    {
        "nvngx_dlss.dll", "nvngx_dlssg.dll", "sl.interposer.dll", "sl.dlss_g.dll",
        "amd_fidelityfx_dx12.dll", "libxess.dll", "GameAssembly.dll", "UnityPlayer.dll"
    };

    private static readonly (string Pattern, string Label)[] KnownAntiCheats =
    {
        ("AntiCheatExpert", "ACE"),
        ("ACE-Base", "ACE"),
        ("SGuard", "ACE"),
        ("EasyAntiCheat", "EAC"),
        ("BattlEye", "BattlEye"),
        ("HoYoKProtect", "HoYoKProtect"),
        ("mhyprot", "mhyprot"),
        ("XignCode", "XignCode"),
        ("GameGuard", "GameGuard"),
        ("NeacProtect", "NeacProtect"),
        ("BlackCipher", "BlackCipher")
    };

    private static readonly Dictionary<string, string> KnownUpscalerDlls = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sl.dlss_g.dll"] = "DLSS-G",
        ["nvngx_dlssg.dll"] = "DLSS-G",
        ["sl.interposer.dll"] = "Streamline",
        ["sl.dlss.dll"] = "DLSS",
        ["nvngx_dlss.dll"] = "DLSS",
        ["amd_fidelityfx_framegeneration_dx12.dll"] = "FSR-FG",
        ["amd_fidelityfx_dx12.dll"] = "FSR",
        ["ffx_fsr2_api_x64.dll"] = "FSR",
        ["ffx_fsr2_api_dx12_x64.dll"] = "FSR",
        ["libxess_fg.dll"] = "XeSS-FG",
        ["libxess.dll"] = "XeSS"
    };

    public GameScanResult Scan(string inputPath, TrackerState tracker)
    {
        var isExplicitFile = File.Exists(inputPath);
        var dir = isExplicitFile ? Path.GetDirectoryName(inputPath)! : inputPath;
        if (!Directory.Exists(dir))
            throw new DirectoryNotFoundException($"Folder not found: {dir}");

        var exePath = FindMainExecutable(dir, isExplicitFile ? inputPath : null);
        var resolvedDir = !string.IsNullOrEmpty(exePath) ? Path.GetDirectoryName(exePath)! : dir;
        var exeName = !string.IsNullOrEmpty(exePath) ? Path.GetFileName(exePath) : "";

        var engineHint = DetectEngine(resolvedDir, exeName);
        var scanRoot = GetGameScanRoot(resolvedDir);
        var dlls = ScanForUpscalerDlls(scanRoot);
        var antiCheat = DetectAntiCheat(scanRoot);

        var (level, headline, detail) = EvaluateSupport(dlls);
        var isRunning = IsProcessRunning(exeName);

        tracker.Games.TryGetValue(resolvedDir, out var tracked);
        var occupiedProxies = DetectOccupiedProxies(resolvedDir, tracked);

        var displayName = tracked?.DisplayName ?? InferDisplayName(resolvedDir, exeName);

        return new GameScanResult
        {
            ResolvedDir = resolvedDir,
            ExePath = exePath,
            ExeName = exeName,
            DisplayName = displayName,
            EngineHint = engineHint,
            DetectedAntiCheat = antiCheat,
            OccupiedProxies = occupiedProxies,
            FoundDlls = dlls,
            SupportLevel = level,
            SupportHeadline = headline,
            SupportDetail = detail,
            IsRunning = isRunning,
            TrackedRecord = tracked
        };
    }

    private static string FindMainExecutable(string rootDir, string? explicitExe)
    {
        // Step 0: Direct .exe drop always wins
        if (!string.IsNullOrEmpty(explicitExe) &&
            explicitExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(explicitExe))
        {
            return explicitExe;
        }

        // Step 1: Unreal Engine *-Win64-Shipping.exe (drills up to 5 levels from launcher root)
        var shipping = EnumerateFilesBounded(rootDir, "*-Win64-Shipping.exe", 5)
            .OrderByDescending(p => new FileInfo(p).Length)
            .FirstOrDefault();
        if (shipping != null) return shipping;

        // Step 2: Unity game (UnityPlayer.dll + matching <Name>_Data folder)
        foreach (var unityDll in EnumerateFilesBounded(rootDir, "UnityPlayer.dll", 4))
        {
            var unityDir = Path.GetDirectoryName(unityDll)!;
            var exes = Directory.EnumerateFiles(unityDir, "*.exe")
                .Where(p => !IsIgnoredExe(Path.GetFileName(p)))
                .ToList();

            var matchedData = exes.FirstOrDefault(p =>
                Directory.Exists(Path.Combine(unityDir, Path.GetFileNameWithoutExtension(p) + "_Data")));
            if (matchedData != null) return matchedData;

            var largestUnityExe = exes.OrderByDescending(p => new FileInfo(p).Length).FirstOrDefault();
            if (largestUnityExe != null) return largestUnityExe;
        }

        // Step 3: Scored generic search (skips launchers, CEF/Qt helpers, anti-cheat binaries)
        var candidates = EnumerateFilesBounded(rootDir, "*.exe", 3)
            .Where(p => !IsIgnoredExe(Path.GetFileName(p)))
            .Select(p => new { Path = p, Score = ScoreExecutable(p) })
            .OrderByDescending(x => x.Score)
            .ToList();

        return candidates.FirstOrDefault()?.Path ?? "";
    }

    private static long ScoreExecutable(string exePath)
    {
        var fi = new FileInfo(exePath);
        var dir = fi.DirectoryName ?? "";
        long score = fi.Length / (1024 * 1024); // MB size baseline

        if (fi.Length > 5 * 1024 * 1024) score += 20;

        // Boost if sitting next to upscaler or game engine DLLs
        foreach (var dll in GameProximityDlls)
        {
            if (File.Exists(Path.Combine(dir, dll)))
                score += 50;
        }

        // Penalize folders with Electron/Qt/CEF launcher runtimes
        foreach (var dll in LauncherFrameworkDlls)
        {
            if (File.Exists(Path.Combine(dir, dll)))
                score -= 80;
        }

        return score;
    }

    private static bool IsIgnoredExe(string fileName)
    {
        return IgnoredExeSubstrings.Any(s => fileName.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    private static string DetectEngine(string resolvedDir, string exeName)
    {
        if (exeName.EndsWith("-Win64-Shipping.exe", StringComparison.OrdinalIgnoreCase))
            return "Unreal Engine";
        if (File.Exists(Path.Combine(resolvedDir, "UnityPlayer.dll")))
            return "Unity";
        return "Native";
    }

    private static string GetGameScanRoot(string resolvedDir)
    {
        var dirInfo = new DirectoryInfo(resolvedDir);
        if (dirInfo.Name.Equals("Win64", StringComparison.OrdinalIgnoreCase) &&
            dirInfo.Parent?.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase) == true &&
            dirInfo.Parent.Parent != null)
        {
            var projRoot = dirInfo.Parent.Parent;
            if (projRoot.Parent != null && Directory.Exists(Path.Combine(projRoot.Parent.FullName, "Engine")))
                return projRoot.Parent.FullName;
            return projRoot.FullName;
        }

        return resolvedDir;
    }

    private static List<DetectedDll> ScanForUpscalerDlls(string rootDir)
    {
        var found = new Dictionary<string, DetectedDll>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in EnumerateFilesBounded(rootDir, "*.dll", 5))
        {
            var name = Path.GetFileName(file);
            if (!KnownUpscalerDlls.TryGetValue(name, out var kind)) continue;
            if (found.ContainsKey(name)) continue;

            string ver = "";
            try
            {
                var info = FileVersionInfo.GetVersionInfo(file);
                ver = (info.FileVersion ?? info.ProductVersion ?? "").Trim();
            }
            catch { }

            found[name] = new DetectedDll { Name = name, Kind = kind, Version = ver };
        }

        return found.Values
            .OrderBy(d => d.Kind == "DLSS-G" ? 0 : d.Kind == "Streamline" ? 1 : 2)
            .ThenBy(d => d.Name)
            .ToList();
    }

    private static (SupportLevel, string, string) EvaluateSupport(List<DetectedDll> dlls)
    {
        if (dlls.Count == 0)
        {
            return (
                SupportLevel.NoUpscalerFound,
                "DLSS-G not detected",
                "It may not be supported, or the game hasn't shipped DLSS yet (common for pre-installed live-service games)."
            );
        }

        var dlssg = dlls.FirstOrDefault(d => d.Kind == "DLSS-G");
        var sl = dlls.FirstOrDefault(d => d.Kind == "Streamline");
        if (dlssg != null)
        {
            var verText = !string.IsNullOrEmpty(dlssg.Version) ? $" ({dlssg.Version})" : "";
            var slText = sl != null && !string.IsNullOrEmpty(sl.Version) ? $" · Streamline {sl.Version}" : "";
            return (
                SupportLevel.ReadyForDlssFg,
                "DLSS Frame Generation detected",
                $"Found {dlssg.Name}{verText}{slText}."
            );
        }

        var names = string.Join(", ", dlls.Select(d => d.Name).Take(3));
        return (
            SupportLevel.UpscalerOnly,
            "Upscaler detected (no DLSS-G DLL found)",
            $"Found {names}, but no DLSS Frame Gen DLL. It may not be supported or hasn't shipped yet."
        );
    }

    private static string DetectAntiCheat(string rootDir)
    {
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(rootDir, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 3,
                IgnoreInaccessible = true
            }))
            {
                var name = Path.GetFileName(entry);
                foreach (var (pattern, label) in KnownAntiCheats)
                {
                    if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                        return label;
                }
            }
        }
        catch { }

        return "";
    }

    private static List<string> DetectOccupiedProxies(string resolvedDir, TrackedGame? tracked)
    {
        var ownedFiles = new HashSet<string>(
            tracked?.InstalledFiles ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var occupied = new List<string>();
        foreach (var proxy in ModInstallerService.AllProxies)
        {
            if (ownedFiles.Contains(proxy)) continue;
            if (File.Exists(Path.Combine(resolvedDir, proxy)))
                occupied.Add(proxy);
        }
        return occupied;
    }

    private static string InferDisplayName(string resolvedDir, string exeName)
    {
        if (!string.IsNullOrEmpty(exeName))
        {
            var clean = Path.GetFileNameWithoutExtension(exeName)
                .Replace("-Win64-Shipping", "", StringComparison.OrdinalIgnoreCase)
                .Replace("_", " ")
                .Trim();
            if (!string.IsNullOrEmpty(clean) && !clean.Equals("Client", StringComparison.OrdinalIgnoreCase))
                return clean;
        }
        return new DirectoryInfo(resolvedDir).Name;
    }

    public static bool IsProcessRunning(string exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return false;
        try
        {
            var procName = Path.GetFileNameWithoutExtension(exeName);
            return Process.GetProcessesByName(procName).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateFilesBounded(string rootDir, string pattern, int maxDepth)
    {
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((rootDir, 0));

        while (stack.Count > 0)
        {
            var (current, depth) = stack.Pop();

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(current, pattern); }
            catch { continue; }

            foreach (var f in files)
                yield return f;

            if (depth >= maxDepth) continue;

            IEnumerable<string> subdirs;
            try { subdirs = Directory.EnumerateDirectories(current); }
            catch { continue; }

            foreach (var sub in subdirs)
            {
                var name = Path.GetFileName(sub);
                if (!IgnoredDirs.Contains(name))
                    stack.Push((sub, depth + 1));
            }
        }
    }
}
