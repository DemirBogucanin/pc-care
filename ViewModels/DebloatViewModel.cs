using System.Collections.ObjectModel;
using System.ComponentModel;
using PCCare.Models;
using PCCare.Services;

namespace PCCare.ViewModels;

public sealed class DebloatViewModel : ObservableObject
{
    private readonly DebloatService _debloatService;

    private bool _isSafeTab = true;
    private bool _isLoading;
    private bool _isApplying;
    private bool _hasBackup;
    private bool _isConfirmVisible;
    private bool _confirmHasAdvanced;
    private double _progress;
    private string _statusText = "Checking what is installed...";
    private string _confirmSummary = string.Empty;
    private string _lastResultText = string.Empty;

    public DebloatViewModel(DebloatService debloatService)
    {
        _debloatService = debloatService;

        foreach (var definition in _debloatService.CreateDefinitions())
        {
            var item = new DebloatItem(definition);
            item.PropertyChanged += OnItemPropertyChanged;

            if (definition.Category == DebloatCategory.Safe)
            {
                SafeItems.Add(item);
            }
            else
            {
                AdvancedItems.Add(item);
            }
        }

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        RequestApplyCommand = new RelayCommand(RequestApply, () => !IsBusy && HasSelection);
        ConfirmApplyCommand = new AsyncRelayCommand(ConfirmApplyAsync, () => !IsBusy);
        CancelConfirmCommand = new RelayCommand(() => IsConfirmVisible = false);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => !IsBusy && HasBackup);
        SelectTabCommand = new RelayCommand(SelectTab);
        SelectAllSafeCommand = new RelayCommand(SelectAllSafe, () => !IsBusy);
        ClearSelectionCommand = new RelayCommand(ClearSelection, () => !IsBusy && HasSelection);
    }

    public ObservableCollection<DebloatItem> SafeItems { get; } = [];
    public ObservableCollection<DebloatItem> AdvancedItems { get; } = [];
    public ObservableCollection<DebloatItem> ConfirmItems { get; } = [];

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand RequestApplyCommand { get; }
    public AsyncRelayCommand ConfirmApplyCommand { get; }
    public RelayCommand CancelConfirmCommand { get; }
    public AsyncRelayCommand UndoCommand { get; }
    public RelayCommand SelectTabCommand { get; }
    public RelayCommand SelectAllSafeCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }

    public event EventHandler<string>? Notified;
    public event EventHandler<string>? Failed;

    public bool IsSafeTab
    {
        get => _isSafeTab;
        set
        {
            if (SetProperty(ref _isSafeTab, value))
            {
                OnPropertyChanged(nameof(IsAdvancedTab));
            }
        }
    }

    public bool IsAdvancedTab => !IsSafeTab;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                RefreshCommands();
            }
        }
    }

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                RefreshCommands();
            }
        }
    }

    public bool IsBusy => IsLoading || IsApplying;

    public bool HasBackup
    {
        get => _hasBackup;
        private set
        {
            if (SetProperty(ref _hasBackup, value))
            {
                RefreshCommands();
            }
        }
    }

    public bool IsConfirmVisible
    {
        get => _isConfirmVisible;
        private set => SetProperty(ref _isConfirmVisible, value);
    }

    public bool ConfirmHasAdvanced
    {
        get => _confirmHasAdvanced;
        private set
        {
            if (SetProperty(ref _confirmHasAdvanced, value))
            {
                OnPropertyChanged(nameof(ConfirmWarningText));
            }
        }
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ConfirmSummary
    {
        get => _confirmSummary;
        private set => SetProperty(ref _confirmSummary, value);
    }

    public string LastResultText
    {
        get => _lastResultText;
        private set => SetProperty(ref _lastResultText, value);
    }

    public string ConfirmWarningText => ConfirmHasAdvanced
        ? "Advanced changes affect Windows for every user. PC Care will try to create a System Restore point first, and registry changes can be undone here."
        : "Only the selected apps and suggestions will be changed. Registry changes can be undone here.";

    public ObservableCollection<DebloatItem> AllItems
    {
        get
        {
            var items = new List<DebloatItem>(SafeItems.Count + AdvancedItems.Count);
            items.AddRange(SafeItems);
            items.AddRange(AdvancedItems);
            return new ObservableCollection<DebloatItem>(items);
        }
    }

    public IEnumerable<DebloatItem> SelectedItems =>
        SafeItems.Concat(AdvancedItems).Where(item => item.IsSelected);

    public int SelectedCount => SelectedItems.Count();
    public bool HasSelection => SelectedCount > 0;
    public bool HasAdvancedSelection => SelectedItems.Any(item => item.IsAdvanced);
    public string SelectedSummary => SelectedCount == 0
        ? "Nothing selected"
        : $"{SelectedCount} change{(SelectedCount == 1 ? string.Empty : "s")} selected";

    public string SafeCountText => $"{SafeItems.Count} safe options";
    public string AdvancedCountText => $"{AdvancedItems.Count} advanced options";
    public string UndoText => HasBackup ? "Restore previous settings" : "No changes to restore";

    public bool HasAppliedSafe => SafeItems.Any(item => item.IsApplied);
    public bool HasAppliedAdvanced => AdvancedItems.Any(item => item.IsApplied);

    public async Task EnsureLoadedAsync()
    {
        if (SafeItems.All(item => item.StatusText == "Checking...") && !IsLoading)
        {
            await LoadAsync();
        }
        else if (!IsLoading)
        {
            HasBackup = _debloatService.HasBackup;
        }
    }

    public async Task LoadAsync()
    {
        if (IsLoading || IsApplying)
        {
            return;
        }

        IsLoading = true;
        StatusText = "Checking installed apps and settings...";

        try
        {
            var snapshot = await Task.Run(_debloatService.GetSnapshot);

            foreach (var item in SafeItems.Concat(AdvancedItems))
            {
                switch (item.Kind)
                {
                    case DebloatKind.Appx:
                        ApplyAppxState(item, snapshot);
                        break;
                    case DebloatKind.ProvisionedAppx:
                        ApplyProvisionedState(item, snapshot);
                        break;
                    default:
                        ApplyRegistryState(item);
                        break;
                }
            }

            HasBackup = _debloatService.HasBackup;
            StatusText = "Ready";
            OnPropertyChanged(nameof(HasAppliedSafe));
            OnPropertyChanged(nameof(HasAppliedAdvanced));
        }
        catch (Exception ex)
        {
            StatusText = "Could not read the current state";
            Failed?.Invoke(this, $"Debloat check failed: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyAppxState(DebloatItem item, DebloatSnapshot snapshot)
    {
        if (!snapshot.HasInstalledData || string.IsNullOrWhiteSpace(item.Definition.PackageName))
        {
            item.UpdateState(false, "Could not check");
            return;
        }

        var installed = snapshot.InstalledApps.Contains(item.Definition.PackageName);
        item.UpdateState(!installed, installed ? "Installed" : "Not installed");
    }

    private void ApplyProvisionedState(DebloatItem item, DebloatSnapshot snapshot)
    {
        if (!snapshot.HasProvisionedData)
        {
            item.UpdateState(false, "Could not check");
            return;
        }

        var present = item.Definition.PackageNames.Any(name => snapshot.ProvisionedApps.Contains(name));
        item.UpdateState(!present, present ? "Bundled for new users" : "Not bundled");
    }

    private void ApplyRegistryState(DebloatItem item)
    {
        var applied = _debloatService.IsRegistryApplied(item.Definition);
        item.UpdateState(applied, applied ? "Already applied" : "Can be applied");
    }

    private void SelectTab(object? parameter)
    {
        if (parameter is string tab)
        {
            IsSafeTab = !tab.Equals("advanced", StringComparison.OrdinalIgnoreCase);
        }
    }

    private void SelectAllSafe()
    {
        foreach (var item in SafeItems)
        {
            item.IsSelected = !item.IsApplied;
        }
    }

    private void ClearSelection()
    {
        foreach (var item in SafeItems.Concat(AdvancedItems))
        {
            item.IsSelected = false;
        }
    }

    private void RequestApply()
    {
        var selected = SelectedItems.ToList();
        if (selected.Count == 0)
        {
            Failed?.Invoke(this, "Select at least one option first.");
            return;
        }

        ConfirmItems.Clear();
        foreach (var item in selected)
        {
            ConfirmItems.Add(item);
        }

        ConfirmHasAdvanced = selected.Any(item => item.IsAdvanced);
        ConfirmSummary = selected.Count == 1
            ? selected[0].Name
            : $"{selected.Count} changes across safe and advanced settings";
        IsConfirmVisible = true;
    }

    private async Task ConfirmApplyAsync()
    {
        var definitions = ConfirmItems.Select(item => item.Definition).ToList();
        if (definitions.Count == 0)
        {
            IsConfirmVisible = false;
            return;
        }

        IsConfirmVisible = false;
        IsApplying = true;
        Progress = 0;
        StatusText = "Preparing changes...";

        try
        {
            var reporter = new Progress<DebloatProgress>(update =>
            {
                Progress = update.Percent;
                StatusText = update.Message;
            });

            var result = await _debloatService.ApplyAsync(definitions, reporter);

            LastResultText = result.AppliedCount == 0
                ? "No changes were needed"
                : $"{result.AppliedCount} change{(result.AppliedCount == 1 ? string.Empty : "s")} applied";

            if (result.RestorePointCreated)
            {
                LastResultText += " · restore point created";
            }

            IsApplying = false;
            await LoadAsync();

            foreach (var item in SafeItems.Concat(AdvancedItems))
            {
                item.IsSelected = false;
            }

            if (result.FailedCount > 0 || result.Messages.Count > 0)
            {
                var message = string.Join(" ", result.Messages);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    Failed?.Invoke(this, message);
                }
            }

            if (result.AppliedCount > 0)
            {
                Notified?.Invoke(this, $"{LastResultText}. Restart Windows to finish applying changes.");
            }
        }
        catch (Exception ex)
        {
            StatusText = "Changes could not be applied";
            Failed?.Invoke(this, $"Debloat failed: {ex.Message}");
        }
        finally
        {
            IsApplying = false;
        }
    }

    private async Task UndoAsync()
    {
        if (IsBusy || !HasBackup)
        {
            return;
        }

        IsApplying = true;
        StatusText = "Restoring your previous settings...";

        try
        {
            var restored = await Task.Run(_debloatService.RestoreRegistryBackup);
            HasBackup = _debloatService.HasBackup;
            IsApplying = false;
            await LoadAsync();
            LastResultText = $"{restored} setting{(restored == 1 ? string.Empty : "s")} restored";

            Notified?.Invoke(this,
                "Registry settings restored. Apps removed earlier can be reinstalled from the Microsoft Store.");
        }
        catch (Exception ex)
        {
            Failed?.Invoke(this, $"Restore failed: {ex.Message}");
        }
        finally
        {
            IsApplying = false;
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DebloatItem.IsSelected) or nameof(DebloatItem.IsApplied))
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(HasAdvancedSelection));
            OnPropertyChanged(nameof(SelectedSummary));
            RequestApplyCommand.RaiseCanExecuteChanged();
            ClearSelectionCommand.RaiseCanExecuteChanged();
        }
    }

    private void RefreshCommands()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        RequestApplyCommand.RaiseCanExecuteChanged();
        ConfirmApplyCommand.RaiseCanExecuteChanged();
        UndoCommand.RaiseCanExecuteChanged();
        SelectAllSafeCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(UndoText));
    }
}
