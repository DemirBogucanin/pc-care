using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PCCare.Helpers;
using PCCare.Models;
using PCCare.Services;

namespace PCCare.ViewModels;

public sealed class StorageViewModel : ObservableObject
{
    private readonly DiskHealthService _diskHealthService;
    private readonly StorageAnalyzerService _analyzerService;

    private bool _isOverviewTab = true;
    private bool _isLoadingHealth;
    private bool _hasLoadedHealth;
    private bool _isScanning;
    private bool _isDeleting;
    private bool _hasScanned;
    private bool _isDeleteConfirmVisible;
    private bool _permanentlyDelete;
    private double _scanProgress;
    private string _healthStatusText = "Reading disk health...";
    private string _scanStatusText = "Choose a drive and start a scan.";
    private string _scanCurrentPath = string.Empty;
    private string _breadcrumbText = "C:";
    private string _scanSummaryText = "No scan yet";
    private string _deleteConfirmSummary = string.Empty;
    private string _trimText = "Unknown";
    private string _smartText = "Not reported";
    private string _smartDetail = string.Empty;
    private bool _smartWarning;
    private string _lastHealthCheckText = "Not checked yet";
    private DateTime? _lastScanTime;
    private string _currentRoot = "C:\\";
    private CancellationTokenSource? _scanCancellation;
    private IReadOnlyList<LargeFileEntry> _deleteTargets = [];

    public StorageViewModel(DiskHealthService diskHealthService, StorageAnalyzerService analyzerService)
    {
        _diskHealthService = diskHealthService;
        _analyzerService = analyzerService;

        RefreshHealthCommand = new AsyncRelayCommand(LoadHealthAsync, () => !IsLoadingHealth);
        ScanCommand = new AsyncRelayCommand(
            () => ScanFolderAsync(_currentRoot),
            () => !IsBusy && Directory.Exists(_currentRoot));
        ScanDriveCommand = new AsyncRelayCommand(
            () => ScanFolderAsync(DriveRoot),
            () => !IsBusy && Directory.Exists(DriveRoot));
        CancelScanCommand = new RelayCommand(CancelScan, () => IsScanning);
        SelectTabCommand = new RelayCommand(SelectTab);
        SelectDriveCommand = new AsyncRelayCommand(SelectDriveAsync, _ => !IsBusy);
        OpenFolderCommand = new AsyncRelayCommand(OpenFolderAsync, _ => !IsBusy);
        NavigateUpCommand = new AsyncRelayCommand(NavigateUpAsync, () => !IsBusy && CanNavigateUp);
        OpenInExplorerCommand = new RelayCommand(OpenInExplorer);
        RequestDeleteCommand = new RelayCommand(RequestDelete, () => !IsBusy && HasSelection);
        ConfirmDeleteCommand = new AsyncRelayCommand(ConfirmDeleteAsync, () => !IsBusy);
        CancelDeleteCommand = new RelayCommand(() => IsDeleteConfirmVisible = false);
        ClearSelectionCommand = new RelayCommand(ClearSelection, () => HasSelection);
    }

    public ObservableCollection<DriveVolumeInfo> Volumes { get; } = [];
    public ObservableCollection<DiskHealthInfo> Disks { get; } = [];
    public ObservableCollection<DriveOption> Drives { get; } = [];
    public ObservableCollection<FolderEntry> Folders { get; } = [];
    public ObservableCollection<LargeFileEntry> Files { get; } = [];
    public ObservableCollection<LargeFileEntry> DeleteConfirmItems { get; } = [];

