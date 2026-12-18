using System.Text;
using System.Text.Json;

namespace BasaltStarterApp.Services;

/// <summary>
/// What the .basalt header + meta section say about a model (any error → <see cref="Empty"/>).
/// </summary>
/// <param name="Available">True when the header parsed (magic + version + section table).</param>
/// <param name="Version">Header version (2 or 3).</param>
/// <param name="SectionNames">All section names in table order.</param>
/// <param name="ModelName">meta.name (empty when unavailable).</param>
/// <param name="Architecture">meta gguf_kv "general.architecture" (empty when unavailable).</param>
/// <param name="ContextLength">First "*.context_length" in meta gguf_kv (0 when unavailable).</param>
public sealed record BasaltModelInfo(
    bool Available,
    int Version,
    IReadOnlyList<string> SectionNames,
    string ModelName,
    string Architecture,
    int ContextLength)
{
    public static BasaltModelInfo Empty { get; } = new(false, 0, Array.Empty<string>(), string.Empty, string.Empty, 0);

    /// <summary>True when the pack ships a chat template (section "tokenizer/chat_template.jinja").</summary>
    public bool HasChatTemplate => SectionNames.Contains("tokenizer/chat_template.jinja", StringComparer.Ordinal);
}

/// <summary>
/// Built-in, read-only reader for the .basalt model file header (model_format.hpp layout:
/// magic "BASALTMF", 64 KiB header, 128-byte SectionEntry table) and the "meta" section
/// (JSON streamed with Utf8JsonReader — the section can be large; only the needed keys
/// are read: top-level "name", and gguf_kv "general.architecture" + "*.context_length").
/// Any error (corrupt, unreadable) → <see cref="BasaltModelInfo.Empty"/>.
/// </summary>
public static class BasaltMetadataReader
{
    private const string Magic = "BASALTMF";
    private const int HeaderBytes = 64 << 10;
    private const int HeaderSize = 64;
    private const int EntrySize = 128;
    private const int EntryNameSize = 64;
    private const long MaxMetaBytes = 64L * 1024 * 1024; // runaway guard: bigger meta → stop reading fields

    public static async Task<BasaltModelInfo> TryReadAsync(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[HeaderBytes];
            await ReadExactAsync(stream, header).ConfigureAwait(false);

            if (Encoding.ASCII.GetString(header, 0, Magic.Length) != Magic)
            {
                return BasaltModelInfo.Empty;
            }

            var version = BitConverter.ToUInt32(header, 8);
            var sectionCount = BitConverter.ToUInt32(header, 12);
            if (version is < 2 or > 3 || sectionCount > (HeaderBytes - HeaderSize) / EntrySize)
            {
                return BasaltModelInfo.Empty;
            }

            var sections = new List<(string Name, long Offset, long Bytes)>((int)sectionCount);
            for (var i = 0; i < sectionCount; i++)
            {
                var entry = header.AsSpan(HeaderSize + i * EntrySize, EntrySize);
                var name = Encoding.UTF8.GetString(entry[..EntryNameSize]).Split('\0')[0];
                var offset = BitConverter.ToInt64(entry.Slice(64, 8));
                var bytes = BitConverter.ToInt64(entry.Slice(72, 8));
                sections.Add((name, offset, bytes));
            }

            var names = sections.Select(section => section.Name).ToArray();
            var meta = sections.Find(section => section.Name == "meta");
            if (meta.Name is null)
            {
                return new BasaltModelInfo(true, (int)version, names, string.Empty, string.Empty, 0);
            }

            stream.Seek(meta.Offset, SeekOrigin.Begin);
            var available = meta.Bytes > 0 && meta.Bytes <= MaxMetaBytes ? meta.Bytes : MaxMetaBytes;
            var metaJson = await ReadMetaFieldsAsync(stream, available).ConfigureAwait(false);
            return new BasaltModelInfo(true, (int)version, names, metaJson.ModelName, metaJson.Architecture, metaJson.ContextLength);
        }
        catch
        {
            return BasaltModelInfo.Empty;
        }
    }

    private readonly record struct MetaFields(string ModelName, string Architecture, int ContextLength);

    private static async Task<MetaFields> ReadMetaFieldsAsync(Stream stream, long maxBytes)
    {
        var modelName = string.Empty;
        var architecture = string.Empty;
        var contextLength = 0;
        var fallbackContextLength = 0;

        // Read the whole (bounded) section, then parse with Utf8JsonReader: only the
        // needed keys are extracted, no JSON tree is built. isFinalBlock: true so
        // reader.Skip() may skip unrelated values.
        var buffer = new byte[Math.Min(maxBytes, MaxMetaBytes)];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total)).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }
            total += read;
        }

        var reader = new Utf8JsonReader(buffer.AsSpan(0, total), isFinalBlock: true, new JsonReaderState());
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            var property = reader.GetString();
            if (!reader.Read())
            {
                break;
            }

            if (property == "name" && reader.TokenType == JsonTokenType.String)
            {
                modelName = reader.GetString() ?? string.Empty;
            }
            else if (property == "gguf_kv" && reader.TokenType == JsonTokenType.StartObject)
            {
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName)
                    {
                        continue;
                    }
                    var key = reader.GetString() ?? string.Empty;
                    if (!reader.Read())
                    {
                        break;
                    }

                    if (key == "general.architecture" && reader.TokenType == JsonTokenType.String)
                    {
                        architecture = reader.GetString() ?? string.Empty;
                    }
                    else if (key.EndsWith(".context_length", StringComparison.Ordinal) && reader.TokenType == JsonTokenType.Number)
                    {
                        var value = reader.GetInt64();
                        if (value <= 0)
                        {
                            continue;
                        }
                        // "{architecture}.context_length" wins over any other "*.context_length".
                        if (architecture.Length > 0 && key.StartsWith(architecture + ".", StringComparison.Ordinal))
                        {
                            contextLength = checked((int)Math.Min(value, int.MaxValue));
                        }
                        else
                        {
                            fallbackContextLength = checked((int)Math.Min(value, int.MaxValue));
                        }
                    }
                }
            }
            else
            {
                SkipValue(ref reader);
            }
        }

        return new MetaFields(modelName, architecture, contextLength > 0 ? contextLength : fallbackContextLength);
    }

    /// <summary>Skips the value the reader is positioned on (or its opening token just consumed).</summary>
    private static void SkipValue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            reader.Skip(); // consumes through the matching end token
        }
    }

    private static async Task ReadExactAsync(Stream stream, Memory<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..]).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new EndOfStreamException("Header shorter than 64 KiB.");
            }
            total += read;
        }
    }

}
