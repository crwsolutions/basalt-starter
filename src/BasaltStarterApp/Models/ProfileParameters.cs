using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BasaltStarterApp.Models;

/// <summary>
/// All launch parameters of a profile in one strongly-typed class.
/// Dual use: editor model for the launch-settings panel and storage model
/// (JSON blob in the Profiles.Params column). Null/empty = field not set:
/// the flag is omitted and Basalt's own default applies (data/flags.toml).
/// </summary>
public partial class ProfileParameters : ObservableObject
{
    // Dropdown options (source: docs/basalt-help.txt)
    public const string NotSetLabel = "(Basalt default)";

    public static readonly IReadOnlyList<string> GpuModeValues = new[] { "peer", "split", "tensor" };
    public static readonly IReadOnlyList<string> KvValues = new[] { "fp16", "int8", "nvfp4", "k8v4", "k8v5", "fp8" };

    // Option lists for the pickers: first item = field not set (Basalt's default applies).
    public static readonly IReadOnlyList<string> GpuModeOptions = new[] { NotSetLabel }.Concat(GpuModeValues).ToArray();
    public static readonly IReadOnlyList<string> KvOptions = new[] { NotSetLabel }.Concat(KvValues).ToArray();

    // --log-colors: console log colors (Basalt default auto: colors on a terminal only).
    public static readonly IReadOnlyList<string> LogColorsValues = new[] { "on", "off", "auto" };
    public static readonly IReadOnlyList<string> LogColorsOptions = new[] { NotSetLabel }.Concat(LogColorsValues).ToArray();

    // --ple-io: n-gram table reads (Basalt default direct: 4 KiB SSD reads).
    public static readonly IReadOnlyList<string> PleIoValues = new[] { "direct", "ram" };
    public static readonly IReadOnlyList<string> PleIoOptions = new[] { NotSetLabel }.Concat(PleIoValues).ToArray();

    // --resident-experts: a flag without a value; "(Basalt default)" omits it
    // (Basalt's default: the default mode with an expert profile).
    public static readonly IReadOnlyList<string> ResidentExpertsOptions = new[] { NotSetLabel, "true" };

    // --media-cache: a flag without a value; "(Basalt default)" omits it
    // (Basalt's default: off).
    public static readonly IReadOnlyList<string> MediaCacheOptions = new[] { NotSetLabel, "true" };

    // --drafter: which drafter the pack uses (Basalt default: the pack's own choice).
    public static readonly IReadOnlyList<string> DrafterValues = new[] { "dmtp", "dflash2", "mtp" };
    public static readonly IReadOnlyList<string> DrafterOptions = new[] { NotSetLabel }.Concat(DrafterValues).ToArray();

    // --no-prompt-split: a flag without a value; "(Basalt default)" omits it
    // (Basalt's default: off; Qwen4-35B-A3B peer mode reads long prompts on the main card).
    public static readonly IReadOnlyList<string> NoPromptSplitOptions = new[] { NotSetLabel, "true" };

    // Dropdown options (source: data/flags.toml [server], reasoning-effort)
    public static readonly IReadOnlyList<string> ReasoningEffortValues = new[] { "none", "low", "medium", "high", "xhigh", "max" };
    public static readonly IReadOnlyList<string> ReasoningEffortOptions = new[] { NotSetLabel }.Concat(ReasoningEffortValues).ToArray();

    // Basalt's own defaults (data/flags.toml, docs/basalt-help.txt): placeholders shown when the field is
    // empty. Fields whose default is model-dependent (sampling, VRAM reserve) get no placeholder.
    public const int BasaltMaxContextDefault = 8192;
    public const string GpuPlaceholder = "0";
    public static readonly string MaxContextPlaceholder = BasaltMaxContextDefault.ToString(CultureInfo.InvariantCulture);
    public const string HostPlaceholder = "127.0.0.1";
    public const string VisionPlaceholder = "off";
    public const string PortPlaceholder = "8080";
    public const string SpecPlaceholder = "8";
    public const string SuffixDraftPlaceholder = "3";
    public const string MtpWindowPlaceholder = "32768";
    public const string PromptCachePlaceholder = "6";
    public const string PromptCacheRootPlaceholder = "2048";
    public const string PromptCacheEveryPlaceholder = "16384";
    public const string ConversationCacheMibPlaceholder = "0";
    public const string ConversationCacheSlotsPlaceholder = "4";
    public const string AdaptSwapsPlaceholder = "96";
    public const string AdaptEveryPlaceholder = "1";
    public const string PleRowCachePlaceholder = "1048576";

