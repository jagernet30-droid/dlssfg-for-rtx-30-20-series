namespace DlssfgFor3020Series.Models;

public class ToolReleaseInfo
{
    public string Tag { get; set; } = "";
    public string FileName { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string ETag { get; set; } = "";
}

public class RemoteReleaseCheck
{
    public string Tag { get; set; } = "";
    public string FileName { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string ETag { get; set; } = "";
    public bool IsDownloaded { get; set; }
    public bool UpdateAvailable { get; set; }
}

public class TrackedGame
{
    public string Directory { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ExeName { get; set; } = "";
    public string Mode { get; set; } = "OptiWithSM86"; // OptiWithSM86 | StandaloneSM86
    public string Proxy { get; set; } = "winmm.dll";
    public bool UseNightly { get; set; } = true;
    public bool SpoofVram12 { get; set; }
    public bool DebugHud { get; set; }
    public bool PatchEngineIni { get; set; }
    public bool DisableSplash { get; set; } = true;
    public string InstalledOptiTag { get; set; } = "";
    public string InstalledSm86Tag { get; set; } = "";
    public List<string> InstalledFiles { get; set; } = new();
}

public class TrackerState
{
    public ToolReleaseInfo? OptiNightly { get; set; }
    public ToolReleaseInfo? OptiStable { get; set; }
    public ToolReleaseInfo? Sm86 { get; set; }
    public Dictionary<string, TrackedGame> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public enum SupportLevel
{
    ReadyForDlssFg,   // Native DLSS-G / Streamline DLSS-G DLLs found
    UpscalerOnly,     // DLSS2 / FSR / XeSS found (no native DLSS-G DLL detected)
    NoUpscalerFound   // No known upscaler/FG DLLs found
}

public class DetectedDll
{
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Kind { get; set; } = ""; // DLSS-G, Streamline, DLSS, FSR, XeSS
}

public class GameScanResult
{
    public string ResolvedDir { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string ExeName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string EngineHint { get; set; } = "Unknown";
    public string DetectedAntiCheat { get; set; } = "";
    public List<string> OccupiedProxies { get; set; } = new();
    public List<DetectedDll> FoundDlls { get; set; } = new();
    public SupportLevel SupportLevel { get; set; } = SupportLevel.NoUpscalerFound;
    public string SupportHeadline { get; set; } = "";
    public string SupportDetail { get; set; } = "";
    public bool IsRunning { get; set; }
    public TrackedGame? TrackedRecord { get; set; }
}

public class InstallOptions
{
    public string Mode { get; set; } = "OptiWithSM86";
    public string Proxy { get; set; } = "winmm.dll";
    public bool UseNightly { get; set; } = true;
    public bool SpoofVram12 { get; set; }
    public bool DebugHud { get; set; }
    public bool PatchEngineIni { get; set; }
    public bool DisableSplash { get; set; } = true;
}
