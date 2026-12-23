using System.Text.Json;
using BasaltStarterApp.Models;
using BasaltStarterApp.Repositories;

namespace BasaltStarterApp.Services;

public class ModelScannerService
{
    private readonly IModelRepository _modelRepository;
    private readonly IProfileRepository _profileRepository;

    public ModelScannerService(IModelRepository modelRepository, IProfileRepository profileRepository)
    {
        _modelRepository = modelRepository;
        _profileRepository = profileRepository;
    }

    /// <summary>Number of multi-part pack files (NAME-02+) kept out of the model list during the last scan.</summary>
    public int SkippedPartCount { get; private set; }

    /// <summary>
    /// Recursively scan for *.basalt (reparse points/system files are skipped).
    /// Only NAME-01.basalt (or a plain NAME.basalt) is a model; later parts of a
    /// multi-part pack are skipped (the engine finds them beside part 1).
    /// Upsert on Path (incl. ModelId/MetadataJson); files that disappeared from this folder are deleted.
    /// Every model gets a Default profile seeded with the standard launch values
    /// (an existing one that is still empty gets them too).
    /// </summary>
    public async Task<List<Model>> ScanAsync(string directory)
    {
        var models = new List<Model>();
        var skippedParts = 0;
        var scannedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (Directory.Exists(directory))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint
            };
            var dirs = Directory.EnumerateFiles(directory, "*.basalt", options)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

            foreach (var file in dirs)
            {
                if (ModelNaming.IsLaterPart(file))
                {
                    skippedParts++;
                    continue;
                }

                models.Add(await BuildModelAsync(directory, file, scannedAt));
            }
        }

        SkippedPartCount = skippedParts;

        await _modelRepository.UpsertManyAsync(models);

        // Remove files that disappeared from this folder (only within the scanned folder)
        var dirPrefix = directory.Replace('\\', '/').TrimEnd('/').ToLowerInvariant() + "/";
        var existingPaths = models.Select(m => m.Path.Replace('\\', '/').ToLowerInvariant()).ToHashSet();
        var all = await _modelRepository.GetAllAsync();
        foreach (var model in all)
        {
            var path = model.Path.Replace('\\', '/').ToLowerInvariant();
            if (path.StartsWith(dirPrefix, StringComparison.Ordinal) && !existingPaths.Contains(path))
            {
                await _modelRepository.DeleteAsync(model.Id);
            }
        }

        // Default profile seeding: only the still-existing DB rows from the scanned folder
        // (the local upsert list has no autoincrement Ids yet).
        all = await _modelRepository.GetAllAsync();
        var scannedDbModels = all
            .Where(m => m.Path.Replace('\\', '/').ToLowerInvariant().StartsWith(dirPrefix, StringComparison.Ordinal))
            .ToList();
        await SeedDefaultProfilesAsync(scannedDbModels);

        return all;
    }

    private static async Task<Model> BuildModelAsync(string root, string file, long scannedAt)
    {
        var info = await BasaltMetadataReader.TryReadAsync(file);
        var quant = ModelNaming.InferQuant(file);
        var displayName = Path.GetFileNameWithoutExtension(file);

        // Drop the trailing quant token from the display name (NVFP4/QAD/… read as the Quant column).
        if (!string.IsNullOrEmpty(quant))
        {
            var suffix = displayName.Length >= quant.Length + 1 && displayName[displayName.Length - quant.Length - 1] == '-'
                ? displayName[(displayName.Length - quant.Length - 1)..]
                : string.Empty;
            if (suffix.Length > 0 && displayName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                displayName = displayName[..(displayName.Length - suffix.Length)];
            }
        }

        return new Model
        {
            Path = file,
            ModelId = ModelNaming.ModelIdForPath(root, file),
            Name = ModelNaming.FriendlyName(displayName),
            Quant = string.IsNullOrWhiteSpace(quant) ? "unknown" : quant,
            SizeBytes = new FileInfo(file).Length,
            ScannedAt = scannedAt,
            MetadataJson = BuildMetadataJson(file, quant, scannedAt, info)
        };
    }

    /// <summary>
    /// Metadata JSON blob with exactly the 9 specified fields (source: .basalt header + meta section + file name).
    /// Corrupt/unreadable → basaltMetadataAvailable=false + empty/unknown fields (must not crash).
    /// </summary>
    public static string BuildMetadataJson(string file, string quant, long scannedAt, BasaltModelInfo info)
    {
        var fields = new Dictionary<string, object?>
        {
            ["sourceFolder"] = Path.GetDirectoryName(Path.GetFullPath(file)) ?? string.Empty,
            ["modelFile"] = file,
            ["quant"] = string.IsNullOrWhiteSpace(quant) ? "unknown" : quant,
            ["registeredAt"] = scannedAt,
            ["basaltMetadataAvailable"] = info.Available,
            ["basaltVersion"] = info.Available ? info.Version.ToString() : "unknown",
            ["modelName"] = string.IsNullOrWhiteSpace(info.ModelName) ? "unknown" : info.ModelName,
            ["hasChatTemplate"] = info.HasChatTemplate
        };
        if (info.ContextLength > 0)
        {
            fields["contextLength"] = info.ContextLength;
        }

        return JsonSerializer.Serialize(fields, new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        });
    }

    /// <summary>
    /// Default-profile seeding for all scanned models: a missing Default profile is created
    /// with the standard launch values; an existing one that is still empty gets them too
    /// (a filled profile is never touched).
    /// </summary>
    private async Task SeedDefaultProfilesAsync(List<Model> models)
    {
        foreach (var model in models)
        {
            var profiles = await _profileRepository.GetByModelAsync(model.Id);
            var defaultProfile = profiles.FirstOrDefault(p => p.IsDefault);
            if (defaultProfile is null)
            {
                await _profileRepository.UpsertAsync(new Profile
                {
                    Name = "Default",
                    ModelId = model.Id,
                    IsDefault = true,
                    Port = StandardLaunchValues.Port,
                    ParamsJson = StandardLaunchValues.ToParameters().ToJson()
                });
                continue;
            }

            if (ProfileParameters.TryParse(defaultProfile.ParamsJson, out var parameters, out _))
            {
                // Fill a Default profile that is still empty (e.g. scanned before the standard values existed).
                if (parameters.IsEmpty())
                {
                    defaultProfile.ParamsJson = StandardLaunchValues.ToParameters().ToJson();
                    await _profileRepository.UpsertAsync(defaultProfile);
                }
                else
                {
                    // Default profiles seeded before a standard field existed lack its key
                    // (vision, ple-io, resident-experts, log-colors): fill it so the standard
                    // launch values apply (the scanner is the only writer).
                    var filled = false;
                    if (parameters.Vision is null)
                    {
                        parameters.Vision = StandardLaunchValues.Vision;
                        filled = true;
                    }
                    if (parameters.PleIo is null)
                    {
                        parameters.PleIo = StandardLaunchValues.PleIo;
                        filled = true;
                    }
                    if (parameters.ResidentExperts is null)
                    {
                        parameters.ResidentExperts = StandardLaunchValues.ResidentExperts;
                        filled = true;
                    }
                    if (parameters.LogColors is null)
                    {
                        parameters.LogColors = StandardLaunchValues.LogColors;
                        filled = true;
                    }
                    if (filled)
                    {
                        defaultProfile.ParamsJson = parameters.ToJson();
                        await _profileRepository.UpsertAsync(defaultProfile);
                    }
                }
            }
        }
    }
}