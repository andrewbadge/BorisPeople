using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DirectoryViewer.Models;

public sealed class DirectoryUser : INotifyPropertyChanged
{
    private BitmapImage? _photo;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("mail")]
    public string? Mail { get; set; }

    [JsonPropertyName("userPrincipalName")]
    public string? UserPrincipalName { get; set; }

    [JsonPropertyName("jobTitle")]
    public string? JobTitle { get; set; }

    [JsonPropertyName("department")]
    public string? Department { get; set; }

    [JsonPropertyName("businessPhones")]
    public List<string>? BusinessPhones { get; set; }

    [JsonPropertyName("mobilePhone")]
    public string? MobilePhone { get; set; }

    [JsonPropertyName("officeLocation")]
    public string? OfficeLocation { get; set; }

    [JsonPropertyName("manager")]
    public DirectoryUser? Manager { get; set; }

    [JsonIgnore]
    public BitmapImage? Photo
    {
        get => _photo;
        set
        {
            if (!ReferenceEquals(_photo, value))
            {
                _photo = value;
                OnPropertyChanged();
            }
        }
    }

    [JsonIgnore]
    public string DisplayNameOrFallback =>
        !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : (Mail ?? UserPrincipalName ?? Id);

    [JsonIgnore]
    public string PrimaryBusinessPhone =>
        BusinessPhones is { Count: > 0 } && !string.IsNullOrWhiteSpace(BusinessPhones[0])
            ? string.Join(", ", BusinessPhones.Where(p => !string.IsNullOrWhiteSpace(p)))
            : "—";

    [JsonIgnore]
    public string JobTitleOrFallback =>
        !string.IsNullOrWhiteSpace(JobTitle) ? JobTitle : "—";

    [JsonIgnore]
    public string DepartmentOrFallback =>
        !string.IsNullOrWhiteSpace(Department) ? Department : "—";

    [JsonIgnore]
    public string MailOrFallback =>
        !string.IsNullOrWhiteSpace(Mail) ? Mail : "—";

    [JsonIgnore]
    public string MobilePhoneOrFallback =>
        !string.IsNullOrWhiteSpace(MobilePhone) ? MobilePhone : "—";

    [JsonIgnore]
    public string OfficeLocationOrFallback =>
        !string.IsNullOrWhiteSpace(OfficeLocation) ? OfficeLocation : "—";

    [JsonIgnore]
    public string Subtitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(JobTitle) && !string.IsNullOrWhiteSpace(Department))
            {
                return $"{JobTitle} • {Department}";
            }
            if (!string.IsNullOrWhiteSpace(JobTitle))
            {
                return JobTitle;
            }
            if (!string.IsNullOrWhiteSpace(Department))
            {
                return Department;
            }
            return Mail ?? string.Empty;
        }
    }

    [JsonIgnore]
    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DisplayName))
            {
                return "?";
            }

            var parts = DisplayName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (parts.Length == 0)
            {
                return "?";
            }

            if (parts.Length == 1)
            {
                return parts[0][..1].ToUpperInvariant();
            }

            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed class GraphListResponse<T>
{
    [JsonPropertyName("value")]
    public List<T> Value { get; set; } = [];

    [JsonPropertyName("@odata.nextLink")]
    public string? NextLink { get; set; }
}

public sealed class OrgChainItem
{
    public required DirectoryUser User { get; init; }
    public required string RoleLabel { get; init; }
    public bool IsCurrentSelection { get; init; }
    public bool ShowConnectorBelow { get; init; }
    public Visibility ConnectorVisibility => ShowConnectorBelow ? Visibility.Visible : Visibility.Collapsed;
}
