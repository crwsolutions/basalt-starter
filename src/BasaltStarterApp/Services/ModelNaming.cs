using System.Text.RegularExpressions;

namespace BasaltStarterApp.Services;

/// <summary>
/// Pure static naming helpers for .basalt model files: deterministic ModelId,
/// friendly display name and quantization from the file name.
/// </summary>
public static partial class ModelNaming
{
    /// <summary>
    /// Deterministic model id: relative path w.r.t. the models root (extension stripped),
    /// safely slugged (`[^a-z0-9._-]` → `-`), max 86 chars + `-{8-hex SHA256(lowercase full path)}`.
    /// </summary>
    public static string ModelIdForPath(string scopeRoot, string modelPath)
    {
        var fullPath = Path.GetFullPath(modelPath);
        var seed = RelativePathOrFullPath(scopeRoot, fullPath);
        seed = Path.ChangeExtension(seed, null) ?? seed;
        var safe = SafeId(seed);
        var hash = ShortHash(fullPath);
        var safePrefix = safe[..Math.Min(86, safe.Length)];
        return $"{safePrefix}-{hash}";
    }

    /// <summary>Friendly display name: underscores removed, each dash part capitalized (e.g. `Swift-Qwen4-35B` → `Swift Qwen4 35B`).</summary>
    public static string FriendlyName(string value)
        => string.Join(" ", (value ?? "Local model").Replace('_', '-').Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    /// <summary>
    /// Quantization from the file name (e.g. `NVFP4`, `QAD`, `FP4`); empty when not recognized.
    /// Only the trailing token counts (`Swift-Qwen4-35B-A3B-NVFP4.basalt` → `NVFP4`).
    /// </summary>
    public static string InferQuant(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var match = QuantTokenMatch().Match(name);
        return match.Success ? match.Groups["quant"].Value.ToUpperInvariant() : string.Empty;
    }

    // Trailing quantization token: NVFP4, QAD, FP4, F16, BF16, F32 or a Q-series tag (Q4_K_M).
    [GeneratedRegex(@"(?<quant>nvfp4|qad|fp4|f16|bf16|f32|q\d(?:_[a-z0-9]+)*)$", RegexOptions.IgnoreCase)]
    private static partial Regex QuantTokenMatch();

    /// <summary>
    /// True when the file is a later part of a multi-part pack (`NAME-NN.basalt` with NN ≥ 02);
    /// only part 1 (`NAME-01.basalt`) or a plain `NAME.basalt` is a model entry.
    /// </summary>
    public static bool IsLaterPart(string file)
    {
        var match = PartMatch().Match(Path.GetFileNameWithoutExtension(file));
        return match.Success && match.Groups["part"].Value.TrimStart('0') != "1" && match.Groups["part"].Value.Length > 0;
    }

    // Trailing "-NN" part suffix (two digits, e.g. NAME-01/NAME-02).
    [GeneratedRegex(@"(?<base>.*?)-(?<part>\d{2})$")]
    private static partial Regex PartMatch();

    private static string RelativePathOrFullPath(string scopeRoot, string modelPath)
    {
        var root = Path.GetFullPath(scopeRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        return modelPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(root, modelPath)
            : modelPath;
    }

    private static string ShortHash(string value)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value.ToLowerInvariant()));
        return Convert.ToHexString(bytes)[..8].ToLowerInvariant();
    }

    internal static string SafeId(string value)
    {
        var safe = new string((value ?? "model").ToLowerInvariant().Select(ch =>
            char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-').ToArray()).Trim('-');
        return string.IsNullOrWhiteSpace(safe) ? "model" : safe[..Math.Min(96, safe.Length)];
    }
}