    /// <summary>--alias. Null/empty = not set; at load time the app then uses
    /// the default alias "{model name} [{profile name}]" (see <see cref="Services.BasaltCommandBuilder"/>).</summary>
    [ObservableProperty]
    public partial string? ModelAlias { get; set; }

    /// <summary>--gpu: the GPUs to use, as nvidia-smi numbers (e.g. "0,1").</summary>
    [ObservableProperty]
    public partial string? Gpu { get; set; }

    /// <summary>--gpu-mode: what two or more GPUs do together (peer | split | tensor).</summary>
    [ObservableProperty]
    public partial string? GpuMode { get; set; }

    /// <summary>--kv: KV storage format (fp16 | int8 | nvfp4 | k8v4 | k8v5 | fp8).</summary>
    [ObservableProperty]
    public partial string? Kv { get; set; }

    /// <summary>--max-context: KV/state capacity (Basalt default <see cref="BasaltMaxContextDefault"/>).</summary>
    [ObservableProperty]
    public partial int? MaxContext { get; set; }

    /// <summary>--host bind address. Null/empty = flag omitted (Basalt default 127.0.0.1 applies).</summary>
    [ObservableProperty]
    public partial string? HostBind { get; set; }

    /// <summary>--port (Basalt default 8080).</summary>
    [ObservableProperty]
    public partial int? Port { get; set; }

    /// <summary>--log-colors: console log colors (on | off | auto). Null/empty = flag omitted
    /// (Basalt default: auto — colors on a terminal only, a redirected log stays plain).</summary>
    [ObservableProperty]
    public partial string? LogColors { get; set; }

    /// <summary>--vision: image/video support (off | dynamic | cpu | a GPU number as the sidecar's GPU).
    /// Null/empty = flag omitted (Basalt default off).</summary>
    [ObservableProperty]
    public partial string? Vision { get; set; }

    /// <summary>--ple-io: n-gram table reads (direct | ram). Null/empty = flag omitted
    /// (Basalt default direct: 4 KiB SSD reads, the table stays out of the engine's memory).</summary>
    [ObservableProperty]
    public partial string? PleIo { get; set; }

    /// <summary>--ple-row-cache: bounded cache of fetched n-gram rows (Basalt default 1048576;
    /// 0 = off). Null/empty = flag omitted (Basalt's own default applies).</summary>
    [ObservableProperty]
    public partial int? PleRowCache { get; set; }

    /// <summary>--resident-experts: the low-RAM resident expert mode (a flag without a value).
    /// "true" = pass the flag; null/empty = flag omitted (Basalt default: the default mode
    /// with an expert profile).</summary>
    [ObservableProperty]
    public partial string? ResidentExperts { get; set; }

    /// <summary>--media-cache: reuse in-memory image embeddings with --vision dynamic
    /// (a flag without a value). "true" = pass the flag; null/empty = flag omitted
    /// (Basalt default: off).</summary>
    [ObservableProperty]
    public partial string? MediaCache { get; set; }

    // --- Speculation / MTP ---

    /// <summary>--spec: speculative decoding verify-window size (0/1 = off).</summary>
    [ObservableProperty]
    public partial int? Spec { get; set; }

    /// <summary>--suffix-draft: prompt-lookup draft length (0 = MTP only).</summary>
    [ObservableProperty]
    public partial int? SuffixDraft { get; set; }

    /// <summary>--drafter: which drafter the pack uses (dmtp | dflash2 | mtp). Null/empty = flag
    /// omitted (Basalt's pack default applies).</summary>
    [ObservableProperty]
    public partial string? Drafter { get; set; }

    /// <summary>--mtp-window: cells the drafter attends to (0 = every cell).</summary>
    [ObservableProperty]
    public partial int? MtpWindow { get; set; }

    // --- Prompt cache ---

