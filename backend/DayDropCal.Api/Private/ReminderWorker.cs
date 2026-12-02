namespace DayDropCal.Api.Private;

public sealed class ReminderWorker(PrivateAccounts accounts, PrivateCalendars calendars, PrivateContent content, PrivateOptions options, DeliveryCoordinator deliveries,
    CalendarPush push, IEmailSender sender, TimeProvider time, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
        do
        {
            try { await Sweep(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception) { logger.LogWarning("Calendar reminder sweep failed; will retry."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
    private async Task Sweep(CancellationToken ct)
    {
        var publication = (await content.Published(ct))?.Content;
        if (publication is null) return;
        foreach (var account in await accounts.List(ct))
        {
            if (!account.Active || account.Role != PrivateAccounts.Recipient) continue;
            await calendars.RetryOpenedEmails(account, publication, ct);
            var now = TimeZoneInfo.ConvertTime(account.IsTest && account.TestNow is { } simulated ? simulated : time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(account.TimeZone));
            if (now.Year != options.Year || now.Month != 12 || now.Day > 24 || now.Hour is < 8 or >= 12 || !(account.ReminderEmail || account.ReminderPush)) continue;
            if (PrivateCalendars.DayFromPublication(account, options.Year, now.Day, publication) is not { Definition.Blocks.Count: > 0 }) continue;
            var path = $"/years/{options.Year}/days/{now.Day}";
            var identity = $"{account.Id}/{account.ProgressVersion}/{now:yyyy-MM-dd}";
            if (account.ReminderEmail)
            {
                var id = DeliveryCoordinator.Id("reminder", identity);
                await deliveries.Run(id, token => sender.Send(account.Email, "A new DayDropCal door is waiting", $"Open your calendar: {options.Origin}{path}", id, token), ct);
            }
            if (account.ReminderPush) await push.Send(account, null, identity, path, false, ct);
        }
    }
}
