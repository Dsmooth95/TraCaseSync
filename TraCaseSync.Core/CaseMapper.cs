using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TraCaseSync.Core;

// Failure reasons never include source values, so they are safe to log and store.
public static partial class CaseMapper
{
    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];

    [GeneratedRegex("^(?:LGX-)?([0-9]+)$")]
    private static partial Regex CaseNumberPattern();

    public static MapResult Map(LegacyCase source)
    {
        var reasons = new List<string>();

        var id = NormalizeCaseNumber(source.CaseNumber);
        if (id is null) reasons.Add("invalid case number");

        var name = string.Join(' ', (source.ClientName ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) reasons.Add("empty client name");

        var amountText = (source.DebtAmount ?? "").Replace("$", "").Replace(",", "");
        if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            reasons.Add("debt amount is not a number");
        else if (amount <= 0)
            reasons.Add("debt amount is not positive");

        CaseStatus? status = source.StatusCode?.Trim().ToUpperInvariant() switch
        {
            "OPEN" => CaseStatus.New,
            "PEND" => CaseStatus.Verified,
            "ASGN" => CaseStatus.Assigned,
            "CLSD" => CaseStatus.Closed,
            _ => null,
        };
        if (status is null) reasons.Add("unknown status code");

        var modified = ParseDate(source.LastModified);
        if (modified is null) reasons.Add("invalid last modified date");

        if (reasons.Count > 0) return new MapResult.Failure(reasons);

        var agent = string.IsNullOrWhiteSpace(source.AgentCode) ? null : source.AgentCode.Trim();
        var hash = ComputeHash(id!, name, amount);
        return new MapResult.Success(new CrmCaseDto(id!, name, amount, status!.Value, agent, modified!.Value, hash));
    }

    public static string? NormalizeCaseNumber(string? raw)
    {
        var match = CaseNumberPattern().Match((raw ?? "").Trim().ToUpperInvariant());
        return match.Success ? "LGX-" + match.Groups[1].Value : null;
    }

    public static DateTime? ParseDate(string? raw) =>
        DateTimeOffset.TryParseExact((raw ?? "").Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.UtcDateTime
            : null;

    // Covers only what sync may rewrite. Status and agent belong to Dataverse once a case exists,
    // and the timestamp is left out so that a touch without a data change stays Unchanged.
    private static string ComputeHash(string id, string name, decimal amount)
    {
        string?[] fields = [id, name, amount.ToString("0.############################", CultureInfo.InvariantCulture)];
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fields)));
    }
}
