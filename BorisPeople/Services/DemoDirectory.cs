using System.Text.Json;
using BorisPeople.Models;

namespace BorisPeople.Services;

/// <summary>
/// A made-up organisation (Contoso) for screenshots and demos, used when the app is started with
/// --demo. No sign-in and no network: every name, email and number here is fictional. Phone
/// numbers are from the ranges ACMA reserves for fiction ((02) 5550 xxxx and 0491 570 xxx).
/// </summary>
public sealed class DemoDirectory : IDirectoryService
{
    private const string Domain = "contoso.com";

    /// <summary>All demo users by ID.</summary>
    private readonly Dictionary<string, DirectoryUser> _users = [];

    /// <summary>Each user's manager's ID; the managing director has none.</summary>
    private readonly Dictionary<string, string> _managerOf = [];

    public DemoDirectory()
    {
        // Name, title, department, manager, office. Managers are listed before their reports.
        (string Name, string Title, string Department, string? Manager, string Office)[] people =
        [
            ("Olivia Bennett", "Managing Director", "Executive", null, "Sydney"),
            ("Liam Carter", "Chief Operating Officer", "Operations", "Olivia Bennett", "Sydney"),
            ("Priya Raman", "Chief Financial Officer", "Finance", "Olivia Bennett", "Sydney"),
            ("Marcus Webb", "Head of Technology", "IT", "Olivia Bennett", "Sydney"),
            ("Hannah Lee", "People & Culture Manager", "People & Culture", "Olivia Bennett", "Sydney"),
            ("Charlotte King", "Marketing Manager", "Marketing", "Olivia Bennett", "Sydney"),
            ("Jack O'Neill", "State Manager | NSW", "Operations", "Liam Carter", "Sydney"),
            ("Sophie Turner", "State Manager | VIC", "Operations", "Liam Carter", "Melbourne"),
            ("Ethan Brooks", "State Manager | QLD", "Operations", "Liam Carter", "Brisbane"),
            ("Chloe Nguyen", "Project Manager", "Operations", "Jack O'Neill", "Sydney"),
            ("Daniel Harris", "Site Supervisor", "Operations", "Jack O'Neill", "Sydney"),
            ("Mia Thompson", "Estimator", "Operations", "Jack O'Neill", "Sydney"),
            ("Noah Kelly", "Carpenter", "Operations", "Jack O'Neill", "Sydney"),
            ("Ruby Walsh", "Project Coordinator", "Operations", "Jack O'Neill", "Sydney"),
            ("Lucas Martin", "Project Manager", "Operations", "Sophie Turner", "Melbourne"),
            ("Grace Wilson", "Site Supervisor", "Operations", "Sophie Turner", "Melbourne"),
            ("Isaac Clarke", "Carpenter", "Operations", "Sophie Turner", "Melbourne"),
            ("Zara Ahmed", "Project Administrator", "Operations", "Sophie Turner", "Melbourne"),
            ("Oscar Davies", "Project Manager", "Operations", "Ethan Brooks", "Brisbane"),
            ("Ava Robinson", "Claims Coordinator", "Operations", "Ethan Brooks", "Brisbane"),
            ("Henry Scott", "Plumber", "Operations", "Ethan Brooks", "Brisbane"),
            ("Amelia Fraser", "Accounts Payable Officer", "Finance", "Priya Raman", "Sydney"),
            ("William Chen", "Financial Accountant", "Finance", "Priya Raman", "Sydney"),
            ("Isla Patel", "Payroll Officer", "Finance", "Priya Raman", "Sydney"),
            ("Ben Foster", "Systems Engineer", "IT", "Marcus Webb", "Sydney"),
            ("Leah Morgan", "Service Desk Analyst", "IT", "Marcus Webb", "Melbourne"),
            ("Samuel Price", "Developer", "IT", "Marcus Webb", "Sydney"),
            ("Ella Hughes", "Recruitment Advisor", "People & Culture", "Hannah Lee", "Sydney"),
            ("Thomas Reid", "WHS Advisor", "People & Culture", "Hannah Lee", "Brisbane"),
            ("Jasmine Lopez", "Graphic Designer", "Marketing", "Charlotte King", "Sydney"),
            ("Jordan Blake", "Carpenter", "Operations", "Daniel Harris", "Sydney"),
        ];

        for (var i = 0; i < people.Length; i++)
        {
            var (name, title, department, manager, office) = people[i];
            var user = Person(i, name, $"{name.ToLowerInvariant().Replace(' ', '.').Replace("'", "")}@{Domain}");
            user.JobTitle = title;
            user.Department = department;
            user.OfficeLocation = office;
            user.MobilePhone = $"0491 570 {110 + i * 7:000}";
            // Leave some business phones empty so the "â€”" placeholder shows too.
            user.BusinessPhones = i % 3 == 0 ? [] : [$"(02) 5550 {1000 + i * 37:0000}"];
            if (manager is not null)
            {
                _managerOf[user.Id] = _users.Values.First(u => u.DisplayName == manager).Id;
            }
        }

        // Accounts the filters exist for: a leaver, a guest and two shared mailboxes.
        _users.Values.First(u => u.DisplayName == "Jordan Blake").AccountEnabled = false;

        var guest = Person(100, "Alex Morgan (Fabrikam)", "alex.morgan@fabrikam.com");
        guest.UserType = "Guest";
        guest.JobTitle = "Consultant";
        _managerOf[guest.Id] = _users.Values.First(u => u.DisplayName == "Marcus Webb").Id;

        foreach (var (id, name, mail) in new[] { (101, "Accounts Payable", "accounts"), (102, "Reception", "reception") })
        {
            Person(id, name, $"{mail}@{Domain}").AssignedLicenses = []; // no licence, as a shared mailbox has
        }
    }

    /// <summary>Creates a licensed, enabled member and adds it to the directory.</summary>
    private DirectoryUser Person(int number, string name, string mail)
    {
        var user = new DirectoryUser
        {
            Id = $"demo-{number}",
            DisplayName = name,
            Mail = mail,
            UserPrincipalName = mail,
            AccountEnabled = true,
            UserType = "Member",
            AssignedLicenses = [JsonDocument.Parse("{}").RootElement]
        };
        _users[user.Id] = user;
        return user;
    }

    /// <inheritdoc />
    public string? AccountDomain => Domain;

    /// <inheritdoc />
    public Task<List<DirectoryUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_users.Values.OrderBy(u => u.DisplayNameOrFallback, StringComparer.CurrentCultureIgnoreCase).ToList());

