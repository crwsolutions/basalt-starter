---
title: llama-cpp-starter volledig overnemen als basalt-starter
status: done
created: 2026-12-18
summary: Kopieer het complete .NET MAUI-project naar basalt-starter en vervang de llama.cpp-laag (GGUF-scan, profiel-flags, serverproces, Prometheus-metrics) door de Basalt-equivalenten (.basalt-header, gegenereerde config-JSON + `basalt serve`, JSON-/metrics).
---

# basalt-starter: llama-cpp-starter porteren naar Basalt

`llama-cpp-starter` stuurt `llama-server.exe` met een profiel vol CLI-flags. Basalt draait anders: `basalt.exe serve --config FILE` leest één config-JSON (`models[]` + `engine` + `server`), het serverside is een Python-server met OpenAI/Anthropic-API en JSON-endpoints (`/health`, `/slots`, `/metrics`). Na dit werk is `basalt-starter` een werkend MAUI-project dat `E:\basalt`-runtimes en `.basalt`-modellen scant, per model een klein profiel (alias, gpu, gpu-mode, kv, max-context, host, port) bewaart, laadt via een gegenereerde config, en dezelfde 6 status-kaarten + benchmark toont — zonder vision/mmproj-logica (out of the box).

**Beveiliging:** de draaiende Basalt-server (poort 8080, engine van deze sessie) wordt nooit gestart, gestopt of geraakt; alleen leesbare HTTP-GETs (`/health`, `/metrics`, `/slots`) en `--help` zijn gebruikt. Het plan voert nooit `basalt serve` uit; validatie is `dotnet build`.

## Wat verandert

### Kopie en renaming

Kopieer van `E:\repos\crwsolutions\llama-cpp-starter` naar de bestaande `basalt-starter`-repo: `src/` (alleen bronbestanden, géén `bin/obj`), `art/`, `.gitignore`, `AGENTS.md` (hieronder herschreven). Skip: `.git`, `.vs`, `.alta`, `.build-verifyPlatforms`, `.verify-pp`, `docs/llama-server-help.txt`. Renames: projectmap en `-namespace LlamaCppStarterApp` → `BasaltStarterApp`, `llama-cpp-starter.slnx` → `basalt-starter.slnx`, csproj/assembly `llama_cpp_starter` → `basalt_starter`, DB-bestand `llamacppstarter_data.db` → `basaltstarter_data.db` (nieuwe app, dus schone migratie 0→4), UI-tekst "llama-server" → "basalt".

### docs/basalt-help.txt

De volledige `basalt --help` (serve/doctor/config-check + alle engine-flags) wordt opgeslagen als `docs/basalt-help.txt` — hetzelfde referentiepatroon als `docs/llama-server-help.txt`. De output is al vastgelegd in deze sessie.

### Profiel: klein veldenset, config-JSON in plaats van CLI-flags

`ProfileParameters` wordt de kleine set (allemaal nullable, leeg = app-default):

```csharp
public partial string? ModelAlias { get; set; }   // leeg = "{model} [{profiel}]"
public partial string? Gpu { get; set; }          // "0,1" (nvidia-smi-nummers)
public partial string? GpuMode { get; set; }      // peer | split | tensor
public partial string? Kv { get; set; }           // fp16 | int8 | nvfp4 | k8v4 | k8v5 | fp8
public partial int? MaxContext { get; set; }      // default 131072
public partial string? HostBind { get; set; }     // server.host, leeg = key weg
public partial int? Port { get; set; }            // server.port, default 8080
```

Weg: alle llama-specifieke velden (CtxSize, SplitMode, Ngl, spec-*, cache-type-*, mmproj/vision, thinking, sampling-*, Jinja, LogColors, EnableMetrics, …) inclusief `GlobalLaunchDefaults`' grote referentie-commando en `Model.MmprojPath`.

`LlamaServerCommandBuilder` wordt **`BasaltConfigWriter`** (pure static): schrijft de gegenereerde config naar `FileSystem.AppDataDirectory/basaltstarter/profiles/{profileId}.json` en geeft tegelijk de preview-JSON terug. De app-defaults (door de gebruiker aangeleverd) vullen in wat het profiel leeg laat:

```json
{
  "version": 2,
  "models": [{
    "model": "E:\\basalt\\models\\Swift-Qwen4-35B-A3B-NVFP4.basalt",
    "alias": "Swift-Qwen4-35B-A3B-NVFP4 [Default]",
    "gpu": "0,1", "gpu-mode": "split", "kv": "int8",
    "max-context": 131072
  }],
  "engine": {
    "spec": 8, "suffix-draft": 3, "mtp-window": 32768,
    "prompt-cache": 6, "prompt-cache-root": 2048, "prompt-cache-every": 16384,
    "expert-cache": "auto", "resident-experts": true,
    "conversation-cache-mib": 12288, "conversation-cache-slots": 4,
    "vram-reserve-mib": 4096, "adapt-swaps": 16, "adapt-every": 1
  },
  "server": { "host": "0.0.0.0", "port": 8080 }
}
```

