using PCCare.Helpers;
using PCCare.ViewModels;

namespace PCCare.Models;

public sealed class DriveVolumeInfo
{
    public required string RootPath { get; init; }
    public required string Letter { get; init; }
    public required string Label { get; init; }
    public required string Format { get; init; }
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? UsedBytes * 100.0 / TotalBytes : 0;
    public string UsedPercentText => $"{UsedPercent:0}%";
    public string SizeText => $"{Formatters.Bytes(FreeBytes)} free of {Formatters.Bytes(TotalBytes)}";
    public string UsedText => $"{Formatters.Bytes(UsedBytes)} used";
    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? $"Local disk ({Letter})" : $"{Label} ({Letter})";
}

public sealed class DiskHealthInfo
{
    public required string DeviceId { get; init; }
    public required string Model { get; init; }
    public required string MediaTypeText { get; init; }
    public required string HealthText { get; init; }
    public required string HealthHex { get; init; }
    public required string OperationalText { get; init; }
    public required string SizeText { get; init; }
    public string TemperatureText { get; init; } = "Not reported";
    public string WearText { get; init; } = "Not reported";
    public string PowerOnText { get; init; } = "Not reported";
    public int HealthPercent { get; init; } = -1;
    public int? WearPercent { get; init; }
    public bool HasWarning => HealthHex is "#F4B860" or "#F06E7A";

    public bool HasHealthPercent => HealthPercent >= 0;
    public string HealthPercentText => HealthPercent < 0 ? "—" : $"{HealthPercent}%";
    public double HealthPercentValue => HealthPercent < 0 ? 0 : HealthPercent;
    public string HealthPercentHex => HealthPercent switch
    {
        < 0 => "#94A4B6",
        >= 90 => "#3DDC97",
        >= 70 => "#F4B860",
        _ => "#F06E7A"
    };
}

public sealed class DiskHealthReport
{
    public required IReadOnlyList<DriveVolumeInfo> Volumes { get; init; }
    public required IReadOnlyList<DiskHealthInfo> Disks { get; init; }
    public required string TrimText { get; init; }
    public required string SmartText { get; init; }
    public required string SmartDetail { get; init; }
    public required bool SmartWarning { get; init; }
    public required DateTime GeneratedAt { get; init; }
}

public sealed class FolderEntry
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required long SizeBytes { get; init; }
    public required long FileCount { get; init; }
    public double SharePercent { get; set; }

    public string SizeText => Formatters.Bytes(SizeBytes);
    public string FileCountText => FileCount == 1 ? "1 file" : $"{FileCount:N0} files";
}

public sealed class LargeFileEntry : ObservableObject
{
    private bool _isSelected;

    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string Folder { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTime LastWrite { get; init; }
    public double SharePercent { get; set; }
    public bool IsProtected { get; set; }

    public string SizeText => Formatters.Bytes(SizeBytes);
    public string LastWriteText => LastWrite == DateTime.MinValue ? "—" : LastWrite.ToString("dd.MM.yyyy");
    public string FolderText => Folder;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(IsSelected));
            }
        }
    }
}

public sealed class StorageScanResult
{
    public required string RootPath { get; init; }
    public required IReadOnlyList<FolderEntry> Folders { get; init; }
    public required IReadOnlyList<LargeFileEntry> Files { get; init; }
    public required long TotalBytes { get; init; }
    public required long FileCount { get; init; }
    public required DateTime CompletedAt { get; init; }
}

public sealed class StorageScanProgress
{
    public required long FilesScanned { get; init; }
    public required long BytesScanned { get; init; }
    public required string CurrentPath { get; init; }
}

public sealed class StorageDeleteResult
{
    public required long FreedBytes { get; init; }
    public required int DeletedCount { get; init; }
    public required int FailedCount { get; init; }
    public required string? Error { get; init; }
}

public sealed class DriveOption : ObservableObject
{
    private bool _isCurrent;

    public required string RootPath { get; init; }
    public required string Letter { get; init; }
    public required string DisplayName { get; init; }
    public required long FreeBytes { get; init; }
    public required long TotalBytes { get; init; }

    public string FreeText => $"{Formatters.Bytes(FreeBytes)} free";
    public string CapacityText => Formatters.Bytes(TotalBytes);

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}