    /// <summary>--prompt-cache: conversation checkpoints kept between requests (0 = off).</summary>
    [ObservableProperty]
    public partial int? PromptCache { get; set; }

    /// <summary>--prompt-cache-root: checkpoint a prompt's first turn boundary at N tokens (0 = never).</summary>
    [ObservableProperty]
    public partial int? PromptCacheRoot { get; set; }

    /// <summary>--prompt-cache-every: also checkpoint every N fresh prompt tokens (0 = off).</summary>
    [ObservableProperty]
    public partial int? PromptCacheEvery { get; set; }

    // --- Performance & Memory ---

    /// <summary>--expert-cache: expert blobs resident in VRAM; a number or "auto".</summary>
    [ObservableProperty]
    public partial string? ExpertCache { get; set; }

    /// <summary>--conversation-cache-mib: RAM budget for parked conversations (0 = off).</summary>
    [ObservableProperty]
    public partial int? ConversationCacheMib { get; set; }

    /// <summary>--conversation-cache-slots: at most N parked conversations.</summary>
    [ObservableProperty]
    public partial int? ConversationCacheSlots { get; set; }

    /// <summary>--vram-reserve-mib: VRAM left free on the primary GPU for the expert-cache tier.</summary>
    [ObservableProperty]
    public partial int? VramReserveMib { get; set; }

    /// <summary>--adapt-swaps: most experts a round swaps into the main GPU (0 = off).</summary>
    [ObservableProperty]
    public partial int? AdaptSwaps { get; set; }

    /// <summary>--adapt-every: adaptive expert tier round every N decode windows.</summary>
    [ObservableProperty]
    public partial int? AdaptEvery { get; set; }

    // --- Peer mode ---

    /// <summary>--no-prompt-split: Qwen4-35B-A3B peer mode reads long prompts entirely on the
    /// main card (a flag without a value). "true" = pass the flag; null/empty = flag omitted
    /// (Basalt default: off).</summary>
    [ObservableProperty]
    public partial string? NoPromptSplit { get; set; }

    // --- Thinking ---

    /// <summary>--reasoning-effort: default reasoning effort for requests that name none
    /// (none | low | medium | high | xhigh | max). Null/empty = flag omitted; the model's
    /// chat template decides.</summary>
    [ObservableProperty]
    public partial string? ReasoningEffort { get; set; }

    // --- Generation defaults ---

    /// <summary>--temperature: default for requests that leave it out (0 = greedy).</summary>
    [ObservableProperty]
    public partial double? Temperature { get; set; }

    /// <summary>--top-p: nucleus cutoff, 0 &lt; value &lt;= 1 (1 = off).</summary>
    [ObservableProperty]
    public partial double? TopP { get; set; }

    /// <summary>--top-k: keep the K likeliest tokens (0 = off: every token).</summary>
    [ObservableProperty]
    public partial int? TopK { get; set; }

    /// <summary>--min-p: drop tokens below min-p times the top token's probability (0..1).</summary>
    [ObservableProperty]
    public partial double? MinP { get; set; }

    /// <summary>--presence-penalty: flat penalty on a token seen in the window.</summary>
    [ObservableProperty]
    public partial double? PresencePenalty { get; set; }

    /// <summary>--repetition-penalty: multiplicative penalty on seen tokens (&gt; 0; 1 = off).</summary>
    [ObservableProperty]
    public partial double? RepeatPenalty { get; set; }

    // --- JSON (de)serialization for the Params blob ---

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Field-by-field copy (new instance, so callers never mutate a stored profile).</summary>
    public ProfileParameters Clone() => new()
    {
        ModelAlias = ModelAlias,
        Gpu = Gpu,
        GpuMode = GpuMode,
        Kv = Kv,
        MaxContext = MaxContext,
        HostBind = HostBind,
        Port = Port,
        LogColors = LogColors,
        Vision = Vision,
        PleIo = PleIo,
        PleRowCache = PleRowCache,
        ResidentExperts = ResidentExperts,
        MediaCache = MediaCache,
        Spec = Spec,
        SuffixDraft = SuffixDraft,
        Drafter = Drafter,
        MtpWindow = MtpWindow,
        PromptCache = PromptCache,
        PromptCacheRoot = PromptCacheRoot,
        PromptCacheEvery = PromptCacheEvery,
        ExpertCache = ExpertCache,
        ConversationCacheMib = ConversationCacheMib,
        ConversationCacheSlots = ConversationCacheSlots,
        VramReserveMib = VramReserveMib,
        AdaptSwaps = AdaptSwaps,
        AdaptEvery = AdaptEvery,
        ReasoningEffort = ReasoningEffort,
        Temperature = Temperature,
        TopP = TopP,
        TopK = TopK,
        MinP = MinP,
        PresencePenalty = PresencePenalty,
        RepeatPenalty = RepeatPenalty
    };