(Leeg profiel = bovenstaande waarden; `host` alleen wanneer `HostBind` gezet is.)

### Process: `basalt.exe serve --config`

`LlamaServerProcessService` → `BasaltProcessService`: start `bin\basalt.exe serve --config <gegenereerde-config.json>` met `WorkingDirectory = bin-map` (het `start.bat`-patroon) en `CreateNoWindow`; het bestaande Unload-mechanisme (Ctrl+C via `AttachConsole` → 30 s → `Kill(entireProcessTree)`; shutdown-sync op `Window.Destroying`) blijft onaangeroerd. `serve` draait eerst `basalt doctor`; faalt een check, dan stopt het proces met de doctor-regels in het log. Health-polling op `GET /health` tot `loaded == true` (`ServerHealthService`; veld `status:"ok"`, `loaded`, `loading`).

### Runtimes en modellen scannen

- `RuntimeScannerService`: recursief zoeken op `basalt.exe`; `DetectBackend` valt weg → `Backend = "Blackwell/CUDA"` (Basalt ondersteunt alleen sm_120). Runtime-map = de basalt-install-root (bijv. `E:\basalt\basalt-v0.8.0-windows-x64`).
- `ModelScannerService`: `*.basalt`-scan; alleen `NAME-01.basalt` geldt als model, `NAME-02+` (partbestanden) worden overgeslagen zoals nu projectors. Naam uit bestandsnaam (PascalCase), quant uit bestandsnaam (`NVFP4`); `ModelCompanionService` valt weg (één `.basalt`-pack bevat alles), alleen de naam/quant-helpers blijven.

### Metadata: `BasaltMetadataReader` (vervangt `GgufMetadataReader`)

Leest de binaire header (`model_format.hpp`: magic `BASALTMF`, 64 KiB header, `SectionEntry`-table van 128 B) en de `meta`-sectie (JSON met modelnaam en `gguf_kv`):

```csharp
// Header: 8 B magic + uint32 version + uint32 n_sections; entries: name[64], offset u64, bytes u64, sha256[32], part u8
// meta-JSON streamen met Utf8JsonReader (sectie kan groot zijn; alleen benodigde keys)
```

`Model.MetadataJson` (9 velden, spiegel van het llama-patroon): sourceFolder, modelFile, quant, registeredAt, basaltMetadataAvailable, basaltVersion (header), modelName, contextLength (uit `gguf_kv`), hasChatTemplate (section `tokenizer/chat_template.jinja` aanwezig). Elke fout → lege dictionary.

### Capabilities en vision-logica weg

`ModelCapabilityService` blijft (12-veld-samenvatting + chips) maar leest uit header-`meta` + section-namen: MoE = `experts`-sectie, drafter-chip = `mtp/*` (→ "MTP") / `dspark/gguf` (→ "DSpark") / `hc8`, vision = `vision/*`-secties, context en chat template uit `meta`. Weg: `MmprojModeConverters`, mmproj-toggle in `ModelsViewModel`, `MmprojMode`-enum, `GetEffectiveMmproj`, companion-resolutie (`ResolveDraftModelPath`, `WithoutMtpSpec`).

### Metrics: JSON i.p.v. Prometheus

`/metrics` is één JSON-object (`engine`, `live`, `requests[]`, `best`), `/slots` één object (niet een array). Kaart-mapping:

| Kaart | Bron (Bestaand) | Basalt-bron |
| --- | --- | --- |
| Model status | lokale state | ongewijzigd (`ModelRuntimeStatusTracker`) |
| Hardware | nvidia-smi | ongewijzigd |
| Stats | `/slots` | `/slots`: `state`, `tok_s`, `generated`, `ctx_used` |
| Tokens | `/metrics` Prometheus | `/metrics`: laatste request `decode_tok_s`, `live.tok_s` |
| MTP tokens | Prometheus drafter-totalen | `/slots` `drafts_accepted`/`drafts_offered` (+ `/metrics` `best`) |
| KV cache | Prometheus kv | `/metrics` `live.kv.used_tokens`/`capacity_tokens` (balk 0..1) |

`RuntimeMetrics`/`RuntimeDashboardService` worden herschreven als JSON-parsing (`System.Text.Json`); `RuntimeMetricPollerService` verliest de 501-/metrics-uitzondering (altijd aanwezig) en de Prometheus-regels; `KvCacheUsagePercent`/`KvCacheBarValue`-patroon blijft.

### Benchmark: overnemen, minimaal aanpassen

`BenchmarkRunnerService` blijft (werkt tegen `v1/chat/completions`): val `cache_prompt: false` uit de body, val de cached-prompt-assertie uit (Basalt cacheert altijd; `reused`-tokens uit `/metrics`-requests zijn dan de eerlijke bron — tonen alleen wat de server meldt, zoals nu), lees de engine-version via `basalt.exe --version`. Workloads, geschiedenis en UI blijven.

## Steps

