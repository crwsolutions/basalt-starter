using System.ComponentModel;
using CommunityToolkit.Maui.Storage;
using BasaltStarterApp.Models;
using BasaltStarterApp.Repositories;
using BasaltStarterApp.Services;

namespace BasaltStarterApp.ViewModels;

public partial class ModelsViewModel : BaseViewModel
{
    public const string ModelsDirectorySetting = "ModelsDirectory";

    private readonly IModelRepository _modelRepository;
    private readonly IProfileRepository _profileRepository;
    private readonly ModelScannerService _modelScanner;
    private readonly IAppSettingsRepository _appSettings;

    private bool _loaded;
    private string? _selectedProfileOriginalName;

    public ModelsViewModel(
        IModelRepository modelRepository,
        IProfileRepository profileRepository,
        ModelScannerService modelScanner,
        IAppSettingsRepository appSettings)
    {
        _modelRepository = modelRepository;
        _profileRepository = profileRepository;
        _modelScanner = modelScanner;
        _appSettings = appSettings;
        Title = "Models";
    }

    [ObservableProperty]
    public partial ObservableCollection<Model> Models { get; set; } = new();

    [ObservableProperty]
    public partial ObservableCollection<Profile> Profiles { get; set; } = new();

    [ObservableProperty]
    public partial string FolderPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [NotifyPropertyChangedFor(nameof(ModelAliasDefaultPlaceholder))]
    [ObservableProperty]
    public partial Model? SelectedModel { get; set; }

    [NotifyPropertyChangedFor(nameof(ModelAliasDefaultPlaceholder))]
    [ObservableProperty]
    public partial Profile? SelectedProfile { get; set; }

    /// <summary>One instance per selected profile; the bottom-right panel binds directly to it.</summary>
    [ObservableProperty]
    public partial ProfileParameters? CurrentParameters { get; set; }

