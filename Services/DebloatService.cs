using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PCCare.Models;

namespace PCCare.Services;

public sealed class DebloatService
{
    private static readonly string BackupDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCCare");

    private static readonly string BackupPath = Path.Combine(BackupDirectory, "debloat-backup.json");

    private static readonly string PowerShellPath = Path.Combine(
        Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    public IReadOnlyList<DebloatDefinition> CreateDefinitions()
    {
        return
        [
            App("bing-weather", "Weather", "Removes the MSN Weather app. Weather still works in your browser.",
                "\uE9CA", "#6EA8FF", "Microsoft.BingWeather"),
            App("bing-news", "News", "Removes the MSN News app and its background feeds.",
                "\uE7F5", "#F2B968", "Microsoft.BingNews"),
            App("get-help", "Get Help", "Removes the support app. Windows Help still opens online.",
                "\uE897", "#B795FF", "Microsoft.GetHelp"),
            App("tips", "Tips", "Removes the Tips app that suggests Windows features and promotions.",
                "\uE82F", "#5EE0A8", "Microsoft.Getstarted"),
            App("office-hub", "Office Hub", "Removes the Office promotional hub. Office apps are unaffected.",
                "\uE8A5", "#F08A96", "Microsoft.MicrosoftOfficeHub"),
            App("solitaire", "Solitaire Collection", "Removes the preinstalled card game bundle.",
                "\uE7FC", "#64D8E8", "Microsoft.MicrosoftSolitaireCollection"),
            App("people", "People", "Removes the People app. Contacts remain in Mail and Outlook.",
                "\uE716", "#7FB0FF", "Microsoft.People"),
            App("skype", "Skype (preview)", "Removes the old Skype app bundled with Windows.",
                "\uE8F4", "#6EA8FF", "Microsoft.SkypeApp"),
            App("feedback-hub", "Feedback Hub", "Removes the feedback app used to send diagnostics to Microsoft.",
                "\uE939", "#F2B968", "Microsoft.WindowsFeedbackHub"),
            App("maps", "Maps", "Removes the offline Maps app. Web maps are unaffected.",
                "\uE707", "#5EE0A8", "Microsoft.WindowsMaps"),
            App("clipchamp", "Clipchamp", "Removes the bundled video editor. It can be reinstalled from the Store.",
                "\uE714", "#F08A96", "Clipchamp.Clipchamp"),
            App("todos", "Microsoft To Do", "Removes the bundled task app. Your Microsoft account data stays intact.",
                "\uE8FD", "#B795FF", "Microsoft.Todos"),
            App("power-automate", "Power Automate", "Removes the automation app for personal Microsoft accounts.",
                "\uE945", "#7FB0FF", "Microsoft.PowerAutomateDesktop"),
            App("spotify", "Spotify", "Removes the Spotify trial that some PC makers preinstall.",
                "\uE8D6", "#5EE0A8", "SpotifyAB.SpotifyMusic"),

            Registry("tips-suggestions", "Tips & suggestions", "Stops Windows from showing tips, suggestions, and promotional cards.",
                "\uE82F", "#5EE0A8", Hkcu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", new[]
                {
                    Dword("SubscribedContent-338389Enabled", 0),
                    Dword("SoftLandingEnabled", 0),
                    Dword("SystemPaneSuggestionsEnabled", 0)
                }), DebloatCategory.Safe),
            Registry("start-suggestions", "Start menu suggestions", "Stops app suggestions from appearing in the Start menu.",
                "\uE80F", "#6EA8FF", Hkcu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", new[]
                {
                    Dword("SubscribedContent-338388Enabled", 0),
                    Dword("SubscribedContent-338393Enabled", 0)
                }), DebloatCategory.Safe),
            Registry("web-search", "Web results in Start", "Keeps the Start menu search focused on your own files and apps.",
                "\uE721", "#B795FF", Hkcu(@"Software\Policies\Microsoft\Windows\Explorer", new[]
                {
                    Dword("DisableSearchBoxSuggestions", 1)
                }), DebloatCategory.Safe),
            Registry("widgets", "Widgets button", "Removes the Widgets button and its background news feed.",
                "\uE7F4", "#64D8E8", Hkcu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", new[]
                {
                    Dword("TaskbarDa", 0)
                }), DebloatCategory.Safe),
            Registry("news-interests", "News and interests", "Removes the weather and news widget from the taskbar.",
                "\uE7F5", "#F2B968", Hkcu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", new[]
                {
                    Dword("TaskbarMn", 0)
                }), DebloatCategory.Safe),
            Registry("copilot", "Copilot button", "Hides Windows Copilot. The feature is not uninstalled and can be re-enabled.",
                "\uE99A", "#F08A96", Hkcu(@"Software\Policies\Microsoft\Windows\WindowsCopilot", new[]
                {
                    Dword("TurnOffWindowsCopilot", 1)
                }), DebloatCategory.Safe),
            Registry("telemetry", "Diagnostic telemetry", "Sets Windows diagnostic data to the minimum level allowed on this edition.",
                "\uE9D9", "#F06E7A", Hklm(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", new[]
                {
                    Dword("AllowTelemetry", 0)
                })),
            Registry("advertising-id", "Advertising ID", "Stops apps from using your advertising ID for personalized ads.",
                "\uE8D7", "#F2B968", Hkcu(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", new[]
                {
                    Dword("Enabled", 0)
                }), second: Hklm(@"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", new[]
                {
                    Dword("DisabledByGroupPolicy", 1)
                })),
            Registry("activity-history", "Activity history", "Stops Windows from collecting and uploading your activity timeline.",
                "\uE81C", "#6EA8FF", Hklm(@"SOFTWARE\Policies\Microsoft\Windows\System", new[]
                {
                    Dword("EnableActivityFeed", 0),
                    Dword("PublishUserActivities", 0),
                    Dword("UploadUserActivities", 0)
                })),
            Registry("game-dvr", "Background game recording", "Turns off Game DVR background capture. The Game Bar still opens on demand.",
                "\uE7FC", "#B795FF", Hkcu(@"System\GameConfigStore", new[]
                {
                    Dword("GameDVR_Enabled", 0)
                }), second: Hkcu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", new[]
                {
                    Dword("AppCaptureEnabled", 0)
                })),
            Registry("consumer-features", "Suggested apps & content", "Stops Windows from automatically installing promoted apps and games.",
                "\uE896", "#5EE0A8", Hklm(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", new[]
                {
                    Dword("DisableWindowsConsumerFeatures", 1)
                })),

            new DebloatDefinition
            {
                Id = "provisioned-apps",
                Name = "Bloatware for all users",
                Description = "Removes the apps above from the Windows image so they are not installed for new accounts. Existing accounts keep their copies unless those apps are selected too.",
                Glyph = "\uE7B8",
                AccentHex = "#F06E7A",
                Category = DebloatCategory.Advanced,
                Kind = DebloatKind.ProvisionedAppx,
                PackageNames =
                [
                    "Microsoft.BingWeather",
                    "Microsoft.BingNews",
                    "Microsoft.GetHelp",
                    "Microsoft.Getstarted",
                    "Microsoft.MicrosoftOfficeHub",
                    "Microsoft.MicrosoftSolitaireCollection",
                    "Microsoft.People",
                    "Microsoft.SkypeApp",
                    "Microsoft.WindowsFeedbackHub",
                    "Microsoft.WindowsMaps",
                    "Clipchamp.Clipchamp",
                    "Microsoft.Todos",
                    "Microsoft.PowerAutomateDesktop",
                    "SpotifyAB.SpotifyMusic"
                ]
            }
        ];
    }

    public DebloatSnapshot GetSnapshot()
    {
        var installed = ReadPowerShellSet("Get-AppxPackage | ForEach-Object { $_.Name }");
        var provisioned = ReadPowerShellSet(
            "Get-AppxProvisionedPackage -Online | ForEach-Object { $_.DisplayName }");

        return new DebloatSnapshot
        {
            InstalledApps = installed ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ProvisionedApps = provisioned ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            HasInstalledData = installed is not null,
            HasProvisionedData = provisioned is not null
        };
    }

    public bool IsRegistryApplied(DebloatDefinition definition)
    {
        if (definition.Changes.Count == 0)
        {
            return false;
        }

        foreach (var change in definition.Changes)
        {
            if (!ReadRegistryValue(change, out var value) || !ValuesMatch(change, value))
            {
                return false;
            }
        }

        return true;
    }

    public async Task<DebloatApplyResult> ApplyAsync(
        IReadOnlyList<DebloatDefinition> definitions,
        IProgress<DebloatProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var messages = new List<string>();
        var applied = 0;
        var failed = 0;
        var restorePointCreated = false;

        try
        {
            if (definitions.Any(definition => definition.Category == DebloatCategory.Advanced))
            {
                progress?.Report(new DebloatProgress
                {
                    Percent = 2,
                    Message = "Creating a System Restore point..."
                });

                restorePointCreated = await Task.Run(TryCreateRestorePoint, cancellationToken);
                messages.Add(restorePointCreated
                    ? "System Restore point created."
                    : "Restore point could not be created. Registry changes can still be undone in PC Care.");
            }

            var registryDefinitions = definitions
                .Where(definition => definition.Kind == DebloatKind.Registry)
                .ToList();

            if (registryDefinitions.Count > 0)
            {
                progress?.Report(new DebloatProgress
                {
                    Percent = restorePointCreated ? 18 : 8,
                    Message = "Saving the current settings..."
                });

                var backups = LoadBackup();
                var changed = false;

                foreach (var definition in registryDefinitions)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    foreach (var change in definition.Changes)
                    {
                        var keyExists = backups.Any(entry =>
                            entry.Machine == change.Machine &&
                            string.Equals(entry.KeyPath, change.KeyPath, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(entry.ValueName, change.ValueName, StringComparison.OrdinalIgnoreCase));

                        if (!keyExists)
                        {
                            backups.Add(CaptureBackup(change));
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    SaveBackup(backups);
                }

                var index = 0;
                foreach (var definition in registryDefinitions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    index++;
                    progress?.Report(new DebloatProgress
                    {
                        Percent = 20 + index * 25.0 / Math.Max(1, registryDefinitions.Count),
                        Message = $"Applying {definition.Name}..."
                    });

                    if (TryApplyRegistry(definition))
                    {
                        applied++;
                    }
                    else
                    {
                        failed++;
                        messages.Add($"Could not apply {definition.Name}.");
                    }
                }
            }

            var appPackages = definitions
                .Where(definition => definition.Kind == DebloatKind.Appx && !string.IsNullOrWhiteSpace(definition.PackageName))
                .Select(definition => definition.PackageName!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var appsScriptOk = false;
            if (appPackages.Count > 0)
            {
                progress?.Report(new DebloatProgress
                {
                    Percent = 55,
                    Message = $"Removing {appPackages.Count} app{(appPackages.Count == 1 ? string.Empty : "s")}..."
                });

                appsScriptOk = await RemoveAppsAsync(appPackages, cancellationToken);
                if (!appsScriptOk)
                {
                    messages.Add("Some apps could not be removed. They may be protected or in use.");
                }
            }

            var provisioned = definitions
                .Where(definition => definition.Kind == DebloatKind.ProvisionedAppx)
                .SelectMany(definition => definition.PackageNames)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var provisionedScriptOk = false;
            if (provisioned.Count > 0)
            {
                progress?.Report(new DebloatProgress
                {
                    Percent = 78,
                    Message = "Removing bloatware from the Windows image..."
                });

                provisionedScriptOk = await RemoveProvisionedAsync(provisioned, cancellationToken);
                if (!provisionedScriptOk)
                {
                    messages.Add("Provisioned packages could not be removed. Try again as administrator.");
                }
            }

            if (appPackages.Count > 0 || provisioned.Count > 0)
            {
                progress?.Report(new DebloatProgress
                {
                    Percent = 92,
                    Message = "Verifying the result..."
                });

                var after = GetSnapshot();

                if (appPackages.Count > 0)
                {
                    if (after.HasInstalledData)
                    {
                        var gone = appPackages.Count(name => !after.InstalledApps.Contains(name));
                        applied += gone;
                        failed += appPackages.Count - gone;
                    }
                    else if (appsScriptOk)
                    {
                        applied += appPackages.Count;
                    }
                }

                if (provisioned.Count > 0)
                {
                    if (after.HasProvisionedData)
                    {
                        var gone = provisioned.Count(name => !after.ProvisionedApps.Contains(name));
                        applied += gone;
                        failed += provisioned.Count - gone;
                    }
                    else if (provisionedScriptOk)
                    {
                        applied++;
                    }
                }
            }

            progress?.Report(new DebloatProgress
            {
                Percent = 100,
                Message = "Finished."
            });
        }
        catch (OperationCanceledException)
        {
            messages.Add("Operation cancelled.");
        }
        catch (Exception ex)
        {
            failed++;
            messages.Add(ex.Message);
        }

        return new DebloatApplyResult
        {
            AppliedCount = applied,
            FailedCount = failed,
            RestorePointCreated = restorePointCreated,
            Messages = messages
        };
    }

    public bool HasBackup => File.Exists(BackupPath);

    public int RestoreRegistryBackup()
    {
        var entries = LoadBackup();
        if (entries.Count == 0)
        {
            return 0;
        }

        var restored = 0;

        foreach (var entry in entries)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(
                    entry.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                    RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(entry.KeyPath, writable: true);

                if (key is null)
                {
                    continue;
                }

                if (!entry.Existed)
                {
                    key.DeleteValue(entry.ValueName, throwOnMissingValue: false);
                    restored++;
                    continue;
                }

                var value = entry.Kind == RegistryValueKind.DWord
                    ? (object)(int.TryParse(entry.Value, out var number) ? number : 0)
                    : entry.Value ?? string.Empty;

                key.SetValue(entry.ValueName, value, entry.Kind);
                restored++;
            }
            catch
            {
                // Keep restoring the remaining values.
            }
        }

        try
        {
            File.Delete(BackupPath);
        }
        catch
        {
            // The backup can be restored again if the file cannot be removed.
        }

        return restored;
    }

    private static bool TryApplyRegistry(DebloatDefinition definition)
    {
        try
        {
            foreach (var change in definition.Changes)
            {
                using var baseKey = RegistryKey.OpenBaseKey(
                    change.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                    RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(change.KeyPath, writable: true);
                if (key is null)
                {
                    return false;
                }

                key.SetValue(change.ValueName, change.Value, change.Kind);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ReadRegistryValue(RegistryChange change, out object? value)
    {
        value = null;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(
                change.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(change.KeyPath, writable: false);
            if (key is null)
            {
                return false;
            }

            value = key.GetValue(change.ValueName, null);
            return value is not null;
        }
        catch
        {
            return false;
        }
    }

    private static bool ValuesMatch(RegistryChange change, object? current)
    {
        if (current is null)
        {
            return false;
        }

        try
        {
            if (change.Kind == RegistryValueKind.DWord)
            {
                return Convert.ToInt64(current) == Convert.ToInt64(change.Value);
            }

            return string.Equals(
                Convert.ToString(current),
                Convert.ToString(change.Value),
                StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static DebloatBackupEntry CaptureBackup(RegistryChange change)
    {
        var exists = ReadRegistryValue(change, out var current);
        var kind = change.Kind;

        if (exists)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(
                    change.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                    RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(change.KeyPath, writable: false);
                if (key is not null)
                {
                    var currentKind = key.GetValueKind(change.ValueName);
                    if (currentKind is not RegistryValueKind.Unknown)
                    {
                        kind = currentKind;
                    }
                }
            }
            catch
            {
                // Fall back to the definition's value kind.
            }
        }

        return new DebloatBackupEntry
        {
            Machine = change.Machine,
            KeyPath = change.KeyPath,
            ValueName = change.ValueName,
            Existed = exists,
            Kind = kind,
            Value = exists ? Convert.ToString(current) : null
        };
    }

    private static List<DebloatBackupEntry> LoadBackup()
    {
        try
        {
            if (!File.Exists(BackupPath))
            {
                return [];
            }

            var json = File.ReadAllText(BackupPath);
            return JsonSerializer.Deserialize<List<DebloatBackupEntry>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void SaveBackup(List<DebloatBackupEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            File.WriteAllText(BackupPath, JsonSerializer.Serialize(entries, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
        }
        catch
        {
            // The apply operation can still continue; undo then reports no backup.
        }
    }

    private static async Task<bool> RemoveAppsAsync(
        IReadOnlyList<string> packageNames,
        CancellationToken cancellationToken)
    {
        var list = string.Join(",", packageNames.Select(name => $"'{Escape(name)}'"));
        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
$names = @({list})
foreach ($name in $names) {{
    Get-AppxPackage -Name $name | Remove-AppxPackage
}}
";
        var result = await RunPowerShellAsync(script, cancellationToken);
        return result.ExitCode == 0;
    }

    private static async Task<bool> RemoveProvisionedAsync(
        IReadOnlyList<string> packageNames,
        CancellationToken cancellationToken)
    {
        var list = string.Join(",", packageNames.Select(name => $"'{Escape(name)}'"));
        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
$names = @({list})
$packages = Get-AppxProvisionedPackage -Online
foreach ($name in $names) {{
    $packages | Where-Object {{ $_.DisplayName -eq $name -or $_.PackageName -like ""$name*"" }} | Remove-AppxProvisionedPackage -Online
}}
";
        var result = await RunPowerShellAsync(script, cancellationToken);
        return result.ExitCode == 0;
    }

    private static HashSet<string>? ReadPowerShellSet(string script)
    {
        try
        {
            var result = RunPowerShell(script, TimeSpan.FromSeconds(90));
            if (result.ExitCode != 0)
            {
                return null;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in result.Output.Split('\n'))
            {
                var value = line.Trim();
                if (value.Length > 0 && value.Contains('.'))
                {
                    set.Add(value);
                }
            }

            return set;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<PowerShellResult> RunPowerShellAsync(
        string script,
        CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = File.Exists(PowerShellPath) ? PowerShellPath : "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("PowerShell could not be started.");

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        return new PowerShellResult(process.ExitCode, await outputTask + await errorTask);
    }

    private static PowerShellResult RunPowerShell(string script, TimeSpan timeout)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var startInfo = new ProcessStartInfo
        {
            FileName = File.Exists(PowerShellPath) ? PowerShellPath : "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("PowerShell could not be started.");

        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();

        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // Already exited.
            }

            throw new TimeoutException("PowerShell took too long.");
        }

        return new PowerShellResult(process.ExitCode, output + error);
    }

    private static bool TryCreateRestorePoint()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\default");
            scope.Connect();

            using var restoreClass = new ManagementClass(
                scope, new ManagementPath("SystemRestore"), new ObjectGetOptions());
            using var parameters = restoreClass.GetMethodParameters("CreateRestorePoint");
            parameters["Description"] = "PC Care debloat";
            parameters["RestorePointType"] = 0;
            parameters["EventType"] = 100;

            using var result = restoreClass.InvokeMethod("CreateRestorePoint", parameters, null);
            return Convert.ToUInt32(result?["ReturnValue"] ?? 1) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string Escape(string value) => value.Replace("'", "''");

    private static RegistryChange Dword(string name, int value) =>
        new(false, string.Empty, name, value, RegistryValueKind.DWord);

    private static IReadOnlyList<RegistryChange> Hkcu(
        string keyPath,
        IReadOnlyList<RegistryChange> changes) =>
        changes.Select(change => change with { Machine = false, KeyPath = keyPath }).ToList();

    private static IReadOnlyList<RegistryChange> Hklm(
        string keyPath,
        IReadOnlyList<RegistryChange> changes) =>
        changes.Select(change => change with { Machine = true, KeyPath = keyPath }).ToList();

    private static IReadOnlyList<RegistryChange> Merge(
        IReadOnlyList<RegistryChange> first,
        IReadOnlyList<RegistryChange> second) =>
        first.Concat(second).ToList();

    private static DebloatDefinition App(
        string id,
        string name,
        string description,
        string glyph,
        string accent,
        string packageName) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Glyph = glyph,
        AccentHex = accent,
        Category = DebloatCategory.Safe,
        Kind = DebloatKind.Appx,
        PackageName = packageName
    };

    private static DebloatDefinition Registry(
        string id,
        string name,
        string description,
        string glyph,
        string accent,
        IReadOnlyList<RegistryChange> first,
        DebloatCategory category = DebloatCategory.Advanced,
        IReadOnlyList<RegistryChange>? second = null) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Glyph = glyph,
        AccentHex = accent,
        Category = category,
        Kind = DebloatKind.Registry,
        Changes = second is null ? first : Merge(first, second)
    };

    private sealed class DebloatBackupEntry
    {
        public bool Machine { get; set; }
        public string KeyPath { get; set; } = string.Empty;
        public string ValueName { get; set; } = string.Empty;
        public bool Existed { get; set; }
        public RegistryValueKind Kind { get; set; }
        public string? Value { get; set; }
    }

    private sealed record PowerShellResult(int ExitCode, string Output);
}
