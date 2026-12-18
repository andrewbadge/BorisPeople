using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BorisPeople.Models;

public sealed class DirectoryUser : INotifyPropertyChanged
{
    private BitmapImage? _photo;
    private string? _presence;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("accountEnabled")]
    public bool? AccountEnabled { get; set; }

    [JsonPropertyName("userType")]
    public string? UserType { get; set; }

    // Only the count matters, so the entries' shape (skuId, disabledPlans) isn't modelled.
    [JsonPropertyName("assignedLicenses")]
    public List<System.Text.Json.JsonElement>? AssignedLicenses { get; set; }

    // Shared, room and equipment mailboxes normally have no licence. Null = Graph omitted it: don't hide.
    [JsonIgnore]
    public bool IsLicensed => AssignedLicenses is null || AssignedLicenses.Count > 0;

    [JsonIgnore]
    public bool IsGuest => string.Equals(UserType, "Guest", StringComparison.OrdinalIgnoreCase);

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

    /// <summary>
    /// Teams availability from Graph (Available, Busy, Away, Offline, ...), or null when unknown:
    /// not fetched, or no Presence.Read.All. Fetched for the people on the contact card only.
    /// </summary>
    [JsonIgnore]
    public string? Presence
    {
        get => _presence;
        set
        {
            if (_presence != value)
            {
                _presence = value;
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

    /// <summary>Chip on the contact card: Member or Guest, plus Disabled when sign-in is blocked.</summary>
    [JsonIgnore]
    public string KindLabel => (IsGuest ? "Guest" : "Member") + (AccountEnabled == false ? " · Disabled" : "");

    /// <summary>List group: first letter of the name, or "#" for anything else.</summary>
    [JsonIgnore]
    public string GroupKey
    {
        get
        {
            var first = DisplayNameOrFallback.FirstOrDefault();
            return char.IsLetter(first) ? char.ToUpperInvariant(first).ToString() : "#";
        }
    }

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
    public bool HasMail => !string.IsNullOrWhiteSpace(Mail);

    [JsonIgnore]
    public bool HasDepartment => !string.IsNullOrWhiteSpace(Department);

    /// <summary>Shows the job title's copy button only when there is a title to copy.</summary>
    [JsonIgnore]
    public bool HasJobTitle => !string.IsNullOrWhiteSpace(JobTitle);

    /// <summary>Number for the Call button: mobile first, then the first business phone.</summary>
    [JsonIgnore]
    public string? CallNumber =>
        !string.IsNullOrWhiteSpace(MobilePhone) ? MobilePhone
        : BusinessPhones?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));

    [JsonIgnore]
    public bool HasCallNumber => CallNumber is not null;

    /// <summary>Teams identifies people by UPN, which is usually but not always their email.</summary>
    [JsonIgnore]
    public string? ChatAddress => !string.IsNullOrWhiteSpace(UserPrincipalName) ? UserPrincipalName : Mail;

    [JsonIgnore]
    public bool HasChatAddress => !string.IsNullOrWhiteSpace(ChatAddress);

    /// <summary>The name, which list rows use as their accessible name (screen readers, UI Automation).</summary>
    public override string ToString() => DisplayNameOrFallback;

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
    public bool IsNotCurrentSelection => !IsCurrentSelection;
    public bool ShowConnectorBelow { get; init; }
}

/// <summary>A letter group in the people list ("A", "B", ...).</summary>
public sealed class UserGroup(string key, IEnumerable<DirectoryUser> users) : List<DirectoryUser>(users)
{
    public string Key { get; } = key;
}

/// <summary>One labelled value on the contact card (Email, Mobile, ...).</summary>
public sealed class ContactField
{
    public required string Label { get; init; }
    public string? Value { get; init; }
    public bool IsLink { get; init; }
    public Uri? LinkUri { get; init; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Value);
    public bool HasValue => !IsEmpty;
    public string DisplayValue => IsEmpty ? "—" : Value!;
    public bool ShowAsLink => IsLink && !IsEmpty;
    public bool ShowAsText => !IsLink && !IsEmpty;
}