- [x] 1. Kopieer `src/`, `art/`, `.gitignore` uit llama-cpp-starter naar basalt-starter (zonder bin/obj/.vs/.git); rename map/csproj/slnx/namespace/assembly/DB-bestand; global search-replace `LlamaCppStarter`/`llama_cpp_starter` → `BasaltStarter`/`basalt_starter`.
- [x] 2. Schrijf `docs/basalt-help.txt` (de vastgelegde `basalt --help`-output); verwijder `docs/llama-server-help.txt` en `docs/prototype-schermen.txt` uit de kopie.
- [x] 3. `Models/ProfileParameters.cs`: kleine veldenset + `BasaltLaunchDefaults` (de aangeleverde waarden) + `Clone/ToJson/FromJson/TryParse/IsEmpty`; verwijder mmproj/spec/thinking-velden.
- [x] 4. Nieuwe `Services/BasaltConfigWriter.cs` (pure static): profiel + app-defaults → config-JSON (voorbeelding en opslag); `ModelsViewModel`-preview en veldeneditors hierop; mmproj-toggle en `MmprojModeConverters` weg.
- [x] 5. `Services/BasaltProcessService.cs` + `ServerHealthService` op `/health` (`loaded`); `BasaltConfigWriter`-pad meesturen; bestaand Ctrl+C/kill-mechanisme behouden.
- [x] 6. `RuntimeScannerService` (basalt.exe, Backend "Blackwell/CUDA") en `ModelScannerService` (`*.basalt`, `-01`-only, naam/quant uit bestandsnaam); `ModelCompanionService` verwijderen.
- [x] 7. Nieuwe `Services/BasaltMetadataReader.cs` (header + `meta`-streamen) i.p.v. `GgufMetadataReader`; `Model.MetadataJson`-velden; `ModelCapabilityService` op header-meta + section-namen.
- [x] 8. `RuntimeMetrics`/`RuntimeDashboardService`/`RuntimeMetricPollerService` op JSON `/metrics` + `/slots` volgens de kaart-tabel; `RuntimeMetricSummaryTracker`-snapshot velden (tok/s, KV 0..1) aanpassen.
- [x] 9. `BenchmarkRunnerService`: `cache_prompt` en de reuse-assertie eruit, `basalt.exe --version` voor de run-history.
- [x] 10. UI-teksten en XAML: "llama"→"basalt", profielpanel op de nieuwe velden; `AGENTS.md` en `README.md` herschrijven voor Basalt; `AppSettings`-sleutels (`ModelsDirectory`/`RuntimeDirectory`) unchanged.

## How it is verified

- [x] `dotnet build src/BasaltStarterApp -f net11.0-windows10.0.19041.0` → 0 warnings / 0 errors.
- [x] `BasaltConfigWriter`-preview handmatig gecontroleerd tegen het bovenstaande voorbeeld-JSON (leeg profiel = app-defaults).
- [x] `BasaltMetadataReader` op de 3 modellen in `E:\basalt\models` (naam, versie, context, chat template) — alleen header-bytes lezen, geen engine.
- [ ] `grep -ri "llama\|gguf\|mmproj" src/` → alleen historische referenties in comments, geen codepaden.
- [ ] De gebruiker start de app zelf en laadt een profiel (poort 8080 conflict dan met de draaiende server — bewust gekozen).

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Launch-mechanisme | Gegenereerde config-JSON + `basalt serve --config` | Basalt's server leest al zijn opties uit de config; CLI-flags na `serve` zijn server-args, geen engine-flags |
| Poort-profieldefault | 8080 | Keuze van Colin; conflict met de draaiende server is zijn keuze |
| Aangeleverde default-blok | Profiel leeg → die waarden in de config; `max-context` in `models[]`, rest in `engine`; `kv-resident` achterwege gelaten | Helpdefinities: `max-context` is een model-flag; `kv-resident` is onduidelijk (ratio vs. cellen) en door Colin weggelaten |
| Vision/mmproj | Helemaal weg | Werkt out of the box; geen companion-bestanden bij `.basalt`-packs |
| Metrics-parsing | Herschrijven naar JSON | Basalt `/metrics` is JSON, geen Prometheus-tekst |
| `--python` | Niet doorgeven | `serve` pakt `.venv`/`python` zelf; de install-root heeft geen `.venv` en draait nu ook zó |

## Risks

- Poort 8080 is bezet zolang de huidige server draait: een Load-test faalt op de doctor-portcheck; dat is het doctor-gedrag, geen bug.
- `/slots` is een object met wisselende velden per state; de Stats-kaart moet null-safe parsen (patroon uit de llama-versie behouden).

## Out of scope

- Het aanpassen/theoreren van de Basalt-engine zelf; geen `basalt serve`-starts door de agent.
- Nieuwe features bovenop het llama-cpp-starter-functionele spectrum (Settings blijft placeholder).
- Android/iOS/MacCatalyst-targets: wel meegenomen in de csproj-rename, niet gevalideerd (Windows-only validatie zoals in het origineel).