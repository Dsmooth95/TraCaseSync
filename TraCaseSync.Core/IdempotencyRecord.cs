namespace TraCaseSync.Core;

public sealed class IdempotencyRecord
{
    public required string Key { get; set; }
    public required string BodyHash { get; set; }
    public int? Status { get; set; }
    public string? ResponseJson { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