/// <summary>Someone's automatic reply ("out of office") while it is on.</summary>
/// <param name="Message">The reply as plain text.</param>
/// <param name="Until">When it is scheduled to end (local time), if it is scheduled.</param>
public sealed record AutomaticReply(string Message, DateTime? Until)
{
    /// <summary>"Out of office until Mon 5 Jan", or just "Out of office" when there is no end date.</summary>
    public string Title => Until is { } until ? $"Out of office until {until:ddd d MMM}" : "Out of office";

    /// <summary>
    /// Automatic replies are HTML (often a whole Outlook page with styles). This keeps the words:
    /// line breaks for paragraphs and breaks, no tags, entities decoded, blank lines squeezed.
    /// </summary>
    public static string PlainText(string html)
    {
        var text = Regex.Replace(html, @"<(style|head|script)[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<(br|/p|/div)[^>]*>", "\n", RegexOptions.IgnoreCase);
        text = System.Net.WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
        text = Regex.Replace(text, @"[ \t\u00A0]+", " ");
        return Regex.Replace(text, @"\s*\n\s*", "\n").Trim();
    }
}

/// <summary>
/// The selected person, shared by the large and compact layouts. Each property is replaced
/// whole, so one PropertyChanged per property is enough for x:Bind.
/// </summary>
public sealed class PersonDetail : INotifyPropertyChanged
{
    private DirectoryUser? _user;
    private List<ContactField> _fields = [];
    private List<OrgChainItem> _chain = [];
    private List<DirectoryUser> _reports = [];
    private DirectoryUser? _manager;
    private bool _isLoadingRelationships;
    private AutomaticReply? _automaticReply;

    public event PropertyChangedEventHandler? PropertyChanged;

    public DirectoryUser? User { get => _user; set => Set(ref _user, value, nameof(User), nameof(HasUser), nameof(NoUser), nameof(TitleAndDepartment)); }
    public List<ContactField> Fields { get => _fields; set => Set(ref _fields, value, nameof(Fields)); }
    public List<OrgChainItem> Chain { get => _chain; set => Set(ref _chain, value, nameof(Chain), nameof(ChainEmails), nameof(CanCopyChainEmails)); }
    public List<DirectoryUser> Reports { get => _reports; set => Set(ref _reports, value, nameof(Reports), nameof(ReportsHeader), nameof(NoReports)); }
    public DirectoryUser? Manager { get => _manager; set => Set(ref _manager, value, nameof(Manager), nameof(HasManager)); }
    public bool IsLoadingRelationships { get => _isLoadingRelationships; set => Set(ref _isLoadingRelationships, value, nameof(IsLoadingRelationships), nameof(ReportsHeader), nameof(NoReports), nameof(CanCopyChainEmails)); }

    /// <summary>The selected person's automatic reply while it is on; null otherwise or without Mail.Read.</summary>
    public AutomaticReply? AutomaticReply { get => _automaticReply; set => Set(ref _automaticReply, value, nameof(AutomaticReply), nameof(HasAutomaticReply), nameof(AutomaticReplyTitle), nameof(AutomaticReplyMessage)); }

    public bool HasAutomaticReply => _automaticReply is not null;
    public string AutomaticReplyTitle => _automaticReply?.Title ?? string.Empty;
    public string AutomaticReplyMessage => _automaticReply?.Message ?? string.Empty;

    public bool HasUser => _user is not null;
    public bool NoUser => _user is null;
    public bool HasManager => _manager is not null;
    public bool NoReports => !_isLoadingRelationships && _reports.Count == 0;
    /// <summary>The reporting line's addresses, top manager first and the selected person last, "; "-separated to paste into Outlook's To box.</summary>
    public string ChainEmails => string.Join("; ", _chain.Where(c => c.User.HasMail).Select(c => c.User.Mail));

    /// <summary>Copying waits for the whole chain to load, and needs at least one address.</summary>
    public bool CanCopyChainEmails => !_isLoadingRelationships && ChainEmails.Length > 0;

    public string ReportsHeader => _isLoadingRelationships ? "Direct reports" : $"Direct reports · {_reports.Count}";

    public string TitleAndDepartment => string.Join(" · ",
        new[] { _user?.JobTitle, _user?.Department }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private void Set<T>(ref T field, T value, params string[] names)
    {
        field = value;
        foreach (var name in names)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
