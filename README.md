# basalt-starter

![basalt-starter overview](art/screenshot.png)

A .NET MAUI desktop app (Windows) that launches `basalt.exe serve` with per-model launch profiles. The user interface is in English.

## What the app does

- **Runtimes** — pick a folder with Basalt installations; the app scans it recursively for `basalt.exe` and stores the runtimes in a local SQLite database.
- **Models** — scan a models folder for `.basalt` model files (PascalCase name and quantization from the file name, size; only `NAME-01.basalt` counts as the model — later part files are skipped). Each model gets Basalt metadata (JSON blob in the DB) and, on selection, a capability summary (architecture, context length, chat template, vision, MoE, …) — cached as a JSON blob on the model and re-read as soon as the file changes. Models are single-selectable; below the selected model sit its **launch profiles**. Per model you manage launch profiles: the Basalt config fields (alias, gpu, gpu-mode, kv, max-context, host, port) in one editor panel with a live command preview. Profiles are stored as JSON blobs; each new model gets a `Default` profile seeded from the app-global defaults (cannot be renamed or removed).
- **Overview** — pick model + launch profile + runtime and click **Load**: the app starts `basalt.exe serve --model <file> <flags>` from the profile (live log + health polling on `/health` until `loaded`). **Unload** stops the server with Ctrl+C (console signal), waits up to 30 s and then kills the process tree. When the app closes, a running server is stopped. The middle shows 6 status cards (Model status, Hardware, Stats, Tokens, MTP tokens, KV cache): Model status from local status state, Hardware via **nvidia-smi** (machine-wide, independent of a loaded model: per-PID as soon as the server is running, otherwise the full GPU list; 10 s cache; absent → "Unavailable"), Stats live from `/slots`, and Tokens/MTP tokens/KV cache from `/metrics` (JSON, poll every 2 s).
- **Benchmark** — run a fixed set of sequential coding-agent workloads against the model/profile/runtime selected on Overview (which must already be loaded). Choose measurement repetitions and toggle warm-up; those preferences are remembered between visits. Add an optional comment for each run. Run history saves the settings, comment, and Basalt version (read from `basalt.exe --version`) alongside the result. It never starts or stops the server. Simulated tool calls and run snapshots are saved locally for history and category breakdowns.
- **Settings** — placeholder (still to do). Folder settings are already persisted internally.

## Workflow

1. **Select runtime** — on the Runtimes screen, pick the Basalt install folder and scan; the app finds `basalt.exe` and stores it.
2. **Scan models** — on the Models screen, pick a models folder and scan for `.basalt` model files (part files `NAME-02+` are skipped).
3. **Select model** — pick a model; its Basalt metadata and capability summary are shown (cached in the DB, re-read when the file changes).
4. **Maintain profile** — manage the model's launch profiles: the Basalt config fields in one editor panel with a live config-JSON preview; new models start from a `Default` profile based on the app-global defaults.
5. **Overview** — on the Overview screen, pick the model, launch profile and runtime; the status cards show model status, hardware, stats, tokens, MTP tokens and KV cache.
6. **Load** — click **Load**: the app starts `basalt serve` with the profile's flags (live log + health polling); **Unload** stops it (Ctrl+C, kill after 30 s if needed).
7. **Benchmark** — select and load a model/profile/runtime on Overview, then start the fixed workload from Benchmark. Missing or unverifiable timings stay unavailable. Tool actions are deterministic simulations without filesystem or external side effects.

## Architecture

MVVM (CommunityToolkit.MVVM) with a Repository/Services layer:

```
Models/        : Model (ModelId + MetadataJson + CapabilitiesJson), Profile, ProfileParameters, Runtime, BasaltServerState
Repositories/  : IModelRepository, IProfileRepository, IRuntimeRepository, IAppSettingsRepository,
                  IBenchmarkRepository (Dapper + SQLite, user_version 4)
Services/      : BenchmarkRunnerService, BasaltMetadataReader, ModelNaming (pure static), ModelCapabilityService (pure static),
                 ModelScannerService, RuntimeScannerService, BasaltCommandBuilder (pure static),
                 BasaltProcessService (singleton, LoadedSession), ServerHealthService,
                 RuntimeMetrics/RuntimeDashboardService (pure static, JSON /metrics + /slots), ModelRuntimeStatusTracker,
                 GpuStatusProbeService/GpuSummaryCache/GpuSummaryService (nvidia-smi only),
                 RuntimeMetricSummaryTracker, RuntimeMetricPollerService
ViewModels/    : OverviewViewModel, ModelsViewModel, RuntimesViewModel, SettingsViewModel, BenchmarkViewModel
Views/         : OverviewPage, ModelsPage, RuntimesPage, SettingsPage, BenchmarkPage (Shell flyout)
```

Database: `basaltstarter_data.db` in `FileSystem.AppDataDirectory`, migrated via `PRAGMA user_version`.