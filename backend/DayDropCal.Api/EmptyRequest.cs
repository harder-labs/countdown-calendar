namespace DayDropCal.Api;

// Actions with no input accept an absent body or consume legacy empty JSON before replying.
public sealed record EmptyRequest;
