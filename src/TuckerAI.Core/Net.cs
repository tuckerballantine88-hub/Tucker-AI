using System.Text.Json;

namespace TuckerAI.Core;

/// <summary>HTTP helper: timeouts, one retry with backoff, honest failures (no silent fallbacks).</summary>
public static class Net
{
    public const string UserAgent = "TuckerAI/1.0 (NFL research application; contact: local user)";

    public static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct = default, int timeoutSec = 20)
    {
        string text = await GetStringAsync(url, ct, timeoutSec).ConfigureAwait(false);
        return JsonDocument.Parse(text);
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default, int timeoutSec = 20)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSec) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                if (attempt == 0) await Task.Delay(1200, ct).ConfigureAwait(false);
            }
        }
        throw new InvalidOperationException($"Request failed: {url} ({last?.Message})");
    }
}

public static class Json
{
    private static readonly System.Text.Json.Nodes.JsonArray EmptyArray = new();
    private static readonly JsonElement EmptyArrayElement = System.Text.Json.JsonSerializer.SerializeToElement(EmptyArray);

    public static string S(JsonElement e, string prop, string def = "")
    {
        if (e.ValueKind != JsonValueKind.Object) return def;
        return e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? def : def;
    }

    public static int I(JsonElement e, string prop, int def = 0)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt32(out var i) => i,
            JsonValueKind.Number => (int)v.GetDouble(),
            JsonValueKind.String when int.TryParse(v.GetString(), out var i) => i,
            _ => def
        };
    }

    public static double D(JsonElement e, string prop, double def = 0)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(v.GetString(), out var d) => d,
            _ => def
        };
    }

    public static JsonElement Array(JsonElement e, string prop)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array) return v;
        return EmptyArrayElement;
    }

    public static JsonElement Obj(JsonElement e, string prop)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Object) return v;
        return default;
    }

    public static DateTime? Date(JsonElement e, string prop)
    {
        var s = S(e, prop);
        return DateTime.TryParse(s, out var d) ? d.ToUniversalTime() : null;
    }
}
