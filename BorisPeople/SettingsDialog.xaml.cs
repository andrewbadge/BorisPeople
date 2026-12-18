using BorisPeople.Services;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NLog;
using WinRT.Interop;

namespace BorisPeople;

/// <summary>
/// Settings, three sections. Connection: Tenant ID and Client ID (saved per user; values an
/// administrator set in HKLM win, so they are read-only). Directory: launch filters and auto-refresh.
/// Appearance: theme (applies and saves straight away), default view and profile photos.
/// About: version, links and how updates are installed.
/// </summary>
public sealed partial class SettingsDialog : Window
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();
    private const string AllDepartments = "All departments";

    private readonly AppConfig _config;
    private readonly bool _managed;
    private readonly Action<ElementTheme> _applyTheme;
    private readonly TaskCompletionSource<bool> _closed = new();
    private bool _saved;

    /// <summary>True when Save stored a different Tenant ID or Client ID.</summary>
    public bool ConnectionChanged { get; private set; }

    public SettingsDialog(AppConfig config, ConnectionStatus? status, IReadOnlyList<string> departments,
        Action<ElementTheme> applyTheme)
    {
        InitializeComponent();
        _config = config;
        _applyTheme = applyTheme;
        _managed = config.Source == ConfigurationService.ManagedSource;

        // Connection
        TenantIdBox.Password = config.IsConfigured ? config.TenantId : string.Empty;
        ClientIdBox.Password = config.IsConfigured ? config.ClientId : string.Empty;
        TenantIdBox.IsEnabled = ClientIdBox.IsEnabled = !_managed; // PasswordBox has no read-only mode
        ConnectionNoteText.Text = _managed
            ? $"Set by your administrator ({ConfigurationService.ManagedSource})."
            : "Your IT admins will have to provide these details. They're saved for your Windows account only.";
        // The SDK stamps "1.1.0+<commit>" from Directory.Build.props; the commit suffix is noise here.
        var version = typeof(App).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? string.Empty;
        VersionText.Text = $"Version {version.Split('+')[0]}";
        if (status is null)
        {
            ShowStatus(false, "Not connected", config.IsConfigured ? "Couldn't sign in yet" : "Enter the IDs from your app registration");
        }
        else
        {
            var refreshed = status.LastRefresh is { } t ? $" · last refresh {t:h:mm tt}" : "";
            ShowStatus(true, $"Connected to {status.Domain ?? "your directory"}", $"{status.UserCount} users synced{refreshed}");
        }

        // Directory
        var statusFilter = ConfigurationService.GetUserSetting(SettingNames.StatusFilter) ?? "Active";
        var hideGuests = ConfigurationService.GetUserSetting(SettingNames.HideGuests) != bool.FalseString;
        var licensedOnly = ConfigurationService.GetUserSetting(SettingNames.LicensedOnly) != bool.FalseString;
        UserFilterBox.SelectedIndex = (statusFilter, hideGuests, licensedOnly) switch
        {
            ("Active", true, true) => 0,
            ("Active", false, false) => 1,
            ("All", false, false) => 2,
            _ => -1 // a mix picked from the filter menu: shown as "Custom" and left alone
        };
        SharedMailboxesSwitch.IsOn = !licensedOnly;

        var departmentItems = departments.Count > 0 ? departments : new[] { AllDepartments };
        DepartmentBox.ItemsSource = departmentItems;
        var savedDepartment = ConfigurationService.GetUserSetting(SettingNames.DepartmentFilter);
        DepartmentBox.SelectedItem = departmentItems.FirstOrDefault(d => d == savedDepartment) ?? departmentItems[0];

        var minutes = ConfigurationService.GetUserSetting(SettingNames.AutoRefreshMinutes) ?? "60";
        AutoRefreshBox.SelectedItem = AutoRefreshBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == minutes)
                                      ?? AutoRefreshBox.Items[0];
        var photoHours = ConfigurationService.GetUserSetting(SettingNames.PhotoRefreshHours) ?? "24";
        PhotoRefreshBox.SelectedItem = PhotoRefreshBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == photoHours)
                                       ?? PhotoRefreshBox.Items[0];

        // Appearance
        var theme = ConfigurationService.GetUserSetting(SettingNames.Theme) ?? "System";
        foreach (var card in ThemeCards.Children.OfType<RadioButton>())
        {
            card.IsChecked = (string)card.Tag == theme;
        }
        DefaultViewButtons.SelectedIndex = ConfigurationService.GetUserSetting(SettingNames.DefaultView) == "Compact" ? 1 : 0;
        PhotosSwitch.IsOn = ConfigurationService.GetUserSetting(SettingNames.ShowPhotos) != bool.FalseString;
        SeasonalSwitch.IsOn = SeasonalTheme.IsEnabled;
        var closeAction = ConfigurationService.GetUserSetting(SettingNames.CloseAction) ?? "Taskbar";
        CloseActionBox.SelectedItem = CloseActionBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == closeAction)
                                      ?? CloseActionBox.Items[0];

        // About
        AutoUpdateBox.SelectedItem = AutoUpdateBox.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == UpdateService.Mode);

        SectionList.SelectedItem = ConnectionItem;

        AppWindow.SetIcon(App.IconPath);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        Closed += (_, _) => _closed.TrySetResult(_saved);
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private const int GWLP_HWNDPARENT = -8;

    /// <summary>
    /// Shows Settings as a modal window owned by <paramref name="owner"/>: it stays above it,
    /// minimises with it and blocks it until closed. True if the user saved.
    /// </summary>
    public Task<bool> ShowAsync(Window owner)
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var ownerHwnd = WindowNative.GetWindowHandle(owner);
        SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, ownerHwnd);

        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsModal = true;
        AppWindow.SetPresenter(presenter);

        // The design's 880x600, in physical pixels, centred on the owner but kept on its screen
        // (the compact window is narrower than Settings and may sit at the screen edge).
        var scale = GetDpiForWindow(ownerHwnd) / 96.0;
        var (width, height) = ((int)(880 * scale), (int)(600 * scale));
        var o = owner.AppWindow;
        var area = DisplayArea.GetFromWindowId(o.Id, DisplayAreaFallback.Nearest).WorkArea;
        var x = Math.Clamp(o.Position.X + (o.Size.Width - width) / 2, area.X, Math.Max(area.X, area.X + area.Width - width));
        var y = Math.Clamp(o.Position.Y + (o.Size.Height - height) / 2, area.Y, Math.Max(area.Y, area.Y + area.Height - height));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));

        Activate();
        return _closed.Task;
    }

    /// <summary>The theme the user picked last time; Default (follow Windows) if none.</summary>
    public static ElementTheme SavedTheme => ToElementTheme(ConfigurationService.GetUserSetting(SettingNames.Theme));

    private static ElementTheme ToElementTheme(string? value) => value switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    private void ShowStatus(bool ok, string title, string detail)
    {
        StatusDot.Fill = (Brush)Application.Current.Resources[ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCautionBrush"];
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
    }

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var section = (SectionList.SelectedItem as ListViewItem)?.Tag as string;
        ConnectionPanel.Visibility = section == "Connection" ? Visibility.Visible : Visibility.Collapsed;
        DirectoryPanel.Visibility = section == "Directory" ? Visibility.Visible : Visibility.Collapsed;
        AppearancePanel.Visibility = section == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        AboutPanel.Visibility = section == "About" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    // The licensed part of "Active, no guests, licensed" is the shared-mailbox switch, inverted.
    private void UserFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UserFilterBox.SelectedIndex >= 0)
        {
            SharedMailboxesSwitch.IsOn = UserFilterBox.SelectedIndex != 0;
        }
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        var value = (string)((RadioButton)sender).Tag;
        ConfigurationService.SetUserSetting(SettingNames.Theme, value);
        var theme = ToElementTheme(value);
        RootGrid.RequestedTheme = theme; // a separate window, so repaint it too
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode
        };
        _applyTheme(theme);
    }

    // async void: the whole body is inside the try, so no error can escape to the dispatcher.
    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Validate() is { } problem)
            {
                ShowError(problem);
                return;
            }

            ErrorText.Visibility = Visibility.Collapsed;
            TestConnectionButton.IsEnabled = false;
            ShowStatus(false, "Testing…", "Signing in to Microsoft Graph");
            var graph = new GraphService(new AuthService(TenantIdBox.Password.Trim(), ClientIdBox.Password.Trim(), () => WindowNative.GetWindowHandle(this)));
            var domain = await graph.TestConnectionAsync();
            ShowStatus(true, $"Connected to {domain ?? "your directory"}", "Sign-in and directory read succeeded");
        }
        catch (Exception ex)
        {
            Log.Warn(ex, "Test connection failed");
            ShowStatus(false, "Connection failed", ex.Message);
        }
        finally
        {
            TestConnectionButton.IsEnabled = true;
        }
    }

    private string? Validate()
    {
        // The tenant may be a GUID or a domain; the client ID is always a GUID.
        var tenantId = TenantIdBox.Password.Trim();
        return string.IsNullOrEmpty(tenantId) || tenantId.Contains(' ') ? "Enter the Directory (tenant) ID."
            : !Guid.TryParse(ClientIdBox.Password.Trim(), out _) ? "The Application (client) ID must be a GUID."
            : null;
    }

    private void ShowError(string problem)
    {
        ErrorText.Text = problem;
        ErrorText.Visibility = Visibility.Visible;
        SectionList.SelectedItem = ConnectionItem; // show the error if Save was pressed on another section
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_managed)
            {
                if (Validate() is { } problem)
                {
                    ShowError(problem);
                    return;
                }

                var tenantId = TenantIdBox.Password.Trim();
                var clientId = ClientIdBox.Password.Trim();
                ConnectionChanged = tenantId != _config.TenantId || clientId != _config.ClientId || !_config.IsConfigured;
                if (ConnectionChanged)
                {
                    ConfigurationService.SaveUserConfig(tenantId, clientId);
                    Log.Info("Tenant ID and Client ID saved from Settings");
                }
            }

            switch (UserFilterBox.SelectedIndex)
            {
                case 0: SaveFilter("Active", hideGuests: true); break;
                case 1: SaveFilter("Active", hideGuests: false); break;
                case 2: SaveFilter("All", hideGuests: false); break;
            }
            ConfigurationService.SetUserSetting(SettingNames.LicensedOnly, (!SharedMailboxesSwitch.IsOn).ToString());
            ConfigurationService.SetUserSetting(SettingNames.DepartmentFilter, DepartmentBox.SelectedItem as string ?? AllDepartments);
            ConfigurationService.SetUserSetting(SettingNames.AutoRefreshMinutes, (string)((ComboBoxItem)AutoRefreshBox.SelectedItem).Tag);
            ConfigurationService.SetUserSetting(SettingNames.PhotoRefreshHours, (string)((ComboBoxItem)PhotoRefreshBox.SelectedItem).Tag);
            ConfigurationService.SetUserSetting(SettingNames.DefaultView, DefaultViewButtons.SelectedIndex == 1 ? "Compact" : "Large");
            ConfigurationService.SetUserSetting(SettingNames.ShowPhotos, PhotosSwitch.IsOn.ToString());
            ConfigurationService.SetUserSetting(SettingNames.SeasonalThemes, SeasonalSwitch.IsOn.ToString());
            ConfigurationService.SetUserSetting(SettingNames.CloseAction, (string)((ComboBoxItem)CloseActionBox.SelectedItem).Tag);
            ConfigurationService.SetUserSetting(SettingNames.AutoUpdate, (string)((ComboBoxItem)AutoUpdateBox.SelectedItem).Tag);
            _saved = true;
            Close();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save settings");
            ShowError($"Couldn't save the settings: {ex.Message}");
        }
    }

    private static void SaveFilter(string status, bool hideGuests)
    {
        ConfigurationService.SetUserSetting(SettingNames.StatusFilter, status);
        ConfigurationService.SetUserSetting(SettingNames.HideGuests, hideGuests.ToString());
    }
}
