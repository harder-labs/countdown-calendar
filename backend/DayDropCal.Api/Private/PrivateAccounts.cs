using DayDropCal.Core;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace DayDropCal.Api.Private;

public sealed record LoginLink(string Hash, DateTimeOffset ExpiresAt, string ReturnPath);
public sealed record LoginSession(string Hash, DateTimeOffset ExpiresAt, string Role);
public sealed record AccountIndex(string AccountId);
public sealed class Account
{
    public required string Id { get; init; }
    public required string Email { get; init; }
    public required string DisplayName { get; set; }
    public required string Role { get; init; }
    public string TimeZone { get; set; } = "UTC";
    public bool Active { get; set; } = true;
    public bool IsTest { get; init; }
    public DateTimeOffset? TestNow { get; set; }
    public int ProgressVersion { get; set; }
    public int ProfileRevision { get; set; }
    public bool AutomaticEmail { get; set; } = true;
    public bool ReminderEmail { get; set; }
    public bool ReminderPush { get; set; }
    public LoginLink? Link { get; set; }
    public List<LoginSession> Sessions { get; set; } = [];
    public List<DateTimeOffset> LinkRequests { get; set; } = [];
}

public sealed record LinkRequest(string? Email, string? Purpose, string? ReturnPath);
public sealed record ExchangeRequest(string? Token, string? Purpose);
public sealed record ExchangeResult(string AccountId, string Secret, string ReturnPath, DateTimeOffset ExpiresAt, string Role);
public sealed record CreateRecipient(string? Email, string? DisplayName, string? TimeZone, bool IsTest = false, DateTimeOffset? TestNow = null);
public sealed record UpdateRecipient(string? DisplayName, string? TimeZone, bool Active, bool AutomaticEmail, int? ProfileRevision = null);
public sealed record CreateAdministrator(string? Email, string? DisplayName);
public sealed record AdministratorAccess(bool Active);
public sealed record SetTestClock(DateTimeOffset? TestNow);

public sealed class PrivateAccounts(BlobDocuments blobs, PrivateOptions options, IEmailSender email, TimeProvider time, ILogger<PrivateAccounts> logger)
{
    private const string BootstrapId = "00000000000000000000000000000001";
    public const string Recipient = "recipient";
    public const string Admin = "admin";
    private static string Key(string id) => $"accounts/{id}.json";
    private static string EmailKey(string email) => "recipient-index/" + Hash(email) + ".json";
    private static string AdminEmailKey(string email) => "admin-index/" + Hash(email) + ".json";
    public static bool IsOwner(Account account) => account.Role == Admin && account.Id == BootstrapId;

    public async Task InitializeAsync()
    {
        foreach (var name in new[] { "content", "media", "state" })
        {
            if (options.TestMode) await blobs.Container(name).CreateIfNotExistsAsync();
            else if (!(await blobs.Container(name).ExistsAsync()).Value)
                throw new InvalidOperationException($"Required private Blob container '{name}' does not exist.");
        }
        await blobs.Change<Account, bool>("state", Key(BootstrapId), current =>
        {
            if (current is not null)
            {
                if (current.Role != Admin || current.Email != options.AdminEmail)
                    throw new InvalidOperationException("Bootstrap administrator does not match the existing account.");
                return (null, true);
            }
            return (new Account { Id = BootstrapId, Email = options.AdminEmail, DisplayName = "Calendar administrator", Role = Admin }, true);
        });
    }

