using BasaltStarterApp.Models;

namespace BasaltStarterApp.Services;

/// <summary>
/// Pure static builder for the basalt.exe serve command line (one argument list:
/// the model and the profile's server options).
/// Builds the preview shown in the UI and the arguments the process service starts.
/// The profile sets what it sets; empty fields omit the flag → Basalt's own
/// default applies (data/flags.toml).
/// </summary>
public static class BasaltCommandBuilder
{
    /// <summary>
    /// The serve arguments for a model + profile combination: the profile's values
    /// become flags, empty fields are omitted; alias default "{model name} [{profile name}]".
    /// </summary>
    public static string[] BuildArgs(Model model, ProfileParameters p, int port, string? profileName)
    {
        var args = new List<string> { "serve" };

        // --model <path>
        args.Add("--model");
        args.Add(Quote(model.Path));

        // --alias (always passed; the app default is "{model name} [{profile name}]"
        // when the profile does not specify its own alias)
        var alias = p.ModelAlias;
        if (string.IsNullOrWhiteSpace(alias))
        {
            alias = $"[{profileName}]";
            if (!string.IsNullOrWhiteSpace(model.Name))
            {
                alias = model.Name + " " + alias;
            }
        }
        args.Add("--alias");
        args.Add(Quote(alias));

        // Profile-set server options: empty = flag omitted (Basalt's default applies)
        if (!string.IsNullOrWhiteSpace(p.Gpu))
        {
            args.Add("--gpu");
            args.Add(p.Gpu);
        }
        if (!string.IsNullOrWhiteSpace(p.GpuMode))
        {
            args.Add("--gpu-mode");
            args.Add(p.GpuMode);
        }
        if (!string.IsNullOrWhiteSpace(p.Kv))
        {
            args.Add("--kv");
            args.Add(p.Kv);
        }

        // --vision: image/video support (off | dynamic | cpu | the sidecar's GPU number;
        // the standard value "0" puts the vision sidecar on GPU 0)
        if (!string.IsNullOrWhiteSpace(p.Vision))
        {
            args.Add("--vision");
            args.Add(p.Vision);
        }

        if (p.MaxContext is int maxContext)
        {
            args.Add("--max-context");
            args.Add(maxContext.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(p.HostBind))
        {
            args.Add("--host");
            args.Add(p.HostBind);
        }

        // --port: Profile.Port (always set; Basalt's default is 8080 too);
        // a params-blob Port (older profiles) wins when present
        args.Add("--port");
        args.Add((p.Port ?? port).ToString(CultureInfo.InvariantCulture));

        // --log-colors: console log colors (profile-set; empty = flag omitted, Basalt default
        // auto applies — colors on a terminal only, so a redirected log would stay plain)
        if (!string.IsNullOrWhiteSpace(p.LogColors))
        {
            args.Add("--log-colors");
            args.Add(p.LogColors);
        }

        // --media-cache: reuse in-memory image embeddings with --vision dynamic
        // (a flag without a value; "true" passes it, empty = Basalt's default off applies)
        if (string.Equals(p.MediaCache, "true", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--media-cache");
        }

        // Thinking + generation defaults (profile-set server options; empty = flag
        // omitted, the model's sampling/template defaults apply)
        if (!string.IsNullOrWhiteSpace(p.ReasoningEffort))
        {
            args.Add("--reasoning-effort");
            args.Add(p.ReasoningEffort);
        }
        if (p.Temperature is double temperature) AddFlag(args, "--temperature", temperature, "0.0");
        if (p.TopP is double topP) AddFlag(args, "--top-p", topP, "0.##");
        if (p.TopK is int topK) AddFlag(args, "--top-k", topK);
        if (p.MinP is double minP) AddFlag(args, "--min-p", minP, "0.00");
        if (p.PresencePenalty is double presencePenalty) AddFlag(args, "--presence-penalty", presencePenalty, "0.0");
        if (p.RepeatPenalty is double repeatPenalty) AddFlag(args, "--repetition-penalty", repeatPenalty, "0.0");

        // Engine options (profile-set; empty = flag omitted, Basalt's own default applies)
        if (p.Spec is int spec) AddFlag(args, "--spec", spec);
        if (p.SuffixDraft is int suffixDraft) AddFlag(args, "--suffix-draft", suffixDraft);
        if (!string.IsNullOrWhiteSpace(p.Drafter))
        {
            args.Add("--drafter");
            args.Add(p.Drafter);
        }
        if (p.MtpWindow is int mtpWindow) AddFlag(args, "--mtp-window", mtpWindow);
        if (p.PromptCache is int promptCache) AddFlag(args, "--prompt-cache", promptCache);
        if (p.PromptCacheRoot is int promptCacheRoot) AddFlag(args, "--prompt-cache-root", promptCacheRoot);
        if (p.PromptCacheEvery is int promptCacheEvery) AddFlag(args, "--prompt-cache-every", promptCacheEvery);
        if (!string.IsNullOrWhiteSpace(p.ExpertCache))
        {
            args.Add("--expert-cache");
            args.Add(p.ExpertCache);
        }
        if (p.ConversationCacheMib is int conversationCacheMib) AddFlag(args, "--conversation-cache-mib", conversationCacheMib);
        if (p.ConversationCacheSlots is int conversationCacheSlots) AddFlag(args, "--conversation-cache-slots", conversationCacheSlots);
        if (p.VramReserveMib is int vramReserveMib) AddFlag(args, "--vram-reserve-mib", vramReserveMib);
        if (p.AdaptSwaps is int adaptSwaps) AddFlag(args, "--adapt-swaps", adaptSwaps);
        if (p.AdaptEvery is int adaptEvery) AddFlag(args, "--adapt-every", adaptEvery);

        // --resident-experts: the low-RAM resident expert mode (a flag without a value;
        // "on" passes it, empty = Basalt's own default applies)
        if (string.Equals(p.ResidentExperts, "true", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--resident-experts");
        }

        // --no-prompt-split: Qwen4-35B-A3B peer mode reads long prompts entirely on the
        // main card (a flag without a value; "true" passes it, empty = Basalt default off)
        if (string.Equals(p.NoPromptSplit, "true", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--no-prompt-split");
        }

        // --ple-io: the n-gram table reads (direct | ram; the standard value "ram" locks
        // the table in RAM at start)
        if (!string.IsNullOrWhiteSpace(p.PleIo))
        {
            args.Add("--ple-io");
            args.Add(p.PleIo);
        }

        // --ple-row-cache: bounded cache of fetched n-gram rows (default 1048576; 0 = off)
        if (p.PleRowCache is int pleRowCache) AddFlag(args, "--ple-row-cache", pleRowCache);

        return args.ToArray();
    }

    /// <summary>Read-only preview: the full command line including the executable.</summary>
    public static string BuildCommandLine(string[] args) =>
        "basalt.exe " + string.Join(' ', args);

    /// <summary>Quote a value when it contains spaces (e.g. "C:\path with space\model.basalt").</summary>
    private static string Quote(string value) =>
        value.Contains(' ') ? $"\"{value}\"" : value;

    /// <summary>Append a flag with its integer value (invariant culture).</summary>
    private static void AddFlag(List<string> args, string flag, int value)
    {
        args.Add(flag);
        args.Add(value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Append a flag with its double value (invariant culture, the given format).</summary>
    private static void AddFlag(List<string> args, string flag, double value, string format)
    {
        args.Add(flag);
        args.Add(value.ToString(format, CultureInfo.InvariantCulture));
    }
}