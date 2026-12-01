namespace DayDropCal.Core;

// Only intentional, user-facing calendar errors may be sent to the client.
public sealed class CalendarRuleException(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
