using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DlssfgFor3020Series.Models;
using DlssfgFor3020Series.Services;
using Forms = System.Windows.Forms;

namespace DlssfgFor3020Series;

public partial class MainWindow : Window
{
    private readonly ToolVaultService _vault = new();
    private readonly GameScanner _scanner = new();
    private readonly ModInstallerService _installer;

    private TrackerState _state;
    private RemoteReleaseCheck? _latestOpti;
    private RemoteReleaseCheck? _latestSm86;
    private GameScanResult? _currentScan;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        _installer = new ModInstallerService(_vault);
        _state = _vault.LoadTracker();

        PopulateProxyDropdown(Array.Empty<string>(), "winmm.dll");

        RefreshTrackedGamesList();
        Loaded += async (_, _) => await CheckToolsAsync();
    }

    private async Task CheckToolsAsync()
    {
        SetBusy(true, "Checking GitHub for OptiScaler and dlssg_for_sm86…");
        SetHeaderPill("Checking…", "TextTertiary", "SubtleBg", "TextSecondary");

        try
        {
            var useNightly = ChkNightly.IsChecked != false;
            var (opti, sm86) = await _vault.CheckLatestReleasesAsync(_state, useNightly);
            _latestOpti = opti;
            _latestSm86 = sm86;

            UpdateToolsCard();
            RefreshTrackedGamesList();
            if (_currentScan != null)
                UpdateSelectedGameView();

            SetFooter("Ready");
        }
        catch (Exception ex)
        {
            SetHeaderPill("Offline", "StatusAmber", "StatusAmberBg", "StatusAmber");
            TxtOptiStatus.Text = _state.OptiNightly != null ? $"Cached: {_state.OptiNightly.Tag}" : "Could not reach GitHub";
            TxtSm86Status.Text = _state.Sm86 != null ? $"Cached: {_state.Sm86.Tag}" : "Could not reach GitHub";
            SetFooter($"GitHub check failed: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateToolsCard()
    {
        if (_latestOpti == null || _latestSm86 == null) return;

        var optiReady = _latestOpti.IsDownloaded;
        var sm86Ready = _latestSm86.IsDownloaded;

        if (optiReady && sm86Ready)
        {
            ToolsReadyRow.Visibility = Visibility.Visible;
            ToolsActionPanel.Visibility = Visibility.Collapsed;
            ToolsReadySummary.Text = $"OptiScaler {_latestOpti.Tag}  ·  dlssg_for_sm86 {_latestSm86.Tag}";
            ToolsReadySub.Text = "Up to date and cached locally";
            SetHeaderPill("Tools ready", "StatusGreen", "StatusGreenBg", "StatusGreen");
        }
        else
        {
            ToolsReadyRow.Visibility = Visibility.Collapsed;
            ToolsActionPanel.Visibility = Visibility.Visible;

            TxtOptiStatus.Text = optiReady ? $"Cached ({_latestOpti.Tag})" : $"Latest: {_latestOpti.Tag}";
            TxtOptiBadge.Text = optiReady ? "Ready" : "Download needed";
            TxtOptiBadge.Foreground = BrushOf(optiReady ? "StatusGreen" : "StatusAmber");

            TxtSm86Status.Text = sm86Ready ? $"Cached ({_latestSm86.Tag})" : $"Latest: {_latestSm86.Tag}";
            TxtSm86Badge.Text = sm86Ready ? "Ready" : "Download needed";
            TxtSm86Badge.Foreground = BrushOf(sm86Ready ? "StatusGreen" : "StatusAmber");

            var anyCached = _state.OptiNightly != null || _state.Sm86 != null;
            BtnDownloadTools.Content = anyCached ? "Update Required Tools" : "Download Required Tools";
            BtnDownloadTools.IsEnabled = true;

            SetHeaderPill(anyCached ? "Update available" : "Setup needed", "StatusAmber", "StatusAmberBg", "StatusAmber");
        }
    }

    private async void BtnDownloadTools_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _latestOpti == null || _latestSm86 == null) return;
        SetBusy(true, "Downloading required tools…");

        try
        {
            var progress = new Progress<string>(SetFooter);
            var useNightly = ChkNightly.IsChecked != false;

            await _vault.DownloadToolAsync(
                _latestOpti,
                useNightly ? _state.OptiNightly : _state.OptiStable,
                info =>
                {
                    if (useNightly) _state.OptiNightly = info;
                    else _state.OptiStable = info;
                },
                _state,
                progress);

            await _vault.DownloadToolAsync(
                _latestSm86,
                _state.Sm86,
                info => _state.Sm86 = info,
                _state,
                progress);

            UpdateToolsCard();
            RefreshTrackedGamesList();
            if (_currentScan != null)
                UpdateSelectedGameView();

            SetFooter("Tools downloaded and ready.");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Download failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetFooter("Download failed.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void BtnRecheckTools_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) await CheckToolsAsync();
    }

    private async void ChkNightly_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy) await CheckToolsAsync();
    }

    private void BtnSelectGame_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Select a game or launcher folder",
            UseDescriptionForTitle = true
        };

        if (_currentScan != null && Directory.Exists(_currentScan.ResolvedDir))
            dialog.SelectedPath = _currentScan.ResolvedDir;

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
            InspectAndSelectGame(dialog.SelectedPath);
    }

    private void BtnPickExe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select the game executable (.exe)",
            Filter = "Game Executable (*.exe)|*.exe",
            CheckFileExists = true
        };

        if (_currentScan != null && Directory.Exists(_currentScan.ResolvedDir))
            dialog.InitialDirectory = _currentScan.ResolvedDir;

        if (dialog.ShowDialog(this) == true)
            InspectAndSelectGame(dialog.FileName);
    }

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        var paths = (string[])e.Data.GetData(System.Windows.DataFormats.FileDrop);
        if (paths.Length > 0)
            InspectAndSelectGame(paths[0]);
    }

    private void InspectAndSelectGame(string path)
    {
        try
        {
            _currentScan = _scanner.Scan(path, _state);
            ApplyDefaultsToAdvancedControls(_currentScan);
            UpdateSelectedGameView();
            SetFooter($"Inspected {_currentScan.DisplayName}");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Could not inspect folder", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool _suppressSelectionEvents;

    private void ApplyDefaultsToAdvancedControls(GameScanResult scan)
    {
        _suppressSelectionEvents = true;
        try
        {
            if (scan.TrackedRecord != null)
            {
                SelectComboTag(CmbMode, scan.TrackedRecord.Mode);
                PopulateProxyDropdown(scan.OccupiedProxies, scan.TrackedRecord.Proxy);
                ChkNightly.IsChecked = scan.TrackedRecord.UseNightly;
                ChkDisableSplash.IsChecked = scan.TrackedRecord.DisableSplash;
                ChkVram12.IsChecked = scan.TrackedRecord.SpoofVram12;
                ChkDebugHud.IsChecked = scan.TrackedRecord.DebugHud;
                ChkEngineIni.IsChecked = scan.TrackedRecord.PatchEngineIni;
            }
            else if (!string.IsNullOrEmpty(scan.DetectedAntiCheat))
            {
                // Anti-cheat detected: default to OptiScaler + SM86 ASI using first free proxy (preferring winmm.dll)
                SelectComboTag(CmbMode, "OptiWithSM86");
                var bestProxy = PickFirstFreeProxy(scan.OccupiedProxies, preferWinmm: true);
                PopulateProxyDropdown(scan.OccupiedProxies, bestProxy);
                ChkNightly.IsChecked = true;
                ChkDisableSplash.IsChecked = true;
                ChkVram12.IsChecked = false;
                ChkDebugHud.IsChecked = false;
                ChkEngineIni.IsChecked = scan.EngineHint == "Unreal Engine";
            }
            else
            {
                // No anti-cheat detected: Standalone SM86 using first free proxy (preferring version.dll)
                SelectComboTag(CmbMode, "StandaloneSM86");
                var bestProxy = PickFirstFreeProxy(scan.OccupiedProxies, preferWinmm: false);
                PopulateProxyDropdown(scan.OccupiedProxies, bestProxy);
                ChkNightly.IsChecked = true;
                ChkDisableSplash.IsChecked = true;
                ChkVram12.IsChecked = false;
                ChkDebugHud.IsChecked = false;
                ChkEngineIni.IsChecked = false;
            }
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private void PopulateProxyDropdown(IEnumerable<string> occupiedList, string preferredProxy)
    {
        var occupied = new HashSet<string>(occupiedList, StringComparer.OrdinalIgnoreCase);
        CmbProxy.Items.Clear();
        ComboBoxItem? toSelect = null;

        foreach (var proxy in ModInstallerService.AllProxies)
        {
            var isUsed = occupied.Contains(proxy);
            var item = new ComboBoxItem
            {
                Content = isUsed ? $"{proxy}  (in use)" : proxy,
                Tag = proxy
            };
            CmbProxy.Items.Add(item);
            if (proxy.Equals(preferredProxy, StringComparison.OrdinalIgnoreCase))
                toSelect = item;
        }

        CmbProxy.SelectedItem = toSelect ?? (CmbProxy.Items.Count > 0 ? CmbProxy.Items[0] : null);
    }

    private static string PickFirstFreeProxy(IEnumerable<string> occupiedList, bool preferWinmm)
    {
        var occupied = new HashSet<string>(occupiedList, StringComparer.OrdinalIgnoreCase);
        var order = preferWinmm
            ? new[] { "winmm.dll", "dbghelp.dll", "version.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll" }
            : new[] { "version.dll", "winmm.dll", "dbghelp.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll" };

        return order.FirstOrDefault(p => !occupied.Contains(p)) ?? order[0];
    }

    private string GetSelectedProxy()
    {
        if (CmbProxy.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            return tag;
        return "winmm.dll";
    }

    private void UpdateSelectedGameView()
    {
        if (_currentScan == null)
        {
            GameEmptyState.Visibility = Visibility.Visible;
            GameSelectedState.Visibility = Visibility.Collapsed;
            return;
        }

        // Refresh tracked & running status
        _state.Games.TryGetValue(_currentScan.ResolvedDir, out var tracked);
        _currentScan.TrackedRecord = tracked;
        _currentScan.IsRunning = GameScanner.IsProcessRunning(_currentScan.ExeName);

        GameEmptyState.Visibility = Visibility.Collapsed;
        GameSelectedState.Visibility = Visibility.Visible;

        TxtGameName.Text = _currentScan.DisplayName;
        TxtPresetTag.Text = !string.IsNullOrEmpty(_currentScan.DetectedAntiCheat)
            ? $"{_currentScan.EngineHint} · {_currentScan.DetectedAntiCheat}"
            : _currentScan.EngineHint;

        TxtGameExe.Text = string.IsNullOrEmpty(_currentScan.ExeName)
            ? "Detected exe: none found"
            : $"Detected exe: {_currentScan.ExeName}";

        if (_currentScan.IsRunning)
        {
            SupportBanner.Background = BrushOf("StatusRedBg");
            TxtSupportHeadline.Foreground = BrushOf("StatusRed");
            TxtSupportHeadline.Text = "Game is currently running";
            TxtSupportDetail.Text = $"Close {_currentScan.ExeName} before installing or uninstalling mod files.";
        }
        else
        {
            var (bg, fg) = _currentScan.SupportLevel switch
            {
                SupportLevel.ReadyForDlssFg => ("StatusGreenBg", "StatusGreen"),
                SupportLevel.UpscalerOnly => ("StatusAmberBg", "StatusAmber"),
                _ => ("StatusAmberBg", "StatusAmber")
            };
            SupportBanner.Background = BrushOf(bg);
            TxtSupportHeadline.Foreground = BrushOf(fg);
            TxtSupportHeadline.Text = _currentScan.SupportHeadline;
            TxtSupportDetail.Text = _currentScan.SupportDetail;
        }

        TxtPresetNote.Visibility = Visibility.Collapsed;

        // Show note if any foreign proxy DLLs were detected in the game folder
        if (_currentScan.OccupiedProxies.Count > 0)
        {
            var usedNames = string.Join(", ", _currentScan.OccupiedProxies);
            var chosenProxy = GetSelectedProxy();
            var isOverwriting = _currentScan.OccupiedProxies.Any(p => p.Equals(chosenProxy, StringComparison.OrdinalIgnoreCase));
            TxtOccupiedNote.Text = isOverwriting
                ? $"Warning: {chosenProxy} is already in use by another mod/loader."
                : $"Existing {usedNames} detected (kept untouched) — using {chosenProxy}.";
            TxtOccupiedNote.Visibility = Visibility.Visible;
        }
        else
        {
            TxtOccupiedNote.Visibility = Visibility.Collapsed;
        }

        var toolsReady = ToolsAreCachedForCurrentSelection();
        BtnInstallGame.IsEnabled = !_isBusy && !_currentScan.IsRunning && toolsReady;

        // Calm neutral button style when DLSS-G is not detected; blue primary button only when ready
        var usePrimaryStyle = _currentScan.SupportLevel == SupportLevel.ReadyForDlssFg && !_currentScan.IsRunning;
        BtnInstallGame.Style = (Style)System.Windows.Application.Current.Resources[usePrimaryStyle ? "PrimaryButton" : "SecondaryButton"];

        var opts = ReadInstallOptions();
        var modeSummary = opts.Mode == "OptiWithSM86"
            ? (!string.IsNullOrEmpty(_currentScan.DetectedAntiCheat)
                ? $"{_currentScan.DetectedAntiCheat} detected · uses OptiScaler ({opts.Proxy}) + SM86 ASI, splash disabled."
                : $"Uses OptiScaler ({opts.Proxy}) + SM86 ASI, splash disabled. Home key opens menu.")
            : $"No anti-cheat detected · uses lightweight Standalone SM86 ({opts.Proxy}), no OptiScaler needed.";

        if (tracked != null)
        {
            var needsUpdate = IsGameOutdated(tracked);
            BtnInstallGame.Content = needsUpdate ? "Update" : "Reinstall";
            BtnUninstallGame.Visibility = Visibility.Visible;
            BtnUninstallGame.IsEnabled = !_isBusy && !_currentScan.IsRunning;
            TxtActionHint.Text = $"Installed ({tracked.InstalledOptiTag} + {tracked.InstalledSm86Tag} via {tracked.Proxy}).";
        }
        else
        {
            BtnInstallGame.Content = "Install";
            BtnUninstallGame.Visibility = Visibility.Collapsed;
            TxtActionHint.Text = toolsReady
                ? modeSummary
                : "Download the required tools above first to enable installation.";
        }
    }

    private async void BtnInstallGame_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentScan == null) return;

        if (_currentScan.SupportLevel != SupportLevel.ReadyForDlssFg)
        {
            var msg = _currentScan.SupportLevel == SupportLevel.NoUpscalerFound
                ? "DLSS Frame Generation was not detected in this game.\n\nIt may not be supported, or the game hasn't shipped DLSS yet (common for pre-installed live-service games).\n\nInstall anyway?"
                : "Native DLSS Frame Generation DLL was not detected in this game (only an upscaler was found).\n\nFrame Gen may not be supported, or the game hasn't shipped it yet.\n\nInstall anyway?";

            var confirm = System.Windows.MessageBox.Show(
                this,
                msg,
                "DLSS-G Not Detected",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;
        }

        var options = ReadInstallOptions();

        // Protect foreign proxy DLLs (other mods, ReShade, loaders, etc.) from accidental overwrite
        if (_currentScan.OccupiedProxies.Any(p => p.Equals(options.Proxy, StringComparison.OrdinalIgnoreCase)))
        {
            var overwrite = System.Windows.MessageBox.Show(
                this,
                $"{options.Proxy} already exists in this game folder (likely from another mod or loader).\n\nPick a different Proxy DLL instead, or click Yes to overwrite it.",
                "Proxy DLL Already In Use",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (overwrite != MessageBoxResult.Yes)
                return;
        }

        SetBusy(true, $"Installing to {_currentScan.DisplayName}…");

        try
        {
            var progress = new Progress<string>(SetFooter);
            await _installer.InstallAsync(_currentScan, options, _state, progress);
            RefreshTrackedGamesList();
            UpdateSelectedGameView();
            SetFooter($"Installed to {_currentScan.DisplayName}.");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Install failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetFooter("Install failed.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BtnUninstallGame_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _currentScan == null) return;

        try
        {
            _installer.Uninstall(_currentScan.ResolvedDir, _currentScan.ExeName, _state);
            RefreshTrackedGamesList();
            UpdateSelectedGameView();
            SetFooter($"Removed mod files from {_currentScan.DisplayName}.");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Uninstall failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_currentScan == null || !Directory.Exists(_currentScan.ResolvedDir)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", _currentScan.ResolvedDir) { UseShellExecute = true });
    }

    private async void BtnUpdateAllTracked_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        SetBusy(true, "Updating outdated tracked games…");

        int updated = 0, skippedRunning = 0;
        try
        {
            var progress = new Progress<string>(SetFooter);
            foreach (var game in _state.Games.Values.ToList())
            {
                if (!Directory.Exists(game.Directory) || !IsGameOutdated(game)) continue;
                if (GameScanner.IsProcessRunning(game.ExeName))
                {
                    skippedRunning++;
                    continue;
                }

                var scan = _scanner.Scan(game.Directory, _state);
                var opts = new InstallOptions
                {
                    Mode = game.Mode,
                    Proxy = game.Proxy,
                    UseNightly = game.UseNightly,
                    SpoofVram12 = game.SpoofVram12,
                    DebugHud = game.DebugHud,
                    PatchEngineIni = game.PatchEngineIni,
                    DisableSplash = game.DisableSplash
                };

                await _installer.InstallAsync(scan, opts, _state, progress);
                updated++;
            }

            RefreshTrackedGamesList();
            if (_currentScan != null)
                UpdateSelectedGameView();

            SetFooter(skippedRunning > 0
                ? $"Updated {updated} game(s); skipped {skippedRunning} running game(s)."
                : $"Updated {updated} game(s).");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Update failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetFooter("Update failed.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void TrackedGameItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string dir)
            InspectAndSelectGame(dir);
    }

    private void BtnToggleAdvanced_Click(object sender, RoutedEventArgs e)
    {
        var open = AdvancedPanel.Visibility == Visibility.Visible;
        AdvancedPanel.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        BtnToggleAdvanced.Content = open ? "▸  Advanced options" : "▾  Advanced options";
    }

    private void CmbMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents || CmbProxy == null || CmbMode.SelectedItem is not ComboBoxItem item) return;
        var mode = item.Tag?.ToString() ?? "OptiWithSM86";
        var isOpti = mode == "OptiWithSM86";
        var occupied = _currentScan?.OccupiedProxies ?? (IEnumerable<string>)Array.Empty<string>();
        var best = PickFirstFreeProxy(occupied, preferWinmm: isOpti);
        _suppressSelectionEvents = true;
        PopulateProxyDropdown(occupied, best);
        _suppressSelectionEvents = false;
        if (ChkNightly != null) ChkNightly.IsEnabled = isOpti;
        if (ChkDisableSplash != null) ChkDisableSplash.IsEnabled = isOpti;
        if (ChkVram12 != null) ChkVram12.IsEnabled = isOpti;
        if (_currentScan != null) UpdateSelectedGameView();
    }

    private void CmbProxy_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents || _currentScan == null) return;
        UpdateSelectedGameView();
    }

    private void RefreshTrackedGamesList()
    {
        var items = new List<TrackedGameRow>();
        int outdatedCount = 0;

        foreach (var g in _state.Games.Values.OrderBy(x => x.DisplayName))
        {
            if (!Directory.Exists(g.Directory)) continue;
            var outdated = IsGameOutdated(g);
            if (outdated) outdatedCount++;

            items.Add(new TrackedGameRow
            {
                Directory = g.Directory,
                DisplayName = string.IsNullOrWhiteSpace(g.DisplayName) ? Path.GetFileName(g.Directory) : g.DisplayName,
                Subtitle = $"{g.Proxy} · {g.InstalledOptiTag} + {g.InstalledSm86Tag}",
                StatusText = outdated ? "Update available" : "Up to date",
                StatusBrush = BrushOf(outdated ? "StatusAmber" : "StatusGreen")
            });
        }

        TrackedGamesList.ItemsSource = items;
        TrackedGamesSection.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var toolsCached = _state.Sm86 != null && _state.OptiNightly != null;
        if (outdatedCount > 0 && toolsCached)
        {
            TxtUpdateTrackedBanner.Text = outdatedCount == 1
                ? "A newer tool version is ready for 1 tracked game."
                : $"A newer tool version is ready for {outdatedCount} tracked games.";
            UpdateTrackedBanner.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateTrackedBanner.Visibility = Visibility.Collapsed;
        }
    }

    private bool IsGameOutdated(TrackedGame game)
    {
        if (_state.Sm86 != null && game.InstalledSm86Tag != _state.Sm86.Tag)
            return true;

        if (game.Mode == "OptiWithSM86")
        {
            var latestOpti = game.UseNightly ? _state.OptiNightly : _state.OptiStable;
            if (latestOpti != null && game.InstalledOptiTag != latestOpti.Tag)
                return true;
        }

        return false;
    }

    private bool ToolsAreCachedForCurrentSelection()
    {
        var sm86Ok = _state.Sm86 != null && File.Exists(_vault.GetToolPath(_state.Sm86));
        var mode = (CmbMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "OptiWithSM86";
        if (mode == "StandaloneSM86") return sm86Ok;

        var optiInfo = ChkNightly.IsChecked != false ? _state.OptiNightly : _state.OptiStable;
        var optiOk = optiInfo != null && File.Exists(_vault.GetToolPath(optiInfo));
        return sm86Ok && optiOk;
    }

    private InstallOptions ReadInstallOptions()
    {
        var mode = (CmbMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "OptiWithSM86";
        return new InstallOptions
        {
            Mode = mode,
            Proxy = GetSelectedProxy(),
            UseNightly = ChkNightly.IsChecked != false,
            DisableSplash = ChkDisableSplash.IsChecked != false,
            SpoofVram12 = ChkVram12.IsChecked == true,
            DebugHud = ChkDebugHud.IsChecked == true,
            PatchEngineIni = ChkEngineIni.IsChecked == true
        };
    }

    private static void SelectComboTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (var obj in combo.Items)
        {
            if (obj is ComboBoxItem item && string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void SetHeaderPill(string text, string dotKey, string bgKey, string textKey)
    {
        HeaderStatusText.Text = text;
        HeaderStatusDot.Fill = BrushOf(dotKey);
        HeaderStatusPill.Background = BrushOf(bgKey);
        HeaderStatusText.Foreground = BrushOf(textKey);
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _isBusy = busy;
        FooterProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BtnDownloadTools.IsEnabled = !busy && (_latestOpti != null && _latestSm86 != null);
        BtnUpdateAllTracked.IsEnabled = !busy;
        if (_currentScan != null)
        {
            BtnInstallGame.IsEnabled = !busy && !_currentScan.IsRunning && ToolsAreCachedForCurrentSelection();
            BtnUninstallGame.IsEnabled = !busy && !_currentScan.IsRunning;
        }
        if (status != null) SetFooter(status);
    }

    private void SetFooter(string message) => TxtFooterStatus.Text = message;

    private SolidColorBrush BrushOf(string resourceKey) =>
        (SolidColorBrush)System.Windows.Application.Current.Resources[resourceKey];

    private sealed class TrackedGameRow
    {
        public string Directory { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public string StatusText { get; set; } = "";
        public SolidColorBrush StatusBrush { get; set; } = System.Windows.Media.Brushes.Gray;
    }
}
