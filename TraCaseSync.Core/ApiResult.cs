using System.Text.Json;
using System.Text.Json.Serialization;

namespace TraCaseSync.Core;

/// <summary>An HTTP-shaped result: a status code and a JSON body (RFC 7807 for errors).</summary>
public sealed record ApiResult(int Status, string Json)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static ApiResult Ok<T>(T body, int status = 200) => new(status, JsonSerializer.Serialize(body, JsonOptions));

    public static ApiResult Problem(int status, string title, string correlationId) =>
        Ok(new { type = "about:blank", title, status, correlationId }, status);

    public static T? Read<T>(byte[] body) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