    /// <inheritdoc />
    public Task<List<DirectoryUser>> GetManagementChainAsync(string userId, CancellationToken cancellationToken = default)
    {
        var chain = new List<DirectoryUser>();
        for (var id = userId; _managerOf.TryGetValue(id, out var managerId); id = managerId)
        {
            chain.Insert(0, _users[managerId]); // walking up, so each manager goes in front
        }
        return Task.FromResult(chain);
    }

    /// <inheritdoc />
    public Task<List<DirectoryUser>> GetDirectReportsAsync(string userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_managerOf.Where(m => m.Value == userId).Select(m => _users[m.Key])
            .OrderBy(u => u.DisplayNameOrFallback, StringComparer.CurrentCultureIgnoreCase).ToList());

    /// <summary>A mix of availabilities, the same for a person every time.</summary>
    public Task<Dictionary<string, string>> GetPresencesAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken = default)
    {
        string[] cycle = ["Available", "Busy", "Away", "Available", "DoNotDisturb", "Offline", "InAMeeting", "Available"];
        return Task.FromResult(userIds.ToDictionary(id => id, id => cycle[(id.Length + id[^1]) % cycle.Length], StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Ethan Brooks is on leave, with the kind of HTML Outlook writes for a reply.</summary>
    public Task<AutomaticReply?> GetAutomaticReplyAsync(string mail, CancellationToken cancellationToken = default)
    {
        if (mail != $"ethan.brooks@{Domain}")
        {
            return Task.FromResult<AutomaticReply?>(null);
        }

        var back = DateTime.Today.AddDays(10);
        var html = $"<html><head><style>p {{ margin: 0 }}</style></head><body><p>Hi,</p><p>I&#39;m on leave and back on {back:dddd d MMMM}, " +
                   "with limited access to email.</p><p>For anything urgent, please contact Oscar Davies.</p></body></html>";
        return Task.FromResult<AutomaticReply?>(new AutomaticReply(AutomaticReply.PlainText(html), back.AddDays(-1).AddHours(17)));
    }

    /// <summary>From the office: Brisbane has no daylight saving, the guest is in London.</summary>
    public Task<TimeZoneInfo?> GetTimeZoneAsync(string mail, CancellationToken cancellationToken = default)
    {
        var user = _users.Values.FirstOrDefault(u => u.Mail == mail);
        var id = user?.IsGuest == true ? "GMT Standard Time"
            : user?.OfficeLocation == "Brisbane" ? "E. Australia Standard Time"
            : "AUS Eastern Standard Time";
        return Task.FromResult<TimeZoneInfo?>(TimeZoneInfo.FindSystemTimeZoneById(id));
    }

    /// <summary>No photos: everyone shows coloured initials.</summary>
    public Task<byte[]?> GetUserPhotoBytesAsync(string userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<byte[]?>(null);
}
