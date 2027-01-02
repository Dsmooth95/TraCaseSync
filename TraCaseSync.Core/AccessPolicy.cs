using System.Security.Cryptography;
using System.Text;

namespace TraCaseSync.Core;

/// <summary>DEMO stand-in for Entra ID: a shared API key plus a role the caller states itself.</summary>
public sealed class AccessPolicy(ApiSecurityOptions options)
{
    public const string Manager = "Manager";

    public ApiResult? Check(string? apiKey, string? role, string correlationId)
    {
        if (string.IsNullOrEmpty(options.ApiKey) || apiKey is null
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(apiKey), Encoding.UTF8.GetBytes(options.ApiKey)))
            return ApiResult.Problem(401, "Missing or invalid API key", correlationId);
        return string.IsNullOrWhiteSpace(role) ? ApiResult.Problem(401, "Missing user role", correlationId) : null;
    }
}
