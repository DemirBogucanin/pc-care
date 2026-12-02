using System.Globalization;
using System.IO;
using Microsoft.Win32;
using PCCare.Models;

namespace PCCare.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string DisabledFileSuffix = ".pccare-disabled";

    private static readonly string BackupRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PCCare",
        "startup-backup");

    private static readonly string[] AccentPalette =
    [
        "#5EE0A8", "#6EA8FF", "#B795FF", "#F2B968", "#64D8E8", "#F08A96", "#91D36F"
    ];

    private static readonly byte[] ApprovedEnabled =
        [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    private static readonly byte[] ApprovedDisabled =
        [0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    public IReadOnlyList<StartupEntry> LoadStartupEntries()
    {
        var entries = new List<StartupEntry>();

        AddCurrentUserRunEntries(entries);
        AddMachineRunEntries(entries);
        AddStartupFolderEntries(entries);

        return entries
            .GroupBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(entry => entry.IsEnabled)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public void SetEnabled(StartupEntry entry, bool enabled)
    {
        try
        {
            if (entry.SourceKind == StartupSourceKind.RegistryRun)
            {
                SetRegistryEntryEnabled(entry, enabled);
            }
            else
            {
                SetFolderEntryEnabled(entry, enabled);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException(
                "Windows denied access to this startup item. Run PC Care as administrator and try again.", ex);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                "This startup item is in use and could not be changed right now.", ex);
        }
    }

    private static void AddCurrentUserRunEntries(List<StartupEntry> entries)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        AddRunEntries(entries, baseKey, RegistryHive.CurrentUser, false);
    }

    private static void AddMachineRunEntries(List<StartupEntry> entries)
    {
        if (Environment.Is64BitOperatingSystem)
        {
            using (var key64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                AddRunEntries(entries, key64, RegistryHive.LocalMachine, false);
            }

            using var key32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            AddRunEntries(entries, key32, RegistryHive.LocalMachine, true);
        }
        else
        {
            using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);
            AddRunEntries(entries, key, RegistryHive.LocalMachine, false);
        }
    }

    private static void AddRunEntries(
        List<StartupEntry> entries,
        RegistryKey baseKey,
        RegistryHive hive,
        bool is32Bit)
    {
        using var runKey = baseKey.OpenSubKey(RunKeyPath);
        if (runKey is null)
        {
            return;
        }

        foreach (var valueName in runKey.GetValueNames())
        {
            if (string.IsNullOrWhiteSpace(valueName))
            {
                continue;
            }

            var command = runKey.GetValue(valueName)?.ToString();
            if (string.IsNullOrWhiteSpace(command))
            {
                continue;
            }

            var enabled = ReadApprovedState(baseKey, valueName, is32Bit);
            var userLabel = hive == RegistryHive.CurrentUser ? "Current user" : "All users";
            var architecture = is32Bit ? " · 32-bit" : string.Empty;
            var hiveLabel = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
            var idSuffix = is32Bit ? "32" : "64";

            entries.Add(new StartupEntry
            {
                Id = $"registry:{hiveLabel}:{idSuffix}:{valueName}",
                Name = valueName,
                Command = command.Trim(),
                Location = $"Registry · {userLabel}{architecture}",
                AccentHex = AccentFor(valueName),
                SourceKind = StartupSourceKind.RegistryRun,
                RegistryHive = hiveLabel,
                RegistryKeyPath = RunKeyPath,
                RegistryValueName = valueName,
                Registry32Bit = is32Bit,
                IsEnabled = enabled
            });
        }
    }

    private static bool ReadApprovedState(RegistryKey baseKey, string valueName, bool is32Bit)
    {
        var path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" +
                   (is32Bit ? "Run32" : "Run");

        using var key = baseKey.OpenSubKey(path);
        if (key?.GetValue(valueName) is byte[] data && data.Length > 0)
        {
            return data[0] != 0x03 && data[0] != 0x07;
        }

        return true;
    }

    private static void SetRegistryEntryEnabled(StartupEntry entry, bool enabled)
    {
        var hive = entry.RegistryHive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        var view = entry.Registry32Bit ? RegistryView.Registry32 : RegistryView.Default;
        var approvedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" +
                           (entry.Registry32Bit ? "Run32" : "Run");

        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var approvedKey = baseKey.CreateSubKey(approvedPath, true);
        approvedKey.SetValue(
            entry.RegistryValueName!,
            enabled ? ApprovedEnabled : ApprovedDisabled,
            RegistryValueKind.Binary);
    }

    private static void AddStartupFolderEntries(List<StartupEntry> entries)
    {
        AddStartupFolderEntries(
            entries,
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            "Current user");

        AddStartupFolderEntries(
            entries,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            "All users");
    }

    private static void AddStartupFolderEntries(List<StartupEntry> entries, string folder, string userLabel)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        MigrateLegacyDisabledFiles(folder);

        try
        {
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                var fileName = Path.GetFileName(path);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(DisabledFileSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = Path.GetFileNameWithoutExtension(fileName);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var command = fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? ResolveShortcut(path)
                    : path;

                entries.Add(new StartupEntry
                {
                    Id = $"folder:{path}",
                    Name = name,
                    Command = command,
                    Location = $"Startup folder · {userLabel}",
                    AccentHex = AccentFor(name),
                    SourceKind = StartupSourceKind.StartupFolder,
                    FilePath = path,
                    StartupFolder = folder,
                    IsEnabled = true
                });
            }
        }
        catch
        {
            // The folder can be locked while Windows updates it.
        }

        var backupFolder = GetBackupFolder(folder);
        if (!Directory.Exists(backupFolder))
        {
            return;
        }

        try
        {
            foreach (var path in Directory.EnumerateFiles(backupFolder))
            {
                var fileName = Path.GetFileName(path);
                var name = Path.GetFileNameWithoutExtension(fileName);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var command = fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? ResolveShortcut(path)
                    : Path.Combine(folder, fileName);

                entries.Add(new StartupEntry
                {
                    Id = $"folder-backup:{path}",
                    Name = name,
                    Command = command,
                    Location = $"Startup folder · {userLabel}",
                    AccentHex = AccentFor(name),
                    SourceKind = StartupSourceKind.StartupFolder,
                    FilePath = path,
                    StartupFolder = folder,
                    IsEnabled = false
                });
            }
        }
        catch
        {
            // A backup folder may disappear if the user cleans it manually.
        }
    }

    private static void SetFolderEntryEnabled(StartupEntry entry, bool enabled)
    {
        var currentPath = entry.FilePath;
        var folder = entry.StartupFolder;

        if (string.IsNullOrWhiteSpace(currentPath) || !File.Exists(currentPath))
        {
            throw new IOException("The startup shortcut no longer exists.");
        }

        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new IOException("The startup folder could not be determined.");
        }

        var fileName = Path.GetFileName(currentPath);
        if (fileName.EndsWith(DisabledFileSuffix, StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^DisabledFileSuffix.Length];
        }

        var livePath = Path.Combine(folder, fileName);
        var backupPath = Path.Combine(GetBackupFolder(folder), fileName);

        if (enabled)
        {
            if (Path.GetFullPath(currentPath).Equals(Path.GetFullPath(livePath), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(livePath))
            {
                throw new IOException("A startup item with the same name already exists.");
            }

            File.Move(currentPath, livePath);
        }
        else
        {
            if (Path.GetFullPath(currentPath).Equals(Path.GetFullPath(backupPath), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (File.Exists(backupPath))
            {
                throw new IOException("This startup item is already disabled.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            File.Move(currentPath, backupPath);
        }
    }

    private static string GetBackupFolder(string startupFolder)
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
        var isCommon = !string.IsNullOrWhiteSpace(common) &&
                       startupFolder.TrimEnd(Path.DirectorySeparatorChar)
                           .Equals(common.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        return Path.Combine(BackupRoot, isCommon ? "all-users" : "current-user");
    }

    private static void MigrateLegacyDisabledFiles(string folder)
    {
        List<string> legacyFiles;
        try
        {
            legacyFiles = Directory.EnumerateFiles(folder, "*" + DisabledFileSuffix).ToList();
        }
        catch
        {
            return;
        }

        foreach (var legacyPath in legacyFiles)
        {
            var fileName = Path.GetFileName(legacyPath);
            if (!fileName.EndsWith(DisabledFileSuffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var originalName = fileName[..^DisabledFileSuffix.Length];
            if (string.IsNullOrWhiteSpace(originalName))
            {
                continue;
            }

            var livePath = Path.Combine(folder, originalName);
            var backupPath = Path.Combine(GetBackupFolder(folder), originalName);

            try
            {
                if (File.Exists(livePath) || File.Exists(backupPath))
                {
                    // The real item or a backup already exists, so the renamed file is a leftover.
                    File.Delete(legacyPath);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                File.Move(legacyPath, backupPath);
            }
            catch
            {
                // Leave the file if Windows denies the move; the next elevated run retries.
            }
        }
    }

    private static string ResolveShortcut(string path)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return path;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(path);
            string target = shortcut.TargetPath as string ?? string.Empty;
            string arguments = shortcut.Arguments as string ?? string.Empty;
            return string.IsNullOrWhiteSpace(target)
                ? path
                : string.IsNullOrWhiteSpace(arguments) ? target : $"{target} {arguments}";
        }
        catch
        {
            return path;
        }
    }

    private static string AccentFor(string name)
    {
        var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(name);
        var index = (int)((uint)hash % (uint)AccentPalette.Length);
        return AccentPalette[index];
    }
}
