using Microsoft.Win32;
using PCCare.ViewModels;

namespace PCCare.Models;

public enum DebloatCategory
{
    Safe,
    Advanced
}

public enum DebloatKind
{
    Appx,
    ProvisionedAppx,
    Registry
}

public sealed record RegistryChange(
    bool Machine,
    string KeyPath,
    string ValueName,
    object Value,
    RegistryValueKind Kind);

public sealed class DebloatDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Glyph { get; init; }
    public required string AccentHex { get; init; }
    public required DebloatCategory Category { get; init; }
    public required DebloatKind Kind { get; init; }

    public string? PackageName { get; init; }
    public IReadOnlyList<string> PackageNames { get; init; } = [];
    public IReadOnlyList<RegistryChange> Changes { get; init; } = [];
}

public sealed class DebloatItem : ObservableObject
{
    private bool _isSelected;
    private bool _isApplied;
    private string _statusText = "Checking...";
    private bool _isBusy;

    public DebloatItem(DebloatDefinition definition)
    {
        Definition = definition;
    }

    public DebloatDefinition Definition { get; }
    public string Id => Definition.Id;
    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public string Glyph => Definition.Glyph;
    public string AccentHex => Definition.AccentHex;
    public DebloatCategory Category => Definition.Category;
    public DebloatKind Kind => Definition.Kind;
    public bool IsAdvanced => Category == DebloatCategory.Advanced;
    public string CategoryText => IsAdvanced ? "ADVANCED" : "SAFE";
    public string ActionGlyph => Kind == DebloatKind.Registry ? "\uE713" : "\uE7B8";

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsApplied
    {
        get => _isApplied;
        private set
        {
            if (SetProperty(ref _isApplied, value))
            {
                OnPropertyChanged(nameof(StateText));
                OnPropertyChanged(nameof(StateHex));
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (SetProperty(ref _statusText, value))
            {
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public string StateText => IsApplied ? "Already applied" : "Ready";
    public string StateHex => IsApplied ? "#3DDC97" : "#F4B860";
    public bool NeedsChange => !IsApplied;

    public void UpdateState(bool applied, string statusText)
    {
        IsApplied = applied;
        StatusText = statusText;
    }
}

public sealed class DebloatSnapshot
{
    public HashSet<string> InstalledApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ProvisionedApps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool HasInstalledData { get; init; }
    public bool HasProvisionedData { get; init; }
}

public sealed class DebloatProgress
{
    public required double Percent { get; init; }
    public required string Message { get; init; }
}

public sealed class DebloatApplyResult
{
    public required int AppliedCount { get; init; }
    public required int FailedCount { get; init; }
    public required bool RestorePointCreated { get; init; }
    public required IReadOnlyList<string> Messages { get; init; }
}
