namespace TraCaseSync.Core;

public sealed record ApiSecurityOptions(string? ApiKey, string? WebhookSecret, string? PreviousWebhookSecret = null);