    /// <summary>
    /// Model alias default for the "Model alias" entry (converter parameter): the app default
    /// that the generated config gets when the field is left unspecified ("{model name} [{profile name}]").
    /// </summary>
    public string ModelAliasDefaultPlaceholder
    {
        get
        {
            var model = SelectedModel?.Name;
            var profile = SelectedProfile?.Name;
            if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(profile))
            {
                return string.Empty;
            }

            return $"{model} [{profile}]";
        }
    }

    /// <summary>Read-only command preview: the command line that Load actually starts.</summary>
    [ObservableProperty]
    public partial string CommandPreview { get; set; } = string.Empty;

    /// <summary>Capability chips (metadata summary) of the selected model; empty = not selected yet.</summary>
    [ObservableProperty]
    public partial string SelectedModelCapabilitySummaryText { get; set; } = string.Empty;

    internal async Task EnsureLoadedAsync()
    {
        if (!_loaded)
        {
            _loaded = true;
            IsBusy = true;
            try
            {
                FolderPath = await _appSettings.GetValueAsync(ModelsDirectorySetting) ?? string.Empty;
                Models = new ObservableCollection<Model>(await _modelRepository.GetAllAsync());
                if (Models.Count > 0)
                {
                    // Triggers OnSelectedModelChanged → loads profiles + capabilities.
                    SelectedModel = Models[0];
                }
            }
            catch (Exception ex)
            {
                StatusText = $"Failed to load: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
        else
        {
            await RefreshAsync();
        }
    }

    internal async Task RefreshAsync()
    {
        var prevModelId = SelectedModel?.Id;
        Models = new ObservableCollection<Model>(await _modelRepository.GetAllAsync());

        var target = prevModelId is int id ? Models.FirstOrDefault(m => m.Id == id) : null;
        SelectedModel = target ?? Models.FirstOrDefault();
        await LoadProfilesAsync();
        await LoadCapabilityAsync();
    }

    partial void OnSelectedModelChanged(Model? value)
    {
        _ = LoadProfilesAsync();
        _ = LoadCapabilityAsync();
    }

    private async Task LoadProfilesAsync()
    {
        var model = SelectedModel;
        if (model is null)
        {
            Profiles = new ObservableCollection<Profile>();
            SelectedProfile = null;
            return;
        }

        var prevProfileId = SelectedProfile?.Id;
        var profiles = (await _profileRepository.GetByModelAsync(model.Id)).ToList();

        foreach (var profile in profiles)
        {
            profile.ModelName = model.Name;
        }

        // Model changed while loading → ignore the result
        if (!ReferenceEquals(SelectedModel, model))
        {
            return;
        }

        Profiles = new ObservableCollection<Profile>(profiles);
        SelectedProfile = (prevProfileId is int pid ? profiles.FirstOrDefault(p => p.Id == pid) : null)
            ?? profiles.FirstOrDefault(p => p.IsDefault)
            ?? profiles.FirstOrDefault();
    }

    /// <summary>
    /// Capability of the selected model: DB blob + fingerprint check; on miss/stale
    /// Inspect runs in the background, after which the cache blob is stored.
    /// </summary>
    private async Task LoadCapabilityAsync()
    {
        var model = SelectedModel;
        if (model is null)
        {
            SelectedModelCapabilitySummaryText = string.Empty;
            return;
        }

        ModelCapabilitySummary? summary = null;
        var summaryText = string.Empty;
        if (ModelCapabilityService.TryReadCached(model, out var cached, out summaryText))
        {
            summary = cached;
        }
        else
        {
            var inspection = await ModelCapabilityService.InspectAsync(model);
            // Model changed during the inspection → ignore the result
            if (!ReferenceEquals(SelectedModel, model))
            {
                return;
            }

            summary = inspection.Summary;
            summaryText = inspection.SummaryText;
            model.CapabilitiesJson = ModelCapabilityService.BuildCacheJson(model, summary, summaryText);
            await _modelRepository.UpdateCapabilityAsync(model.ModelId, model.CapabilitiesJson);
        }

        SelectedModelCapabilitySummaryText = summaryText;
    }

    partial void OnSelectedProfileChanged(Profile? value)
    {
        if (value is null)
        {
            CurrentParameters = null;
            CommandPreview = string.Empty;
            _selectedProfileOriginalName = null;
            return;
        }

        _selectedProfileOriginalName = value.Name;

        // Corrupt/old blob → fall back to an empty profile + message (must not crash)
        ProfileParameters.TryParse(value.ParamsJson, out var parameters, out var error);
        if (error is not null)
        {
            StatusText = error;
        }

        if (CurrentParameters is not null)
        {
            CurrentParameters.PropertyChanged -= OnParametersChanged;
        }

        CurrentParameters = parameters;
        CurrentParameters.PropertyChanged += OnParametersChanged;

        value.PropertyChanged -= OnProfileChanged;
        value.PropertyChanged += OnProfileChanged;

        UpdateCommandPreview();
    }

    private void OnParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        UpdateCommandPreview();
    }

    private void OnProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The alias field shows the default alias built from the model + profile name.
        if (e.PropertyName == nameof(Profile.Name))
        {
            OnPropertyChanged(nameof(ModelAliasDefaultPlaceholder));
        }
    }

    private void UpdateCommandPreview()
    {
        if (SelectedModel is null || SelectedProfile is null || CurrentParameters is null)
        {
            CommandPreview = string.Empty;
            return;
        }

        // Same resolution as the real load (pure static) → the preview shows exactly what is started.
        CommandPreview = BasaltCommandBuilder.BuildCommandLine(
            BasaltCommandBuilder.BuildArgs(SelectedModel, CurrentParameters, SelectedProfile.Port, SelectedProfile.Name));
    }

    /// <summary>Step size for the +/- buttons next to Max context (± one 32768-token step).</summary>
    private const int MaxContextStep = 32768;

    /// <summary>Increase the max context by one step (null = Basalt's default 8192; result never below 0).</summary>
    [RelayCommand]
    private void IncreaseMaxContext()
    {
        var parameters = CurrentParameters;
        if (parameters is null)
        {
            return;
        }

        parameters.MaxContext = Math.Max(0, (parameters.MaxContext ?? ProfileParameters.BasaltMaxContextDefault) + MaxContextStep);
    }

    /// <summary>Decrease the max context by one step (null = Basalt's default 8192; result never below 0).</summary>
    [RelayCommand]
    private void DecreaseMaxContext()
    {
        var parameters = CurrentParameters;
        if (parameters is null)
        {
            return;
        }

        parameters.MaxContext = Math.Max(0, (parameters.MaxContext ?? ProfileParameters.BasaltMaxContextDefault) - MaxContextStep);
    }

    /// <summary>Scan the models folder (*.basalt files; Default profiles are seeded by the scanner).</summary>
    [RelayCommand]
    private async Task ScanModelsAsync()
    {
        if (string.IsNullOrEmpty(FolderPath) || !System.IO.Directory.Exists(FolderPath))
        {
            StatusText = "Models folder not found. Choose a folder first.";
            return;
        }

        IsBusy = true;
        try
        {
            var models = await _modelScanner.ScanAsync(FolderPath);
            Models = new ObservableCollection<Model>(models);

            var prevId = SelectedModel?.Id;
            SelectedModel = (prevId is int id ? models.FirstOrDefault(m => m.Id == id) : null) ?? models.FirstOrDefault();
            await LoadProfilesAsync();
            await LoadCapabilityAsync();

            var status = $"{Models.Count} model(len) gevonden in {FolderPath}";
            if (_modelScanner.SkippedPartCount > 0)
            {
                status += $" ({_modelScanner.SkippedPartCount} partbestanden overgeslagen: alleen -01.t/make is een model)";
            }
            StatusText = status;
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to scan: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Pick a different models folder (remembered in AppSettings) and scan immediately.</summary>
    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        try
        {
            var result = await FolderPicker.Default.PickAsync();
            if (!result.IsSuccessful || result.Folder is null || string.IsNullOrEmpty(result.Folder.Path))
            {
                return;
            }

            FolderPath = result.Folder.Path;
            await _appSettings.SetAsync(ModelsDirectorySetting, result.Folder.Path);
            await ScanModelsAsync();
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to choose folder: {ex.Message}";
        }
    }

    /// <summary>Create a new profile for the selected model, seeded with the app-global launch defaults.</summary>
    [RelayCommand]
    private async Task AddProfileAsync() => await AddProfileCoreAsync();

    private async Task AddProfileCoreAsync()
    {
        var model = SelectedModel;
        if (model is null)
        {
            StatusText = "Select a model first.";
            return;
        }

        var name = $"Profiel {Profiles.Count + 1}";
        var i = 2;
        while (Profiles.Any(p => p.Name == name))
        {
            name = $"Profiel {i++}";
        }

        // New profiles start empty: every unset field omits its flag (Basalt's default
        // applies). The standard values seed the Default profile only (see the scanner).
        var profile = new Profile
        {
            Name = name,
            ModelId = model.Id,
            ParamsJson = new ProfileParameters().ToJson()
        };
        profile.ModelName = model.Name;
        await _profileRepository.UpsertAsync(profile);

        await LoadProfilesAsync();
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == profile.Id);
        StatusText = $"New profile '{name}' created for {model.Name}.";
    }

    /// <summary>
    /// Copy a profile for its model (same model, settings, and port); the copy gets a
    /// unique 'Copy of {original name}' name and becomes the selected profile.
    /// </summary>
    [RelayCommand]
    private async Task CopyProfileAsync(Profile? profile)
    {
        if (profile is null)
        {
            return;
        }

        var model = SelectedModel;
        if (model is null || profile.ModelId != model.Id)
        {
            StatusText = "Select this profile's model first.";
            return;
        }

        var baseName = profile.Name;
        var name = $"Copy of {baseName}";
        var i = 2;
        while (Profiles.Any(p => p.Name == name))
        {
            name = $"Copy of {baseName} ({i++})";
        }

        var copy = new Profile
        {
            Name = name,
            ModelId = profile.ModelId,
            IsDefault = false,
            Port = profile.Port,
            ParamsJson = profile.ParamsJson,
            ModelName = model.Name
        };
        await _profileRepository.UpsertAsync(copy);

        await LoadProfilesAsync();
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == copy.Id);
        StatusText = $"Profiel '{name}' aangemaakt (kopie van '{baseName}').";
    }

    /// <summary>Save: ProfileParameters → JSON blob → repo. Renaming the Default profile is blocked.</summary>
    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (SelectedProfile is null || CurrentParameters is null)
        {
            StatusText = "No profile selected.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedProfile.Name))
        {
            StatusText = "Give the profile a name.";
            return;
        }

        if (SelectedProfile.IsDefault
            && _selectedProfileOriginalName is not null
            && !string.Equals(SelectedProfile.Name, _selectedProfileOriginalName, StringComparison.Ordinal))
        {
            // Revert the name and do not save.
            SelectedProfile.Name = _selectedProfileOriginalName;
            StatusText = "The Default profile cannot be renamed.";
            return;
        }

        SelectedProfile.ParamsJson = CurrentParameters.ToJson();
        await _profileRepository.UpsertAsync(SelectedProfile);
        _selectedProfileOriginalName = SelectedProfile.Name;
        StatusText = $"Profile '{SelectedProfile.Name}' saved.";
    }

    /// <summary>Delete; the Default profile is blocked.</summary>
    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        if (SelectedProfile.IsDefault)
        {
            StatusText = "The Default profile cannot be deleted.";
            return;
        }

        var name = SelectedProfile.Name;
        await _profileRepository.DeleteAsync(SelectedProfile.Id);
        await LoadProfilesAsync();
        StatusText = $"Profile '{name}' deleted.";
    }

    /// <summary>Delete a model (profiles disappear via ON DELETE CASCADE).</summary>
    [RelayCommand]
    private async Task DeleteModelAsync(Model? model)
    {
        if (model is null)
        {
            return;
        }

        var name = model.Name;
        await _modelRepository.DeleteAsync(model.Id);
        Models.Remove(model);

        if (ReferenceEquals(SelectedModel, model))
        {
            SelectedModel = Models.FirstOrDefault();
        }

        StatusText = $"Model '{name}' deleted (including profiles).";
    }

    [RelayCommand]
    private async Task OpenFolderAsync(Model? model)
    {
        if (model is null)
        {
            return;
        }

        var folder = Path.GetDirectoryName(model.Path);
        if (folder is not null && System.IO.Directory.Exists(folder))
        {
            try
            {
                await Launcher.OpenAsync(new Uri(folder));
            }
            catch (Exception ex)
            {
                StatusText = $"Could not open folder: {ex.Message}";
            }
        }
    }
}