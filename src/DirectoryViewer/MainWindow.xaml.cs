using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using DirectoryViewer.Models;
using DirectoryViewer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace DirectoryViewer;

public sealed partial class MainWindow : Window
{
    private const string AllDepartmentsOption = "All departments";

    private GraphService? _graphService;
    private List<DirectoryUser> _allUsers = [];
    private readonly Dictionary<string, DirectoryUser> _usersById = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BitmapImage?> _photoCache = new(StringComparer.OrdinalIgnoreCase);

    private DirectoryUser? _currentImmediateManager;
    private CancellationTokenSource? _selectionCts;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1380, 860));

        Activated += MainWindow_Activated;
    }

    private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= MainWindow_Activated;
        await InitializeAndLoadDirectoryAsync();
    }

    private async Task InitializeAndLoadDirectoryAsync()
    {
        StatusInfoBar.IsOpen = false;
        var config = ConfigurationService.Load();
        ConfigSourceText.Text = $"Config: {config.Source}";

        if (!config.IsConfigured)
        {
            MainWorkspaceGrid.Visibility = Visibility.Collapsed;
            NotConfiguredPanel.Visibility = Visibility.Visible;
            return;
        }

        NotConfiguredPanel.Visibility = Visibility.Collapsed;
        MainWorkspaceGrid.Visibility = Visibility.Visible;

        var hwnd = WindowNative.GetWindowHandle(this);
        var authService = new AuthService(config.TenantId, config.ClientId, () => hwnd);
        _graphService = new GraphService(authService);

        await LoadUsersAsync();
    }

    private async Task LoadUsersAsync()
    {
        if (_graphService is null)
        {
            return;
        }

        try
        {
            UsersLoadingRing.IsActive = true;
            RefreshButton.IsEnabled = false;
            StatusInfoBar.IsOpen = false;

            _allUsers = await _graphService.GetAllUsersAsync();
            _usersById.Clear();
            foreach (var user in _allUsers)
            {
                if (!string.IsNullOrWhiteSpace(user.Id))
                {
                    _usersById[user.Id] = user;
                }
            }

            PopulateDepartmentFilter();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            ShowError("Failed to load Entra ID users", ex.Message);
        }
        finally
        {
            UsersLoadingRing.IsActive = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private void PopulateDepartmentFilter()
    {
        var departments = _allUsers
            .Select(u => u.Department)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d!.Trim())
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var items = new List<string> { AllDepartmentsOption };
        items.AddRange(departments);

        DepartmentFilterComboBox.ItemsSource = items;
        DepartmentFilterComboBox.SelectedIndex = 0;
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        var selectedDept = DepartmentFilterComboBox.SelectedItem as string;

        IEnumerable<DirectoryUser> filtered = _allUsers;

        if (!string.IsNullOrWhiteSpace(selectedDept) &&
            !string.Equals(selectedDept, AllDepartmentsOption, StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(u =>
                string.Equals(u.Department?.Trim(), selectedDept, StringComparison.CurrentCultureIgnoreCase));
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

        var resultList = filtered.ToList();
        UsersListView.ItemsSource = resultList;
        UserCountBadge.Text = resultList.Count == _allUsers.Count
            ? $"{_allUsers.Count} users"
            : $"{resultList.Count} of {_allUsers.Count} users";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
    }

    private void DepartmentFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyFilter();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await InitializeAndLoadDirectoryAsync();
    }

    private async void UsersListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UsersListView.SelectedItem is not DirectoryUser selectedUser)
        {
            return;
        }

        await DisplaySelectedUserAsync(selectedUser);
    }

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

        EmptySelectionPrompt.Visibility = Visibility.Collapsed;
        ContactDetailsPanel.Visibility = Visibility.Visible;
        RelationshipsContentPanel.Visibility = Visibility.Visible;

        // Populate immediate contact details
        SelectedDisplayNameText.Text = user.DisplayNameOrFallback;
        SelectedJobTitleText.Text = user.JobTitleOrFallback;

        if (!string.IsNullOrWhiteSpace(user.Department))
        {
            SelectedDepartmentBadge.Visibility = Visibility.Visible;
            SelectedDepartmentBadgeText.Text = user.Department;
        }
        else
        {
            SelectedDepartmentBadge.Visibility = Visibility.Collapsed;
        }

        SelectedUserPicture.DisplayName = user.DisplayNameOrFallback;
        SelectedUserPicture.Initials = user.Initials;
        SelectedUserPicture.ProfilePicture = user.Photo;

        DetailMailText.Text = user.MailOrFallback;
        DetailBusinessPhonesText.Text = user.PrimaryBusinessPhone;
        DetailMobilePhoneText.Text = user.MobilePhoneOrFallback;
        DetailOfficeLocationText.Text = user.OfficeLocationOrFallback;
        DetailDepartmentText.Text = user.DepartmentOrFallback;
        DetailJobTitleText.Text = user.JobTitleOrFallback;

        // Reset relationship sections while loading
        RelationshipsLoadingRing.IsActive = true;
        ImmediateManagerCardButton.Visibility = Visibility.Collapsed;
        NoManagerText.Visibility = Visibility.Collapsed;
        ManagementChainListView.ItemsSource = null;
        DirectReportsListView.ItemsSource = null;
        NoDirectReportsText.Visibility = Visibility.Collapsed;
        DirectReportsCountText.Text = "(...)";

        try
        {
            // Run Graph calls concurrently:
            // 1. Photo: GET /users/{id}/photo/$value
            // 2. Manager: GET /users/{id}/manager
            // 3. Management chain: GET /users/{id}?$expand=manager($levels=max)&$count=true (ConsistencyLevel: eventual)
            // 4. Direct reports: GET /users/{id}/directReports
            var photoTask = LoadUserPhotoAsync(user, token);
            var managerTask = _graphService.GetManagerAsync(user.Id, token);
            var chainTask = _graphService.GetManagementChainAsync(user.Id, token);
            var directReportsTask = _graphService.GetDirectReportsAsync(user.Id, token);

            await Task.WhenAll(photoTask, managerTask, chainTask, directReportsTask);
            if (token.IsCancellationRequested)
            {
                return;
            }

            SelectedUserPicture.ProfilePicture = user.Photo;

            // Immediate manager card
            var manager = await managerTask;
            _currentImmediateManager = manager;
            if (manager is not null)
            {
                ImmediateManagerCardButton.Visibility = Visibility.Visible;
                NoManagerText.Visibility = Visibility.Collapsed;
                ManagerCardNameText.Text = manager.DisplayNameOrFallback;
                ManagerCardSubtitleText.Text = manager.Subtitle;
                ManagerCardPicture.DisplayName = manager.DisplayNameOrFallback;
                ManagerCardPicture.Initials = manager.Initials;
                ManagerCardPicture.ProfilePicture = null;
                _ = LoadManagerCardPhotoAsync(manager, token);
            }
            else
            {
                ImmediateManagerCardButton.Visibility = Visibility.Collapsed;
                NoManagerText.Visibility = Visibility.Visible;
            }

            // Management chain (from top of org down to selected user)
            var chainUsers = await chainTask;
            var chainItems = new List<OrgChainItem>();

            for (var i = 0; i < chainUsers.Count; i++)
            {
                var chainUser = ResolveCanonicalUser(chainUsers[i]);
                var levelFromUser = chainUsers.Count - i;
                var roleLabel = levelFromUser == 1
                    ? "Direct Manager"
                    : $"Manager (+{levelFromUser} levels)";

                chainItems.Add(new OrgChainItem
                {
                    User = chainUser,
                    RoleLabel = roleLabel,
                    IsCurrentSelection = false,
                    ShowConnectorBelow = true
                });
            }

            chainItems.Add(new OrgChainItem
            {
                User = user,
                RoleLabel = "Selected Person",
                IsCurrentSelection = true,
                ShowConnectorBelow = false
            });

            ManagementChainListView.ItemsSource = chainItems;

            // Direct reports
            var directReports = (await directReportsTask)
                .Select(ResolveCanonicalUser)
                .ToList();

            DirectReportsCountText.Text = $"({directReports.Count})";
            DirectReportsListView.ItemsSource = directReports;
            NoDirectReportsText.Visibility = directReports.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            // Load photos for management chain and direct reports in background
            var relatedUsers = chainItems.Select(c => c.User).Concat(directReports).DistinctBy(u => u.Id);
            foreach (var relatedUser in relatedUsers)
            {
                _ = LoadUserPhotoAsync(relatedUser, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Selection changed before completion
        }
        catch (Exception ex)
        {
            ShowError($"Failed to load details for {user.DisplayNameOrFallback}", ex.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                RelationshipsLoadingRing.IsActive = false;
            }
        }
    }

    private DirectoryUser ResolveCanonicalUser(DirectoryUser user)
    {
        if (!string.IsNullOrWhiteSpace(user.Id) && _usersById.TryGetValue(user.Id, out var existing))
        {
            return existing;
        }
        return user;
    }

    private async Task LoadManagerCardPhotoAsync(DirectoryUser manager, CancellationToken cancellationToken)
    {
        var canonical = ResolveCanonicalUser(manager);
        await LoadUserPhotoAsync(canonical, cancellationToken);
        if (!cancellationToken.IsCancellationRequested)
        {
            ManagerCardPicture.ProfilePicture = canonical.Photo;
        }
    }

    private async Task LoadUserPhotoAsync(DirectoryUser user, CancellationToken cancellationToken)
    {
        if (_graphService is null || string.IsNullOrWhiteSpace(user.Id))
        {
            return;
        }

        if (_photoCache.TryGetValue(user.Id, out var cachedPhoto))
        {
            user.Photo = cachedPhoto;
            return;
        }

        var bytes = await _graphService.GetUserPhotoBytesAsync(user.Id, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (bytes is null || bytes.Length == 0)
        {
            _photoCache[user.Id] = null;
            return;
        }

        var bitmap = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        await bitmap.SetSourceAsync(stream);

        _photoCache[user.Id] = bitmap;
        user.Photo = bitmap;
    }

    private void ImmediateManagerCardButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentImmediateManager is not null)
        {
            NavigateToUser(_currentImmediateManager);
        }
    }

    private void ManagementChainListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OrgChainItem item && !item.IsCurrentSelection)
        {
            NavigateToUser(item.User);
        }
    }

    private void DirectReportsListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DirectoryUser report)
        {
            NavigateToUser(report);
        }
    }

    private void NavigateToUser(DirectoryUser target)
    {
        var canonical = ResolveCanonicalUser(target);

        // If user is in the current filtered list, select them there; otherwise clear filters first
        if (UsersListView.ItemsSource is IList<DirectoryUser> currentList && !currentList.Contains(canonical))
        {
            SearchBox.Text = string.Empty;
            DepartmentFilterComboBox.SelectedIndex = 0;
        }

        UsersListView.SelectedItem = canonical;
        UsersListView.ScrollIntoView(canonical);
    }

    private void ShowError(string title, string message)
    {
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.Severity = InfoBarSeverity.Error;
        StatusInfoBar.IsOpen = true;
    }
}