    public static string? NormalizeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254) return null;
        value = value.Trim().ToLowerInvariant();
        return MailAddress.TryCreate(value, out var address) && address.Address == value ? value : null;
    }

    public static bool ValidId(string? id) => id is not null && Guid.TryParseExact(id, "N", out _) && id == id.ToLowerInvariant();
    private static bool ValidRole(string? role) => role is Recipient or Admin;
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    private static bool EqualHash(string expected, string actual) =>
        expected.Length == 64 && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));

    private static (string Id, string Secret)? ParseToken(string? token)
    {
        if (token is null || token.Length != 97 || token[32] != '.') return null;
        var id = token[..32]; var secret = token[33..];
        return ValidId(id) && secret.All(Uri.IsHexDigit) ? (id, secret) : null;
    }

    public async Task<IReadOnlyList<Account>> List(CancellationToken ct = default)
    {
        var keys = await blobs.Keys("state", "accounts/", ct);
        var docs = await Task.WhenAll(keys.Select(key => blobs.Read<Account>("state", key, ct)));
        return docs.Where(d => d is not null).Select(d => d!.Value).ToArray();
    }
    public async Task<Account?> FindRecipient(string id, CancellationToken ct)
    {
        if (!ValidId(id)) return null;
        var account = (await blobs.Read<Account>("state", Key(id), ct))?.Value;
        return account?.Role == Recipient ? account : null;
    }

    public async Task RequestLink(LinkRequest request, CancellationToken ct)
    {
        var normalized = NormalizeEmail(request.Email);
        if (normalized is null || !ValidRole(request.Purpose)) return;
        var accountId = request.Purpose == Admin
            ? normalized == options.AdminEmail ? BootstrapId : (await blobs.Read<AccountIndex>("state", AdminEmailKey(normalized), ct))?.Value.AccountId
            : (await blobs.Read<AccountIndex>("state", EmailKey(normalized), ct))?.Value.AccountId;
        if (accountId is null) return;
        var account = (await blobs.Read<Account>("state", Key(accountId), ct))?.Value;
        if (account is null || !account.Active || account.Role != request.Purpose || account.Email != normalized) return;
        var secret = Secret();
        var hash = Hash(secret);
        var now = time.GetUtcNow();
        var returnPath = SafeReturnPath(request.ReturnPath, account.Role, options.Year);
        var issued = await blobs.Change<Account, bool>("state", Key(account.Id), current =>
        {
            if (current is null || !current.Active || current.Role != account.Role || current.Email != normalized) return (null, false);
            current.LinkRequests.RemoveAll(at => at <= now.AddHours(-1));
            if (current.LinkRequests.Count >= 5 || current.LinkRequests.Any(at => at > now.AddSeconds(-60))) return (null, false);
            current.LinkRequests.Add(now);
            current.Link = new(hash, options.PreviewMode ? now.AddHours(24) : now.AddMinutes(15), returnPath);
            return (current, true);
        }, ct);
        if (!issued) return;
        var link = $"{options.Origin}/auth/confirm#token={account.Id}.{secret}&purpose={account.Role}";
        try
        {
            await email.Send(account.Email, "Your DayDropCal sign-in link",
                $"Open this link to sign in to DayDropCal. It expires in {(options.PreviewMode ? "24 hours (preview only)" : "15 minutes")}.\n\n{link}\n\nIf you did not request this link, ignore this email.",
                "login-" + hash, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            // Never reveal whether an account exists or log an address, link or provider response.
            logger.LogWarning("A sign-in email could not be submitted.");
        }
    }

    public async Task<ExchangeResult?> Exchange(ExchangeRequest request, CancellationToken ct)
    {
        var token = ParseToken(request.Token);
        if (token is null || !ValidRole(request.Purpose)) return null;
        var (id, secret) = token.Value;
        var hash = Hash(secret);
        var sessionSecret = Secret();
        var sessionHash = Hash(sessionSecret);
        return await blobs.Change<Account, ExchangeResult?>("state", Key(id), current =>
        {
            var now = time.GetUtcNow();
            if (current is null || !current.Active || current.Role != request.Purpose
                || current.Link is not { } link || link.ExpiresAt <= now || !EqualHash(link.Hash, hash)) return (null, null);
            var expires = current.Role == Admin ? now.AddHours(24) : now.AddDays(60);
            current.Link = null;
            current.Sessions.RemoveAll(session => session.ExpiresAt <= now);
            // Bound storage while allowing multiple phones and browsers.
            if (current.Sessions.Count >= 20) current.Sessions.RemoveAt(0);
            current.Sessions.Add(new(sessionHash, expires, current.Role));
            return (current, new ExchangeResult(current.Id, sessionSecret, link.ReturnPath, expires, current.Role));
        }, ct);
    }

    public string CookieName(string role) => (options.TestMode ? "countdown-test-" : "__Host-countdown-") + role;
    public CookieOptions CookieOptions(DateTimeOffset? expires = null) => new()
    {
        Secure = !options.TestMode || options.Origin.StartsWith("https://", StringComparison.Ordinal),
        HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires, IsEssential = true
    };

    public async Task<Account?> Resolve(HttpContext context, string role)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName(role), out var value) || ParseToken(value) is not { } token) return null;
        var account = (await blobs.Read<Account>("state", Key(token.Id), context.RequestAborted))?.Value;
        var hash = Hash(token.Secret);
        return account is { Active: true } && account.Role == role && account.Sessions.Any(s => s.Role == role && s.ExpiresAt > time.GetUtcNow() && EqualHash(s.Hash, hash)) ? account : null;
    }

    public async Task Logout(HttpContext context, string role)
    {
        if (context.Request.Cookies.TryGetValue(CookieName(role), out var value) && ParseToken(value) is { } token)
        {
            var hash = Hash(token.Secret);
            await blobs.Change<Account, bool>("state", Key(token.Id), current =>
            {
                if (current is null || current.Role != role || current.Sessions.RemoveAll(s => EqualHash(s.Hash, hash)) == 0) return (null, false);
                return (current, true);
            }, context.RequestAborted);
        }
        context.Response.Cookies.Delete(CookieName(role), CookieOptions());
    }

    public async Task<Account> CreateAdmin(CreateAdministrator input, CancellationToken ct)
    {
        var address = NormalizeEmail(input.Email) ?? throw new CalendarRuleException("Enter a valid email.");
        if (options.PreviewMode && !address.EndsWith(".test", StringComparison.Ordinal))
            throw new CalendarRuleException("Use a fictional .test email in this preview.");
        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Length > 100)
            throw new CalendarRuleException("Enter the administrator's display name.");
        if (address == options.AdminEmail) throw new CalendarRuleException("That email is already the owner.", 409);
        // Administrator and recipient indexes are intentionally separate.
        var id = await blobs.Change<AccountIndex, string>("state", AdminEmailKey(address), current =>
        {
            if (current is not null) return (null, current.AccountId);
            var randomId = Guid.NewGuid().ToString("N");
            return (new AccountIndex(randomId), randomId);
        }, ct);
        var account = new Account { Id = id, Email = address, DisplayName = input.DisplayName.Trim(), Role = Admin };
        if (!await blobs.Write("state", Key(id), account, ct: ct))
            throw new CalendarRuleException("That administrator already exists. Restore access if it was removed.", 409);
        return account;
    }

    public async Task<Account?> SetAdminAccess(string id, bool active, CancellationToken ct)
    {
        if (!ValidId(id)) return null;
        if (id == BootstrapId) throw new CalendarRuleException("The owner cannot be removed.", 409);
        return await blobs.Change<Account, Account?>("state", Key(id), current =>
        {
            if (current is null || current.Role != Admin) return (null, null);
            if (current.Active == active) return (null, current);
            current.Active = active;
            // A restored administrator must request a fresh sign-in link.
            current.Link = null;
            current.Sessions.Clear();
            current.LinkRequests.Clear();
            return (current, current);
        }, ct);
    }

    public async Task<Account> Create(CreateRecipient input, CancellationToken ct)
    {
        var emailAddress = NormalizeEmail(input.Email) ?? throw new CalendarRuleException("Enter a valid email.");
        if (options.PreviewMode && !emailAddress.EndsWith(".test", StringComparison.Ordinal)) throw new CalendarRuleException("Use a fictional .test email in this preview.");
        ValidateProfile(input.DisplayName, input.TimeZone);
        if (!input.IsTest && input.TestNow is not null) throw new CalendarRuleException("Only a test calendar can have a simulated clock.");
        // The index claims a random ID for this email. If a write is interrupted, a later retry can finish it.
        var id = await blobs.Change<AccountIndex, string>("state", EmailKey(emailAddress), current =>
        {
            if (current is not null) return (null, current.AccountId);
            var randomId = Guid.NewGuid().ToString("N");
            return (new AccountIndex(randomId), randomId);
        }, ct);
        var account = new Account { Id = id, Email = emailAddress, DisplayName = input.DisplayName!.Trim(), Role = Recipient,
            TimeZone = input.TimeZone!, IsTest = input.IsTest, TestNow = input.TestNow?.ToUniversalTime() };
        if (!await blobs.Write("state", Key(id), account, ct: ct)) throw new CalendarRuleException("A recipient already uses that email.", 409);
        return account;
    }

    public async Task<Account?> Update(string id, UpdateRecipient input, CancellationToken ct)
    {
        ValidateProfile(input.DisplayName, input.TimeZone);
        return await ChangeRecipient(id, current =>
        {
            var name = input.DisplayName!.Trim();
            var identical = current.DisplayName == name && current.TimeZone == input.TimeZone
                && current.Active == input.Active && current.AutomaticEmail == input.AutomaticEmail;
            if (identical) return;
            if (current.ProfileRevision != (input.ProfileRevision ?? 0))
                throw new CalendarRuleException("Another administrator or the recipient changed these settings. Refresh the recipient list before saving.", 409);
            if (!current.IsTest && current.TimeZone != input.TimeZone && time.GetUtcNow() >= new DateTimeOffset(options.Year, 12, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-1))
                throw new CalendarRuleException("A live recipient's time zone is frozen during the season.", 409);
            current.DisplayName = name;
            current.ProfileRevision = checked(current.ProfileRevision + 1);
            current.TimeZone = input.TimeZone!;
            current.Active = input.Active;
            current.AutomaticEmail = input.AutomaticEmail;
            if (!current.Active) { current.Link = null; current.Sessions.Clear(); }
        }, ct);
    }
    public Task<Account?> SetClock(string id, SetTestClock input, CancellationToken ct) => ChangeRecipient(id, current =>
    {
        if (!current.IsTest) throw new CalendarRuleException("Only test calendars have a simulated clock.", 409);
        current.TestNow = input.TestNow?.ToUniversalTime();
    }, ct);
    public Task<Account?> ResetTest(string id, CancellationToken ct) => ChangeRecipient(id, current =>
    {
        if (!current.IsTest) throw new CalendarRuleException("Only test calendars can be reset.", 409);
        current.ProgressVersion = checked(current.ProgressVersion + 1);
    }, ct);
    public Task<Account?> Revoke(string id, CancellationToken ct) => ChangeRecipient(id, current =>
    {
        current.Link = null; current.Sessions.Clear();
    }, ct);
    public Task<Account?> SetAutomaticEmail(string id, bool enabled, CancellationToken ct) => ChangeRecipient(id, current =>
    {
        if (current.AutomaticEmail == enabled) return;
        current.AutomaticEmail = enabled;
        current.ProfileRevision = checked(current.ProfileRevision + 1);
    }, ct);

    public Task<Account?> SetReminders(string id, bool email, bool push, CancellationToken ct) => ChangeRecipient(id, current =>
    {
        current.ReminderEmail = email;
        current.ReminderPush = push;
    }, ct);
    public string? SessionHash(HttpContext context) => context.Request.Cookies.TryGetValue(CookieName(Recipient), out var value) && ParseToken(value) is { } token ? Hash(token.Secret) : null;

    private async Task<Account?> ChangeRecipient(string id, Action<Account> action, CancellationToken ct)
    {
        if (!ValidId(id)) return null;
        return await blobs.Change<Account, Account?>("state", Key(id), current =>
        {
            if (current is null || current.Role != Recipient) return (null, null);
            action(current);
            return (current, current);
        }, ct);
    }

    private static void ValidateProfile(string? name, string? zone)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || zone is null || zone.Length > 100 || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            throw new CalendarRuleException("A display name and valid IANA time zone are required.");
    }

    private static string SafeReturnPath(string? path, string role, int year)
    {
        if (role == Admin) return "/admin";
        if (path == "/settings" || path == $"/years/{year}") return path;
        if (path is not null && path.StartsWith($"/years/{year}/days/", StringComparison.Ordinal)
            && int.TryParse(path.Split('/').Last(), out var day) && day is >= 1 and <= 24)
            return $"/years/{year}/days/{day}";
        return $"/years/{year}";
    }
}
