using Microsoft.Extensions.DependencyInjection;
using BasaltStarterApp.Services;

namespace BasaltStarterApp;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = default!;

    private BasaltProcessService? _processService;

    public App(IServiceProvider serviceProvider)
    {
        Services = serviceProvider;

        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = Services.GetRequiredService<AppWindow>();

        // App exit: stop a running Basalt server synchronously so no orphan
        // process is left behind (see BasaltProcessService.ShutdownServer).
        _processService = Services.GetService<BasaltProcessService>();
        window.Destroying += OnWindowDestroying;

        return window;
    }

    private void OnWindowDestroying(object? sender, EventArgs e)
    {
        try
        {
            _processService?.ShutdownServer();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"OnExit unload failed: {ex.Message}");
        }
    }
}