    public AsyncRelayCommand RefreshHealthCommand { get; }
    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand ScanDriveCommand { get; }
    public RelayCommand CancelScanCommand { get; }
    public RelayCommand SelectTabCommand { get; }
    public AsyncRelayCommand SelectDriveCommand { get; }
    public AsyncRelayCommand OpenFolderCommand { get; }
    public AsyncRelayCommand NavigateUpCommand { get; }
    public RelayCommand OpenInExplorerCommand { get; }
    public RelayCommand RequestDeleteCommand { get; }
    public AsyncRelayCommand ConfirmDeleteCommand { get; }
    public RelayCommand CancelDeleteCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }

    public event EventHandler<string>? Notified;
    public event EventHandler<string>? Failed;

    public bool IsOverviewTab
    {
        get => _isOverviewTab;
        set
        {
            if (SetProperty(ref _isOverviewTab, value))
            {
                OnPropertyChanged(nameof(IsAnalyzerTab));
            }
        }
    }

    public bool IsAnalyzerTab => !IsOverviewTab;

    public bool IsLoadingHealth
    {
        get => _isLoadingHealth;
        private set
        {
            if (SetProperty(ref _isLoadingHealth, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                RefreshCommands();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(ShowFolderEmptyState));
                OnPropertyChanged(nameof(ShowFileEmptyState));
                RefreshCommands();
            }
        }
    }

    public bool IsDeleting
    {
        get => _isDeleting;
        private set
        {
            if (SetProperty(ref _isDeleting, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                RefreshCommands();
            }
        }
    }

    public bool IsBusy => IsLoadingHealth || IsScanning || IsDeleting;

    public bool HasScanned
    {
        get => _hasScanned;
        private set
        {
            if (SetProperty(ref _hasScanned, value))
            {
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    public bool ShowEmptyState => !HasScanned && !IsScanning;
    public bool HasFolders => Folders.Count > 0;
    public bool HasFiles => Files.Count > 0;
    public bool ShowFolderEmptyState => !IsScanning && !HasFolders;
    public bool ShowFileEmptyState => !IsScanning && !HasFiles;

    public double ScanProgress
    {
        get => _scanProgress;
        private set => SetProperty(ref _scanProgress, value);
    }

    public string HealthStatusText
    {
        get => _healthStatusText;
        private set => SetProperty(ref _healthStatusText, value);
    }

    public string ScanStatusText
    {
        get => _scanStatusText;
        private set => SetProperty(ref _scanStatusText, value);
    }

    public string ScanCurrentPath
    {
        get => _scanCurrentPath;
        private set => SetProperty(ref _scanCurrentPath, value);
    }

    public string BreadcrumbText
    {
        get => _breadcrumbText;
        private set => SetProperty(ref _breadcrumbText, value);
    }

    public string ScanSummaryText
    {
        get => _scanSummaryText;
        private set => SetProperty(ref _scanSummaryText, value);
    }

    public string DeleteConfirmSummary
    {
        get => _deleteConfirmSummary;
        private set => SetProperty(ref _deleteConfirmSummary, value);
    }

    public string TrimText
    {
        get => _trimText;
        private set => SetProperty(ref _trimText, value);
    }

    public string SmartText
    {
        get => _smartText;
        private set => SetProperty(ref _smartText, value);
    }

    public string SmartDetail
    {
        get => _smartDetail;
        private set => SetProperty(ref _smartDetail, value);
    }

    public bool SmartWarning
    {
        get => _smartWarning;
        private set => SetProperty(ref _smartWarning, value);
    }

    public string LastHealthCheckText
    {
        get => _lastHealthCheckText;
        private set => SetProperty(ref _lastHealthCheckText, value);
    }

    public DateTime? LastScanTime
    {
        get => _lastScanTime;
        private set
        {
            if (SetProperty(ref _lastScanTime, value))
            {
                OnPropertyChanged(nameof(LastScanText));
            }
        }
    }

    public string LastScanText => LastScanTime.HasValue
        ? $"Last scan {LastScanTime.Value:HH:mm}"
        : "No scan yet";

    public bool IsDeleteConfirmVisible
    {
        get => _isDeleteConfirmVisible;
        private set => SetProperty(ref _isDeleteConfirmVisible, value);
    }

    public bool PermanentlyDelete
    {
        get => _permanentlyDelete;
        set
        {
            if (SetProperty(ref _permanentlyDelete, value))
            {
                OnPropertyChanged(nameof(DeletePrimaryText));
                OnPropertyChanged(nameof(DeletePrimaryHex));
                OnPropertyChanged(nameof(DeleteWarningText));
            }
        }
    }

    public string DeletePrimaryText => PermanentlyDelete ? "Delete permanently" : "Move to Recycle Bin";
    public string DeletePrimaryHex => PermanentlyDelete ? "#F06E7A" : "#3DDC97";
    public string DeleteWarningText => PermanentlyDelete
        ? "Permanent deletion cannot be undone. Files will not go to the Recycle Bin."
        : "Files go to the Recycle Bin and can be restored from there.";

    public bool CanNavigateUp
    {
        get
        {
            try
            {
                var parent = Path.GetDirectoryName(_currentRoot.TrimEnd(Path.DirectorySeparatorChar));
                return !string.IsNullOrWhiteSpace(parent) &&
                       _currentRoot.TrimEnd(Path.DirectorySeparatorChar).Length > 2;
            }
            catch
            {
                return false;
            }
        }
    }

    public int SelectedCount => Files.Count(file => file.IsSelected);
    public long SelectedBytes => Files.Where(file => file.IsSelected).Sum(file => file.SizeBytes);
    public string SelectedSizeText => Formatters.Bytes(SelectedBytes);
    public bool HasSelection => SelectedCount > 0;
    public string SelectionText => SelectedCount == 0
        ? "Select files to remove"
        : $"{SelectedCount} file{(SelectedCount == 1 ? string.Empty : "s")} · {SelectedSizeText}";

    public string VolumeSummaryText => Volumes.Count == 0
        ? "No fixed drives found"
        : $"{Volumes.Count} volume{(Volumes.Count == 1 ? string.Empty : "s")} detected";

    public bool HasSmartInfo => Disks.Count > 0;
    public string SmartHex => SmartWarning ? "#F06E7A" : "#3DDC97";
    public string CurrentPath => _currentRoot;
    public string DriveRoot => Path.GetPathRoot(_currentRoot) ?? _currentRoot;
    public string ScanDriveText => $"Scan {DriveRoot.TrimEnd(Path.DirectorySeparatorChar)}";
    public bool CanScanCurrentFolder => !IsAtDriveRoot && Directory.Exists(_currentRoot);
    private bool IsAtDriveRoot => string.Equals(
        _currentRoot.TrimEnd(Path.DirectorySeparatorChar),
        DriveRoot.TrimEnd(Path.DirectorySeparatorChar),
        StringComparison.OrdinalIgnoreCase);

    public async Task EnsureLoadedAsync()
    {
        if (!_hasLoadedHealth)
        {
            await LoadHealthAsync();
        }
    }

    public async Task LoadHealthAsync()
    {
        if (IsLoadingHealth)
        {
            return;
        }

        IsLoadingHealth = true;
        HealthStatusText = "Reading disk health...";

        try
        {
            var report = await Task.Run(_diskHealthService.GetReport);

            Volumes.Clear();
            foreach (var volume in report.Volumes)
            {
                Volumes.Add(volume);
            }

            Disks.Clear();
            foreach (var disk in report.Disks)
            {
                Disks.Add(disk);
            }

            TrimText = report.TrimText;
            SmartText = report.SmartText;
            SmartDetail = report.SmartDetail;
            SmartWarning = report.SmartWarning;
            LastHealthCheckText = $"Checked at {report.GeneratedAt:HH:mm}";
            OnPropertyChanged(nameof(HasSmartInfo));
            OnPropertyChanged(nameof(SmartHex));
            HealthStatusText = report.Disks.Count == 0
                ? "Drive health information is limited on this system."
                : "Disk health loaded";
            _hasLoadedHealth = true;

            SyncDrives(report.Volumes);
            OnPropertyChanged(nameof(VolumeSummaryText));
        }
        catch (Exception ex)
        {
            HealthStatusText = "Disk health could not be read";
            Failed?.Invoke(this, $"Disk health failed: {ex.Message}");
        }
        finally
        {
            IsLoadingHealth = false;
        }
    }

    private void SyncDrives(IReadOnlyList<DriveVolumeInfo> volumes)
    {
        var previousRoot = _currentRoot;

        Drives.Clear();
        foreach (var volume in volumes)
        {
            Drives.Add(new DriveOption
            {
                RootPath = volume.RootPath,
                Letter = volume.Letter,
                DisplayName = volume.DisplayName,
                FreeBytes = volume.FreeBytes,
                TotalBytes = volume.TotalBytes
            });
        }

        if (Drives.Count == 0)
        {
            return;
        }

        var match = Drives.FirstOrDefault(drive => IsWithin(previousRoot, drive.RootPath));
        match ??= Drives[0];

        if (!HasScanned || !IsWithin(previousRoot, match.RootPath))
        {
            SelectDriveInternal(match);
            return;
        }

        foreach (var option in Drives)
        {
            option.IsCurrent = ReferenceEquals(option, match);
        }
    }

    private void SelectDriveInternal(DriveOption drive)
    {
        foreach (var option in Drives)
        {
            option.IsCurrent = ReferenceEquals(option, drive);
        }

        _currentRoot = drive.RootPath;
        BreadcrumbText = BuildBreadcrumb(_currentRoot);
        NotifyPathChanged();
    }

    private void SelectTab(object? parameter)
    {
        if (parameter is string tab)
        {
            IsOverviewTab = !tab.Equals("analyzer", StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task SelectDriveAsync(object? parameter)
    {
        if (parameter is not DriveOption drive || IsBusy)
        {
            return;
        }

        SelectDriveInternal(drive);
        ClearResults();
        IsOverviewTab = false;
        await ScanFolderAsync(drive.RootPath);
    }

    private async Task OpenFolderAsync(object? parameter)
    {
        if (parameter is FolderEntry folder && !IsBusy)
        {
            await ScanFolderAsync(folder.Path);
        }
    }

    private async Task NavigateUpAsync()
    {
        if (!CanNavigateUp || IsBusy)
        {
            return;
        }

        var trimmed = _currentRoot.TrimEnd(Path.DirectorySeparatorChar);
        var parent = Path.GetDirectoryName(trimmed);
        if (string.IsNullOrWhiteSpace(parent))
        {
            return;
        }

        if (parent.Length == 2 && parent[1] == ':')
        {
            parent += Path.DirectorySeparatorChar;
        }

        await ScanFolderAsync(parent);
    }

    private async Task ScanFolderAsync(string path)
    {
        if (IsScanning || IsDeleting)
        {
            return;
        }

        string root;
        try
        {
            root = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            Failed?.Invoke(this, $"Folder path is not valid: {ex.Message}");
            return;
        }

        if (!Directory.Exists(root))
        {
            Failed?.Invoke(this, "That folder no longer exists.");
            return;
        }

        _scanCancellation?.Dispose();
        _scanCancellation = new CancellationTokenSource();
        var token = _scanCancellation.Token;

        IsScanning = true;
        ScanProgress = 0;
        ScanCurrentPath = root;
        ScanStatusText = "Counting files...";

        try
        {
            var progress = new Progress<StorageScanProgress>(snapshot =>
            {
                ScanStatusText = $"{snapshot.FilesScanned:N0} files · {Formatters.Bytes(snapshot.BytesScanned)}";
                ScanCurrentPath = snapshot.CurrentPath;
            });

            var result = await Task.Run(
                () => _analyzerService.Scan(root, progress, token),
                token);

            _currentRoot = result.RootPath;
            BreadcrumbText = BuildBreadcrumb(result.RootPath);
            NotifyPathChanged();
            ScanSummaryText = $"{Formatters.Bytes(result.TotalBytes)} across {result.FileCount:N0} files";
            LastScanTime = result.CompletedAt;

            Folders.Clear();
            foreach (var folder in result.Folders)
            {
                Folders.Add(folder);
            }

            ReplaceFiles(result.Files);
            HasScanned = true;
            ScanProgress = 100;
            ScanStatusText = result.FileCount == 0
                ? "This folder is empty."
                : "Scan complete";

            OnPropertyChanged(nameof(HasFolders));
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(ShowFolderEmptyState));
            OnPropertyChanged(nameof(ShowFileEmptyState));
            RefreshSelection();
        }
        catch (OperationCanceledException)
        {
            ScanStatusText = "Scan cancelled";
        }
        catch (Exception ex)
        {
            ScanStatusText = "Scan could not be completed";
            Failed?.Invoke(this, $"Scan failed: {ex.Message}");
        }
        finally
        {
            IsScanning = false;
            _scanCancellation?.Dispose();
            _scanCancellation = null;
        }
    }

    private void ReplaceFiles(IReadOnlyList<LargeFileEntry> files)
    {
        foreach (var file in Files)
        {
            file.PropertyChanged -= OnFilePropertyChanged;
        }

        Files.Clear();
        foreach (var file in files)
        {
            file.PropertyChanged += OnFilePropertyChanged;
            Files.Add(file);
        }
    }

    private void OnFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LargeFileEntry.IsSelected))
        {
            RefreshSelection();
        }
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedSizeText));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        RequestDeleteCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
    }

    private void ClearSelection()
    {
        foreach (var file in Files)
        {
            file.IsSelected = false;
        }
    }

    private void RequestDelete()
    {
        if (IsBusy || !HasSelection)
        {
            return;
        }

        _deleteTargets = Files.Where(file => file.IsSelected && !file.IsProtected).ToList();
        DeleteConfirmItems.Clear();
        foreach (var file in _deleteTargets)
        {
            DeleteConfirmItems.Add(file);
        }

        DeleteConfirmSummary = $"{_deleteTargets.Count} file{(_deleteTargets.Count == 1 ? string.Empty : "s")} · {Formatters.Bytes(_deleteTargets.Sum(file => file.SizeBytes))}";
        PermanentlyDelete = false;
        IsDeleteConfirmVisible = true;
    }

    private async Task ConfirmDeleteAsync()
    {
        if (IsDeleting || _deleteTargets.Count == 0)
        {
            return;
        }

        var targets = _deleteTargets;
        var permanent = PermanentlyDelete;
        IsDeleteConfirmVisible = false;
        IsDeleting = true;

        try
        {
            var paths = targets.Select(file => file.Path).ToList();
            var root = _currentRoot;

            // The Recycle Bin uses a shell API that must run on the STA UI thread.
            var result = permanent
                ? await Task.Run(() => _analyzerService.DeletePermanently(paths, root))
                : _analyzerService.MoveToRecycleBin(paths, root);

            if (result.DeletedCount > 0)
            {
                var verb = permanent ? "Deleted" : "Moved to Recycle Bin";
                Notified?.Invoke(this,
                    $"{verb} {result.DeletedCount} file{(result.DeletedCount == 1 ? string.Empty : "s")} · {Formatters.Bytes(result.FreedBytes)} freed");
            }

            if (result.FailedCount > 0)
            {
                Failed?.Invoke(this,
                    $"{result.FailedCount} file{(result.FailedCount == 1 ? string.Empty : "s")} could not be removed. Protected or in-use files are skipped.");
            }

            if (result.Error is not null && result.DeletedCount == 0)
            {
                Failed?.Invoke(this, result.Error);
            }

            _deleteTargets = [];
            DeleteConfirmItems.Clear();
            IsDeleting = false;
            await ScanFolderAsync(_currentRoot);
        }
        catch (Exception ex)
        {
            Failed?.Invoke(this, $"Delete failed: {ex.Message}");
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private void CancelScan()
    {
        try
        {
            _scanCancellation?.Cancel();
        }
        catch
        {
            // The scan may have already finished.
        }
    }

    private void OpenInExplorer(object? parameter)
    {
        string? path = parameter switch
        {
            LargeFileEntry file => file.Path,
            FolderEntry folder => folder.Path,
            string text => text,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Explorer is optional; never crash the app because of it.
        }
    }

    private void ClearResults()
    {
        ReplaceFiles([]);
        Folders.Clear();
        HasScanned = false;
        ScanSummaryText = "No scan yet";
        ScanStatusText = "Choose a drive and start a scan.";
        ScanCurrentPath = string.Empty;
        OnPropertyChanged(nameof(HasFolders));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(ShowFolderEmptyState));
        OnPropertyChanged(nameof(ShowFileEmptyState));
        RefreshSelection();
    }

    private static bool IsWithin(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar);
        var normalizedPath = path.TrimEnd(Path.DirectorySeparatorChar);

        return string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
               normalizedPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshCommands()
    {
        RefreshHealthCommand.RaiseCanExecuteChanged();
        ScanCommand.RaiseCanExecuteChanged();
        ScanDriveCommand.RaiseCanExecuteChanged();
        CancelScanCommand.RaiseCanExecuteChanged();
        SelectDriveCommand.RaiseCanExecuteChanged();
        OpenFolderCommand.RaiseCanExecuteChanged();
        NavigateUpCommand.RaiseCanExecuteChanged();
        RequestDeleteCommand.RaiseCanExecuteChanged();
        ConfirmDeleteCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
    }

    private void NotifyPathChanged()
    {
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(DriveRoot));
        OnPropertyChanged(nameof(ScanDriveText));
        OnPropertyChanged(nameof(CanScanCurrentFolder));
    }

    private static string BuildBreadcrumb(string path)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Length == 2 && full[1] == ':')
            {
                return full;
            }

            var root = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(root))
            {
                return full;
            }

            var parts = full[root.Length..]
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

            return string.Join("  ›  ", new[] { root.TrimEnd(Path.DirectorySeparatorChar) }.Concat(parts));
        }
        catch
        {
            return path;
        }
    }
}
