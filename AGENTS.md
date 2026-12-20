# AGENTS.md

Guidance for AI agents working in this repository.

## Purpose

`basalt-starter` is a .NET MAUI desktop app (Windows) that lets the user:

- choose a **runtime** (a local `basalt.exe` discovered by scanning a folder),
- scan a **models folder** for `.basalt` model files,
- manage **per-model launch profiles** (the Basalt config fields: alias, gpu, gpu-mode, kv, max-context, host, port,
  log colors, plus Thinking, Generation defaults and the engine options (speculation, caches, adaptive tier) — all optional;
  each model's `Default` profile cannot be deleted),
- **load/unload** a model from the Overview screen (start `basalt.exe serve --model ... <flags>`, show a live log colored with ANSI, retain up to 2000 lines, and poll `/health` until `loaded == true`), whose center displays **6 status cards** (Model status, Hardware, Stats, Tokens, MTP tokens, KV cache; data sources: local status state, nvidia-smi, `/slots`, `/metrics` (JSON); the KV cache card shows a usage ProgressBar (0..1; 0 = idle/not calculable) below the text on one line).

Basalt runs differently from llama.cpp: `basalt serve MODEL.basalt <flags>` takes the model plus server/engine flags on the command line (no config file needed); the server side is a Python server with OpenAI/Anthropic API and JSON endpoints (`/health`, `/slots`, `/metrics`). One `.basalt` pack holds everything (weights, tokenizer, chat template, drafter, vision projector) — there is no companion/projector logic.

Scope boundaries: GPU probing uses nvidia-smi only (Blackwell/CUDA); Settings is a placeholder. See `.alta/plans/2026-12-18-basalt-starter-port.md` for the approved port plan.

## Architecture

MVVM with a Repository/Services layer. ViewModels call services; repositories handle only SQL/Dapper (a separate `SqliteConnection` per call, database path via `Database.DbPath`). Everything is a singleton (single-user app); registration is in `MauiProgram.cs` (repositories + services) and `Views/AddViewsExtension.cs` (views + viewmodels; VMs are singletons so selections persist across navigation).

```
src/BasaltStarterApp/
  Models/        : Model (Id int PK + deterministic string ModelId, MetadataJson, CapabilitiesJson),
                   Profile, ProfileParameters, Runtime, BasaltServerState, GpuSummary
                   ProfileParameters = ObservableObject with nullable fields; sections in the Models panel
                   like the llama.cpp original: Basalt settings, Speculation / MTP, Prompt Cache,
                   Performance & Memory, Thinking, Generation defaults;
                   used both as the editor model (panel) and as the JSON blob (Params column).
                   Null/empty = flag omitted → Basalt's own default applies (data/flags.toml;
                   the UI shows those values as placeholders; pickers offer "(Basalt default)" = not set).
                   StandardLaunchValues = the standard launch values (gpu 0,1 / gpu-mode split / kv int8 /
                   max-context 262144 / host 0.0.0.0 / port 8080 / log-colors on) + the fixed flags --vision 0 / --ple-io ram.
                   GpuSummary (record: id, name, usage %, temp °C, memory used/available GiB; display text +
                   0..1 bar fractions; TryParseParts = 6 CSV parts → record?; unparseable part → null field),
  Repositories/  : Database (user_version migration 0→4), IModelRepository,
                   IProfileRepository, IRuntimeRepository, IAppSettingsRepository (Dapper)
  Services/      : BasaltMetadataReader (pure static; reads the .basalt 64 KiB header block
                   (magic BASALTMF, SectionEntry table) + streams the meta section JSON with
                   Utf8JsonReader (never fully deserialized — the meta can be 8–12 MB);
                   any error → defaults),
                   ModelNaming (pure static; ModelIdForPath/FriendlyName/InferQuant from file name),
                   ModelCapabilityService (pure static; 12-field summary + SummaryText chips,
                   filled from header meta + section names (experts = MoE, mtp/*, dspark/gguf,
                   hc8 = drafter chips, vision/* = vision);
                   Fingerprint + TryReadCached/BuildCacheJson for the DB cache blob),
                   ModelScannerService (*.basalt scan; only NAME-01.basalt counts as a model,
                   NAME-02+ part files are skipped; MetadataJson with 9 fields;
                   Default profile seeding from StandardLaunchValues (missing → created; existing empty → filled;
                   existing filled ones missing LogColors get "on" — backfill)),
                   RuntimeScannerService (recursive basalt.exe scan; Backend = "Blackwell/CUDA"
                   — Basalt supports sm_120 only),
                   BasaltCommandBuilder (pure static; profile + app defaults → serve argument list:
                   serve --model --alias [--gpu --gpu-mode --kv] --max-context [--host] --port [--log-colors]
                   + the engine-default flags; BuildCommandLine = the full command-line preview),
                   BasaltProcessService (singleton; one current server; Load writes the config,
                   starts bin\basalt.exe serve --model ... <flags> with WorkingDirectory = bin map and
                   CreateNoWindow; Unload: Ctrl+C (console CTRL_C_EVENT via AttachConsole)
                   → wait up to 30 s → Kill(entireProcessTree);
                   ShutdownServer() = synchronous, blocking exit path (app shutdown):
                   Ctrl+C → wait 5 s → Kill(entireProcessTree); suppress StateChanged/LogReceived
                   via _shuttingDown so the UI dispatcher is not accessed;
                   LoadedSession record (Runtime, Model, LoadedProfileId, Parameters, Port, ProcessId)
                   as public Session, null when stopped),
                   ServerHealthService (poll GET /health every 2 s while Starting/Running;
                   ready when status:"ok" AND loaded == true; fields: status, loaded, loading),
                   RuntimeMetrics + RuntimeDashboardService (pure static; JSON /metrics + /slots
                   parsing, card labels),
                   ModelRuntimeStatusTracker (Loading/Loaded/Fallback + Loading Time),
                   GpuStatusProbeService (nvidia-smi only; per-PID UUID match + fallback;
                   both methods → IReadOnlyList<GpuSummary>, any error → empty list),
                   GpuSummaryCache (single-slot key/list/10 s freshness),
                   GpuSummaryService (nvidia-smi; with a session = per-PID UUID match,
                    otherwise/empty = full --query-gpu list; 10 s cache, "machine" key),
                   RuntimeMetricSummaryTracker (rates/totals/last-known per session key),
                   RuntimeMetricPollerService (poll /slots + /metrics every 2 s;
                   MetricsUpdated event; MetricCardsSnapshot = 4 card texts + KvCacheBarValue (0..1))
  ViewModels/    : BaseViewModel, OverviewViewModel, ModelsViewModel,
                   RuntimesViewModel, SettingsViewModel, BenchmarkViewModel
  Views/         : AppShell (ShellContents, FlyoutBehavior=Locked, glyph item template),
                   OverviewPage, ModelsPage, RuntimesPage, SettingsPage, BenchmarkPage
  Controls/      : CopyIconButton (ContentView; copies Text to clipboard, FA-copy f0c5 →
                   green check f00c ±4 s → copy; used next to the "Runtime Command" header (Models))
  Converters/    : converters in Converters.xaml (SizeToGb, nullable int/double/bool,
                   PickerDefault, visibility, TitleToGlyph for flyout icons)
```

Core mechanisms:

- **Database**: `basaltstarter_data.db` in `FileSystem.AppDataDirectory`. Migrations are forward-only via `PRAGMA user_version`; adding tables/columns requires a new migration step in `Database.Migrate()`.
- **.basalt metadata**: `BasaltMetadataReader` reads the header block in binary (magic `BASALTMF`, header struct `<8sIIQBB6s32s` = magic, version u32, n_sections u32, file_bytes u64, part u8, extra_parts u8, pad, pack_id(32); section entries `<64sQQ32sB15s` = name[64], offset u64, bytes u64, sha256[32], part u8) and streams the `meta` section JSON (keys: `name`, `gguf_kv` with `general.architecture`, `*.context_length`, …). Any error → defaults. The scan stores a metadata JSON blob (`Model.MetadataJson`, exactly 9 fields: sourceFolder, modelFile, quant, registeredAt, basaltMetadataAvailable, basaltVersion (header), modelName, contextLength, hasChatTemplate (section `tokenizer/chat_template.jinja` present)).
- **Capabilities**: `ModelCapabilityService` (pure static) inspects on selection (not during scanning) → 12-field summary + `SummaryText` chips. Cache = JSON blob in `Model.CapabilitiesJson` (fingerprint from path/size/last write; `TryReadCached` miss/stale → inspect again, then save via `UpdateCapabilityAsync(ModelId, …)`).
- **Command construction**: `BasaltCommandBuilder.BuildArgs` is pure static; empty profile fields omit the flag (Basalt's own default applies); always passed: --alias (default "{model} [{profile}]"), --vision 0, --resident-experts, --ple-io ram, --port. The standard values land in the Default profile at scan time (ModelScannerService), not in the builder. New profiles start empty. The Overview and Models previews use the same call → preview matches the actual load. Manually verify changes here (there is no test project).
- **Process management**: marshal process events to the UI via `MainThread.BeginInvokeOnMainThread` (AppendOutput pattern → per-line `LogLines` collection; ANSI colors → `FormattedString` spans via `AnsiLogFormatter`; trim to 2000 lines). On app exit, `Window.Destroying` calls `BasaltProcessService.ShutdownServer()` synchronously and blocks the UI thread (Ctrl+C → wait 5 s → `Kill(entireProcessTree)`). Do NOT use `async void`/`await` in the Destroying handler; suppress StateChanged/LogReceived during shutdown (via `_shuttingDown`), otherwise listeners throw "Window was already deactivated". Every `Process.Start` in the app must redirect stdin/stdout/stderr: .NET duplicates the parent's own standard handles for unredirected streams, and those are invalid (Win32 error 6, "The handle is invalid.") once the server's console died during an unload — do not remove a redirect.
- **Hardware card**: the nvidia-smi list is machine-wide and independent of a loaded model. `OverviewViewModel` polls `GpuSummaryService` every 10 s (Timer; per-PID with a session, otherwise the full `--query-gpu` list). One line per GPU plus 2 horizontal bars; `HardwareUnavailable` = placeholder before the first probe.
- **Folder settings**: `ModelsDirectory`/`RuntimeDirectory` in the `AppSettings` table; scan screens read/write them (not hard-coded).
- **Navigation**: Shell routes `OverviewPage`, `ModelsPage`, `RuntimesPage`, `SettingsPage`, `BenchmarkPage`.

## Tech stack

- **Language/SDK**: C# (LangVersion preview), .NET 11.
- **UI**: .NET MAUI 11.0.10 (`Microsoft.Maui.Controls`), Windows desktop (`net11.0-windows10.0.19041.0`, `WindowsPackageType=None`); the csproj also targets Android/iOS/Mac Catalyst — validation runs on the Windows target framework.
- **MVVM**: CommunityToolkit.MVVM 8.4.2 (`[ObservableProperty]`/`[RelayCommand]` source generation) + CommunityToolkit.Maui 17.0.0 (`FolderPicker` is in `CommunityToolkit.Maui.Storage`).
- **Data**: Microsoft.Data.Sqlite 11.0.0 + Dapper 2.1.100. SkiaSharp.Views.Maui.Controls 4.157.0.
- **Icons**: FontAwesome6 Free Solid (`FontFamily="FontAwesomeSolid"`), registered in `MauiProgram.cs`; flyout glyphs via `TitleToGlyphConverter` in `AppShell.xaml`.
- **Styles**: `Resources/Styles/Styles.xaml` + app styles (`SectionTitle`, `PanelBorder`, `TableHeaderLabel`, `TableRowBorder`, `RowButton`, `DangerButton`, `FieldLabel`, `FieldEntry`, `FieldPicker`, `LogLabel`). English UI text.

## Building and validation

```powershell
dotnet build src/BasaltStarterApp -f net11.0-windows10.0.19041.0   # should have 0 warnings / 0 errors
```

- There is intentionally **no test project** (per user). `BasaltCommandBuilder`/`BasaltMetadataReader` are pure static → manually verify changes (e.g. with a temporary console project linking the source files; remove it afterward).
- In this MAUI version, `LineBreakMode` has no `TailTrunc` (use `CharacterWrap`); `ScrollBarVisibility` has no `Auto` (use `Default`/`Hidden`/`Visible`).
- .NET 11's CsWinRT source generator raises `CsWinRT1032` for collection expressions targeting an interface: use `new[] { ... }` instead.
- Compiled bindings (`x:DataType`) are enabled; check new XAML bindings for MAUIX errors during the build.
- Do not start, stop, or otherwise touch the running Basalt server (engine of the dev machine); read-only HTTP GETs (`/health`, `/metrics`, `/slots`) and `basalt.exe --help` are safe.

## Conventions

- Follow existing patterns: one repository per domain object with an interface and its own connection per call; VMs inherit from `BaseViewModel` (`IsBusy`, `Title`).
- UI text (labels, placeholders, hints, status messages, server log lines) and code comments (.cs and .xaml) must be in English. UI references in comments should use English names too.
- Plans live under `.alta/plans/` (not ignored) and should be committed with the corresponding implementation.
- Do not add dependencies/frameworks/layers for small changes; prefer the smallest coherent change.