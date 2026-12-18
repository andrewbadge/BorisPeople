using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BorisPeople.Models;
using BorisPeople.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace BorisPeople;

public sealed partial class MainWindow : Window
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private const string AllDepartmentsOption = "All departments";
    private const string CopyGlyph = "", CopiedGlyph = "";

    private IDirectoryService? _graphService; // Graph, or the demo organisation with --demo
    private List<DirectoryUser> _allUsers = [];
    private List<DirectoryUser> _filteredUsers = [];
    private readonly CollectionViewSource _usersView = new() { IsSourceGrouped = true };
    private readonly Dictionary<string, DirectoryUser> _usersById = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CachedPhoto> _photoCache = new(StringComparer.OrdinalIgnoreCase);
    private TimeSpan? _photoMaxAge = TimeSpan.FromDays(1); // how long a photo is kept before it is fetched again; null = until Refresh
    private DateTime _photosStaleBefore = DateTime.MinValue; // photos fetched before this (the last manual Refresh) are fetched again

    /// <summary>A downloaded photo (null: the person has none) and when it was fetched.</summary>
    private sealed record CachedPhoto(BitmapImage? Photo, DateTime Fetched);

    private string _statusFilter = "Active";
    private string _department = AllDepartmentsOption;
    private bool _promptedForConfig;
    private bool _isCompact;
    private bool _compactBeforeMaximize;
    private bool _exiting;
    private TrayIcon? _trayIcon;
    private bool _showPhotos = true;
    private bool _isLoading;
    private DateTime? _lastRefresh;
    private DispatcherQueueTimer? _refreshTimer;
    private CancellationTokenSource? _selectionCts;
    private DispatcherQueueTimer? _updateTimer;
    private AvailableUpdate? _availableUpdate;  // the newer release found by the last check
    private string? _downloadedUpdate;          // its MSI, once downloaded
    private bool _isGallery;
    private ObservableCollection<DirectoryUser> _galleryUsers = []; // edited in step with the filters, so the scroll position stays
    private CancellationTokenSource? _galleryCts;
    private DispatcherQueueTimer? _gallerySyncTimer; // batches gallery updates while photos stream in
    private DispatcherQueueTimer? _searchTimer;      // waits for a pause in typing before filtering
    private string _appliedQuery = string.Empty;     // the search text the list was last filtered by
    private Season _season;                          // the seasonal look being shown (None out of season)
    private bool _seasonApplied;                     // false until ApplySeason first runs
    private ResourceDictionary? _seasonResources;    // the season's brushes, merged into the root while shown
    private DispatcherQueueTimer? _seasonTimer;      // re-checks the season at midnight
    private TimeZoneInfo? _cardTimeZone;             // the selected person's time zone, when it differs from ours
    private DispatcherQueueTimer? _localTimeTimer;   // keeps their "Local time" field current

    /// <summary>The selected person, bound by both the large and the compact layout.</summary>
    public PersonDetail Detail { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        RestoreFilters();
        ApplyTheme(SettingsDialog.SavedTheme);
        ApplySeason();
        _showPhotos = ConfigurationService.GetUserSetting(SettingNames.ShowPhotos) != bool.FalseString;
        GalleryToggleButton.IsEnabled = _showPhotos;
        GalleryShowAllCheckBox.IsChecked = ConfigurationService.GetUserSetting(SettingNames.GalleryShowAll) == bool.TrueString;
        GalleryGridView.ItemsSource = _galleryUsers;
        SetCompact(ConfigurationService.GetUserSetting(SettingNames.DefaultView) == "Compact");

        Activated += MainWindow_Activated;
        // Coming back to the window (restored, or switched to) re-checks the season, so it starts and
        // ends without a restart; a timer does the same at midnight for a window left open.
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                ApplySeason();
            }
        };
        AppWindow.Changed += AppWindow_Changed;
        AppWindow.Closing += AppWindow_Closing;
        Closed += (_, _) => _trayIcon?.Dispose();

        // Ctrl+Q quits even when the X only minimises.
        var quit = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Q, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        quit.Invoked += (_, args) => { args.Handled = true; ExitApp(); };
        ((UIElement)Content).KeyboardAccelerators.Add(quit);
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= MainWindow_Activated;
        RunGuarded(InitializeAndLoadDirectoryAsync, "Couldn't start loading the directory");
        StartUpdateChecks();
    }

    /// <summary>
    /// Runs an event handler's async work so that no error can escape it: anything thrown is logged
    /// and shown in the error bar instead of reaching the dispatcher, where it would end the app.
    /// Every async event handler goes through this.
    /// </summary>
    private async void RunGuarded(Func<Task> work, string failureTitle)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Failure}", failureTitle);
            ShowError(failureTitle, ex.Message);
        }
    }

    /// <summary>Called by the app-wide handler for an error nothing else caught.</summary>
    internal void ShowUnexpectedError(Exception ex) =>
        ShowError("Something went wrong", $@"{ex.Message} The details are in the log (%LOCALAPPDATA%\BorisPeople\logs).");

    /// <summary>
    /// Completes once the window's content has loaded and had its first layout pass. A ContentDialog
    /// opened before then can crash WinUI natively (0xc000027b in CoreMessagingXP.dll), which no
    /// handler can catch: that was the first-run crash, when the set-up prompt opened from the
    /// window's first Activated event.
    /// </summary>
    private async Task WhenContentReadyAsync()
    {
        var root = (FrameworkElement)Content;
        if (!root.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            void OnLoaded(object s, RoutedEventArgs e) { root.Loaded -= OnLoaded; loaded.TrySetResult(); }
            root.Loaded += OnLoaded;
            await loaded.Task;
        }

        // Then let anything already queued (layout, the compact-view resize) run first.
        var idle = new TaskCompletionSource();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => idle.TrySetResult());
        await idle.Task;
    }

    // ---------------------------------------------------------------- Loading

    private async Task InitializeAndLoadDirectoryAsync()
    {
        StatusInfoBar.IsOpen = false;

        // --demo: a made-up organisation, no sign-in, nothing read from the real directory.
        if (App.IsDemo)
        {
            Log.Info("Demo mode: showing the sample organisation");
            NotConfiguredPanel.Visibility = Visibility.Collapsed;
            MainWorkspaceGrid.Visibility = Visibility.Visible;
            _graphService ??= new DemoDirectory();
            await LoadUsersAsync();
            return;
        }

        var config = ConfigurationService.Load();
        Log.Info("Configuration source: {Source}", config.Source);

        if (!config.IsConfigured)
        {
            _graphService = null;
            ConfigureAutoRefresh();
            MainWorkspaceGrid.Visibility = Visibility.Collapsed;
            NotConfiguredPanel.Visibility = Visibility.Visible;

            // Offer setup once per launch; the panel's Open Settings button covers later attempts.
            if (!_promptedForConfig)
            {
                _promptedForConfig = true;
                await WhenContentReadyAsync();
                var prompt = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    RequestedTheme = ((FrameworkElement)Content).RequestedTheme,
                    Title = "Set up Boris People",
                    Content = "The Tenant ID and Client ID aren't set yet. Do you want to enter them now?",
                    PrimaryButtonText = "Set up now",
                    CloseButtonText = "Not now",
                    DefaultButton = ContentDialogButton.Primary
                };

                if (await prompt.ShowAsync() == ContentDialogResult.Primary)
                {
                    await ShowSettingsDialogAsync();
                }
            }

            return;
        }

        NotConfiguredPanel.Visibility = Visibility.Collapsed;
        MainWorkspaceGrid.Visibility = Visibility.Visible;

        var hwnd = WindowNative.GetWindowHandle(this);
        _graphService = new GraphService(new AuthService(config.TenantId, config.ClientId, () => hwnd));

        await LoadUsersAsync();
        ConfigureAutoRefresh();
    }

    private async Task LoadUsersAsync()
    {
        if (_graphService is null || _isLoading)
        {
            return;
        }

        try
        {
            _isLoading = true;
            UsersLoadingRing.IsActive = true;
            RefreshButton.IsEnabled = false;
            StatusInfoBar.IsOpen = false;

            _allUsers = await _graphService.GetAllUsersAsync();
            _usersById.Clear();
            foreach (var user in _allUsers.Where(u => !string.IsNullOrWhiteSpace(u.Id)))
            {
                _usersById[user.Id] = user;
            }

            // Fresh objects from Graph: carry over photos already downloaded.
            foreach (var user in _allUsers)
            {
                if (_showPhotos && _photoCache.TryGetValue(user.Id, out var cached))
                {
                    user.Photo = cached.Photo; // even if due for a refetch: shown until the new one arrives
                }
            }

            _lastRefresh = DateTime.Now;
            Log.Info("Loaded {Count} users", _allUsers.Count);
            PopulateDepartmentFilter();

            var selectedId = Detail.User?.Id;
            ApplyFilter();
            if (_isGallery)
            {
                LoadGalleryPhotos(); // people new since the last load
            }

            // Keep the same person selected across a refresh.
            if (selectedId is not null && _usersById.TryGetValue(selectedId, out var reselect) && _filteredUsers.Contains(reselect))
            {
                UsersListView.SelectedItem = reselect;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load Entra ID users");
            ShowError("Failed to load Entra ID users", ex.Message);
        }
        finally
        {
            _isLoading = false;
            UsersLoadingRing.IsActive = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private void ConfigureAutoRefresh()
    {
        var photoHours = int.TryParse(ConfigurationService.GetUserSetting(SettingNames.PhotoRefreshHours), out var h) ? h : 24;
        _photoMaxAge = photoHours > 0 ? TimeSpan.FromHours(photoHours) : null;

        var minutes = int.TryParse(ConfigurationService.GetUserSetting(SettingNames.AutoRefreshMinutes), out var m) ? m : 60;

        _refreshTimer?.Stop();
        if (_graphService is null || minutes <= 0)
        {
            return;
        }

        _refreshTimer ??= CreateRefreshTimer();
        _refreshTimer.Interval = TimeSpan.FromMinutes(minutes);
        _refreshTimer.Start();
    }

    private DispatcherQueueTimer CreateRefreshTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Tick += (_, _) =>
        {
            Log.Info("Auto-refresh");
            RunGuarded(LoadUsersAsync, "Auto-refresh failed");
        };
        return timer;
    }

    // ---------------------------------------------------------------- Updates

    /// <summary>
    /// Every 15 minutes: check GitHub when the daily check is due, and install a downloaded update
    /// once nobody is using the window. Not in demo mode or in a copy built from source.
    /// </summary>
    private void StartUpdateChecks()
    {
        if (App.IsDemo || !UpdateService.IsInstalled)
        {
            return;
        }

        _updateTimer = DispatcherQueue.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromMinutes(15);
        _updateTimer.Tick += (_, _) => _ = UpdateTickAsync();
        _updateTimer.Start();
        _ = UpdateTickAsync();
    }

    /// <summary>One tick of the update timer. Never throws: a background update problem is only logged.</summary>
    private async Task UpdateTickAsync()
    {
        try
        {
            var mode = UpdateService.Mode;
            if (mode == "Off")
            {
                return;
            }

            if (_downloadedUpdate is not null)
            {
                if (mode == "Automatic" && !IsInUse())
                {
                    InstallUpdate(_downloadedUpdate);
                }
                return;
            }

            if (_availableUpdate is not null || !UpdateService.IsCheckDue())
            {
                return;
            }

            // Scheduled first, so a failed check (offline, GitHub down) waits a day rather than retrying every tick.
            UpdateService.ScheduleNextCheck();
            _availableUpdate = await UpdateService.CheckAsync();
            if (_availableUpdate is null)
            {
                return;
            }

            Log.Info("Version {Version} is available", _availableUpdate.Version);
            if (mode == "Notify")
            {
                ShowUpdateBar($"Boris People {_availableUpdate.Version} is available.", "Update now");
                return;
            }

            _downloadedUpdate = await UpdateService.DownloadAsync(_availableUpdate);
            if (!IsInUse())
            {
                InstallUpdate(_downloadedUpdate);
                return;
            }
            ShowUpdateBar($"Boris People {_availableUpdate.Version} is ready. It installs next time you're not using the app.", "Restart now");
        }
        catch (Exception ex)
        {
            // An update that can't be checked or downloaded only waits for the next check.
            Log.Warn(ex, "Update check failed");
            _availableUpdate = null;
        }
    }

    private void ShowUpdateBar(string message, string buttonText)
    {
        UpdateInfoBar.Message = message;
        UpdateNowButton.Content = buttonText;
        UpdateNowButton.IsEnabled = true;
        UpdateInfoBar.IsOpen = true;
    }

    private void UpdateNowButton_Click(object sender, RoutedEventArgs e) =>
        RunGuarded(async () =>
        {
            if (_availableUpdate is null)
            {
                return;
            }

            UpdateNowButton.IsEnabled = false;
            UpdateInfoBar.Message = $"Downloading Boris People {_availableUpdate.Version}…";
            try
            {
                _downloadedUpdate ??= await UpdateService.DownloadAsync(_availableUpdate);
            }
            finally
            {
                UpdateInfoBar.IsOpen = false;
            }
            InstallUpdate(_downloadedUpdate);
        }, "Update failed");

    /// <summary>Hands over to the installer and quits; the installer starts the new version.</summary>
    private void InstallUpdate(string msiPath)
    {
        UpdateService.StartInstall(msiPath);
        ExitApp();
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    private const uint GA_ROOTOWNER = 3;

    /// <summary>True while this window, or a window it owns such as Settings, is in the foreground.</summary>
    private bool IsInUse() =>
        GetAncestor(GetForegroundWindow(), GA_ROOTOWNER) == WindowNative.GetWindowHandle(this);

    // ---------------------------------------------------------------- Filters

    private void PopulateDepartmentFilter()
    {
        var departments = _allUsers
            .Select(u => u.Department)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d!.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase)
            .Prepend(AllDepartmentsOption)
            .ToList();

        var saved = ConfigurationService.GetUserSetting(SettingNames.DepartmentFilter);
        _department = departments.FirstOrDefault(d => string.Equals(d, saved, StringComparison.CurrentCultureIgnoreCase))
                      ?? AllDepartmentsOption;

        DepartmentFlyout.Items.Clear();
        foreach (var department in departments)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = department,
                GroupName = "Department",
                IsChecked = department == _department
            };
            item.Click += (_, _) =>
            {
                ConfigurationService.SetUserSetting(SettingNames.DepartmentFilter, department);
                SetDepartment(department);
            };
            DepartmentFlyout.Items.Add(item);
        }

        DepartmentFilterText.Text = _department;
    }

    /// <summary>The departments in the current directory, for the Settings dialog.</summary>
    private List<string> Departments => DepartmentFlyout.Items.OfType<RadioMenuFlyoutItem>().Select(i => i.Text).ToList();

    private void SetDepartment(string department)
    {
        _department = department;
        DepartmentFilterText.Text = department;
        foreach (var item in DepartmentFlyout.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = item.Text == department;
        }
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = _appliedQuery = SearchBox.Text?.Trim() ?? string.Empty;
        IEnumerable<DirectoryUser> filtered = _allUsers.Where(MatchesStatusFilter);

        if (_department != AllDepartmentsOption)
        {
            filtered = filtered.Where(u => string.Equals(u.Department?.Trim(), _department, StringComparison.CurrentCultureIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(u =>
                (u.DisplayName?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (u.Mail?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (u.JobTitle?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (u.Department?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                (u.OfficeLocation?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false));
        }

        // _allUsers is sorted by name, so grouping in order gives A, B, C... groups.
        _filteredUsers = filtered.ToList();
        _usersView.Source = _filteredUsers.GroupBy(u => u.GroupKey).Select(g => new UserGroup(g.Key, g)).ToList();
        UsersListView.ItemsSource = _usersView.View;

        UpdateCountBadge(_filteredUsers.Count);
        SyncGallery();
    }

    private void UpdateCountBadge(int shown) =>
        UserCountBadge.Text = shown == _allUsers.Count ? $"{_allUsers.Count}" : $"{shown} of {_allUsers.Count}";

    // accountEnabled is null only if Graph omitted it; treat that as active rather than hide the user.
    private bool MatchesStatusFilter(DirectoryUser user) =>
        !(HideGuestsFilterItem.IsChecked && user.IsGuest) &&
        !(LicensedOnlyFilterItem.IsChecked && !user.IsLicensed) &&
        _statusFilter switch
        {
            "Active" => user.AccountEnabled != false,
            "Disabled" => user.AccountEnabled == false,
            _ => true
        };

    // Large: "Active · No guests · Licensed". Compact: "3 filters". The tooltip always spells it out.
    private void UpdateStatusFilterText()
    {
        var parts = new List<string> { _statusFilter == "All" ? "All users" : _statusFilter };
        if (HideGuestsFilterItem.IsChecked) parts.Add("No guests");
        if (LicensedOnlyFilterItem.IsChecked) parts.Add("Licensed");

        var count = (_statusFilter == "All" ? 0 : 1) + (HideGuestsFilterItem.IsChecked ? 1 : 0) + (LicensedOnlyFilterItem.IsChecked ? 1 : 0);
        StatusFilterText.Text = !_isCompact ? string.Join(" · ", parts)
            : count == 0 ? "No filters"
            : count == 1 ? "1 filter" : $"{count} filters";
        ToolTipService.SetToolTip(StatusFilterButton, $"Showing: {string.Join(", ", parts)}");
    }

    private void StatusFilter_Click(object sender, RoutedEventArgs e)
    {
        _statusFilter = (string)((RadioMenuFlyoutItem)sender).Tag;
        ConfigurationService.SetUserSetting(SettingNames.StatusFilter, _statusFilter);
        UpdateStatusFilterText();
        ApplyFilter();
    }

    private void ToggleFilter_Click(object sender, RoutedEventArgs e)
    {
        ConfigurationService.SetUserSetting(SettingNames.HideGuests, HideGuestsFilterItem.IsChecked.ToString());
        ConfigurationService.SetUserSetting(SettingNames.LicensedOnly, LicensedOnlyFilterItem.IsChecked.ToString());
        UpdateStatusFilterText();
        ApplyFilter();
    }

    /// <summary>Applies the saved filter choices (at start-up and after Settings is saved).</summary>
    private void RestoreFilters()
    {
        var item = ConfigurationService.GetUserSetting(SettingNames.StatusFilter) switch
        {
            "Disabled" => DisabledUsersFilterItem,
            "All" => AllUsersFilterItem,
            _ => ActiveUsersFilterItem
        };
        item.IsChecked = true;
        _statusFilter = (string)item.Tag;
        HideGuestsFilterItem.IsChecked = ConfigurationService.GetUserSetting(SettingNames.HideGuests) != bool.FalseString;
        LicensedOnlyFilterItem.IsChecked = ConfigurationService.GetUserSetting(SettingNames.LicensedOnly) != bool.FalseString;
        UpdateStatusFilterText();
    }

    /// <summary>
    /// Filters 150 ms after the last keystroke, not on every key: each pass rebuilds the whole
    /// list, which at thousands of people would make typing lag.
    /// </summary>
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchTimer is null)
        {
            _searchTimer = DispatcherQueue.CreateTimer();
            _searchTimer.Interval = TimeSpan.FromMilliseconds(150);
            _searchTimer.IsRepeating = false;
            // Skipped if something already filtered for this text (clicking a manager clears the
            // search and filters at once): re-filtering would reset the list and lose its selection.
            _searchTimer.Tick += (_, _) =>
            {
                if ((SearchBox.Text?.Trim() ?? string.Empty) != _appliedQuery)
                {
                    ApplyFilter();
                }
            };
        }

        _searchTimer.Stop(); // restart the wait
        _searchTimer.Start();
    }

    // ---------------------------------------------------------------- Header

    /// <summary>
    /// Reloads the people and fetches photos again: each one shown (the selected person's card, the
    /// gallery) is downloaded afresh, the old one staying until the new one arrives.
    /// </summary>
    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _photosStaleBefore = DateTime.Now;
        RunGuarded(InitializeAndLoadDirectoryAsync, "Refresh failed");
    }

    /// <summary>
    /// Whether the cached photo can be used as it is: fetched since the last manual Refresh and
    /// within the Settings > Directory > Profile photos interval (daily by default).
    /// </summary>
    private bool IsPhotoFresh(string userId) =>
        _photoCache.TryGetValue(userId, out var cached) && cached.Fetched >= _photosStaleBefore &&
        (_photoMaxAge is not { } maxAge || DateTime.Now - cached.Fetched < maxAge);

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        RunGuarded(ShowSettingsDialogAsync, "Couldn't open Settings");

    // ---------------------------------------------------------------- Closing

    /// <summary>The window's X minimises to the taskbar (default), hides to the tray, or quits.</summary>
    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting)
        {
            return;
        }

        switch (ConfigurationService.GetUserSetting(SettingNames.CloseAction))
        {
            case "Exit":
                return;

            case "Tray":
                args.Cancel = true;
                if (_trayIcon is null)
                {
                    _trayIcon = new TrayIcon(WindowNative.GetWindowHandle(this), RestoreFromTray, ExitApp);
                    _trayIcon.SetLook(SeasonIconPath, Title);
                }
                _trayIcon.Show();
                AppWindow.Hide();
                break;

            default:
                args.Cancel = true;
                (AppWindow.Presenter as OverlappedPresenter)?.Minimize();
                break;
        }
    }

    private void RestoreFromTray()
    {
        _trayIcon?.Hide();
        AppWindow.Show();
        Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    private void ViewToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _compactBeforeMaximize = false;
        SetCompact(!_isCompact);
    }

    // Maximising the compact window switches to the large view; restoring it goes back to compact.
    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidSizeChange && !args.DidPresenterChange)
        {
            return;
        }

        var maximized = sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        if (maximized && _isCompact)
        {
            _compactBeforeMaximize = true;
            SetCompact(false);
        }
        else if (!maximized && _compactBeforeMaximize)
        {
            _compactBeforeMaximize = false;
            SetCompact(true);
        }
    }

    /// <summary>
    /// Compact is a 420px window with just the list; picking someone swaps the list for their card.
    /// Large is the three-column layout.
    /// </summary>
    private void SetCompact(bool compact)
    {
        _isCompact = compact;

        ListColumn.Width = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(320);
        DetailColumn.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        OrgColumn.Width = compact ? new GridLength(0) : new GridLength(330);
        DetailCard.Visibility = OrgCard.Visibility = compact || _isGallery ? Visibility.Collapsed : Visibility.Visible;
        MainWorkspaceGrid.ColumnSpacing = compact ? 0 : 12;
        MainWorkspaceGrid.Padding = compact ? new Thickness(12, 0, 12, 12) : new Thickness(16, 0, 16, 16);

        RefreshLabel.Visibility = ViewToggleLabel.Visibility = GalleryLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ViewToggleIcon.Glyph = compact ? "" : "";
        var toggleText = compact ? "Expand to full view" : "Switch to compact view";
        ToolTipService.SetToolTip(ViewToggleButton, toggleText);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ViewToggleButton, toggleText);
        SearchBox.PlaceholderText = compact ? "Search people" : "Search name, title or email";
        Grid.SetRow(DepartmentFilterButton, compact ? 0 : 1);
        Grid.SetColumn(DepartmentFilterButton, compact ? 1 : 0);
        Grid.SetColumnSpan(DepartmentFilterButton, compact ? 1 : 2);

        ShowCompactDetail(false);
        UpdateStatusFilterText();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } maximized)
        {
            if (compact)
            {
                maximized.Restore(); // compact is a fixed narrow window, not a maximised one
                ResizeWindow(420, 860);
            }
        }
        else
        {
            ResizeWindow(compact ? 420 : 1380, 860);
        }
    }

    private void ShowCompactDetail(bool show)
    {
        var detail = show && _isCompact;
        CompactDetailCard.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        ListCard.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BackToList_Click(object sender, RoutedEventArgs e) => ShowCompactDetail(false);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    // AppWindow sizes are physical pixels; scale the design's sizes by the monitor's DPI.
    private void ResizeWindow(int width, int height)
    {
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width * scale), (int)(height * scale)));
    }

    // ---------------------------------------------------------------- Gallery

    private void GalleryToggleButton_Click(object sender, RoutedEventArgs e) => SetGallery(GalleryToggleButton.IsChecked == true);

    /// <summary>
    /// The gallery takes the list's place: the same search and filters, photo tiles instead of rows.
    /// Large: it spans all three columns, and picking someone goes back to the list with them open.
    /// Compact: picking someone swaps their card in over the gallery, so Back returns to it.
    /// </summary>
    private void SetGallery(bool on)
    {
        _isGallery = on;
        GalleryToggleButton.IsChecked = on;
        UsersListView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        GalleryGridView.Visibility = GalleryOptions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(ListCard, on ? 3 : 1);
        DetailCard.Visibility = OrgCard.Visibility = _isCompact || on ? Visibility.Collapsed : Visibility.Visible;
        ShowCompactDetail(false);

        if (on)
        {
            SyncGallery();
            LoadGalleryPhotos();
        }
        else
        {
            _galleryCts?.Cancel();
            GalleryLoadingPanel.Visibility = Visibility.Collapsed;
            UpdateCountBadge(_filteredUsers.Count);
        }
    }

    /// <summary>
    /// Brings the gallery in line with the filtered list: everyone, or only people whose photo has
    /// loaded. Edits the collection in place rather than replacing it, so the gallery doesn't jump
    /// back to the top each time another photo arrives.
    /// </summary>
    private void SyncGallery()
    {
        if (!_isGallery)
        {
            return;
        }

        var showAll = GalleryShowAllCheckBox.IsChecked == true;
        var target = _filteredUsers.Where(u => showAll || u.Photo is not null).ToList();
        var keep = new HashSet<DirectoryUser>(target, ReferenceEqualityComparer.Instance);

        // A big change (opening the gallery, a new filter or search) is quicker as one new collection
        // than thousands of single edits, each redrawing the gallery. Only then does the scroll reset.
        var common = _galleryUsers.Count(keep.Contains);
        if (_galleryUsers.Count - common + target.Count - common > 200)
        {
            _galleryUsers = new ObservableCollection<DirectoryUser>(target);
            GalleryGridView.ItemsSource = _galleryUsers;
            UpdateCountBadge(_galleryUsers.Count);
            return;
        }

        for (var i = _galleryUsers.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(_galleryUsers[i]))
            {
                _galleryUsers.RemoveAt(i);
            }
        }

        // Both lists are in name order, so what's left is in target's order: inserting at each
        // mismatch rebuilds target exactly.
        for (var i = 0; i < target.Count; i++)
        {
            if (i >= _galleryUsers.Count || !ReferenceEquals(_galleryUsers[i], target[i]))
            {
                _galleryUsers.Insert(i, target[i]);
            }
        }

        UpdateCountBadge(_galleryUsers.Count);
    }

    /// <summary>
    /// Fetches the photo of everyone not asked about yet, four at a time, adding each person to the
    /// gallery as their photo arrives. Photos go in the shared cache, so the list and cards use them too.
    /// </summary>
    // async void: the whole body is inside the try, so no error can escape to the dispatcher.
    private async void LoadGalleryPhotos()
    {
        _galleryCts?.Cancel();
        var cts = _galleryCts = new CancellationTokenSource();
        try
        {
            // The people the filters show first, in gallery order; everyone else after.
            var pending = _filteredUsers.Concat(_allUsers).Distinct()
                .Where(u => !string.IsNullOrWhiteSpace(u.Id) && !IsPhotoFresh(u.Id)).ToList();
            if (pending.Count == 0)
            {
                return;
            }

            GalleryLoadingPanel.Visibility = Visibility.Visible;
            using var gate = new SemaphoreSlim(4); // gentle on Graph's throttling
            await Task.WhenAll(pending.Select(async user =>
            {
                await gate.WaitAsync(cts.Token);
                try
                {
                    await LoadUserPhotoAsync(user, cts.Token);
                    RequestGallerySync();
                }
                finally
                {
                    gate.Release();
                }
            }));
        }
        catch (OperationCanceledException)
        {
            // The gallery was closed, or a refresh started a new load.
        }
        catch (Exception ex)
        {
            Log.Warn(ex, "Couldn't load the gallery's photos");
        }
        finally
        {
            if (_galleryCts == cts)
            {
                GalleryLoadingPanel.Visibility = Visibility.Collapsed;
                SyncGallery(); // the last photos, without waiting for the batch timer
            }
        }
    }

    /// <summary>
    /// Updates the gallery within a quarter of a second, once for however many photos arrived in
    /// that time: syncing per photo is a pass over everyone each time, which at 10,000 people stalls the window.
    /// </summary>
    private void RequestGallerySync()
    {
        if (_gallerySyncTimer is null)
        {
            _gallerySyncTimer = DispatcherQueue.CreateTimer();
            _gallerySyncTimer.Interval = TimeSpan.FromMilliseconds(250);
            _gallerySyncTimer.IsRepeating = false;
            _gallerySyncTimer.Tick += (_, _) => SyncGallery();
        }

        if (!_gallerySyncTimer.IsRunning)
        {
            _gallerySyncTimer.Start();
        }
    }

    private void GalleryGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not DirectoryUser user)
        {
            return;
        }

        if (!_isCompact)
        {
            SetGallery(false); // the card needs the columns the gallery was using
        }
        NavigateToUser(user);
        ShowCompactDetail(true); // compact only
    }

    private void GalleryShowAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        ConfigurationService.SetUserSetting(SettingNames.GalleryShowAll, (GalleryShowAllCheckBox.IsChecked == true).ToString());
        SyncGallery();
    }

    // ---------------------------------------------------------------- Settings and theme

    private async Task ShowSettingsDialogAsync()
    {
        var status = _graphService is null ? null
            : new ConnectionStatus(_graphService.AccountDomain, _allUsers.Count, _lastRefresh);

        var settings = new SettingsDialog(ConfigurationService.Load(), status, Departments, ApplyTheme);
        settings.RootGrid.RequestedTheme = ((FrameworkElement)Content).RequestedTheme;
        settings.AppWindow.TitleBar.PreferredTheme = AppWindow.TitleBar.PreferredTheme;
        if (!await settings.ShowAsync(this))
        {
            return;
        }

        // Directory and appearance choices saved by the dialog.
        RestoreFilters();
        ApplySeason();
        var showPhotos = ConfigurationService.GetUserSetting(SettingNames.ShowPhotos) != bool.FalseString;
        if (showPhotos != _showPhotos)
        {
            SetPhotosEnabled(showPhotos);
        }

        if (settings.ConnectionChanged)
        {
            await InitializeAndLoadDirectoryAsync();
        }
        else
        {
            if (_allUsers.Count > 0)
            {
                PopulateDepartmentFilter();
                ApplyFilter();
            }
            ConfigureAutoRefresh();
        }
    }

    /// <summary>The window, taskbar and tray icon for the season being shown.</summary>
    private string SeasonIconPath => _season switch
    {
        Season.Christmas => App.ChristmasIconPath,
        Season.NewYear => App.NewYearIconPath,
        Season.Easter => App.EasterIconPath,
        Season.Halloween => App.HalloweenIconPath,
        _ => App.IconPath
    };

    /// <summary>
    /// Shows the seasonal look (Christmas through December, New Year 1–7 January, Easter from Good
    /// Friday to Easter Monday, Halloween 24–31 October) or takes it away, when the date or the
    /// SeasonalThemes setting says it has changed. It sits on top of the Light / Dark / System theme:
    /// the season's .xaml brushes override Fluent's for this window, and the mascot, the hat, the title
    /// and the icons are switched here. Cheap when nothing changed, so it runs on every activation.
    /// </summary>
    private void ApplySeason()
    {
        var season = SeasonalTheme.Current;
        if (_seasonApplied && season == _season)
        {
            return;
        }
        _season = season;
        _seasonApplied = true;
        Log.Info("Seasonal theme: {Season}", season);

        var root = (FrameworkElement)Content;
        if (_seasonResources is not null)
        {
            root.Resources.MergedDictionaries.Remove(_seasonResources);
            _seasonResources = null;
        }
        var resources = season switch
        {
            Season.Christmas => "ChristmasTheme.xaml",
            Season.NewYear => "NewYearTheme.xaml",
            Season.Easter => "EasterTheme.xaml",
            Season.Halloween => "HalloweenTheme.xaml",
            _ => null
        };
        if (resources is not null)
        {
            // A dictionary of its own: one already in the app's resources can't be merged here too.
            _seasonResources = new ResourceDictionary { Source = new Uri($"ms-appx:///{resources}") };
            root.Resources.MergedDictionaries.Add(_seasonResources);
        }

        // {ThemeResource} references are only looked up again when the theme changes: flip it and back.
        // Flip to the opposite of the theme actually shown: with System on a dark Windows, setting Dark
        // changes nothing, so the season's colours stayed after it was turned off.
        var theme = root.RequestedTheme;
        root.RequestedTheme = root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        root.RequestedTheme = theme;

        SantaHat.Visibility = SantaMascot.Visibility = season == Season.Christmas ? Visibility.Visible : Visibility.Collapsed;
        PartyHat.Visibility = NewYearMascot.Visibility = season == Season.NewYear ? Visibility.Visible : Visibility.Collapsed;
        BunnyEars.Visibility = EasterMascot.Visibility = season == Season.Easter ? Visibility.Visible : Visibility.Collapsed;
        WitchHat.Visibility = HalloweenMascot.Visibility = season == Season.Halloween ? Visibility.Visible : Visibility.Collapsed;
        Title = season switch
        {
            Season.Christmas => "Boris People · Merry Christmas",
            Season.NewYear => "Boris People · Happy New Year",
            Season.Easter => "Boris People · Happy Easter",
            Season.Halloween => "Boris People · Happy Halloween",
            _ => "Boris People"
        };
        AppWindow.SetIcon(SeasonIconPath);
        _trayIcon?.SetLook(SeasonIconPath, Title);
        ScheduleSeasonCheck();
    }

    /// <summary>Checks the season again just after the next midnight.</summary>
    private void ScheduleSeasonCheck()
    {
        if (_seasonTimer is null)
        {
            _seasonTimer = DispatcherQueue.CreateTimer();
            _seasonTimer.IsRepeating = false;
            _seasonTimer.Tick += (_, _) => { ApplySeason(); ScheduleSeasonCheck(); };
        }
        _seasonTimer.Interval = DateTime.Today.AddDays(1) - DateTime.Now + TimeSpan.FromSeconds(5);
        _seasonTimer.Start();
    }

    private void ApplyTheme(ElementTheme theme)
    {
        ((FrameworkElement)Content).RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => Microsoft.UI.Windowing.TitleBarTheme.Light,
            ElementTheme.Dark => Microsoft.UI.Windowing.TitleBarTheme.Dark,
            _ => Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode
        };
    }

    private void SetPhotosEnabled(bool enabled)
    {
        _showPhotos = enabled;
        GalleryToggleButton.IsEnabled = enabled; // a gallery of photos needs photos
        if (!enabled)
        {
            SetGallery(false);
        }
        if (!enabled)
        {
            // Avatars fall back to initials as soon as Photo is cleared.
            foreach (var user in _allUsers.Concat(Detail.Chain.Select(c => c.User)).Concat(Detail.Reports))
            {
                user.Photo = null;
            }
            _photoCache.Clear();
        }
        else if (Detail.User is not null)
        {
            var current = Detail.User;
            RunGuarded(() => DisplaySelectedUserAsync(current), $"Couldn't show {current.DisplayNameOrFallback}");
        }
    }

    // ---------------------------------------------------------------- Selected person

    private void UsersListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UsersListView.SelectedItem is DirectoryUser user)
        {
            RunGuarded(() => DisplaySelectedUserAsync(user), $"Couldn't show {user.DisplayNameOrFallback}");
        }
    }

    // ItemClick (not SelectionChanged) so tapping the already-selected person in compact still opens them.
    private void UsersListView_ItemClick(object sender, ItemClickEventArgs e) => ShowCompactDetail(true);

    private async Task DisplaySelectedUserAsync(DirectoryUser user)
    {
        if (_graphService is null)
        {
            return;
        }

        _selectionCts?.Cancel();
        _selectionCts?.Dispose();
        _selectionCts = new CancellationTokenSource();
        var token = _selectionCts.Token;

        Detail.User = user;
        Detail.Fields =
        [
            new ContactField { Label = "Email", Value = user.Mail, IsLink = true, LinkUri = user.HasMail ? new Uri($"mailto:{user.Mail}") : null },
            new ContactField { Label = "Mobile", Value = user.MobilePhone },
            new ContactField { Label = "Business phone", Value = user.BusinessPhones?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) },
            new ContactField { Label = "Office", Value = user.OfficeLocation }
        ];
        Detail.Chain = [new OrgChainItem { User = user, RoleLabel = "Selected", IsCurrentSelection = true }];
        Detail.Manager = null;
        Detail.Reports = [];
        Detail.AutomaticReply = null;
        Detail.IsLoadingRelationships = true;
        _cardTimeZone = null;
        _ = LoadCardExtrasAsync(user, token);

        try
        {
            // Photo: GET /users/{id}/photo/$value
            // Management chain: GET /users/{id}?$expand=manager($levels=max) (its last entry is the direct manager)
            // Direct reports: GET /users/{id}/directReports
            var photoTask = LoadUserPhotoAsync(user, token);
            var chainTask = _graphService.GetManagementChainAsync(user.Id, token);
            var reportsTask = _graphService.GetDirectReportsAsync(user.Id, token);
            await Task.WhenAll(photoTask, chainTask, reportsTask);
            if (token.IsCancellationRequested)
            {
                return;
            }

            var managers = (await chainTask).Select(ResolveCanonicalUser).ToList();
            var chain = managers
                .Select((manager, i) => new OrgChainItem
                {
                    User = manager,
                    RoleLabel = i == managers.Count - 1 ? "Direct manager" : "Manager",
                    ShowConnectorBelow = true
                })
                .Append(new OrgChainItem { User = user, RoleLabel = "Selected", IsCurrentSelection = true })
                .ToList();
            var reports = (await reportsTask).Select(ResolveCanonicalUser).ToList();

            Detail.Chain = chain;
            Detail.Manager = managers.LastOrDefault();
            Detail.Reports = reports;

            foreach (var related in managers.Concat(reports).DistinctBy(u => u.Id))
            {
                _ = LoadUserPhotoAsync(related, token);
            }

            _ = LoadPresenceAsync(managers.Concat(reports).Append(user).DistinctBy(u => u.Id).ToList(), token);
        }
        catch (OperationCanceledException)
        {
            // Selection changed before completion
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load details for user {UserId}", user.Id);
            ShowError($"Failed to load details for {user.DisplayNameOrFallback}", ex.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                Detail.IsLoadingRelationships = false;
            }
        }
    }

    /// <summary>
    /// Teams presence for everyone on the card (the person, their managers and reports), fresh for
    /// each selection. Without Presence.Read.All the call returns nothing and no dots show.
    /// </summary>
    private async Task LoadPresenceAsync(List<DirectoryUser> people, CancellationToken token)
    {
        try
        {
            var presences = await _graphService!.GetPresencesAsync(people.Select(p => p.Id).ToList(), token);
            if (!token.IsCancellationRequested)
            {
                foreach (var person in people)
                {
                    person.Presence = presences.GetValueOrDefault(person.Id);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Another person was selected first.
        }
    }

    /// <summary>
    /// The automatic reply banner and the "Local time" field. Each needs an optional permission
    /// (Mail.Read, Calendars.ReadBasic); without it the call returns null and nothing shows.
    /// </summary>
    private async Task LoadCardExtrasAsync(DirectoryUser user, CancellationToken token)
    {
        if (!user.HasMail)
        {
            return;
        }

        try
        {
            var replyTask = _graphService!.GetAutomaticReplyAsync(user.Mail!, token);
            var zoneTask = _graphService.GetTimeZoneAsync(user.Mail!, token);

            var reply = await replyTask;
            if (token.IsCancellationRequested)
            {
                return;
            }
            Detail.AutomaticReply = reply;

            var zone = await zoneTask;
            if (token.IsCancellationRequested || zone is null || zone.GetUtcOffset(DateTime.UtcNow) == TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow))
            {
                return; // same time as here: nothing worth showing
            }

            _cardTimeZone = zone;
            UpdateLocalTimeField();
            if (_localTimeTimer is null)
            {
                _localTimeTimer = DispatcherQueue.CreateTimer();
                _localTimeTimer.Interval = TimeSpan.FromSeconds(30);
                _localTimeTimer.Tick += (_, _) => UpdateLocalTimeField();
            }
            _localTimeTimer.Start();
        }
        catch (OperationCanceledException)
        {
            // Another person was selected first.
        }
    }

    /// <summary>
    /// Adds or refreshes the "Local time" field: "4:12 pm · 1 h behind". Stops its timer once
    /// the card shows someone in our own time zone again.
    /// </summary>
    private void UpdateLocalTimeField()
    {
        var fields = Detail.Fields.Where(f => f.Label != "Local time").ToList();
        if (_cardTimeZone is { } zone)
        {
            var now = DateTime.UtcNow;
            var hours = (zone.GetUtcOffset(now) - TimeZoneInfo.Local.GetUtcOffset(now)).TotalHours;
            var theirs = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
            fields.Add(new ContactField { Label = "Local time", Value = $"{theirs:t} · {Math.Abs(hours):0.#} h {(hours < 0 ? "behind" : "ahead")}" });
        }
        else
        {
            _localTimeTimer?.Stop();
        }

        Detail.Fields = fields;
    }

    private DirectoryUser ResolveCanonicalUser(DirectoryUser user) =>
        !string.IsNullOrWhiteSpace(user.Id) && _usersById.TryGetValue(user.Id, out var existing) ? existing : user;

    private async Task LoadUserPhotoAsync(DirectoryUser user, CancellationToken cancellationToken)
    {
        if (!_showPhotos || _graphService is null || string.IsNullOrWhiteSpace(user.Id))
        {
            return;
        }

        // A cached photo shows at once; if it is due for a refetch it stays until the new one arrives
        // (or for good, if the fetch fails).
        if (_photoCache.TryGetValue(user.Id, out var cached))
        {
            user.Photo = cached.Photo;
            if (IsPhotoFresh(user.Id))
            {
                return;
            }
        }

        // A photo is optional: if it can't be fetched or decoded, the initials stay. Caught here
        // because related people's photos load in the background with nothing awaiting them.
        try
        {
            var bytes = await _graphService.GetUserPhotoBytesAsync(user.Id, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (bytes is null || bytes.Length == 0)
            {
                _photoCache[user.Id] = new CachedPhoto(null, DateTime.Now);
                user.Photo = null; // they removed their photo
                return;
            }

            // Decoded small: Graph sends up to 648x648, which held unshrunk is ~1.6 MB a person. 144 px
            // covers the largest avatar (96) at 150% scaling, at ~80 KB.
            var bitmap = new BitmapImage { DecodePixelWidth = 144 };
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);

            _photoCache[user.Id] = new CachedPhoto(bitmap, DateTime.Now);
            user.Photo = bitmap;
        }
        catch (OperationCanceledException)
        {
            // Another person was selected first.
        }
        catch (Exception ex)
        {
            Log.Warn(ex, "Couldn't load the photo for user {UserId}", user.Id);
        }
    }

    private void ChainItem_Click(object sender, RoutedEventArgs e)
    {
        // The person comes from Tag: an x:Bind template in an ItemsRepeater leaves DataContext null.
        if ((sender as FrameworkElement)?.Tag is DirectoryUser user)
        {
            NavigateToUser(user);
        }
    }

    private void ManagerButton_Click(object sender, RoutedEventArgs e)
    {
        if (Detail.Manager is not null)
        {
            NavigateToUser(Detail.Manager);
        }
    }

    private void DirectReports_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DirectoryUser report)
        {
            NavigateToUser(report);
        }
    }

    private void NavigateToUser(DirectoryUser target)
    {
        var canonical = ResolveCanonicalUser(target);

        // Someone outside the current list needs the filters widened to be selectable.
        // Not saved: it's a one-off jump, not the user's chosen filter.
        if (!_filteredUsers.Contains(canonical))
        {
            SearchBox.Text = string.Empty;
            if (_department != AllDepartmentsOption)
            {
                SetDepartment(AllDepartmentsOption);
            }

            if (!MatchesStatusFilter(canonical))
            {
                AllUsersFilterItem.IsChecked = true;
                _statusFilter = "All";
                HideGuestsFilterItem.IsChecked = false;
                LicensedOnlyFilterItem.IsChecked = false;
                UpdateStatusFilterText();
            }

            ApplyFilter();
        }

        if (_filteredUsers.Contains(canonical))
        {
            UsersListView.SelectedItem = canonical;
            UsersListView.ScrollIntoView(canonical);
        }
        else
        {
            // Not in the directory list at all (e.g. outside the loaded users): show them anyway.
            RunGuarded(() => DisplaySelectedUserAsync(canonical), $"Couldn't show {canonical.DisplayNameOrFallback}");
        }
    }

    // ---------------------------------------------------------------- Actions

    private void EmailButton_Click(object sender, RoutedEventArgs e)
    {
        if (Detail.User?.HasMail == true)
        {
            Launch($"mailto:{Detail.User.Mail}", "Couldn't start an email", "No email app is set up on this PC.");
        }
    }

    private void CallButton_Click(object sender, RoutedEventArgs e)
    {
        if (Detail.User?.CallNumber is { } number)
        {
            // tel: opens the default calling app (Teams, Phone Link, ...).
            Launch($"tel:{new string(number.Where(c => char.IsDigit(c) || c == '+').ToArray())}",
                   "Couldn't start a call", "No calling app (such as Teams or Phone Link) is set up on this PC.");
        }
    }

    private void TeamsButton_Click(object sender, RoutedEventArgs e)
    {
        if (Detail.User?.ChatAddress is { } address)
        {
            Launch($"https://teams.microsoft.com/l/chat/0/0?users={Uri.EscapeDataString(address)}",
                   "Couldn't open Teams", "No browser or Teams app opened the chat link.");
        }
    }

    /// <summary>Opens a link in its default app, with an error bar if nothing opens it or it fails.</summary>
    private void Launch(string uri, string failureTitle, string noHandlerMessage) =>
        RunGuarded(async () =>
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(uri)))
            {
                ShowError(failureTitle, noHandlerMessage);
            }
        }, failureTitle);

    private void CopyEmailButton_Click(object sender, RoutedEventArgs e)
    {
        if (Detail.User?.HasMail == true)
        {
            var mail = Detail.User.Mail!;
            RunGuarded(() => CopyWithFeedbackAsync((Button)sender, mail), "Couldn't copy to the clipboard");
        }
    }

    /// <summary>Copies the reporting line's email addresses (organisation header, and compact "Reports to").</summary>
    private void CopyChainEmails_Click(object sender, RoutedEventArgs e)
    {
        var emails = Detail.ChainEmails;
        if (emails.Length > 0)
        {
            RunGuarded(() => CopyWithFeedbackAsync((Button)sender, emails), "Couldn't copy to the clipboard");
        }
    }

    private void CopyField_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value } button && !string.IsNullOrWhiteSpace(value))
        {
            // Another app holding the clipboard open makes SetContent throw; that is reported, not fatal.
            RunGuarded(() => CopyWithFeedbackAsync(button, value), "Couldn't copy to the clipboard");
        }
    }

    /// <summary>Copies the text and swaps the button's icon for a tick for a moment.</summary>
    private static async Task CopyWithFeedbackAsync(Button button, string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);

        var icon = button.Content as FontIcon ?? (button.Content as Panel)?.Children.OfType<FontIcon>().FirstOrDefault();
        if (icon is null)
        {
            return;
        }

        icon.Glyph = CopiedGlyph;
        await Task.Delay(1500);
        icon.Glyph = CopyGlyph;
    }

    // Copy buttons on contact fields appear on hover or keyboard focus.
    private void Field_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => SetCopyButtonOpacity(sender, 1);

    private void Field_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => SetCopyButtonOpacity(sender, 0);

    private static void SetCopyButtonOpacity(object field, double opacity)
    {
        var button = (field as Panel)?.Children.OfType<Button>().FirstOrDefault();
        if (button is not null && (opacity > 0 || button.FocusState != FocusState.Keyboard))
        {
            button.Opacity = opacity;
        }
    }

    private void CopyField_GotFocus(object sender, RoutedEventArgs e) => ((Button)sender).Opacity = 1;

    private void CopyField_LostFocus(object sender, RoutedEventArgs e) => ((Button)sender).Opacity = 0;

    private void ShowError(string title, string message)
    {
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.Severity = InfoBarSeverity.Error;
        StatusInfoBar.IsOpen = true;
    }
}

/// <summary>What the Settings dialog shows about the live connection.</summary>
public sealed record ConnectionStatus(string? Domain, int UserCount, DateTime? LastRefresh);
