using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Newtonsoft.Json;
using ToolkitGUI.Models;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services;
using ToolkitGUI.Services.Assistant;
using ToolkitGUI.Views;

namespace ToolkitGUI.ViewModels
{
    // ─── Startup Manager ─────────────────────────────────────────────────────────

    public class StartupManagerViewModel : INotifyPropertyChanged, IAssistantContextProvider
    {
        public const string TabStartupItems = "StartupItems";
        public const string TabDrivers = "Drivers";
        public const string TabExtensions = "Extensions";
        public const string TabScheduledTasks = "ScheduledTasks";
        public const string TabServices = "Services";

        private bool _isLoading;
        private bool _isMutating;
        private int _loadGeneration;
        private string _statusText = "Ready";
        private string _activeTab = TabStartupItems;
        private string _filterText = string.Empty;
        private bool _includeWindowsScheduledTasks;
        private bool _showSuspiciousOnly;

        public ObservableCollection<StartupEntry> StartupEntries { get; } = new();
        public ObservableCollection<StartupEntry> FilteredEntries { get; } = new();
        public ObservableCollection<ServiceEntry> Services { get; } = new();
        public ObservableCollection<ServiceEntry> FilteredServices { get; } = new();

        public bool IsLoading
        {
            get => _isLoading;
            set { _isLoading = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsIdle)); }
        }

        public bool IsIdle => !_isLoading;

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public string ActiveTab
        {
            get => _activeTab;
            set
            {
                _activeTab = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsScheduledTasksTabActive));
                ApplyFilter();
            }
        }

        public bool IsScheduledTasksTabActive => ActiveTab == TabScheduledTasks;

        public string FilterText
        {
            get => _filterText;
            set { _filterText = value; OnPropertyChanged(); ApplyFilter(); }
        }

        public bool IncludeWindowsScheduledTasks
        {
            get => _includeWindowsScheduledTasks;
            set { _includeWindowsScheduledTasks = value; OnPropertyChanged(); }
        }

        public bool ShowSuspiciousOnly
        {
            get => _showSuspiciousOnly;
            set { _showSuspiciousOnly = value; OnPropertyChanged(); ApplyFilter(); }
        }

        private static string ScriptPath => WorkflowViewModelBase_GetScriptPath("StartupManager.ps1");
        private static string QuotedScriptPath => PowerShellArgumentHelper.QuoteForScriptParameter(ScriptPath);

        public ICommand RefreshCommand   => new RelayCommand(async () => await RefreshAsync());
        public ICommand EnableCommand    => new RelayCommand<StartupEntry>(async e => await ToggleEntryAsync(e, true));
        public ICommand DisableCommand   => new RelayCommand<StartupEntry>(async e => await ToggleEntryAsync(e, false));
        public ICommand DeleteCommand    => new RelayCommand<StartupEntry>(async e => await DeleteEntryAsync(e));
        public ICommand ResetCommand     => new RelayCommand<StartupEntry>(async e => await ResetEntryAsync(e));
        public ICommand UndoCommand      => new RelayCommand<StartupEntry>(async e => await UndoEntryAsync(e));
        public ICommand StartSvcCommand  => new RelayCommand<ServiceEntry>(async s => await ServiceActionAsync(s, "StartService"));
        public ICommand StopSvcCommand   => new RelayCommand<ServiceEntry>(async s => await ServiceActionAsync(s, "StopService"));
        public ICommand RestartSvcCommand=> new RelayCommand<ServiceEntry>(async s => await ServiceActionAsync(s, "RestartService"));
        public ICommand DeleteSvcCommand => new RelayCommand<ServiceEntry>(async s => await DeleteServiceAsync(s));
        public ICommand SetStartTypeCommand => new RelayCommand<ServiceEntry>(async s => await SetStartTypeAsync(s));

        public async Task LoadStartupItemsAsync()
        {
            await LoadStartupCategoryAsync("ListStartupItems", "user logon entries");
        }

        public async Task LoadDriversAsync()
        {
            await LoadStartupCategoryAsync("ListDrivers", "driver entries");
        }


        public async Task LoadExtensionsAsync()
        {
            await LoadStartupCategoryAsync("ListExtensions", "extension entries");
        }

        public async Task LoadScheduledTasksAsync()
        {
            await LoadStartupCategoryAsync("ListScheduledTasks", "scheduled task entries");
        }

        public async Task LoadStartupAsync()
        {
            await LoadStartupItemsAsync();
        }

        private async Task LoadStartupCategoryAsync(string action, string statusLabel)
        {
            var gen = ++_loadGeneration;
            IsLoading = true;
            StatusText = $"Loading {statusLabel}...";
            try
            {
                var includeWindowsTasks = string.Equals(action, "ListScheduledTasks", StringComparison.OrdinalIgnoreCase)
                    && IncludeWindowsScheduledTasks;
                var includeArg = includeWindowsTasks ? " -IncludeWindowsScheduledTasks" : string.Empty;
                var (json, psErr) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} -Action {action}{includeArg}");
                if (gen != _loadGeneration) return;
                if (!string.IsNullOrEmpty(psErr)) { StatusText = $"PS Error: {psErr}"; return; }
                var entries = string.IsNullOrWhiteSpace(json) ? null
                    : JsonConvert.DeserializeObject<StartupEntry[]>(
                        json.TrimStart().StartsWith("[") ? json : $"[{json}]");
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    if (gen != _loadGeneration) return;
                    StartupEntries.Clear();
                    if (entries != null)
                        foreach (var e in entries) StartupEntries.Add(e);
                    ApplyFilter();
                    StatusText = $"{StartupEntries.Count} {statusLabel} loaded";
                });
            }
            catch (Exception ex)
            {
                if (gen == _loadGeneration)
                    StatusText = $"Error: {ex.Message}";
            }
            finally
            {
                if (gen == _loadGeneration)
                    IsLoading = false;
            }
        }

        public async Task LoadServicesAsync()
        {
            var gen = ++_loadGeneration;
            IsLoading = true;
            StatusText = "Loading services...";
            try
            {
                var (json, psErr) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} -Action ListServices");
                if (gen != _loadGeneration) return;
                if (!string.IsNullOrEmpty(psErr) && string.IsNullOrWhiteSpace(json))
                {
                    StatusText = $"PS Error: {psErr}";
                    return;
                }

                var svcs = string.IsNullOrWhiteSpace(json) ? null
                    : JsonConvert.DeserializeObject<ServiceEntry[]>(
                        json.TrimStart().StartsWith("[") ? json : $"[{json}]");
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    if (gen != _loadGeneration) return;
                    Services.Clear();
                    if (svcs != null)
                        foreach (var s in svcs.OrderBy(x => x.DisplayName)) Services.Add(s);
                    ApplyFilter();
                    StatusText = string.IsNullOrWhiteSpace(psErr)
                        ? $"{Services.Count} services loaded"
                        : $"{Services.Count} services loaded (with access warnings)";
                });
            }
            catch (Exception ex)
            {
                if (gen == _loadGeneration)
                    StatusText = $"Error: {ex.Message}";
            }
            finally
            {
                if (gen == _loadGeneration)
                    IsLoading = false;
            }
        }

        private async Task RefreshAsync()
        {
            switch (ActiveTab)
            {
                case TabDrivers:
                    await LoadDriversAsync();
                    break;
                case TabExtensions:
                    await LoadExtensionsAsync();
                    break;
                case TabScheduledTasks:
                    await LoadScheduledTasksAsync();
                    break;
                case TabServices:
                    await LoadServicesAsync();
                    break;
                default:
                    await LoadStartupItemsAsync();
                    break;
            }
        }

        private static bool ContainsIgnoreCase(string? source, string query)
            => !string.IsNullOrEmpty(source) && source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        private void ApplyFilter()
        {
            var q = FilterText ?? string.Empty;
            var hasQuery = !string.IsNullOrEmpty(q);

            if (ActiveTab == TabServices)
            {
                FilteredServices.Clear();
                foreach (var s in Services)
                {
                    if (ShowSuspiciousOnly && !s.IsSuspicious)
                        continue;

                    if (!hasQuery || ContainsIgnoreCase(s.DisplayName, q)
                        || ContainsIgnoreCase(s.ServiceName, q) || ContainsIgnoreCase(s.User, q)
                        || ContainsIgnoreCase(s.SignedDisplay, q) || ContainsIgnoreCase(s.AnalysisDetail, q)
                        || ContainsIgnoreCase(s.FilePath, q) || ContainsIgnoreCase(s.Publisher, q)
                        || ContainsIgnoreCase(s.RiskLevel, q) || ContainsIgnoreCase(s.SuspicionSummary, q))
                        FilteredServices.Add(s);
                }
                return;
            }

            FilteredEntries.Clear();
            foreach (var e in StartupEntries)
            {
                if (ShowSuspiciousOnly && !e.IsHijackSuspicious)
                    continue;

                if (!hasQuery || ContainsIgnoreCase(e.Name, q)
                    || ContainsIgnoreCase(e.Publisher, q) || ContainsIgnoreCase(e.FilePath, q)
                    || ContainsIgnoreCase(e.Source, q) || ContainsIgnoreCase(e.User, q)
                    || ContainsIgnoreCase(e.SignedDisplay, q) || ContainsIgnoreCase(e.AnalysisDetail, q)
                    || ContainsIgnoreCase(e.SourceGroup, q) || ContainsIgnoreCase(e.CorrelationSummary, q))
                    FilteredEntries.Add(e);
            }
        }

        private static bool IsSameStartupEntry(StartupEntry a, StartupEntry b)
        {
            if (!string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.IsNullOrWhiteSpace(a.RowType) || !string.IsNullOrWhiteSpace(b.RowType))
            {
                if (!string.Equals(a.RowType, b.RowType, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            var regA = string.IsNullOrWhiteSpace(a.RegistryKey) ? a.RegistryPath : a.RegistryKey;
            var regB = string.IsNullOrWhiteSpace(b.RegistryKey) ? b.RegistryPath : b.RegistryKey;
            if (!string.IsNullOrWhiteSpace(regA) || !string.IsNullOrWhiteSpace(regB))
            {
                if (!string.Equals(regA, regB, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(a.ServiceName) || !string.IsNullOrWhiteSpace(b.ServiceName))
            {
                if (!string.Equals(a.ServiceName, b.ServiceName, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (!string.IsNullOrWhiteSpace(a.SourceGroup) || !string.IsNullOrWhiteSpace(b.SourceGroup))
            {
                if (!string.Equals(a.SourceGroup, b.SourceGroup, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        private async Task ToggleEntryAsync(StartupEntry? e, bool enable)
        {
            if (e == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }
            if ((enable && !e.SupportsEnable) || (!enable && !e.SupportsDisable))
            {
                StatusText = $"Action not supported for {e.Name}";
                return;
            }

            var action = enable ? "Enable" : "Disable";
            if (!enable && !DestructiveActionDialog.Confirm(
                    "Startup Manager",
                    $"{action} startup entry \"{e.Name}\"?",
                    "This changes how Windows starts programs or services and may affect system behavior.",
                    defaultNo: true))
            {
                StatusText = $"{action} cancelled for {e.Name}";
                return;
            }

            _isMutating = true;
            try
            {
                var actionArgs = BuildStartupActionArgs(e, action);
                var result = await PowerShellService.ExecuteAsync(
                    $"& {QuotedScriptPath} {actionArgs}");
                if (!result.Success)
                {
                    StatusText = $"{action} failed: {FormatExecError(result)}";
                    return;
                }

                await RefreshAsync();

                var updated = StartupEntries.FirstOrDefault(x => IsSameStartupEntry(x, e));
                if (updated == null || updated.IsEnabled != enable)
                {
                    StatusText = $"{action} verification could not be confirmed for {e.Name}";
                    return;
                }

                StatusText = $"{action}d: {e.Name}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private async Task DeleteEntryAsync(StartupEntry? e)
        {
            if (e == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }
            if (!e.SupportsDelete)
            {
                StatusText = $"Delete is not supported for {e.Name}";
                return;
            }

            var resolvedTarget = TryResolveEntryFilePath(e);
            var offerTargetCleanup = !string.IsNullOrWhiteSpace(resolvedTarget)
                && StartupTargetFileCleanup.IsRemediableDropPath(resolvedTarget);

            var impact = "This permanently removes the startup entry. You may need to re-create it manually to restore autostart.";
            if (offerTargetCleanup)
            {
                impact += "\n\nLinked file (still on disk):\n" + resolvedTarget
                    + "\n\nAfter Delete you can also remove that target file if it looks like a leftover dropper.";
            }
            else if (!string.IsNullOrWhiteSpace(e.FilePath))
            {
                impact += "\n\nCommand / path:\n" + e.FilePath;
            }

            if (!DestructiveActionDialog.Confirm(
                    "Startup Manager",
                    $"Delete startup entry \"{e.Name}\"?",
                    impact,
                    defaultNo: true))
            {
                StatusText = $"Delete cancelled for {e.Name}";
                return;
            }

            _isMutating = true;
            try
            {
                var actionArgs = BuildStartupActionArgs(e, "Delete");
                var result = await PowerShellService.ExecuteAsync(
                    $"& {QuotedScriptPath} {actionArgs}");
                if (!result.Success)
                {
                    StatusText = $"Delete failed: {FormatExecError(result)}";
                    return;
                }

                await RefreshAsync();

                var stillExists = StartupEntries.Any(x => IsSameStartupEntry(x, e));
                if (stillExists)
                {
                    StatusText = $"Delete verification failed for {e.Name}";
                    return;
                }

                if (offerTargetCleanup && File.Exists(resolvedTarget!))
                {
                    var removeTarget = MessageBox.Show(
                        "Startup entry deleted.\n\nAlso delete the linked target file?\n\n"
                        + resolvedTarget
                        + "\n\nUse Yes for leftover droppers under ProgramData/AppData/Temp/Public. "
                        + "Choose No if you only wanted the autorun removed.",
                        "Startup Manager — remove target file?",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question,
                        MessageBoxResult.No);

                    if (removeTarget == MessageBoxResult.Yes)
                    {
                        if (StartupTargetFileCleanup.TryDeleteFileAndEmptyParents(resolvedTarget!, out var detail))
                        {
                            StatusText = $"Deleted: {e.Name}. {detail}";
                        }
                        else
                        {
                            StatusText = $"Deleted: {e.Name}. Target file cleanup failed: {detail}";
                            MessageBox.Show(
                                $"Could not remove:\n{resolvedTarget}\n\n{detail}",
                                "Startup Manager",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                        }

                        return;
                    }

                    StatusText = $"Deleted: {e.Name}. Target file left on disk: {resolvedTarget}";
                    return;
                }

                StatusText = $"Deleted: {e.Name}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private async Task ResetEntryAsync(StartupEntry? e)
        {
            if (e == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }
            if (!e.SupportsReset)
            {
                StatusText = $"Reset is not available for {e.Name}";
                return;
            }

            var defaultHint = string.Equals(e.Name, "Userinit", StringComparison.OrdinalIgnoreCase)
                ? "%SystemRoot%\\system32\\userinit.exe,"
                : "explorer.exe";
            var confirm = MessageBox.Show(
                $"Reset Winlogon {e.Name} to the Windows default?\n\nCurrent:\n{e.FilePath}\n\nDefault:\n{defaultHint}",
                "Startup Manager",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                StatusText = $"Reset cancelled for {e.Name}";
                return;
            }

            _isMutating = true;
            try
            {
                var actionArgs = BuildWinlogonActionArgs(e, "ResetWinlogonEntry");
                var result = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {actionArgs}");
                if (!result.Success)
                {
                    StatusText = $"Reset failed: {FormatExecError(result)}";
                    return;
                }

                await RefreshAsync();
                StatusText = $"Reset applied: {e.Name} (Undo available until you close this session or undo)";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private async Task UndoEntryAsync(StartupEntry? e)
        {
            if (e == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }
            if (!e.SupportsUndo)
            {
                StatusText = $"Undo is not available for {e.Name}";
                return;
            }

            var confirm = MessageBox.Show(
                $"Restore the previous Winlogon {e.Name} value from backup?\n\nThis re-applies the value that was saved immediately before the last reset.",
                "Startup Manager",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                StatusText = $"Undo cancelled for {e.Name}";
                return;
            }

            _isMutating = true;
            try
            {
                var actionArgs = BuildWinlogonActionArgs(e, "UndoWinlogonEntry");
                var result = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {actionArgs}");
                if (!result.Success)
                {
                    StatusText = $"Undo failed: {FormatExecError(result)}";
                    return;
                }

                await RefreshAsync();
                StatusText = $"Undo applied: {e.Name}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private static string EscapePs(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        private static string BuildWinlogonActionArgs(StartupEntry entry, string action)
        {
            var valueName = string.IsNullOrWhiteSpace(entry.ValueName) ? entry.Name : entry.ValueName;
            var args = $"-Action {action} -Category '{EscapePs(entry.Category)}' -RowType '{EscapePs(entry.RowType)}' -EntryName '{EscapePs(entry.Name)}'";

            if (!string.IsNullOrWhiteSpace(entry.RegistryPath))
                args += $" -RegistryPath '{EscapePs(entry.RegistryPath)}'";

            if (!string.IsNullOrWhiteSpace(valueName))
                args += $" -ValueName '{EscapePs(valueName)}'";

            return args;
        }

        private static string BuildStartupActionArgs(StartupEntry entry, string action)
        {
            if (string.Equals(entry.RowType, "WinlogonValue", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Winlogon entries use ResetWinlogonEntry or UndoWinlogonEntry.");
            }

            if (!string.IsNullOrWhiteSpace(entry.RowType)
                && !string.Equals(entry.RowType, "FileStartupItem", StringComparison.OrdinalIgnoreCase))
            {
                var entryAction = action == "Enable" ? "EnableEntry" : action == "Disable" ? "DisableEntry" : "DeleteEntry";
                var entryArgs = $"-Action {entryAction} -Category '{EscapePs(entry.Category)}' -RowType '{EscapePs(entry.RowType)}' -EntryName '{EscapePs(entry.Name)}'";

                if (!string.IsNullOrWhiteSpace(entry.ServiceName))
                    entryArgs += $" -ServiceName '{EscapePs(entry.ServiceName)}'";

                if (!string.IsNullOrWhiteSpace(entry.RegistryPath))
                    entryArgs += $" -RegistryPath '{EscapePs(entry.RegistryPath)}'";

                if (!string.IsNullOrWhiteSpace(entry.SourceGroup))
                    entryArgs += $" -SourceGroup '{EscapePs(entry.SourceGroup)}'";

                var valueName = !string.IsNullOrWhiteSpace(entry.ValueName)
                    ? entry.ValueName
                    : (string.Equals(entry.RowType, "RegistryKey", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Clsid)
                        ? entry.Clsid
                        : entry.Name);
                if (!string.IsNullOrWhiteSpace(valueName))
                    entryArgs += $" -ValueName '{EscapePs(valueName)}'";

                if (string.Equals(entry.RowType, "ScheduledTask", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(entry.ActionStatePayload))
                {
                    entryArgs += $" -ActionStatePayload '{EscapePs(entry.ActionStatePayload)}'";
                }
                else if (string.Equals(entry.RowType, "DriverService", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(entry.OriginalData))
                {
                    entryArgs += $" -ActionStatePayload '{EscapePs(entry.OriginalData)}'";
                }

                return entryArgs;
            }

            var args = $"-Action {action} -EntryName '{EscapePs(entry.Name)}'";
            var registryKey = string.IsNullOrWhiteSpace(entry.RegistryKey) ? entry.RegistryPath : entry.RegistryKey;
            if (!string.IsNullOrWhiteSpace(registryKey))
            {
                args += $" -EntryKey '{EscapePs(registryKey)}'";
            }
            else
            {
                args += $" -EntryPath '{EscapePs(entry.FilePath)}'";
            }

            return args;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                return Path.GetFullPath(path).TrimEnd('\\');
            }
            catch
            {
                return path.TrimEnd('\\');
            }
        }

        private async Task ServiceActionAsync(ServiceEntry? s, string action)
        {
            if (s == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }

            _isMutating = true;
            try
            {
                var escapedServiceName = EscapePs(s.ServiceName);

                StatusText = $"{action}: {s.ServiceName}...";
                var previousStatus = s.Status;
                var result = await PowerShellService.ExecuteAsync(
                    $"& {QuotedScriptPath} -Action {action} -ServiceName '{escapedServiceName}'");
                if (!result.Success)
                {
                    var errorText = FormatExecError(result);
                    var (category, message) = ClassifyServiceFailure(errorText);
                    if (category == "AlreadyInDesiredState")
                    {
                        StatusText = $"No change needed: {message}";
                        await LoadServicesAsync();
                        return;
                    }

                    StatusText = $"{action} failed ({category}): {message}";
                    MessageBox.Show(
                        $"{action} failed for '{s.ServiceName}'.\n\nReason: {message}",
                        "Service Action Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(result.Output) &&
                    result.Output.Contains("ALREADY_IN_DESIRED_STATE", StringComparison.OrdinalIgnoreCase))
                {
                    StatusText = $"{s.ServiceName} is already in the desired state.";
                    await LoadServicesAsync();
                    return;
                }

                var newStatus = string.Empty;
                for (var i = 0; i < 20; i++)
                {
                    await Task.Delay(300);
                    var (statusResult, queryErr) = await PowerShellService.QueryAsync(
                        $"$s = Get-Service -Name '{escapedServiceName}' -ErrorAction SilentlyContinue; if ($s) {{ $s.Status.ToString() }} else {{ 'MISSING' }}");
                    if (!string.IsNullOrWhiteSpace(queryErr)) continue;

                    var candidate = statusResult.Trim();
                    if (string.IsNullOrWhiteSpace(candidate)) continue;
                    if (string.Equals(candidate, "MISSING", StringComparison.OrdinalIgnoreCase))
                    {
                        newStatus = string.Empty;
                        break;
                    }

                    newStatus = candidate;
                    if (!string.Equals(newStatus, previousStatus, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(action, "RestartService", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }

                if (!string.IsNullOrWhiteSpace(newStatus))
                {
                    s.Status = newStatus;
                }

                await LoadServicesAsync();

                if (string.IsNullOrWhiteSpace(newStatus))
                {
                    StatusText = $"{action} completed, but status verification timed out for {s.ServiceName}.";
                    return;
                }

                StatusText = $"Done — {s.ServiceName} is now {newStatus}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private async Task DeleteServiceAsync(ServiceEntry? s)
        {
            if (s == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                return;
            }
            if (!s.SupportsDelete)
            {
                var block = string.IsNullOrWhiteSpace(s.DeletionBlockDetail)
                    ? "This service is protected or not eligible for delete."
                    : s.DeletionBlockDetail;
                StatusText = $"Delete not supported: {s.ServiceName}";
                MessageBox.Show(
                    $"Delete is not available for '{s.ServiceName}'.\n\n{block}",
                    "Delete Service",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var impact = "This permanently removes the Windows service registration (sc delete). "
                + "The service binary on disk is not removed automatically.";
            if (!string.IsNullOrWhiteSpace(s.FilePath))
            {
                impact += "\n\nImage path:\n" + s.FilePath;
            }

            if (!DestructiveActionDialog.Confirm(
                    "Startup Manager",
                    $"Delete service \"{s.ServiceName}\"?",
                    impact,
                    defaultNo: true))
            {
                StatusText = $"Delete cancelled for {s.ServiceName}";
                return;
            }

            _isMutating = true;
            try
            {
                var escapedServiceName = EscapePs(s.ServiceName);
                StatusText = $"DeleteService: {s.ServiceName}...";
                var result = await PowerShellService.ExecuteAsync(
                    $"& {QuotedScriptPath} -Action DeleteService -ServiceName '{escapedServiceName}'");
                if (!result.Success)
                {
                    var errorText = FormatExecError(result);
                    var (category, message) = ClassifyServiceFailure(errorText);
                    StatusText = $"Delete failed ({category}): {message}";
                    MessageBox.Show(
                        $"Delete failed for '{s.ServiceName}'.\n\nReason: {message}",
                        "Delete Service Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                await LoadServicesAsync();
                StatusText = $"Deleted service: {s.ServiceName}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private async Task SetStartTypeAsync(ServiceEntry? s)
        {
            if (s == null) return;
            if (_isMutating)
            {
                StatusText = "Another action is already in progress.";
                await LoadServicesAsync();
                return;
            }

            _isMutating = true;
            try
            {
                var escapedServiceName = EscapePs(s.ServiceName);

                var result = await PowerShellService.ExecuteAsync(
                    $"& {QuotedScriptPath} -Action SetStartType -ServiceName '{escapedServiceName}' -StartType '{EscapePs(s.StartupType)}'");
                if (!result.Success)
                {
                    var errorText = FormatExecError(result);
                    var (category, message) = ClassifyServiceFailure(errorText);
                    await LoadServicesAsync();
                    if (category == "AlreadyInDesiredState")
                    {
                        StatusText = $"No change needed: {message}";
                        return;
                    }

                    StatusText = $"Set start type failed ({category}): {message}";
                    MessageBox.Show(
                        $"Set Type failed for '{s.ServiceName}'.\n\nReason: {message}",
                        "Set Start Type Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var (newType, queryErr) = await PowerShellService.QueryAsync(
                    $"$s = Get-Service -Name '{escapedServiceName}' -ErrorAction SilentlyContinue; if ($s) {{ $s.StartType.ToString() }}");
                if (!string.IsNullOrWhiteSpace(queryErr) || string.IsNullOrWhiteSpace(newType))
                {
                    await LoadServicesAsync();
                    StatusText = $"Start type set command completed, but verification failed for {s.ServiceName}";
                    return;
                }

                s.StartupType = NormalizeServiceStartupType(newType.Trim());
                await LoadServicesAsync();
                StatusText = $"Start type set: {s.ServiceName} → {s.StartupType}";
            }
            finally
            {
                _isMutating = false;
            }
        }

        private static (string Category, string Message) ClassifyServiceFailure(string rawError)
        {
            var text = rawError ?? string.Empty;

            if (text.IndexOf("ACCESS_DENIED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("access is denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("cannot be configured", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("cannot open", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ("AccessDenied", "Windows denied this change in the current context. Run CDE elevated (high integrity) and retry.");
            }

            if (text.IndexOf("SERVICE_NOT_FOUND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("cannot find any service", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("does not exist as an installed service", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ("ServiceNotFound", "The selected service was not found on this machine. Refresh and select a valid row.");
            }

            if (text.IndexOf("ALREADY_IN_DESIRED_STATE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("already", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ("AlreadyInDesiredState", "The service is already in the requested state.");
            }

            if (text.IndexOf("PROTECTED_OR_UNSUPPORTED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("cannot be stopped", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ("ProtectedOrUnsupported", "This service does not support that operation in the current context.");
            }

            return ("ExecutionError", text.Trim());
        }

        private static string NormalizeServiceStartupType(string startupType)
        {
            if (string.IsNullOrWhiteSpace(startupType)) return "Manual";

            if (string.Equals(startupType, "Auto", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(startupType, "Automatic", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(startupType, "AutomaticDelayedStart", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(startupType, "Boot", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(startupType, "System", StringComparison.OrdinalIgnoreCase))
            {
                return "Automatic";
            }

            if (string.Equals(startupType, "Manual", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(startupType, "Demand", StringComparison.OrdinalIgnoreCase))
            {
                return "Manual";
            }

            if (string.Equals(startupType, "Disabled", StringComparison.OrdinalIgnoreCase))
            {
                return "Disabled";
            }

            return "Manual";
        }

        private static string FormatExecError(PowerShellExecutionResult result)
        {
            if (!string.IsNullOrWhiteSpace(result.Error)) return result.Error;
            if (!string.IsNullOrWhiteSpace(result.ExceptionMessage)) return result.ExceptionMessage;
            if (!string.IsNullOrWhiteSpace(result.Output)) return result.Output;
            return "Unknown execution error";
        }

        // ─── Context-menu jump actions (no Enable/Disable/Delete) ─────────────────

        public string? TryResolveEntryFilePath(StartupEntry? entry)
            => StartupCommandPathResolver.TryResolveExistingFile(entry?.FilePath);

        public string? TryResolveServiceFilePath(ServiceEntry? service)
            => StartupCommandPathResolver.TryResolveExistingFile(service?.FilePath);

        public void OpenEntryFileLocation(StartupEntry entry)
            => OpenResolvedFileLocation(TryResolveEntryFilePath(entry), entry.FilePath);

        /// <summary>
        /// Removes a remediable dropper file linked to a startup entry (without deleting the autorun).
        /// </summary>
        public void DeleteEntryTargetFile(StartupEntry entry)
        {
            var path = TryResolveEntryFilePath(entry);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(
                    "No existing target file could be resolved for this entry.",
                    "Startup Manager",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (!StartupTargetFileCleanup.IsRemediableDropPath(path))
            {
                MessageBox.Show(
                    "This target path is under an OS or product install tree and will not be deleted automatically.\n\n"
                    + path
                    + "\n\nUse File Manager if you still need to remove it.",
                    "Startup Manager",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (!DestructiveActionDialog.Confirm(
                    "Startup Manager",
                    $"Delete target file for \"{entry.Name}\"?",
                    "This removes the linked file on disk. The startup entry itself is left alone.\n\n" + path,
                    defaultNo: true))
            {
                StatusText = "Target file delete cancelled";
                return;
            }

            if (StartupTargetFileCleanup.TryDeleteFileAndEmptyParents(path, out var detail))
                StatusText = $"{entry.Name}: {detail}";
            else
            {
                StatusText = $"{entry.Name}: target delete failed — {detail}";
                MessageBox.Show(detail, "Startup Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public void OpenServiceFileLocation(ServiceEntry service)
            => OpenResolvedFileLocation(TryResolveServiceFilePath(service), service.FilePath);

        public void CopyEntryFilePath(StartupEntry entry)
        {
            var path = TryResolveEntryFilePath(entry) ?? entry.FilePath;
            CopyTextToClipboard(path, "File path copied.");
        }

        public void CopyEntryCommandLine(StartupEntry entry)
            => CopyTextToClipboard(entry.FilePath, "Command line copied.");

        public void CopyServiceFilePath(ServiceEntry service)
        {
            var path = TryResolveServiceFilePath(service) ?? service.FilePath;
            CopyTextToClipboard(path, "File path copied.");
        }

        public void CopyServiceName(ServiceEntry service)
            => CopyTextToClipboard(service.ServiceName, "Service name copied.");

        public void CopyEntryRegistryPath(StartupEntry entry)
        {
            var path = GetBestRegistryPath(entry);
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show("This entry has no registry path.", "Startup Manager",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            CopyTextToClipboard(path, "Registry path copied.");
        }

        public void OpenEntryInRegistryEditor(StartupEntry entry)
        {
            var path = GetBestRegistryPath(entry);
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show("This entry has no registry path.", "Startup Manager",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var lastKey = ToRegeditLastKey(path);
                using (var key = Registry.CurrentUser.CreateSubKey(
                           @"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                {
                    key?.SetValue("LastKey", lastKey);
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = "regedit.exe",
                    UseShellExecute = true
                });
                StatusText = "Opened Registry Editor.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Open in Registry Editor",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public async Task ScanEntryWithCstAsync(StartupEntry entry)
        {
            await ScanStartupEntryWithCstAsync(entry, service: null);
        }

        public async Task ScanServiceWithCstAsync(ServiceEntry service)
        {
            await ScanStartupEntryWithCstAsync(entry: null, service);
        }

        private Task ScanStartupEntryWithCstAsync(StartupEntry? entry, ServiceEntry? service)
        {
            string displayName;
            string commandLine;
            IReadOnlyList<string> resolvedPaths;
            object metadataEntry;

            if (entry is not null)
            {
                displayName = entry.Name;
                commandLine = entry.FilePath ?? string.Empty;
                resolvedPaths = StartupCommandPathResolver.CollectExistingFiles(entry.FilePath);
                metadataEntry = new
                {
                    name = entry.Name,
                    commandLine,
                    resolvedPaths,
                    rowType = entry.RowType,
                    sourceGroup = entry.SourceGroup,
                    category = entry.Category,
                    registryPath = GetBestRegistryPath(entry) ?? string.Empty,
                    valueName = string.IsNullOrWhiteSpace(entry.ValueName) ? entry.Name : entry.ValueName,
                    user = entry.User,
                    publisher = entry.Publisher,
                    isSigned = entry.IsSigned,
                    riskLevel = entry.RiskLevel,
                    analysisDetail = entry.AnalysisDetail,
                    isHijackSuspicious = entry.IsHijackSuspicious,
                    deviationReason = entry.DeviationReason,
                    correlationSummary = entry.CorrelationSummary
                };
            }
            else if (service is not null)
            {
                displayName = service.DisplayName ?? service.ServiceName;
                commandLine = service.FilePath ?? string.Empty;
                resolvedPaths = StartupCommandPathResolver.CollectExistingFiles(service.FilePath);
                metadataEntry = new
                {
                    name = service.ServiceName,
                    commandLine,
                    resolvedPaths,
                    rowType = "Service",
                    sourceGroup = "Services",
                    category = "Services",
                    registryPath = string.Empty,
                    valueName = service.ServiceName,
                    user = service.User,
                    publisher = service.Publisher,
                    isSigned = service.IsSigned,
                    riskLevel = service.RiskLevel,
                    analysisDetail = service.AnalysisDetail,
                    isHijackSuspicious = service.IsSuspicious,
                    deviationReason = service.SuspicionSummary,
                    correlationSummary = string.Empty
                };
            }
            else
            {
                return Task.CompletedTask;
            }

            StatusText = $"Running CST startup-entry scan on {displayName}...";
            string? metaPath = null;
            try
            {
                var cstDir = ReportPathHelper.GetCstDataRoot();
                Directory.CreateDirectory(cstDir);
                metaPath = Path.Combine(cstDir, $"startup_entry_scan_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.json");
                var payload = new { startupEntry = metadataEntry, scanOptions = new { maxMinutes = 3 } };
                File.WriteAllText(metaPath, JsonConvert.SerializeObject(payload, Formatting.Indented));

                var script = WorkflowViewModelBase_GetScriptPath("ProcessAnalyzer.ps1");
                var owner = Application.Current?.Windows.OfType<Window>()
                    .FirstOrDefault(window => window.IsActive);
                var primaryPath = resolvedPaths.Count > 0 ? resolvedPaths[0] : commandLine;
                var parameters = $"-Action StartupEntryCstScan -StartupEntryMetadataPath \"{metaPath}\"";

                ProcessAnalyzerCstResultService.ShowLiveScan(
                    owner,
                    displayName,
                    primaryPath,
                    "Startup entry scan — File / Command line / Persistence",
                    isStartupEntryScan: true,
                    script,
                    parameters,
                    (presentation, rawOutput) =>
                    {
                        var artifactPath = CstStructuredResultsService.ResolveArtifactPathFromStepOutput(rawOutput)
                            ?? FindLatestCstArtifactPath();
                        WorkOrderService.TryRecordCstScanRun(
                            artifactPath, primaryPath, presentation.Verdict, presentation.ReportPdfPath);
                        StatusText = "CST startup-entry scan completed.";
                    },
                    onFinished: () =>
                    {
                        try
                        {
                            if (!string.IsNullOrWhiteSpace(metaPath) && File.Exists(metaPath))
                                File.Delete(metaPath);
                        }
                        catch { }
                    });
            }
            catch (Exception ex)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(metaPath) && File.Exists(metaPath))
                        File.Delete(metaPath);
                }
                catch { }
                StatusText = $"CST scan error: {ex.Message}";
                MessageBox.Show(ex.Message, "CST Scan", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            return Task.CompletedTask;
        }

        public void ShowEntryDetails(StartupEntry entry)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Name: {entry.Name}");
            sb.AppendLine($"Source: {entry.SourceGroup}");
            sb.AppendLine($"Category / type: {entry.Category} / {entry.RowType}");
            sb.AppendLine($"User: {entry.User}");
            sb.AppendLine($"Publisher: {entry.Publisher}");
            sb.AppendLine($"Signed: {entry.SignedDisplay}");
            sb.AppendLine($"Risk: {entry.RiskLevel}");
            sb.AppendLine($"Enabled: {entry.IsEnabled}");
            if (!string.IsNullOrWhiteSpace(entry.AnalysisDetail))
                sb.AppendLine($"Analysis: {entry.AnalysisDetail}");
            if (!string.IsNullOrWhiteSpace(entry.CorrelationSummary))
                sb.AppendLine($"Related: {entry.CorrelationSummary}");
            if (!string.IsNullOrWhiteSpace(entry.DeviationReason))
                sb.AppendLine($"Deviation: {entry.DeviationReason}");
            sb.AppendLine();
            sb.AppendLine("Command / path:");
            sb.AppendLine(string.IsNullOrWhiteSpace(entry.FilePath) ? "(empty)" : entry.FilePath);
            var resolved = TryResolveEntryFilePath(entry);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                sb.AppendLine();
                sb.AppendLine("Resolved target file:");
                sb.AppendLine(resolved);
                sb.AppendLine(File.Exists(resolved) ? "Target exists: Yes" : "Target exists: No");
                if (StartupTargetFileCleanup.IsRemediableDropPath(resolved))
                    sb.AppendLine("Remediation tip: After Delete, CDE can offer to remove this file if it is a leftover dropper.");
            }
            else if (!string.IsNullOrWhiteSpace(entry.FilePath))
            {
                sb.AppendLine();
                sb.AppendLine("Resolved target file: (not found on disk)");
            }

            var reg = GetBestRegistryPath(entry);
            if (!string.IsNullOrWhiteSpace(reg))
            {
                sb.AppendLine();
                sb.AppendLine("Registry:");
                sb.AppendLine(reg);
                if (!string.IsNullOrWhiteSpace(entry.ValueName))
                    sb.AppendLine($"Value name: {entry.ValueName}");
            }

            MessageBox.Show(sb.ToString(), "Startup entry details",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowServiceDetails(ServiceEntry service)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Service: {service.ServiceName}");
            sb.AppendLine($"Display name: {service.DisplayName}");
            sb.AppendLine($"Status: {service.Status}");
            sb.AppendLine($"Startup type: {service.StartupType}");
            sb.AppendLine($"Risk: {service.RiskLevel}");
            sb.AppendLine($"User: {service.User}");
            sb.AppendLine($"Signed: {service.SignedDisplay}");
            if (!string.IsNullOrWhiteSpace(service.Publisher))
                sb.AppendLine($"Publisher: {service.Publisher}");
            if (service.IsSuspicious && !string.IsNullOrWhiteSpace(service.SuspicionSummary))
                sb.AppendLine($"Suspicious: {service.SuspicionSummary}");
            if (!string.IsNullOrWhiteSpace(service.AnalysisDetail))
                sb.AppendLine($"Analysis: {service.AnalysisDetail}");
            if (!string.IsNullOrWhiteSpace(service.Description))
            {
                sb.AppendLine();
                sb.AppendLine("Description:");
                sb.AppendLine(service.Description);
            }

            sb.AppendLine();
            sb.AppendLine("Image path:");
            sb.AppendLine(service.FilePath);
            var resolved = TryResolveServiceFilePath(service);
            if (!string.IsNullOrWhiteSpace(resolved) &&
                !string.Equals(resolved, service.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine();
                sb.AppendLine("Resolved file:");
                sb.AppendLine(resolved);
            }

            MessageBox.Show(sb.ToString(), "Service details",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void OpenMalwareCleanup()
            => NavigationService.Request("MalwareCleanup");

        public void OpenProcessAnalyzer()
            => NavigationService.Request("ProcessAnalyzer");

        private async Task ScanPathWithCstAsync(string? path, string displayName)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(
                    "No accessible file path to scan for this entry.",
                    "CST Scan",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            IsLoading = true;
            StatusText = $"Running CST scan on {Path.GetFileName(path)}...";
            try
            {
                var script = WorkflowViewModelBase_GetScriptPath("ProcessAnalyzer.ps1");
                var quotedScript = PowerShellArgumentHelper.QuoteForScriptParameter(script);
                var escapedPath = path.Replace("'", "''");
                var result = await PowerShellService.ExecuteAsync(
                    $"& {quotedScript} -Action CstScan -TargetPath '{escapedPath}'");

                if (!result.Success)
                {
                    StatusText = $"CST scan failed: {FormatExecError(result)}";
                    MessageBox.Show(FormatExecError(result), "CST Scan",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                StatusText = "CST scan completed.";
                var owner = Application.Current?.Windows.OfType<Window>()
                    .FirstOrDefault(window => window.IsActive);
                if (ProcessAnalyzerCstResultService.TryBuildPresentation(
                        result.Output, path, displayName, out var presentation, out _))
                {
                    var artifactPath = CstStructuredResultsService.ResolveArtifactPathFromStepOutput(result.Output)
                        ?? FindLatestCstArtifactPath();
                    ProcessAnalyzerCstResultService.TryEnsureOperatorPdf(presentation, out _, out _);
                    WorkOrderService.TryRecordCstScanRun(
                        artifactPath, path, presentation.Verdict, presentation.ReportPdfPath);
                }

                ProcessAnalyzerCstResultService.TryShowResults(result.Output, path, displayName, owner);
            }
            catch (Exception ex)
            {
                StatusText = $"CST scan error: {ex.Message}";
                MessageBox.Show(ex.Message, "CST Scan", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                IsLoading = false;
            }
        }

        private void OpenResolvedFileLocation(string? resolvedPath, string? rawPath)
        {
            if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            {
                var hint = string.IsNullOrWhiteSpace(rawPath) ? "No path is available." : rawPath;
                MessageBox.Show(
                    $"No accessible file path for this entry.\n\n{hint}",
                    "Open file location",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{resolvedPath}\"",
                    UseShellExecute = true
                });
                StatusText = "Opened file location.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Open file location",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CopyTextToClipboard(string? text, string successStatus)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show("Nothing to copy.", "Startup Manager",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Clipboard.SetText(text);
                StatusText = successStatus;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Copy", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static string? GetBestRegistryPath(StartupEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.RegistryPath))
                return entry.RegistryPath.Trim();
            if (!string.IsNullOrWhiteSpace(entry.RegistryKey))
                return entry.RegistryKey.Trim();
            if (!string.IsNullOrWhiteSpace(entry.Source)
                && (entry.Source.StartsWith("HK", StringComparison.OrdinalIgnoreCase)
                    || entry.Source.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase)))
                return entry.Source.Trim();
            return null;
        }

        private static string ToRegeditLastKey(string registryPath)
        {
            var path = registryPath.Trim().TrimStart('\\');
            path = path
                .Replace("HKCU\\", "HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase)
                .Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase)
                .Replace("HKU\\", "HKEY_USERS\\", StringComparison.OrdinalIgnoreCase)
                .Replace("HKCR\\", "HKEY_CLASSES_ROOT\\", StringComparison.OrdinalIgnoreCase);

            if (!path.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith("Computer\\", StringComparison.OrdinalIgnoreCase))
            {
                // Leave as-is; Regedit LastKey still often works with HK* forms on modern Windows.
            }

            if (!path.StartsWith("Computer\\", StringComparison.OrdinalIgnoreCase))
                path = "Computer\\" + path;

            return path;
        }

        private static string? FindLatestCstArtifactPath()
        {
            var cstDir = ReportPathHelper.GetCstDataRoot();
            if (!Directory.Exists(cstDir))
                return null;

            return Directory.GetFiles(cstDir, "CST_Result_*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        private static string WorkflowViewModelBase_GetScriptPath(string name) =>
            WorkflowViewModelBase.GetScriptPath(name);

        // ─── Built-in Assistant Context ──────────────────────────────────────────

        public string ToolId => "StartupManager";
        public string ToolDisplayName => "Startup Manager";

        public IReadOnlyList<string> QuickPrompts { get; } = new[]
        {
            "Are checked items safe to disable?",
            "Explain checked items",
            "How does Startup Manager work?",
            "What does Suspicious mean?"
        };

        public event EventHandler? ContextChanged;

        public void NotifyAssistantContextChanged() => ContextChanged?.Invoke(this, EventArgs.Empty);

        public IReadOnlyList<AssistantContextItem> GetCheckedItems()
        {
            var items = new List<AssistantContextItem>();

            foreach (var entry in FilteredEntries.Where(e => e.IsAssistantSelected))
            {
                items.Add(ToStartupContextItem(entry));
            }

            foreach (var svc in FilteredServices.Where(s => s.IsAssistantSelected))
            {
                items.Add(ToServiceContextItem(svc));
            }

            return items;
        }

        public bool CanClearCheckedItems => true;

        public void ClearCheckedItems()
        {
            foreach (var entry in FilteredEntries.Where(e => e.IsAssistantSelected))
                entry.IsAssistantSelected = false;
            foreach (var svc in FilteredServices.Where(s => s.IsAssistantSelected))
                svc.IsAssistantSelected = false;
            NotifyAssistantContextChanged();
        }

        public IReadOnlyList<AssistantContextItem> GetAllItems()
        {
            if (ActiveTab == TabServices)
                return FilteredServices.Select(ToServiceContextItem).ToList();

            return FilteredEntries.Select(ToStartupContextItem).ToList();
        }

        private AssistantContextItem ToStartupContextItem(StartupEntry entry) => new()
        {
            ToolId = ToolId,
            ItemType = nameof(StartupEntry),
            Title = entry.Name,
            Subtitle = entry.FilePath,
            SourceObject = entry,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Publisher"] = entry.Publisher,
                ["Signed"] = entry.SignedDisplay,
                ["Source"] = entry.SourceGroup,
                ["Risk"] = entry.RiskLevel
            }
        };

        private AssistantContextItem ToServiceContextItem(ServiceEntry svc) => new()
        {
            ToolId = ToolId,
            ItemType = nameof(ServiceEntry),
            Title = string.IsNullOrWhiteSpace(svc.DisplayName) ? svc.ServiceName : svc.DisplayName,
            Subtitle = svc.FilePath,
            SourceObject = svc,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ServiceName"] = svc.ServiceName,
                ["StartupType"] = svc.StartupType,
                ["Signed"] = svc.SignedDisplay,
                ["Risk"] = svc.RiskLevel
            }
        };

        public IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantContextItem>();

            var matches = new List<AssistantContextItem>();

            foreach (var entry in StartupEntries)
            {
                if ((!string.IsNullOrWhiteSpace(entry.Name) && query.Contains(entry.Name, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(entry.ValueName) && query.Contains(entry.ValueName, StringComparison.OrdinalIgnoreCase)))
                {
                    matches.Add(ToStartupContextItem(entry));
                }
            }

            foreach (var svc in Services)
            {
                if ((!string.IsNullOrWhiteSpace(svc.ServiceName) && query.Contains(svc.ServiceName, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(svc.DisplayName) && query.Contains(svc.DisplayName, StringComparison.OrdinalIgnoreCase)))
                {
                    matches.Add(ToServiceContextItem(svc));
                }
            }

            return matches;
        }
    }

    // ─── Temp File Cleaner ───────────────────────────────────────────────────────

    public class TempFileCleanerViewModel : WorkflowViewModelBase
    {
        public ObservableCollection<TempFolderNode> Folders { get; } = new();
        public ObservableCollection<DriveSelectionItem> AvailableDrives { get; } = new();
        public ObservableCollection<TempCleanerLiveFindingGroupViewModel> LiveFindingGroups { get; } = new();

        private readonly HashSet<string> _lastScannedPaths = new(StringComparer.OrdinalIgnoreCase);
        private string _scanStatusText = "Ready \u2014 click Scan to inspect temporary locations.";
        private string _footerSummaryText = "Select one or more locations after scanning, then click Clean Selected.";
        private bool _isScanning;

        private static string ScriptPath => GetScriptPath("TempFileCleaner.ps1");

        public string ScanStatusText
        {
            get => _scanStatusText;
            set { _scanStatusText = value; OnPropertyChanged(); }
        }

        public string FooterSummaryText
        {
            get => _footerSummaryText;
            set { _footerSummaryText = value; OnPropertyChanged(); }
        }

        public bool IsScanning
        {
            get => _isScanning;
            set
            {
                if (_isScanning == value) return;
                _isScanning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanOperate));
            }
        }

        public bool CanOperate => !IsRunning && !IsScanning;

        public ICommand ScanCommand  => new RelayCommand(async () => await ScanAsync());
        public ICommand CleanCommand => new RelayCommand(async () => await CleanAsync());

        public TempFileCleanerViewModel()
        {
            PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IsRunning))
                    OnPropertyChanged(nameof(CanOperate));
            };
            InitializeDrives();
        }

        internal static string BuildCleanArguments(string pathsFile, string whitelistFile)
            => $"-Action Clean -PathsFile {PowerShellArgumentHelper.QuotePathParameterForProcess(pathsFile)} -WhitelistFile {PowerShellArgumentHelper.QuotePathParameterForProcess(whitelistFile)}";

        internal static string GetControlFileDirectory()
        {
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrWhiteSpace(localAppData))
                {
                    var dir = Path.Combine(localAppData, "CoreDiagnosticEngine", "TempCleanerState");
                    Directory.CreateDirectory(dir);
                    return dir;
                }
            }
            catch
            {
                // Fall back to internal runtime data directory when LocalApplicationData is unavailable.
            }

            try
            {
                var internalDir = Path.Combine(ReportPathHelper.GetInternalDataRoot(), "tempcleaner");
                Directory.CreateDirectory(internalDir);
                return internalDir;
            }
            catch
            {
                return Path.GetTempPath();
            }
        }

        private void InitializeDrives()
        {
            AvailableDrives.Clear();

            var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
            var systemRootTrimmed = systemRoot.TrimEnd('\\');

            foreach (var drive in DriveInfo.GetDrives()
                         .Where(d => d.IsReady && d.DriveType != DriveType.CDRom)
                         .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                var root = drive.RootDirectory.FullName;
                var rootTrimmed = root.TrimEnd('\\');
                var freeText = string.Empty;
                try
                {
                    freeText = $" ({SizeDisplayFormatter.FormatBytes(drive.AvailableFreeSpace)} free)";
                }
                catch
                {
                }

                AvailableDrives.Add(new DriveSelectionItem
                {
                    RootPath = root,
                    DisplayName = $"{rootTrimmed}{freeText}",
                    IsSelected = !PowerShellService.IsWinPeEnvironment()
                        && string.Equals(rootTrimmed, systemRootTrimmed, StringComparison.OrdinalIgnoreCase)
                });
            }
        }

        private List<string> GetSelectedDriveRoots()
        {
            return AvailableDrives
                .Where(d => d.IsSelected)
                .Select(d => d.RootPath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public Task ScanAsync() => ScanInternalAsync(preserveWorkflowWindowState: false);

        private async Task ScanInternalAsync(bool preserveWorkflowWindowState)
        {
            if (IsRunning || IsScanning)
                return;

            if (PowerShellService.IsWinPeEnvironment())
            {
                ScanStatusText = "Not applicable in WinPE (live Windows temp cleanup only).";
                return;
            }

            var selectedDrives = GetSelectedDriveRoots();
            if (selectedDrives.Count == 0)
            {
                ScanStatusText = "Select at least one drive to scan.";
                return;
            }

            IsScanning = true;
            ScanStatusText = "Scanning...";
            if (!preserveWorkflowWindowState)
                LogText = string.Empty;
            Folders.Clear();
            _lastScannedPaths.Clear();

            var drivesFile = Path.Combine(GetControlFileDirectory(), $"cde_tempcleaner_drives_{Guid.NewGuid():N}.json");

            try
            {
                File.WriteAllText(drivesFile, JsonConvert.SerializeObject(selectedDrives));
                var (json, psErr) = await PowerShellService.QueryAsync($"& '{ScriptPath.Replace("'", "''")}' -Action Scan -DrivesFile '{drivesFile.Replace("'", "''")}'");
                if (!string.IsNullOrEmpty(psErr)) { ScanStatusText = $"PS Error: {psErr}"; return; }
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var flat = JsonConvert.DeserializeObject<TempFolder[]>(
                        json.TrimStart().StartsWith("[") ? json : $"[{json}]");
                    if (flat != null)
                    {
                        foreach (var row in flat)
                        {
                            if (!string.IsNullOrWhiteSpace(row.Path))
                            {
                                try
                                {
                                    _lastScannedPaths.Add(Path.GetFullPath(row.Path).TrimEnd('\\'));
                                }
                                catch
                                {
                                    _lastScannedPaths.Add(row.Path.TrimEnd('\\'));
                                }
                            }
                        }

                        // Group results by profile/user first, then category-like leaf rows.
                        var grouped = flat
                            .GroupBy(f => string.IsNullOrWhiteSpace(f.ProfileGroup)
                                ? (string.IsNullOrWhiteSpace(f.UserAccount) ? "Other Directories" : f.UserAccount)
                                : f.ProfileGroup)
                            .OrderByDescending(g => g.Sum(x => x.Bytes));

                        foreach (var group in grouped)
                        {
                            var parent = new TempFolderNode
                            {
                                DisplayName = group.Key,
                                Category    = "ProfileGroup",
                                IsParent    = true,
                                FileCount   = group.Sum(x => x.FileCount),
                                Bytes       = group.Sum(x => x.Bytes)
                            };

                            foreach (var f in group.OrderByDescending(x => x.Bytes))
                            {
                                var driveTag = string.IsNullOrWhiteSpace(f.DriveLetter) ? string.Empty : $" ({f.DriveLetter})";
                                var child = new TempFolderNode
                                {
                                    DisplayName  = $"{f.Category}{driveTag}",
                                    Path         = f.Path,
                                    Category     = f.Category,
                                    UserAccount  = f.UserAccount,
                                    DriveLetter  = f.DriveLetter,
                                    DiscoverySource = f.DiscoverySource,
                                    IsProtected  = f.IsProtected,
                                    ProtectionReason = f.ProtectionReason,
                                    FileCount    = f.FileCount,
                                    Bytes        = f.Bytes,
                                    IsParent     = false,
                                    IsSelected   = false
                                };
                                child.PropertyChanged += (_, ev) =>
                                {
                                    if (ev.PropertyName == nameof(TempFolderNode.IsSelected))
                                        NotifyAssistantContextChanged();
                                };
                                parent.Children.Add(child);
                            }

                            parent.SetInitialSelected(false);
                            Folders.Add(parent);
                        }
                    }
                }
                var allLeaves  = Folders.SelectMany(p => p.Children).ToList();
                var totalBytes = allLeaves.Sum(f => f.Bytes);
                ScanStatusText = $"{allLeaves.Count} locations found  |  {SizeDisplayFormatter.FormatBytes(totalBytes)} total";
                NotifyAssistantContextChanged();
            }
            catch (Exception ex) { ScanStatusText = $"Error: {ex.Message}"; }
            finally
            {
                try { if (File.Exists(drivesFile)) File.Delete(drivesFile); } catch { }
                IsScanning = false;
            }
        }

        private async Task CleanAsync()
        {
            if (IsRunning || IsScanning)
                return;

            if (_lastScannedPaths.Count == 0)
            {
                ScanStatusText = "Run a scan before cleaning.";
                return;
            }

            var selectedNodes = Folders
                .SelectMany(p => p.Children.Where(c => c.IsSelected && !c.IsProtected))
                .ToList();
            var selected = selectedNodes
                .Select(c => c.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (selected.Count == 0)
            {
                ScanStatusText = "No cleanable locations selected (protected paths are skipped).";
                return;
            }

            var totalBytes = selectedNodes.Sum(c => c.Bytes);
            if (!DestructiveActionDialog.Confirm(
                    "Temp File Cleaner",
                    $"Clean {selected.Count} selected location(s) (~{SizeDisplayFormatter.FormatBytes(totalBytes)})?",
                    "Files in the selected folders will be permanently deleted. Protected paths are skipped by the script.",
                    defaultNo: true))
            {
                ScanStatusText = "Clean cancelled";
                return;
            }

            // Store control files outside %TEMP% so User Temp scans/cleans do not interfere with them.
            var controlDir = GetControlFileDirectory();
            var tempFile = Path.Combine(
                controlDir,
                $"cde_tempcleaner_{Guid.NewGuid():N}.json");
            var whitelistFile = Path.Combine(
                controlDir,
                $"cde_tempcleaner_whitelist_{Guid.NewGuid():N}.json");

            try
            {
                File.WriteAllText(tempFile, JsonConvert.SerializeObject(selected));
                File.WriteAllText(whitelistFile, JsonConvert.SerializeObject(_lastScannedPaths.ToList()));

                await RunWorkflowAsync(
                    ScriptPath,
                    BuildCleanArguments(tempFile, whitelistFile),
                    "Temporary File Cleanup",
                    "Remove the selected temporary locations and review the cleanup results in a dedicated execution window.");

                LoadCleanupStructuredResults();
            }
            catch (Exception ex)
            {
                ScanStatusText = $"Clean error: {ex.Message}";
                FooterSummaryText = $"Last cleanup error: {ex.Message}";
                return;
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                try { if (File.Exists(whitelistFile)) File.Delete(whitelistFile); } catch { }
            }

            // Re-scan after clean without overwriting the open WorkflowExecutionWindow's status or log stream.
            if (GetSelectedDriveRoots().Count > 0)
            {
                await ScanInternalAsync(preserveWorkflowWindowState: true);
            }
            else
            {
                Folders.Clear();
                _lastScannedPaths.Clear();
                ScanStatusText = "Clean complete. Select a drive to scan again.";
            }
        }

        private void LoadCleanupStructuredResults()
        {
            LiveFindingGroups.Clear();
            string? cleanStepOutput = null;

            if (!string.IsNullOrWhiteSpace(ReportJsonPath) && File.Exists(ReportJsonPath))
            {
                try
                {
                    var json = File.ReadAllText(ReportJsonPath);
                    var report = System.Text.Json.JsonSerializer.Deserialize<WorkflowExecutionReport>(json, new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    cleanStepOutput = report?.Steps
                        ?.FirstOrDefault(step => string.Equals(step.Name, "TempFileClean", StringComparison.OrdinalIgnoreCase))
                        ?.Output;

                    var steps = report?.Steps
                        ?.Where(step => string.Equals(step.Name, "Folder Cleanup", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (steps != null && steps.Any())
                    {
                        var group = new TempCleanerLiveFindingGroupViewModel("Folder Cleanup Results");
                        foreach (var step in steps)
                        {
                            var severity = string.Equals(step.Status, "Pass", StringComparison.OrdinalIgnoreCase)
                                ? "Cleaned"
                                : "Skipped";

                            var location = string.IsNullOrWhiteSpace(step.Detail) ? "(No folder path reported)" : step.Detail;
                            var name = Path.GetFileName(location.TrimEnd('\\'));
                            if (string.IsNullOrWhiteSpace(name))
                            {
                                name = location;
                            }

                            group.AddFinding(new TempCleanerLiveFindingItemViewModel
                            {
                                Name = name,
                                Type = "Folder",
                                Severity = severity,
                                Location = location,
                                Evidence = string.IsNullOrWhiteSpace(step.Output) ? "No cleanup detail provided." : step.Output,
                                Detector = "TempFileCleaner",
                                SeverityBrush = string.Equals(step.Status, "Pass", StringComparison.OrdinalIgnoreCase)
                                    ? new SolidColorBrush(Color.FromRgb(0x0D, 0x7A, 0x3E))
                                    : new SolidColorBrush(Color.FromRgb(0x92, 0x68, 0x00))
                            });
                        }

                        LiveFindingGroups.Add(group);
                    }
                }
                catch
                {
                    // Leave structured findings empty if parsing fails; fallback text remains in execution window.
                }
            }

            var summaryFallback = !string.IsNullOrWhiteSpace(ResultSummary) ? ResultSummary : "Cleanup finished.";
            FooterSummaryText = $"Last cleanup: {(!string.IsNullOrWhiteSpace(cleanStepOutput) ? cleanStepOutput : summaryFallback)}";
        }

        // ─── Assistant Context ────────────────────────────────────────────────────

        public override string ToolId => "TempFileCleaner";

        public override string ToolDisplayName => "Temp File Cleaner";

        public override IReadOnlyList<string> QuickPrompts => new[]
        {
            "Are checked temp locations safe to clear?",
            "Will cleaning delete personal files or logins?",
            "Is it safe to clear Windows Update Cache?",
            "What does Protected mean on a folder?"
        };

        public override IReadOnlyList<AssistantContextItem> GetCheckedItems()
            => Folders
                .SelectMany(p => p.Children.Where(c => c.IsSelected))
                .Select(ToAssistantItem)
                .ToList();

        public override bool CanClearCheckedItems => true;

        public override void ClearCheckedItems()
        {
            foreach (var child in Folders.SelectMany(p => p.Children.Where(c => c.IsSelected)))
                child.IsSelected = false;
            NotifyAssistantContextChanged();
        }

        public override IReadOnlyList<AssistantContextItem> GetAllItems()
            => Folders
                .SelectMany(p => p.Children)
                .Select(ToAssistantItem)
                .ToList();

        public override IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantContextItem>();

            var needle = query.Trim();
            var leaves = Folders.SelectMany(p => p.Children).ToList();

            var direct = leaves
                .Where(c => (!string.IsNullOrWhiteSpace(c.DisplayName) &&
                             (c.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                              needle.Contains(c.DisplayName, StringComparison.OrdinalIgnoreCase)))
                         || (!string.IsNullOrWhiteSpace(c.Category) &&
                             (c.Category.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                              needle.Contains(c.Category, StringComparison.OrdinalIgnoreCase)))
                         || (!string.IsNullOrWhiteSpace(c.Path) &&
                             c.Path.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                .Select(ToAssistantItem)
                .ToList();

            if (direct.Count > 0)
                return direct;

            if (needle.Contains("personal", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("cookie", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("bookmark", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("lose", StringComparison.OrdinalIgnoreCase))
            {
                return new[]
                {
                    new AssistantContextItem
                    {
                        ToolId = "TempFileCleaner",
                        ItemType = "TempLocation",
                        Title = "Personal Files & Saved Logins Safety",
                        Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Key"] = "DataLossGuide"
                        }
                    }
                };
            }

            if (needle.Contains("windows update", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("softwaredistribution", StringComparison.OrdinalIgnoreCase))
            {
                return new[]
                {
                    new AssistantContextItem
                    {
                        ToolId = "TempFileCleaner",
                        ItemType = "TempLocation",
                        Title = "Windows Update Cache",
                        Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Key"] = "WindowsUpdateCache",
                            ["Category"] = "Windows Update Cache"
                        }
                    }
                };
            }

            if (needle.Contains("protected", StringComparison.OrdinalIgnoreCase))
            {
                return new[]
                {
                    new AssistantContextItem
                    {
                        ToolId = "TempFileCleaner",
                        ItemType = "TempLocation",
                        Title = "Protected Temp Locations",
                        Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Key"] = "ProtectedGuide"
                        }
                    }
                };
            }

            if ((needle.Contains("checked", StringComparison.OrdinalIgnoreCase) ||
                 needle.Contains("selected", StringComparison.OrdinalIgnoreCase)) &&
                !leaves.Any(c => c.IsSelected))
            {
                return new[]
                {
                    new AssistantContextItem
                    {
                        ToolId = "TempFileCleaner",
                        ItemType = "TempLocation",
                        Title = "No Locations Checked",
                        Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Key"] = "NoSelectionGuide",
                            ["TotalScanned"] = leaves.Count.ToString()
                        }
                    }
                };
            }

            return Array.Empty<AssistantContextItem>();
        }

        private static AssistantContextItem ToAssistantItem(TempFolderNode node) => new()
        {
            ToolId = "TempFileCleaner",
            ItemType = "TempLocation",
            Title = node.DisplayName,
            Subtitle = $"{node.Category} · {SizeDisplayFormatter.FormatBytes(node.Bytes)}",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Category"] = node.Category,
                ["Path"] = node.Path,
                ["UserAccount"] = node.UserAccount,
                ["FileCount"] = node.FileCount.ToString(),
                ["Size"] = SizeDisplayFormatter.FormatBytes(node.Bytes),
                ["IsProtected"] = node.IsProtected ? "Yes" : "No",
                ["ProtectionReason"] = node.ProtectionReason
            },
            SourceObject = node
        };
    }

    public sealed class TempCleanerLiveFindingGroupViewModel : INotifyPropertyChanged
    {
        private int _count;

        public TempCleanerLiveFindingGroupViewModel(string type)
        {
            Type = type;
            StatusBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        }

        public string Type { get; }
        public string Title => $"{Type} ({Count})";
        public int Count
        {
            get => _count;
            private set
            {
                if (_count == value) return;
                _count = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Title));
            }
        }

        public Brush StatusBrush { get; }
        public ObservableCollection<TempCleanerLiveFindingItemViewModel> Findings { get; } = new();

        public void AddFinding(TempCleanerLiveFindingItemViewModel finding)
        {
            Findings.Add(finding);
            Count = Findings.Count;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class TempCleanerLiveFindingItemViewModel
    {
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Severity { get; init; } = string.Empty;
        public string Location { get; init; } = string.Empty;
        public string Evidence { get; init; } = string.Empty;
        public string Detector { get; init; } = string.Empty;
        public Brush SeverityBrush { get; init; } = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
    }

    // ─── Uninstall Manager ───────────────────────────────────────────────────────

    public class UninstallManagerViewModel : INotifyPropertyChanged, IAssistantContextProvider
    {
        private static readonly ToolItemAdvisor SharedAdvisor = new();

        private bool _isLoading;
        private bool _isMutating;
        private string _statusText = "Ready";
        private string _filterText = string.Empty;
        private InstalledProgram? _selectedProgram;
        private AssistantResponseCard? _selectedProgramEvaluation;

        public ObservableCollection<InstalledProgram> Programs { get; } = new();
        public ObservableCollection<InstalledProgram> FilteredPrograms { get; } = new();

        public bool IsLoading
        {
            get => _isLoading;
            set { _isLoading = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsIdle)); }
        }
        public bool IsIdle => !_isLoading;

        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public string FilterText
        {
            get => _filterText;
            set { _filterText = value; OnPropertyChanged(); ApplyFilter(); }
        }

        public InstalledProgram? SelectedProgram
        {
            get => _selectedProgram;
            set
            {
                if (ReferenceEquals(_selectedProgram, value)) return;
                _selectedProgram = value;
                _selectedProgramEvaluation = value != null
                    ? SharedAdvisor.EvaluateInstalledProgram(ToAssistantContextItem(value))
                    : null;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedProgram));
                OnPropertyChanged(nameof(SelectedProgramVerdictLabel));
                OnPropertyChanged(nameof(SelectedProgramVerdictKey));
                OnPropertyChanged(nameof(SelectedProgramSummary));
                OnPropertyChanged(nameof(SelectedProgramRecommendation));
                OnPropertyChanged(nameof(SelectedProgramMetaLine));
                OnPropertyChanged(nameof(SelectedProgramInstallInfo));
                OnPropertyChanged(nameof(HasSelectedProgramInstallInfo));
            }
        }

        public bool HasSelectedProgram => _selectedProgram != null;

        public string SelectedProgramVerdictLabel =>
            _selectedProgramEvaluation?.HasVerdict == true
                ? _selectedProgramEvaluation.VerdictLabel
                : string.Empty;

        public string SelectedProgramVerdictKey =>
            _selectedProgramEvaluation?.Verdict.ToString() ?? nameof(AssistantVerdict.None);

        public string SelectedProgramSummary =>
            _selectedProgramEvaluation?.Summary ?? string.Empty;

        public string SelectedProgramRecommendation =>
            _selectedProgramEvaluation?.Recommendation ?? string.Empty;

        public string SelectedProgramMetaLine
        {
            get
            {
                if (_selectedProgram == null) return string.Empty;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(_selectedProgram.Publisher))
                    parts.Add(_selectedProgram.Publisher);
                if (!string.IsNullOrWhiteSpace(_selectedProgram.Version))
                    parts.Add($"v{_selectedProgram.Version}");
                if (!string.IsNullOrWhiteSpace(_selectedProgram.Arch))
                    parts.Add(_selectedProgram.Arch);
                if (!string.IsNullOrWhiteSpace(_selectedProgram.SizeDisplay))
                    parts.Add(_selectedProgram.SizeDisplay);
                return string.Join(" · ", parts);
            }
        }

        public string SelectedProgramInstallInfo
        {
            get
            {
                if (_selectedProgram == null) return string.Empty;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(_selectedProgram.InstallLocation))
                    parts.Add($"Install Path: {_selectedProgram.InstallLocation}");
                if (_selectedProgram.HasUninstaller)
                {
                    var method = string.IsNullOrWhiteSpace(_selectedProgram.UninstallMethod)
                        ? "Registered uninstaller"
                        : _selectedProgram.UninstallMethod;
                    parts.Add($"Uninstaller: {method}");
                }
                else
                {
                    parts.Add("No uninstaller registered (parent suite or orphaned ARP entry)");
                }
                return string.Join("  |  ", parts);
            }
        }

        public bool HasSelectedProgramInstallInfo => !string.IsNullOrWhiteSpace(SelectedProgramInstallInfo);

        private static string ScriptPath => WorkflowViewModelBase.GetScriptPath("UninstallManager.ps1");
        private static string QuotedScriptPath => PowerShellArgumentHelper.QuoteForScriptParameter(ScriptPath);

        public ICommand RefreshCommand      => new RelayCommand(async () => await LoadAsync());
        public ICommand UninstallCommand    => new RelayCommand<InstalledProgram>(async p => await UninstallAsync(p));
        public ICommand ForceRemoveCommand  => new RelayCommand<InstalledProgram>(async p => await ForceRemoveAsync(p));

        public async Task LoadAsync()
        {
            if (PowerShellService.IsWinPeEnvironment())
            {
                StatusText = "Not applicable in WinPE (live Windows installed programs only).";
                IsLoading = false;
                return;
            }

            IsLoading = true;
            StatusText = "Loading installed programs...";
            try
            {
                var (json, psErr) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} -Action List");
                if (!string.IsNullOrEmpty(psErr)) { StatusText = $"PS Error: {psErr}"; IsLoading = false; return; }
                var progs = string.IsNullOrWhiteSpace(json) ? null
                    : JsonConvert.DeserializeObject<InstalledProgram[]>(
                        json.TrimStart().StartsWith("[") ? json : $"[{json}]");
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    Programs.Clear();
                    if (progs != null)
                        foreach (var p in progs) Programs.Add(p);
                    ApplyFilter();
                    StatusText = $"{Programs.Count} programs installed";
                });
            }
            catch (Exception ex) { StatusText = $"Error: {ex.Message}"; }
            finally { IsLoading = false; }
        }

        private async Task UninstallAsync(InstalledProgram? p)
        {
            if (p == null) return;
            if (_isMutating)
            {
                StatusText = "Another uninstall/removal is already in progress.";
                return;
            }

            if (!p.HasUninstaller)
            {
                StatusText = $"No uninstaller registered for {p.Name}. Use Force Remove for orphaned/mask entries.";
                return;
            }

            var methodHint = string.IsNullOrWhiteSpace(p.UninstallMethod)
                ? "vendor uninstaller"
                : p.UninstallMethod;
            if (!DestructiveActionDialog.Confirm(
                    "Uninstall Manager",
                    $"Uninstall \"{p.Name}\"?",
                    "Runs the preferred uninstall command (QuietUninstallString when available, otherwise quiet MSI, otherwise UninstallString).\n\nMethod: "
                    + methodHint
                    + "\n\nAfter it finishes, CDE will check for leftover ARP keys and folders.",
                    defaultNo: false))
            {
                StatusText = "Uninstall cancelled";
                return;
            }

            _isMutating = true;
            IsLoading = true;
            try
            {
                var steps = new[]
                {
                    "Run vendor uninstaller",
                    "Wait for background cleanup",
                    "Check for leftover files & registry entries",
                    "Remove leftover folders",
                    "Refresh installed programs list"
                };

                var finalStatus = $"Uninstaller finished: {p.Name}";
                var progressDialog = new UninstallProgressDialog(
                    p.Name,
                    methodHint,
                    steps,
                    async dialog =>
                    {
                        var afterFailedUninstall = false;

                        // Step 0: Run vendor uninstaller
                        dialog.SetStepRunning(0, $"Launching {methodHint}...");
                        StatusText = $"Uninstalling {p.Name} ({methodHint})...";
                        var uninstallArgs = BuildUninstallArgs(p, "Uninstall", preferQuiet: true, removeInstallFolder: false);
                        var result = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {uninstallArgs}");
                        var action = TryParseUninstallActionResult(result.Output);

                        if (!result.Success || (action != null && (!action.Success || action.ExitCode != 0)))
                        {
                            afterFailedUninstall = true;
                            if (action != null)
                            {
                                finalStatus = !string.IsNullOrWhiteSpace(action.Message)
                                    ? action.Message
                                    : $"Uninstall failed or was cancelled for {p.Name} (exit code {action.ExitCode})";
                            }
                            else
                            {
                                finalStatus = $"Uninstall failed: {FormatExecError(result)}";
                            }
                            dialog.SetStepFailed(0, finalStatus);
                            dialog.SetStepSkipped(1, "Skipped because uninstaller did not complete cleanly");
                        }
                        else
                        {
                            finalStatus = action?.Message ?? $"Uninstaller finished: {p.Name}";
                            dialog.SetStepCompleted(0, finalStatus);

                            // Step 1: Wait for ARP key removal (handles stub/child uninstallers)
                            dialog.SetStepRunning(1, "Waiting for background cleanup to remove ARP entry...");
                            var waitArgs = $"-Action WaitArpRemoval -UninstallKey '{EscapePs(p.UninstallKey)}' -TimeoutSeconds 12";
                            var (waitJson, _) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} {waitArgs}");
                            var waitObj = ExtractJsonObject(waitJson ?? string.Empty);
                            var arpRemoved = true;
                            var waitedMs = 0;
                            if (!string.IsNullOrWhiteSpace(waitObj))
                            {
                                try
                                {
                                    var parsedWait = Newtonsoft.Json.Linq.JObject.Parse(waitObj);
                                    arpRemoved = parsedWait.Value<bool?>("ArpKeyRemoved") ?? true;
                                    waitedMs = parsedWait.Value<int?>("WaitedMs") ?? 0;
                                }
                                catch { }
                            }

                            if (arpRemoved)
                            {
                                var waitDetail = waitedMs > 0
                                    ? $"ARP registry entry removed ({waitedMs / 1000.0:0.1}s settle)"
                                    : "ARP registry entry already removed";
                                dialog.SetStepCompleted(1, waitDetail);
                            }
                            else
                            {
                                dialog.SetStepWarning(1, "ARP key still present after 12s settle window");
                            }
                        }

                        // Step 2: Inspect leftovers
                        dialog.SetStepRunning(2, "Scanning ARP key and safe program folders...");
                        var inspectArgs =
                            $"-Action InspectLeftovers -UninstallKey '{EscapePs(p.UninstallKey)}' "
                            + $"-InstallLocation '{EscapePs(p.InstallLocation)}' "
                            + $"-DisplayName '{EscapePs(p.Name)}' "
                            + $"-Publisher '{EscapePs(p.Publisher)}'";
                        var (json, err) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} {inspectArgs}");
                        var report = (!string.IsNullOrEmpty(err) && string.IsNullOrWhiteSpace(json))
                            ? null
                            : TryParseLeftoverReport(json);

                        if (report == null)
                        {
                            dialog.SetStepWarning(2, string.IsNullOrEmpty(err) ? "Leftover check returned no data" : $"Leftover check failed: {err}");
                            dialog.SetStepSkipped(3, "No leftover folders to remove");
                        }
                        else
                        {
                            var folders = (report.LeftoverFolders ?? new List<UninstallLeftoverFolder>())
                                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Path) && f.Safe)
                                .Where(f => Directory.Exists(f.Path))
                                .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                                .Select(g => g.First())
                                .ToList();

                            if (!report.ArpKeyStillPresent && folders.Count == 0)
                            {
                                dialog.SetStepCompleted(2, "No ARP key or leftover folders detected");
                                dialog.SetStepSkipped(3, "No leftover folders to remove");
                                finalStatus = afterFailedUninstall
                                    ? $"{finalStatus} No ARP key or leftover folders found."
                                    : $"Clean uninstall verified for {p.Name} (no ARP key / leftover folders detected).";
                            }
                            else if (folders.Count == 0)
                            {
                                if (afterFailedUninstall)
                                {
                                    dialog.SetStepWarning(2, "ARP uninstall key is still present; no safe leftover folders matched");
                                    dialog.SetStepSkipped(3, "No leftover folders to remove");
                                }
                                else
                                {
                                    dialog.SetStepWarning(2, "ARP key still present — background cleanup may still be finishing");
                                    dialog.SetStepSkipped(3, "No leftover folders to remove");
                                    finalStatus = $"Uninstaller finished for {p.Name}. If the entry still appears after refresh, click Refresh or use Force Remove.";
                                }
                            }
                            else
                            {
                                dialog.SetStepWarning(2, $"Found {folders.Count} possible leftover folder(s)");

                                var sb = new StringBuilder();
                                if (afterFailedUninstall)
                                    sb.AppendLine("Uninstall did not complete cleanly. Leftover check:");
                                else
                                    sb.AppendLine("Leftover check:");
                                sb.AppendLine(report.ArpKeyStillPresent
                                    ? "• ARP uninstall key is still present"
                                    : "• ARP uninstall key is gone");
                                sb.AppendLine("• Possible leftover folders:");
                                foreach (var folder in folders.Take(8))
                                    sb.AppendLine("  - " + folder.Path + " (" + folder.Reason + ")");
                                if (folders.Count > 8)
                                    sb.AppendLine($"  … and {folders.Count - 8} more");
                                sb.AppendLine();
                                sb.AppendLine("Delete these leftover folders now?");
                                sb.AppendLine("Only paths under Program Files / Program Files (x86) / ProgramData are eligible.");

                                var choice = MessageBox.Show(
                                    dialog,
                                    sb.ToString(),
                                    "Uninstall Manager — remove leftovers?",
                                    MessageBoxButton.YesNo,
                                    MessageBoxImage.Question,
                                    MessageBoxResult.No);

                                if (choice != MessageBoxResult.Yes)
                                {
                                    dialog.SetStepSkipped(3, $"Skipped by user ({folders.Count} folder(s) kept)");
                                    finalStatus = $"{finalStatus} Leftovers left on disk ({folders.Count} folder(s)).";
                                }
                                else
                                {
                                    dialog.SetStepRunning(3, $"Removing {folders.Count} leftover folder(s)...");
                                    var folderPathsJson = JsonConvert.SerializeObject(folders.Select(f => f.Path).ToList());
                                    var removeArgs = $"-Action RemoveFolder -FolderPathsJson '{EscapePs(folderPathsJson)}'";
                                    var removeResult = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {removeArgs}");
                                    var batchJson = ExtractJsonObject(removeResult.Output ?? string.Empty);
                                    var handledBatch = false;
                                    if (!string.IsNullOrWhiteSpace(batchJson))
                                    {
                                        try
                                        {
                                            var summary = Newtonsoft.Json.Linq.JObject.Parse(batchJson);
                                            var removedCount = summary.Value<int?>("RemovedCount") ?? 0;
                                            var failedCount = summary.Value<int?>("FailedCount") ?? 0;
                                            var msg = failedCount == 0
                                                ? $"Removed {removedCount} leftover folder(s)."
                                                : $"Removed {removedCount} leftover folder(s); {failedCount} failed.";
                                            if (failedCount == 0) dialog.SetStepCompleted(3, msg);
                                            else dialog.SetStepWarning(3, msg);
                                            finalStatus = $"{finalStatus} {msg}";
                                            handledBatch = true;
                                        }
                                        catch { }
                                    }

                                    if (!handledBatch)
                                    {
                                        if (removeResult.Success)
                                        {
                                            var msg = $"Removed {folders.Count} leftover folder(s).";
                                            dialog.SetStepCompleted(3, msg);
                                            finalStatus = $"{finalStatus} {msg}";
                                        }
                                        else
                                        {
                                            var errMsg = $"Leftover removal failed: {FormatExecError(removeResult)}";
                                            dialog.SetStepFailed(3, errMsg);
                                            finalStatus = $"{finalStatus} {errMsg}";
                                        }
                                    }
                                }
                            }
                        }

                        // Step 4: Refresh program list
                        dialog.SetStepRunning(4, "Reloading installed programs...");
                        await LoadAsync();
                        dialog.SetStepCompleted(4, $"Loaded {Programs.Count} installed programs");

                        StatusText = finalStatus;
                        dialog.MarkFinished(finalStatus, isError: afterFailedUninstall);
                    });

                var owner = System.Windows.Application.Current?.MainWindow;
                if (owner != null && owner.IsLoaded)
                {
                    progressDialog.Owner = owner;
                }
                progressDialog.ShowDialog();
                StatusText = finalStatus;
            }
            finally
            {
                _isMutating = false;
                IsLoading = false;
            }
        }

        private async Task ForceRemoveAsync(InstalledProgram? p)
        {
            if (p == null) return;
            if (_isMutating)
            {
                StatusText = "Another uninstall/removal is already in progress.";
                return;
            }

            var hasInstallFolder = !string.IsNullOrWhiteSpace(p.InstallLocation)
                && Directory.Exists(p.InstallLocation);

            var impact = "Default: deletes the uninstall registry (ARP) key only so the entry disappears from Programs and Features.\n\n"
                + "This is not a full product wipe. Program files, services, and other registry data may remain.";
            if (hasInstallFolder)
            {
                impact += "\n\nInstall folder on disk:\n" + p.InstallLocation
                    + "\n\nAfter ARP removal you can optionally delete that folder and review other leftover matches.";
            }

            if (!DestructiveActionDialog.Confirm(
                    "Uninstall Manager — Force Remove",
                    $"Force remove registry entry for \"{p.Name}\"?",
                    impact,
                    defaultNo: true))
            {
                StatusText = "Force remove cancelled";
                return;
            }

            var removeFolder = false;
            if (hasInstallFolder)
            {
                var folderChoice = MessageBox.Show(
                    "ARP key will be removed.\n\nAlso delete the install folder?\n\n"
                    + p.InstallLocation
                    + "\n\nYes = ARP key + install folder (deep clean for this path)\n"
                    + "No = ARP key only\n"
                    + "Cancel = abort",
                    "Uninstall Manager — install folder?",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (folderChoice == MessageBoxResult.Cancel)
                {
                    StatusText = "Force remove cancelled";
                    return;
                }

                removeFolder = folderChoice == MessageBoxResult.Yes;
            }

            _isMutating = true;
            IsLoading = true;
            try
            {
                StatusText = removeFolder
                    ? $"Force removing {p.Name} (ARP + install folder)..."
                    : $"Force removing ARP entry for {p.Name}...";

                var forceArgs = BuildUninstallArgs(p, "ForceRemove", preferQuiet: false, removeInstallFolder: removeFolder);
                var result = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {forceArgs}");
                if (!result.Success)
                {
                    StatusText = $"Force remove failed: {FormatExecError(result)}";
                    await LoadAsync();
                    return;
                }

                var action = TryParseUninstallActionResult(result.Output);
                StatusText = action?.Message ?? $"Force removed: {p.Name}";

                // Light leftover scan (name matches) — confirm before deleting anything else.
                await PromptLeftoverCleanupAsync(p, afterFailedUninstall: false, skipInstallFolderAlreadyRemoved: removeFolder);
                await LoadAsync();
            }
            finally
            {
                _isMutating = false;
                IsLoading = false;
            }
        }

        private static string BuildUninstallArgs(
            InstalledProgram p,
            string action,
            bool preferQuiet,
            bool removeInstallFolder)
        {
            var parts = new List<string>
            {
                $"-Action {action}",
                $"-UninstallKey '{EscapePs(p.UninstallKey)}'",
                $"-UninstallStr '{EscapePs(p.UninstallStr)}'",
                $"-QuietUninstallStr '{EscapePs(p.QuietUninstallStr)}'",
                $"-InstallLocation '{EscapePs(p.InstallLocation)}'",
                $"-DisplayName '{EscapePs(p.Name)}'",
                $"-Publisher '{EscapePs(p.Publisher)}'"
            };
            if (preferQuiet) parts.Add("-PreferQuiet");
            if (removeInstallFolder) parts.Add("-RemoveInstallFolder");
            return string.Join(" ", parts);
        }

        private static string EscapePs(string? value)
            => (value ?? string.Empty).Replace("'", "''");

        private static UninstallActionResult? TryParseUninstallActionResult(string? output)
        {
            if (string.IsNullOrWhiteSpace(output)) return null;
            try
            {
                var json = ExtractJsonObject(output);
                if (json == null) return null;
                return JsonConvert.DeserializeObject<UninstallActionResult>(json);
            }
            catch
            {
                return null;
            }
        }

        private static UninstallLeftoverReport? TryParseLeftoverReport(string? output)
        {
            if (string.IsNullOrWhiteSpace(output)) return null;
            try
            {
                var json = ExtractJsonObject(output) ?? ExtractJsonArrayWrapped(output);
                if (json == null) return null;
                return JsonConvert.DeserializeObject<UninstallLeftoverReport>(json);
            }
            catch
            {
                return null;
            }
        }

        private static string? ExtractJsonObject(string output)
        {
            var trimmed = output.Trim();
            var start = trimmed.IndexOf('{');
            var end = trimmed.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            return trimmed.Substring(start, end - start + 1);
        }

        private static string? ExtractJsonArrayWrapped(string output)
        {
            // Leftover report is an object; keep helper for resilience.
            return ExtractJsonObject(output);
        }

        private async Task PromptLeftoverCleanupAsync(
            InstalledProgram p,
            bool afterFailedUninstall,
            bool skipInstallFolderAlreadyRemoved = false)
        {
            var inspectArgs =
                $"-Action InspectLeftovers -UninstallKey '{EscapePs(p.UninstallKey)}' "
                + $"-InstallLocation '{EscapePs(p.InstallLocation)}' "
                + $"-DisplayName '{EscapePs(p.Name)}' "
                + $"-Publisher '{EscapePs(p.Publisher)}'";

            var (json, err) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} {inspectArgs}");
            if (!string.IsNullOrEmpty(err) && string.IsNullOrWhiteSpace(json))
            {
                StatusText = $"{StatusText} Leftover check failed: {err}";
                return;
            }

            var report = TryParseLeftoverReport(json);
            if (report == null)
            {
                return;
            }

            var folders = (report.LeftoverFolders ?? new List<UninstallLeftoverFolder>())
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Path) && f.Safe)
                .Where(f => !skipInstallFolderAlreadyRemoved
                    || !string.Equals(f.Path, p.InstallLocation, StringComparison.OrdinalIgnoreCase))
                .Where(f => Directory.Exists(f.Path))
                .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            if (!report.ArpKeyStillPresent && folders.Count == 0)
            {
                StatusText = afterFailedUninstall
                    ? $"{StatusText} No ARP key or leftover folders found."
                    : $"Clean uninstall verified for {p.Name} (no ARP key / leftover folders detected).";
                return;
            }

            var sb = new StringBuilder();
            if (afterFailedUninstall)
                sb.AppendLine("Uninstall did not complete cleanly. Leftover check:");
            else
                sb.AppendLine("Leftover check:");

            sb.AppendLine(report.ArpKeyStillPresent
                ? "• ARP uninstall key is still present"
                : "• ARP uninstall key is gone");

            if (folders.Count == 0)
            {
                if (!afterFailedUninstall)
                {
                    StatusText = $"Uninstaller finished for {p.Name}. If the entry still appears after refresh, click Refresh or use Force Remove.";
                    return;
                }

                sb.AppendLine("• No safe leftover folders matched.");
                MessageBox.Show(sb.ToString().Trim(), "Uninstall Manager — leftovers",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            sb.AppendLine("• Possible leftover folders:");
            foreach (var folder in folders.Take(8))
                sb.AppendLine("  - " + folder.Path + " (" + folder.Reason + ")");
            if (folders.Count > 8)
                sb.AppendLine($"  … and {folders.Count - 8} more");

            sb.AppendLine();
            sb.AppendLine("Delete these leftover folders now?");
            sb.AppendLine("Only paths under Program Files / Program Files (x86) / ProgramData are eligible.");

            var choice = MessageBox.Show(
                sb.ToString(),
                "Uninstall Manager — remove leftovers?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (choice != MessageBoxResult.Yes)
            {
                StatusText = $"{StatusText} Leftovers left on disk ({folders.Count} folder(s)).";
                return;
            }

            var folderPathsJson = JsonConvert.SerializeObject(folders.Select(f => f.Path).ToList());
            var removeArgs = $"-Action RemoveFolder -FolderPathsJson '{EscapePs(folderPathsJson)}'";
            var removeResult = await PowerShellService.ExecuteAsync($"& {QuotedScriptPath} {removeArgs}");
            var batchJson = ExtractJsonObject(removeResult.Output ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(batchJson))
            {
                try
                {
                    var summary = Newtonsoft.Json.Linq.JObject.Parse(batchJson);
                    var removedCount = summary.Value<int?>("RemovedCount") ?? 0;
                    var failedCount = summary.Value<int?>("FailedCount") ?? 0;
                    StatusText = failedCount == 0
                        ? $"{StatusText} Removed {removedCount} leftover folder(s)."
                        : $"{StatusText} Removed {removedCount} leftover folder(s); {failedCount} failed.";
                    return;
                }
                catch { }
            }

            StatusText = removeResult.Success
                ? $"{StatusText} Removed {folders.Count} leftover folder(s)."
                : $"{StatusText} Leftover removal failed: {FormatExecError(removeResult)}";
        }

        private static string FormatExecError(PowerShellExecutionResult result)
        {
            if (!string.IsNullOrWhiteSpace(result.Error)) return result.Error;
            if (!string.IsNullOrWhiteSpace(result.ExceptionMessage)) return result.ExceptionMessage;
            if (!string.IsNullOrWhiteSpace(result.Output)) return result.Output;
            return "Unknown execution error";
        }

        private void ApplyFilter()
        {
            var q = FilterText ?? string.Empty;
            var hasQuery = !string.IsNullOrEmpty(q);
            FilteredPrograms.Clear();
            foreach (var p in Programs)
            {
                if (!hasQuery
                    || (!string.IsNullOrEmpty(p.Name) && p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrEmpty(p.Publisher) && p.Publisher.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    FilteredPrograms.Add(p);
            }

            if (_selectedProgram != null && !FilteredPrograms.Contains(_selectedProgram))
                SelectedProgram = null;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        // ─── Built-in Assistant Context ──────────────────────────────────────────

        public string ToolId => "UninstallManager";
        public string ToolDisplayName => "Uninstall Manager";
        public string? UiSummary =>
            "Table columns: Checkbox, Name, Publisher, Version, Install Date, Size, Arch, Actions (Uninstall, Force Remove). " +
            "No verdict or status column in the table. Selecting a program row displays a bottom Information Bar with its safety evaluation badge, summary, recommendation, and install/uninstaller details. " +
            "Top toolbar has Search, Refresh, and Ask Assistant.";

        public IReadOnlyList<string> QuickPrompts { get; } = new[]
        {
            "Are checked programs safe to uninstall?",
            "Explain checked programs",
            "How does Uninstall Manager work?",
            "When should I use Force Remove?"
        };

        public event EventHandler? ContextChanged;

        public void NotifyAssistantContextChanged() => ContextChanged?.Invoke(this, EventArgs.Empty);

        public IReadOnlyList<AssistantContextItem> GetCheckedItems()
        {
            return FilteredPrograms
                .Where(p => p.IsAssistantSelected)
                .Select(ToAssistantContextItem)
                .ToList();
        }

        public bool CanClearCheckedItems => true;

        public void ClearCheckedItems()
        {
            foreach (var prog in FilteredPrograms.Where(p => p.IsAssistantSelected))
                prog.IsAssistantSelected = false;
            NotifyAssistantContextChanged();
        }

        public IReadOnlyList<AssistantContextItem> GetAllItems()
        {
            return FilteredPrograms
                .Select(ToAssistantContextItem)
                .ToList();
        }

        public IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantContextItem>();

            return Programs
                .Where(p => !string.IsNullOrWhiteSpace(p.Name)
                         && query.Contains(p.Name, StringComparison.OrdinalIgnoreCase))
                .Select(ToAssistantContextItem)
                .ToList();
        }

        private AssistantContextItem ToAssistantContextItem(InstalledProgram p) => new()
        {
            ToolId = ToolId,
            ItemType = "InstalledProgram",
            Title = p.Name,
            Subtitle = p.Publisher,
            SourceObject = p,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Name"] = p.Name,
                ["Publisher"] = p.Publisher,
                ["Version"] = p.Version,
                ["InstallDate"] = p.InstallDate,
                ["Selected"] = ReferenceEquals(p, SelectedProgram) ? "Yes" : "No"
            }
        };
    }

    // ─── Fast Fixes ──────────────────────────────────────────────────────────────

    public class FastFixesViewModel : WorkflowViewModelBase
    {
        private string _selectedCategory = "All";
        private static readonly Regex SfcProgressTokenRegex = new(@"SFC_PROGRESS\s*:\s*(?<percent>\d{1,3})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SfcVerificationRegex = new(@"Verification\s*(?<percent>\d{1,3})\s*%\s*complete", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SfcVerificationCompactRegex = new(@"verification(?<percent>\d{1,3})%complete", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private int _sfcProgressLogIndex = -1;
        private System.Windows.Threading.DispatcherTimer? _sfcSmoothTimer;
        private int _sfcTargetPercent;
        private double _sfcDisplayPercent;
        private static readonly HashSet<string> WinPeUnavailableFixes = new(StringComparer.OrdinalIgnoreCase)
        {
            "ResetWinsock",
            "RenewIp",
            "DisableIPv6",
            "ClearEventLogs",
            "EnableWuauserv",
            "EnableBits",
            "EnableDefender",
            "ResetEdge",
            "ResetChrome",
            "FixBrowserAssoc",
            "DisableAnimations",
            "CleanStartMenu",
            "SetHighPerf"
        };

        public ObservableCollection<FastFix> AllFixes   { get; } = new();
        public ObservableCollection<FastFix> ShownFixes { get; } = new();
        public ObservableCollection<string>  Categories { get; } = new();

        public string SelectedCategory
        {
            get => _selectedCategory;
            set { _selectedCategory = value; OnPropertyChanged(); ApplyFilter(); }
        }

        private static string ScriptPath => GetScriptPath("FastFixes.ps1");
        private static string QuotedScriptPath => PowerShellArgumentHelper.QuoteForScriptParameter(ScriptPath);

        public ICommand LoadFixesCommand => new RelayCommand(async () => await LoadFixesAsync());
        public ICommand ApplyFixCommand  => new RelayCommand<FastFix>(async f => await ApplyFixAsync(f));

        private static bool IsWinPeMode() => PowerShellService.IsWinPeEnvironment();

        public async Task LoadFixesAsync()
        {
            IsRunning = true;
            StatusText = "Loading fixes...";
            try
            {
                var (json, psErr) = await PowerShellService.QueryAsync($"& {QuotedScriptPath} -Action List");
                if (!string.IsNullOrEmpty(psErr)) { StatusText = $"PS Error: {psErr}"; return; }
                AllFixes.Clear();
                Categories.Clear();
                Categories.Add("All");

                if (!string.IsNullOrWhiteSpace(json))
                {
                    var isWinPe = IsWinPeMode();
                    var fixes = JsonConvert.DeserializeObject<FastFix[]>(
                        json.TrimStart().StartsWith("[") ? json : $"[{json}]");
                    if (fixes != null)
                    {
                        foreach (var f in fixes)
                        {
                            if (isWinPe && WinPeUnavailableFixes.Contains(f.Key))
                            {
                                f.IsApplicable = false;
                                f.ActionLabel = "N/A";
                                f.AvailabilityNote = "Not applicable in WinPE.";
                            }
                            AllFixes.Add(f);
                        }
                        foreach (var cat in fixes.Select(f => f.Category).Distinct().OrderBy(c => c))
                            Categories.Add(cat);
                    }
                }
                ApplyFilter();
                NotifyAssistantContextChanged();
                StatusText = $"{AllFixes.Count} fixes available";
            }
            catch (Exception ex) { StatusText = $"Error: {ex.Message}"; }
            finally { IsRunning = false; }
        }

        private async Task ApplyFixAsync(FastFix? fix)
        {
            if (fix == null) return;

            if (!EnvironmentCapabilityService.IsActionSupported("FastFixes", "Apply"))
            {
                StatusText = EnvironmentCapabilityService.GetUnavailableReason("FastFixes", "Apply");
                return;
            }

            if (!fix.IsApplicable)
            {
                StatusText = fix.AvailabilityNote ?? "This fix is not applicable in the current environment.";
                return;
            }

            if (!string.Equals(fix.Risk, "Safe", StringComparison.OrdinalIgnoreCase)
                && !DestructiveActionDialog.Confirm(
                    "Fast Fixes",
                    $"Apply \"{fix.Name}\"?",
                    fix.Description,
                    defaultNo: true))
            {
                StatusText = $"Cancelled: {fix.Name}";
                return;
            }

            StatusText = $"Applying: {fix.Name}...";
            _sfcProgressLogIndex = -1;
            _sfcTargetPercent = 0;
            _sfcDisplayPercent = 0;
            StartSfcSmoothTimer(fix.Key);
            try
            {
                await RunWorkflowAsync(
                    ScriptPath,
                    $"-Action Apply -FixKey {fix.Key}",
                    fix.Name,
                    fix.Description);
            }
            finally
            {
                StopSfcSmoothTimer();
            }
        }

        private void StartSfcSmoothTimer(string fixKey)
        {
            if (!string.Equals(fixKey, "RepairSfc", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            StopSfcSmoothTimer();
            _sfcSmoothTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _sfcSmoothTimer.Tick += SfcSmoothTimer_Tick;
            _sfcSmoothTimer.Start();
        }

        private void StopSfcSmoothTimer()
        {
            if (_sfcSmoothTimer == null)
            {
                return;
            }

            _sfcSmoothTimer.Stop();
            _sfcSmoothTimer.Tick -= SfcSmoothTimer_Tick;
            _sfcSmoothTimer = null;
        }

        private void SfcSmoothTimer_Tick(object? sender, EventArgs e)
        {
            // sfc.exe only reports coarse checkpoints when its output is redirected.
            // Climb the displayed bar one percent at a time toward the latest real
            // checkpoint so no integer is skipped, but never overrun the real value.
            if (_sfcDisplayPercent >= _sfcTargetPercent)
            {
                return;
            }

            _sfcDisplayPercent = Math.Min(_sfcDisplayPercent + 1, _sfcTargetPercent);
            var shown = (int)Math.Floor(_sfcDisplayPercent);
            if (shown > Progress)
            {
                Progress = shown;
            }

            ProgressPercentText = $"{shown}%";
            ProgressCaption = "Execution is in progress";
            PhaseText = $"SFC verification {shown}% complete";
        }

        protected override bool HandleLiveWorkflowOutput(string line)
        {
            if (!TryGetSfcProgressPercent(line, out var percent))
            {
                return false;
            }

            var progressLine = $"[{DateTime.Now:HH:mm:ss}] Verification {percent}% complete.";
            App.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_sfcProgressLogIndex >= 0 && _sfcProgressLogIndex < LogLines.Count)
                {
                    LogLines[_sfcProgressLogIndex] = progressLine;
                }
                else
                {
                    _sfcProgressLogIndex = LogLines.Count;
                    LogLines.Add(progressLine);
                }

                if (int.TryParse(percent, out var parsedPercent))
                {
                    var bounded = Math.Clamp(parsedPercent, 0, 100);
                    if (bounded > _sfcTargetPercent)
                    {
                        _sfcTargetPercent = bounded;
                    }

                    if (_sfcSmoothTimer == null)
                    {
                        // No smoothing active (non-SFC path) -> apply checkpoint directly.
                        if (bounded > Progress)
                        {
                            Progress = bounded;
                        }

                        ProgressPercentText = $"{bounded}%";
                        ProgressCaption = "Execution is in progress";
                        PhaseText = $"SFC verification {bounded}% complete";
                    }
                }

                LogText = string.Join(Environment.NewLine, LogLines);
            }));

            return true;
        }

        private static bool TryGetSfcProgressPercent(string line, out string percent)
        {
            percent = string.Empty;

            var tokenMatch = SfcProgressTokenRegex.Match(line ?? string.Empty);
            if (tokenMatch.Success)
            {
                percent = tokenMatch.Groups["percent"].Value;
                return true;
            }

            var normalized = NormalizeSfcProgressLine(line);
            var match = SfcVerificationRegex.Match(normalized);
            if (match.Success)
            {
                percent = match.Groups["percent"].Value;
                return true;
            }

            var compact = Regex.Replace(line ?? string.Empty, @"[^A-Za-z0-9%]", string.Empty);
            var compactMatch = SfcVerificationCompactRegex.Match(compact);
            if (!compactMatch.Success)
            {
                return false;
            }

            percent = compactMatch.Groups["percent"].Value;
            return true;
        }

        private static string NormalizeSfcProgressLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return string.Empty;
            }

            var normalized = Regex.Replace(line, @"(?<=\p{L})\s+(?=\p{L})", string.Empty);
            normalized = Regex.Replace(normalized, @"\s+%", "%");
            normalized = Regex.Replace(normalized, @"\s+", " ");
            return normalized.Trim();
        }

        private void ApplyFilter()
        {
            ShownFixes.Clear();
            foreach (var f in AllFixes)
                if (_selectedCategory == "All" || f.Category == _selectedCategory)
                    ShownFixes.Add(f);
        }

        // ─── Assistant Context ────────────────────────────────────────────────────

        public override string ToolId => "FastFixes";

        public override string ToolDisplayName => "Fast Fixes";

        public override IReadOnlyList<string> QuickPrompts => new[]
        {
            "Which Fast Fix should I run for network or DNS issues?",
            "What do Caution fixes change?",
            "Which Fast Fixes are available in WinPE?",
            "How do I reset Windows Update?"
        };

        public override IReadOnlyList<AssistantContextItem> GetAllItems()
            => AllFixes.Select(ToAssistantItem).ToList();

        public override IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantContextItem>();

            var needle = query.Trim();

            // 1. Prioritize direct name/key matches (both "Reset Winsock" and "...the Reset Winsock fix...")
            var directMatches = AllFixes
                .Where(f => (!string.IsNullOrWhiteSpace(f.Name) &&
                             (f.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                              needle.Contains(f.Name, StringComparison.OrdinalIgnoreCase)))
                         || (!string.IsNullOrWhiteSpace(f.Key) &&
                             (f.Key.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                              needle.Contains(f.Key, StringComparison.OrdinalIgnoreCase))))
                .Select(ToAssistantItem)
                .ToList();

            if (directMatches.Count > 0)
                return directMatches;

            // 2. Topic/intent keyword matches for common Fast Fixes questions
            if (needle.Contains("caution", StringComparison.OrdinalIgnoreCase))
            {
                return AllFixes
                    .Where(f => string.Equals(f.Risk, "Caution", StringComparison.OrdinalIgnoreCase))
                    .Select(ToAssistantItem)
                    .ToList();
            }

            if (needle.Contains("winpe", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("offline", StringComparison.OrdinalIgnoreCase))
            {
                return AllFixes
                    .Where(f => !IsWinPeMode() ? !WinPeUnavailableFixes.Contains(f.Key) : f.IsApplicable)
                    .Select(ToAssistantItem)
                    .ToList();
            }

            if (needle.Contains("network", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("dns", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("internet", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("winsock", StringComparison.OrdinalIgnoreCase))
            {
                return AllFixes
                    .Where(f => string.Equals(f.Category, "Networking", StringComparison.OrdinalIgnoreCase))
                    .Select(ToAssistantItem)
                    .ToList();
            }

            if (needle.Contains("windows update", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("wuauserv", StringComparison.OrdinalIgnoreCase) ||
                needle.Contains("bits", StringComparison.OrdinalIgnoreCase))
            {
                return AllFixes
                    .Where(f => f.Key.Equals("EnableWuauserv", StringComparison.OrdinalIgnoreCase)
                             || f.Key.Equals("EnableBits", StringComparison.OrdinalIgnoreCase)
                             || f.Name.Contains("Windows Update", StringComparison.OrdinalIgnoreCase))
                    .Select(ToAssistantItem)
                    .ToList();
            }

            // 3. Fallback to category/description substring match for short queries
            return AllFixes
                .Where(f => f.Category.Contains(needle, StringComparison.OrdinalIgnoreCase)
                         || f.Description.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .Select(ToAssistantItem)
                .ToList();
        }

        private static AssistantContextItem ToAssistantItem(FastFix f) => new()
        {
            ToolId = "FastFixes",
            ItemType = "FastFix",
            Title = f.Name,
            Subtitle = $"{f.Category} · {f.Risk}",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Key"] = f.Key,
                ["Category"] = f.Category,
                ["Risk"] = f.Risk,
                ["Description"] = f.Description,
                ["IsApplicable"] = f.IsApplicable ? "Yes" : "No"
            },
            SourceObject = f
        };
    }

    // ─── Shared Relay Commands ────────────────────────────────────────────────────

    public class RelayCommand : ICommand
    {
        private readonly Func<Task> _execute;
        public RelayCommand(Func<Task> execute) => _execute = execute;
        public bool CanExecute(object? _) => true;
        public async void Execute(object? _)
        {
            try
            {
                await _execute();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Action failed: {ex.Message}", "CDE", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
#pragma warning disable CS0067
        public event EventHandler? CanExecuteChanged;
#pragma warning restore CS0067
    }

    public class RelayCommand<T> : ICommand
    {
        private readonly Func<T?, Task> _execute;
        public RelayCommand(Func<T?, Task> execute) => _execute = execute;
        public bool CanExecute(object? _) => true;
        public async void Execute(object? p)
        {
            try
            {
                await _execute(p is T t ? t : default);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Action failed: {ex.Message}", "CDE", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
#pragma warning disable CS0067
        public event EventHandler? CanExecuteChanged;
#pragma warning restore CS0067
    }
}