    // Note: pass the concrete type explicitly. `this`/the generic variant resolves a
    // partial class to the declared type, so the source-generated properties
    // (the [ObservableProperty] fields) would NOT (de)serialize → empty profiles.
    public string ToJson() => JsonSerializer.Serialize(this, typeof(ProfileParameters), JsonOptions);

    public static ProfileParameters FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ProfileParameters();
        }

        try
        {
            return JsonSerializer.Deserialize<ProfileParameters>(json, JsonOptions) ?? new ProfileParameters();
        }
        catch (JsonException)
        {
            // Corrupt/old blob → fall back to an empty profile (must not crash).
            return new ProfileParameters();
        }
    }

    public static bool TryParse(string? json, out ProfileParameters parameters, out string? error)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            parameters = new ProfileParameters();
            error = null;
            return true;
        }

        try
        {
            parameters = JsonSerializer.Deserialize<ProfileParameters>(json, JsonOptions) ?? new ProfileParameters();
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            parameters = new ProfileParameters();
            error = $"Ongeldige profiel-JSON, leeg profiel geladen: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// True when no parameter has been explicitly filled in (all fields null).
    /// Used to recognize empty-seeded Default profiles.
    /// </summary>
    public bool IsEmpty() =>
        ModelAlias is null && Gpu is null && GpuMode is null && Kv is null
        && MaxContext is null && HostBind is null && Port is null && LogColors is null
        && Vision is null && PleIo is null && PleRowCache is null
        && ResidentExperts is null && MediaCache is null
        && Spec is null && SuffixDraft is null && Drafter is null && MtpWindow is null
        && PromptCache is null && PromptCacheRoot is null && PromptCacheEvery is null
        && ExpertCache is null && ConversationCacheMib is null && ConversationCacheSlots is null
        && VramReserveMib is null && AdaptSwaps is null && AdaptEvery is null && NoPromptSplit is null
        && ReasoningEffort is null && Temperature is null && TopP is null && TopK is null
        && MinP is null && PresencePenalty is null && RepeatPenalty is null;
}

/// <summary>
/// The standard launch values: written into each Default profile by the scanner
/// (created, or filled while still empty). The command builder does NOT apply them
/// — an empty profile field omits the flag and Basalt's own default applies.
/// </summary>
public static class StandardLaunchValues
{
    public const string Gpu = "0,1";
    public const string GpuMode = "split";
    public const string Kv = "int8";
    public const int MaxContext = 262_144;
    public const string HostBind = "0.0.0.0";
    public const int Port = 8080;
    // App-side value: Basalt's auto default keeps a redirected log plain, so the Default
    // profile asks for colors explicitly (the Overview log renders them).
    public const string LogColors = "on";

    // Engine options with a standard value: vision sidecar on GPU 0, the n-gram table
    // locked in RAM, the low-RAM resident expert mode on.
    public const string Vision = "0";
    public const string PleIo = "ram";
    public const string ResidentExperts = "true";

    /// <summary>The parameter set written into a Default profile. ModelAlias stays null:
    /// BasaltCommandBuilder then uses the "{model name} [{profile name}]" convention.</summary>
    public static ProfileParameters ToParameters() => new()
    {
        Gpu = Gpu,
        GpuMode = GpuMode,
        Kv = Kv,
        MaxContext = MaxContext,
        HostBind = HostBind,
        LogColors = LogColors,
        Vision = Vision,
        PleIo = PleIo,
        ResidentExperts = ResidentExperts
    };
}