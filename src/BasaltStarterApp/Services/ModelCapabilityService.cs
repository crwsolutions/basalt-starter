using System.Text.Json;
using System.Text.Json.Nodes;
using BasaltStarterApp.Models;

namespace BasaltStarterApp.Services;

/// <summary>
/// Capability listing per model (12 fields: the same summary shape as the
/// original; filled from the .basalt header meta + section names).
/// </summary>
public sealed record ModelCapabilitySummary(
    bool HasMetadata,
    string Architecture,
    string Quantization,
    int ContextLength,
    bool HasChatTemplate,
    bool HasVisionProjector,
    bool LikelyVision,
    bool IsMoe,
    bool LikelyReasoning,
    bool IsEmbedding,
    bool IsFim,
    bool HasMtp);

/// <summary>
/// Pure static capability inspection: reads the .basalt header (meta section + section
/// names, per selection, not at scan time) and builds the read-only chip summary
/// ("  |  "-separated) for the UI. Any error → <see cref="ModelCapabilityService.Empty"/>.
/// </summary>
public static class ModelCapabilityService
{
    public static ModelCapabilitySummary Empty()
        => new(false, "unknown", "unknown", 0, false, false, false, false, false, false, false, false);

    /// <summary>
    /// Fingerprint of what the inspection depends on: model path + size + lastwrite.
    /// </summary>
    public static string Fingerprint(Model model)
    {
        var length = 0L;
        var updated = DateTime.MinValue;
        try
        {
            var info = new FileInfo(model.Path);
            if (info.Exists)
            {
                length = info.Length;
                updated = info.LastWriteTimeUtc;
            }
        }
        catch
        {
            // Fall back to null values: the fingerprint is only missed if the file is unreadable.
        }

        return $"{model.Path}|{length}|{updated:O}";
    }

    /// <summary>
    /// Read the model's capability JSON blob; valid only while the fingerprint
    /// still matches (file not modified). false = miss or stale (re-inspect).
    /// </summary>
    public static bool TryReadCached(Model model, out ModelCapabilitySummary summary, out string summaryText)
    {
        if (string.IsNullOrWhiteSpace(model.CapabilitiesJson))
        {
            summary = Empty();
            summaryText = SummaryText(summary);
            return false;
        }

        try
        {
            var node = JsonNode.Parse(model.CapabilitiesJson);
            var fingerprint = node?["fingerprint"]?.GetValue<string>() ?? "";
            if (!string.Equals(fingerprint, Fingerprint(model), StringComparison.Ordinal))
            {
                summary = Empty();
                summaryText = SummaryText(summary);
                return false;
            }

            summary = node?["summary"]?.Deserialize<ModelCapabilitySummary>() ?? Empty();
            summaryText = node?["summaryText"]?.GetValue<string>() ?? SummaryText(summary);
            return true;
        }
        catch (JsonException)
        {
            // Corrupt blob → treat as a miss (must not crash).
            summary = Empty();
            summaryText = SummaryText(summary);
            return false;
        }
    }

    /// <summary>Cache blob: fingerprint + summary + summary text in a single JSON document.</summary>
    public static string BuildCacheJson(Model model, ModelCapabilitySummary summary, string summaryText)
        => JsonSerializer.Serialize(new { fingerprint = Fingerprint(model), summaryText, summary });

    /// <summary>Inspection result: the 12-field summary + its chip text (with drafter chips).</summary>
    public readonly record struct Inspection(ModelCapabilitySummary Summary, string SummaryText);

    /// <summary>.basalt header (meta + section names) + file-name hints → summary + chip text.</summary>
    public static async Task<Inspection> InspectAsync(Model model)
    {
        var info = await BasaltMetadataReader.TryReadAsync(model.Path);
        if (!info.Available)
        {
            var empty = Empty();
            return new Inspection(empty, SummaryText(empty));
        }

        var quant = ModelNaming.InferQuant(model.Path);
        var nameText = $"{model.Name} {Path.GetFileName(model.Path)}";
        var sections = info.SectionNames;

        var hasVisionProjector = sections.Contains("vision/mmproj", StringComparer.Ordinal);
        var likelyVision = sections.Any(section => section.StartsWith("vision/", StringComparison.Ordinal));
        var isMoe = sections.Contains("experts", StringComparer.Ordinal) || sections.Contains("experts.layout", StringComparer.Ordinal);
        var likelyReasoning = nameText.Contains("qwen3", StringComparison.OrdinalIgnoreCase)
            || nameText.Contains("deepseek-r1", StringComparison.OrdinalIgnoreCase)
            || nameText.Contains("reasoning", StringComparison.OrdinalIgnoreCase);
        var isEmbedding = nameText.Contains("embed", StringComparison.OrdinalIgnoreCase)
            || nameText.Contains("rerank", StringComparison.OrdinalIgnoreCase);
        var isFim = nameText.Contains("fim", StringComparison.OrdinalIgnoreCase);
        var hasMtp = sections.Any(section => section.StartsWith("mtp/", StringComparison.Ordinal));

        // Drafter/hyper-connection chips are computed here (not stored in the 12-field summary).
        var drafterChips = new List<string>();
        if (hasMtp) drafterChips.Add("MTP");
        if (sections.Any(section => section.StartsWith("dspark/", StringComparison.Ordinal))) drafterChips.Add("DSpark");
        if (sections.Contains("dflash2", StringComparer.Ordinal)) drafterChips.Add("DFlash2");
        if (sections.Contains("hc_fp8", StringComparer.Ordinal)) drafterChips.Add("HC8");

        var summary = new ModelCapabilitySummary(
            info.Available,
            string.IsNullOrWhiteSpace(info.Architecture) ? "unknown" : info.Architecture,
            string.IsNullOrWhiteSpace(quant) ? "unknown" : quant,
            info.ContextLength,
            info.HasChatTemplate,
            hasVisionProjector,
            likelyVision,
            isMoe,
            likelyReasoning,
            isEmbedding,
            isFim,
            hasMtp);

        return new Inspection(summary, SummaryText(summary, drafterChips));
    }

    /// <summary>Chip text for an inspected summary (with the section-based drafter chips).</summary>
    public static string SummaryText(ModelCapabilitySummary capabilities, IReadOnlyList<string> extraChips)
    {
        var chips = ChipList(capabilities);
        chips.AddRange(extraChips);
        return string.Join("  |  ", chips);
    }

    /// <summary>Read-only chip text for the UI, separated by "  |  " (per spec).</summary>
    public static string SummaryText(ModelCapabilitySummary capabilities)
        => string.Join("  |  ", ChipList(capabilities));

    private static List<string> ChipList(ModelCapabilitySummary capabilities)
    {
        var chips = new List<string>
        {
            $"Arch: {capabilities.Architecture}",
            $"Quant: {capabilities.Quantization}"
        };
        chips.Add(capabilities.ContextLength > 0 ? $"Context: {capabilities.ContextLength:N0}" : "Context: unknown");
        chips.Add(capabilities.HasChatTemplate ? "Chat template: found" : "Chat template: unknown");
        if (capabilities.HasVisionProjector) chips.Add("Vision: projector found");
        else if (capabilities.LikelyVision) chips.Add("Vision: likely");
        if (capabilities.IsMoe) chips.Add("MoE");
        if (capabilities.LikelyReasoning) chips.Add("Reasoning likely");
        if (capabilities.IsEmbedding) chips.Add("Embedding/reranker");
        if (capabilities.IsFim) chips.Add("FIM");
        if (!capabilities.HasMetadata) chips.Add("Basalt metadata: unavailable");
        return chips;
    }
}