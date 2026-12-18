using System.Text.Json.Nodes;

namespace BasaltStarterApp.Services;

/// <summary>
/// The values the Overview cards need from the Basalt /metrics JSON
/// (one object: engine, live, requests[], best).
/// </summary>
/// <param name="LiveTokS">live.tok_s (null when idle/unknown).</param>
/// <param name="KvUsedTokens">live.kv.used_tokens.</param>
/// <param name="KvCapacityTokens">live.kv.capacity_tokens.</param>
/// <param name="LastDecodeTokS">decode_tok_s of the most recent request (requests[0]).</param>
/// <param name="BestDecodeTokS">best.decode.tok_s (best decode rate seen since start).</param>
public sealed record BasaltMetricsSnapshot(
    double? LiveTokS,
    double? KvUsedTokens,
    double? KvCapacityTokens,
    double? LastDecodeTokS,
    double? BestDecodeTokS);

/// <summary>
/// Pure static parser for the Basalt /metrics JSON (System.Text.Json); any parse error → null.
/// </summary>
public static class RuntimeMetrics
{
    public static BasaltMetricsSnapshot? Parse(string raw)
    {
        try
        {
            var root = JsonNode.Parse(raw);
            if (root is not JsonObject) return null;

            var live = root["live"] as JsonObject;
            var kv = live?["kv"] as JsonObject;

            double? lastDecodeTokS = null;
            if (root["requests"] is JsonArray requests)
            {
                // requests[0] = the most recent request.
                lastDecodeTokS = ReadDouble(requests.FirstOrDefault() as JsonObject, "decode_tok_s");
            }

            return new BasaltMetricsSnapshot(
                LiveTokS: ReadDouble(live, "tok_s"),
                KvUsedTokens: ReadDouble(kv, "used_tokens"),
                KvCapacityTokens: ReadDouble(kv, "capacity_tokens"),
                LastDecodeTokS: lastDecodeTokS,
                BestDecodeTokS: ReadDouble((root["best"] as JsonObject)?["decode"] as JsonObject, "tok_s"));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Read one double field (null/missing/non-numeric → null).</summary>
    public static double? ReadDouble(JsonObject? obj, string key)
    {
        if (obj is null || obj[key] is not JsonValue value) return null;
        return value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : null;
    }
}