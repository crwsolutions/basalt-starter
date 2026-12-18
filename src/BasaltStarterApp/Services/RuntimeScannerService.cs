using BasaltStarterApp.Models;
using BasaltStarterApp.Repositories;

namespace BasaltStarterApp.Services;

public class RuntimeScannerService
{
    private readonly IRuntimeRepository _runtimeRepository;

    public RuntimeScannerService(IRuntimeRepository runtimeRepository)
    {
        _runtimeRepository = runtimeRepository;
    }

    /// <summary>
    /// Recursively find basalt.exe in the given folder. Upsert on ExecutablePath.
    /// Basalt only supports Blackwell (sm_120), so the backend is always "Blackwell/CUDA".
    /// </summary>
    public async Task<List<Runtime>> ScanAsync(string directory)
    {
        var runtimes = new List<Runtime>();

        if (Directory.Exists(directory))
        {
            foreach (var exe in Directory.EnumerateFiles(directory, "basalt.exe", SearchOption.AllDirectories))
            {
                var location = Path.GetDirectoryName(exe) ?? string.Empty;
                // The runtime row names the install root (the folder above the bin folder).
                var name = Path.GetFileName(Path.GetDirectoryName(location) ?? location);
                runtimes.Add(new Runtime
                {
                    Name = name,
                    ExecutablePath = exe,
                    Backend = "Blackwell/CUDA",
                    Status = "Installed",
                    Location = location
                });
            }
        }

        foreach (var runtime in runtimes)
        {
            await _runtimeRepository.UpsertAsync(runtime);
        }

        return await _runtimeRepository.GetAllAsync();
    }
}