using System.Diagnostics;
using System.IO;
using System.Management;
using PCCare.Helpers;
using PCCare.Models;

namespace PCCare.Services;

public sealed class DiskHealthService
{
    public DiskHealthReport GetReport()
    {
        var disks = ReadPhysicalDisks();
        var smart = ReadSmart();
        var trim = ReadTrim();
        ApplyReliabilityCounters(disks);

        string smartText;
        string smartDetail;
        var smartWarning = false;

        if (smart is null)
        {
            smartText = "Not reported";
            smartDetail = "This drive does not expose SMART data through Windows.";
        }
        else if (smart.Count == 0)
        {
            smartText = "Not reported";
            smartDetail = "Windows did not return any SMART status for the installed drives.";
        }
        else
        {
            var failing = smart.Where(entry => entry.PredictFailure).ToList();
            smartWarning = failing.Count > 0;
            smartText = smartWarning ? "Failure predicted" : "No failure predicted";
            smartDetail = smartWarning
                ? "A drive reported an imminent failure. Back up important data and consider replacing it."
                : $"{smart.Count} drive{(smart.Count == 1 ? string.Empty : "s")} checked · SMART reports healthy";
        }

        if (smartWarning)
        {
            for (var index = 0; index < disks.Count; index++)
            {
                if (disks[index].HealthPercent < 0 || disks[index].HealthPercent > 20)
                {
                    disks[index] = WithHealthPercent(disks[index], 20);
                }
            }
        }

        return new DiskHealthReport
        {
            Volumes = ReadVolumes(),
            Disks = disks,
            TrimText = trim,
            SmartText = smartText,
            SmartDetail = smartDetail,
            SmartWarning = smartWarning,
            GeneratedAt = DateTime.Now
        };
    }

