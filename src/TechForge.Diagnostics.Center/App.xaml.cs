using System.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace TechForge.Diagnostics.Center;

public partial class App : Application
{
    private ServiceProvider? _services;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var services = new ServiceCollection();
        services.AddSingleton(_ => WindowsDiagnosticComposition.Create());
        services.AddSingleton(s => s.GetRequiredService<WindowsDiagnosticComposition>().Engine);
        services.AddSingleton(s => s.GetRequiredService<WindowsDiagnosticComposition>().Benchmarks);
        services.AddSingleton<ILocalInteraction, LocalInteraction>();
        services.AddSingleton<DiagnosticCenterViewModel>();
        services.AddSingleton<StorageInspectorViewModel>();
        services.AddSingleton<BenchmarkViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        _services.GetRequiredService<MainWindow>().Show();
    }
    protected override void OnExit(ExitEventArgs e) { _services?.Dispose(); base.OnExit(e); }
}
