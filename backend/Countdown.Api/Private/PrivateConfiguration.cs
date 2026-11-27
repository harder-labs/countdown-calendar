using Azure.Identity;
using Azure.Storage.Blobs;

namespace Countdown.Api.Private;

public sealed record PrivateOptions(string Origin, int Year, DateOnly Cutoff, string AdminEmail, bool TestMode, string EmailFrom, string? EmailApiKey, string? TestMailbox);

public static class PrivateConfiguration
{
    public static IServiceCollection AddPrivateCalendar(this IServiceCollection services, IConfiguration config, IHostEnvironment environment, string origin, bool test)
    {
        string Required(string key) => !string.IsNullOrWhiteSpace(config[key]) ? config[key]! : throw new InvalidOperationException($"Missing configuration: {key}.");
        var year = config.GetValue<int>("Calendar:Year");
        if (year is < 2000 or > 9998) throw new InvalidOperationException("Calendar:Year must be configured.");
        var cutoff = config.GetValue<DateOnly?>("Calendar:Cutoff") ?? new DateOnly(year, 12, 31);
        if (cutoff < new DateOnly(year, 12, 24) || cutoff > new DateOnly(year + 1, 1, 31)) throw new InvalidOperationException("Invalid season cutoff.");
        var admin = PrivateAccounts.NormalizeEmail(Required("Calendar:AdminEmail")) ?? throw new InvalidOperationException("Invalid bootstrap admin email.");
        var from = test ? "Countdown test <no-reply@example.test>" : Required("Email:From");
        var mailbox = test ? Required("Email:TestMailbox") : null;
        BlobServiceClient storage;
        if (test)
        {
            if (!environment.IsDevelopment() || !new Uri(origin).IsLoopback)
                throw new InvalidOperationException("PrivateTest requires Development and a loopback origin.");
            storage = new BlobServiceClient(Required("Storage:ConnectionString"));
            if (storage.Uri.Scheme != "http" || !(storage.Uri.IsLoopback || storage.Uri.Host == "azurite"))
                throw new InvalidOperationException("PrivateTest must use a local Azurite Blob emulator.");
        }
        else
        {
            if (config["Storage:ConnectionString"] is not null || config["Email:TestMailbox"] is not null)
                throw new InvalidOperationException("Production requires managed identity and a real sender.");
            if (!Uri.TryCreate(Required("Storage:ServiceUri"), UriKind.Absolute, out var serviceUri)
                || serviceUri.Scheme != "https" || serviceUri.UserInfo.Length != 0 || serviceUri.Query.Length != 0 || serviceUri.AbsolutePath != "/")
                throw new InvalidOperationException("Storage:ServiceUri must be an HTTPS Blob service URL.");
            storage = new BlobServiceClient(serviceUri, new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));
        }
        services.AddSingleton(new PrivateOptions(origin, year, cutoff, admin, test, from, test ? null : Required("Email:ApiKey"), mailbox));
        services.AddSingleton(storage);
        services.AddSingleton<BlobDocuments>();
        services.AddSingleton<PrivateAccounts>();
        services.AddSingleton<PrivateMedia>();
        services.AddSingleton<PrivateContent>();
        services.AddSingleton<PrivateCalendars>();
        if (test) services.AddSingleton<IEmailSender, TestMailboxSender>();
        else services.AddHttpClient<IEmailSender, ResendEmailSender>(client =>
        {
            client.BaseAddress = new Uri("https://api.resend.com/");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        return services;
    }
}