    private static List<DriveVolumeInfo> ReadVolumes()
    {
        var volumes = new List<DriveVolumeInfo>();

        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            return volumes;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                var root = drive.RootDirectory.FullName;
                var letter = root.TrimEnd(Path.DirectorySeparatorChar);

                string label;
                try
                {
                    label = drive.VolumeLabel;
                }
                catch
                {
                    label = string.Empty;
                }

                string format;
                try
                {
                    format = drive.DriveFormat;
                }
                catch
                {
                    format = "Unknown";
                }

                volumes.Add(new DriveVolumeInfo
                {
                    RootPath = root,
                    Letter = letter,
                    Label = label,
                    Format = format,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                });
            }
            catch
            {
                // A volume can disappear while the list is being built.
            }
        }

        return volumes;
    }

    private static List<DiskHealthInfo> ReadPhysicalDisks()
    {
        var disks = new List<DiskHealthInfo>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT DeviceId, FriendlyName, MediaType, HealthStatus, OperationalStatus, Size, SpindleSpeed FROM MSFT_PhysicalDisk");

            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                using (item)
                {
                    var deviceId = item["DeviceId"]?.ToString() ?? "0";
                    var model = item["FriendlyName"]?.ToString();
                    if (string.IsNullOrWhiteSpace(model))
                    {
                        model = "Storage device";
                    }

                    var mediaType = ToUInt16(item["MediaType"]);
                    var health = ToUInt16(item["HealthStatus"]);
                    var size = ToUInt64(item["Size"]);
                    var operational = item["OperationalStatus"];

                    disks.Add(new DiskHealthInfo
                    {
                        DeviceId = deviceId,
                        Model = model.Trim(),
                        MediaTypeText = MediaTypeText(mediaType),
                        HealthText = HealthText(health),
                        HealthHex = HealthHex(health),
                        OperationalText = OperationalText(operational),
                        SizeText = size > 0 ? Formatters.Bytes((long)size) : "—",
                        HealthPercent = health switch
                        {
                            0 => 100,
                            1 => 65,
                            2 => 25,
                            _ => -1
                        }
                    });
                }
            }
        }
        catch
        {
            // Storage namespace is unavailable on some systems; volumes still render.
        }

        return disks;
    }

    private static void ApplyReliabilityCounters(List<DiskHealthInfo> disks)
    {
        if (disks.Count == 0)
        {
            return;
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT DeviceId, Temperature, Wear, PowerOnHours FROM MSFT_StorageReliabilityCounter");

            var counters = new Dictionary<string, (string Temperature, string Wear, string Hours, int? WearPercent)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                using (item)
                {
                    var id = item["DeviceId"]?.ToString();
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    var temperature = ToUInt16(item["Temperature"]);
                    var wearRaw = item["Wear"];
                    int? wearPercent = null;
                    if (wearRaw is not null)
                    {
                        var wearValue = ToUInt16(wearRaw);
                        if (wearValue <= 100)
                        {
                            wearPercent = wearValue;
                        }
                    }

                    var hours = ToUInt64(item["PowerOnHours"]);

                    counters[id] = (
                        temperature is > 0 and < 120 ? $"{temperature} °C" : "Not reported",
                        wearPercent is > 0 ? $"{wearPercent}% used" : "Not reported",
                        hours > 0 ? $"{hours:N0} h" : "Not reported",
                        wearPercent);
                }
            }

            if (counters.Count == 0)
            {
                return;
            }

            for (var index = 0; index < disks.Count; index++)
            {
                var disk = disks[index];
                if (counters.TryGetValue(disk.DeviceId, out var counter))
                {
                    disks[index] = WithCounter(disk, counter.Temperature, counter.Wear, counter.Hours, counter.WearPercent);
                }
            }
        }
        catch
        {
            // Reliability counters need a cooperating drive and are frequently unavailable.
        }
    }

    private static DiskHealthInfo WithCounter(
        DiskHealthInfo disk,
        string temperature,
        string wear,
        string hours,
        int? wearPercent)
    {
        var percent = disk.HealthPercent;
        if (wearPercent is int wearValue)
        {
            var wearScore = Math.Clamp(100 - wearValue, 0, 100);
            percent = percent < 0 ? wearScore : Math.Min(percent, wearScore);
        }

        return new DiskHealthInfo
        {
            DeviceId = disk.DeviceId,
            Model = disk.Model,
            MediaTypeText = disk.MediaTypeText,
            HealthText = disk.HealthText,
            HealthHex = disk.HealthHex,
            OperationalText = disk.OperationalText,
            SizeText = disk.SizeText,
            TemperatureText = temperature,
            WearText = wear,
            PowerOnText = hours,
            HealthPercent = percent,
            WearPercent = wearPercent ?? disk.WearPercent
        };
    }

    private static DiskHealthInfo WithHealthPercent(DiskHealthInfo disk, int percent)
    {
        return new DiskHealthInfo
        {
            DeviceId = disk.DeviceId,
            Model = disk.Model,
            MediaTypeText = disk.MediaTypeText,
            HealthText = disk.HealthText,
            HealthHex = disk.HealthHex,
            OperationalText = disk.OperationalText,
            SizeText = disk.SizeText,
            TemperatureText = disk.TemperatureText,
            WearText = disk.WearText,
            PowerOnText = disk.PowerOnText,
            HealthPercent = percent,
            WearPercent = disk.WearPercent
        };
    }

    private static List<SmartStatus>? ReadSmart()
    {
        try
        {
            var result = new List<SmartStatus>();

            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT InstanceName, PredictFailure, Reason FROM MSStorageDriver_FailurePredictStatus");

            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                using (item)
                {
                    result.Add(new SmartStatus(
                        item["InstanceName"]?.ToString() ?? "Drive",
                        item["PredictFailure"] is bool predicts && predicts));
                }
            }

            return result;
        }
        catch
        {
            return null;
        }
    }

    private static string ReadTrim()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "fsutil.exe"),
                Arguments = "behavior query DisableDeleteNotify",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return "Unknown";
            }

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(10_000))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Already exited.
                }

                return "Unknown";
            }

            var ntfsLine = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(line => line.Contains("NTFS", StringComparison.OrdinalIgnoreCase));

            if (ntfsLine is null)
            {
                return "Unknown";
            }

            if (ntfsLine.Contains("= 0", StringComparison.Ordinal))
            {
                return "TRIM enabled";
            }

            if (ntfsLine.Contains("= 1", StringComparison.Ordinal))
            {
                return "TRIM disabled";
            }

            return "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }

    private static ushort ToUInt16(object? value)
    {
        try
        {
            return value is null ? (ushort)0 : Convert.ToUInt16(value);
        }
        catch
        {
            return 0;
        }
    }

    private static ulong ToUInt64(object? value)
    {
        try
        {
            return value is null ? 0 : Convert.ToUInt64(value);
        }
        catch
        {
            return 0;
        }
    }

    private static string MediaTypeText(ushort mediaType) => mediaType switch
    {
        3 => "Hard disk drive",
        4 => "Solid state drive",
        5 => "Storage class memory",
        _ => "Storage device"
    };

    private static string HealthText(ushort health) => health switch
    {
        0 => "Healthy",
        1 => "Warning",
        2 => "Unhealthy",
        _ => "Unknown"
    };

    private static string HealthHex(ushort health) => health switch
    {
        0 => "#3DDC97",
        1 => "#F4B860",
        2 => "#F06E7A",
        _ => "#94A4B6"
    };

    private static string OperationalText(object? value)
    {
        if (value is not ushort[] states || states.Length == 0)
        {
            return "Unknown";
        }

        var names = states
            .Select(state => state switch
            {
                2 => "OK",
                3 => "Degraded",
                4 => "Stressed",
                5 => "Predictive failure",
                6 => "Error",
                8 => "Starting",
                9 => "Stopping",
                15 => "No contact",
                _ => "Unknown"
            })
            .Distinct()
            .ToList();

        return string.Join(", ", names);
    }

    private sealed record SmartStatus(string InstanceName, bool PredictFailure);
}
