using System.Text.RegularExpressions;

namespace BasaltStarterApp.Services;

/// <summary>
/// Pure static ANSI (SGR) formatter for runtime log lines. The Basalt server with
/// --log-colors on emits colors even when stdout/stderr is redirected (piped): bold +
/// bright codes (ESC [1 m, ESC [90..97 m) and, on a truecolor terminal, ESC [38;2;r;g;b m.
/// Format() renders one raw line into a FormattedString whose spans carry the
/// mapped color; Strip() removes the sequences for the clipboard copy text.
/// </summary>
public static class AnsiLogFormatter
{
    /// <summary>
    /// Basic SGR sequences "ESC [&lt;params&gt; m". The server emits single codes
    /// (0 = reset, 1 = bold, 31..37 = basic colors); compound codes are handled
    /// anyway by splitting on ';'.
    /// </summary>
    private static readonly Regex AnsiCode = new(@"\x1b\[(?<code>[\d;]*)m", RegexOptions.Compiled);

    // Log panel palette (Overview log: background #1E1E1E, default text #D4D4D4);
    // the ANSI colors are picked to stay readable on that dark background.
    public static readonly Color DefaultText = Color.FromRgb(212, 212, 212); // #D4D4D4
    private static readonly Color DimText = Color.FromRgb(126, 137, 147);    // #7E8993 (server dim: [server] prefix)
    private static readonly Color Red = Color.FromRgb(255, 107, 107);        // #FF6B6B
    private static readonly Color Green = Color.FromRgb(81, 207, 102);       // #51CF66
    private static readonly Color Yellow = Color.FromRgb(255, 212, 59);      // #FFD43B
    private static readonly Color Blue = Color.FromRgb(116, 192, 252);       // #74C0FC
    private static readonly Color Magenta = Color.FromRgb(218, 119, 242);    // #DA77F2
    private static readonly Color Cyan = Color.FromRgb(102, 217, 232);       // #66D9E8

    /// <summary>
    /// Render one raw log line (ANSI sequences included) into a FormattedString.
    /// Every span gets an explicit color (the default log text color when no ANSI
    /// color is active), so the rendering never depends on label color inheritance.
    /// A line without sequences yields a single plain span.
    /// </summary>
    public static FormattedString Format(string raw)
    {
        var result = new FormattedString();
        if (raw.Length == 0)
        {
            return result;
        }

        var color = DefaultText;
        var start = 0;
        foreach (Match match in AnsiCode.Matches(raw))
        {
            AppendSpan(result, raw, start, match.Index, color);
            color = ApplySgr(match.Groups["code"].Value, color);
            start = match.Index + match.Length;
        }

        AppendSpan(result, raw, start, raw.Length, color);
        return result;
    }

    /// <summary>Raw line text without the ANSI escape sequences (clipboard copy).</summary>
    public static string Strip(string raw) => AnsiCode.Replace(raw, string.Empty);

    private static void AppendSpan(FormattedString target, string raw, int from, int to, Color color)
    {
        if (to <= from)
        {
            return;
        }

        // MAUI 10: the span type of FormattedString is Microsoft.Maui.Controls.Span.
        target.Spans.Add(new Span
        {
            Text = raw.AsSpan(from, to - from).ToString(),
            TextColor = color
        });
    }

    /// <summary>
    /// Apply one SGR code group to the current color. 0/39 reset to the default
    /// text color, 31..37 and the bright 90..97 map to the palette (90 = dim gray),
    /// 38;2;r;g;b is a truecolor RGB value; bold (1) and any other codes are
    /// ignored (the text stays, only the color is tracked).
    /// </summary>
    private static Color ApplySgr(string code, Color current)
    {
        var parts = code.Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var sgr))
            {
                continue;
            }

            switch (sgr)
            {
                case 0 or 39:
                    current = DefaultText;
                    break;
                case 38 when i + 4 < parts.Length && parts[i + 1] == "2":
                    // Truecolor "38;2;R;G;B" (the server's web-console palette on truecolor terminals)
                    if (int.TryParse(parts[i + 2], out var r) && int.TryParse(parts[i + 3], out var g) && int.TryParse(parts[i + 4], out var b))
                    {
                        current = Color.FromRgb((byte)r, (byte)g, (byte)b);
                    }
                    i += 4;
                    break;
                case 31 or 91: current = Red; break;
                case 32 or 92: current = Green; break;
                case 33 or 93: current = Yellow; break;
                case 34 or 94: current = Blue; break;
                case 35 or 95: current = Magenta; break;
                case 36 or 96: current = Cyan; break;
                case 37 or 97: current = DefaultText; break;
                case 90: current = DimText; break;
            }
        }

        return current;
    }
}
