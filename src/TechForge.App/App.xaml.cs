using System.Windows;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TechForge.Infrastructure;
using TechForge.Core;
using TechForge.AI;
using TechForge.Mobile;

namespace TechForge.App;
public partial class App : Application
{
    private Mutex? dataMutex;
    private bool ownsDataMutex;
    private readonly IHost host = Host.CreateDefaultBuilder()
        .ConfigureServices((context, services) =>
        {
            services.Configure<LocalDataOptions>(context.Configuration.GetSection("LocalData"));
            services.AddSingleton(provider => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<LocalDataOptions>>().Value);
            services.AddSingleton<SqliteRepairRepository>();
            services.Configure<DeviceReferenceCatalogOptions>(context.Configuration.GetSection("DeviceReferenceCatalog"));
            services.AddSingleton(provider => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DeviceReferenceCatalogOptions>>().Value);
            services.AddSingleton<IDeviceReferenceCatalog, DeviceReferenceCatalog>();
            services.AddSingleton<IManufacturerDocumentation>(provider => new ManufacturerDocumentation(
                provider.GetRequiredService<IDeviceReferenceCatalog>(), provider.GetRequiredService<LocalDataOptions>()));
            services.AddSingleton<IConversationImportStore>(p=>p.GetRequiredService<SqliteRepairRepository>());
            services.AddSingleton<ConversationImportParser>();
            services.AddSingleton<ConversationImportService>();
            services.AddSingleton<ImportAnalysisService>();
            services.AddSingleton<IHistoricalReader>(p=>p.GetRequiredService<SqliteRepairRepository>());
            services.AddSingleton<IIntelligenceStore>(p=>p.GetRequiredService<SqliteRepairRepository>());
            services.AddSingleton<HistoricalContext>();
            services.AddSingleton<IntelligenceEngine>();
            services.AddSingleton<ILaboratoryIntelligence>(p=>p.GetRequiredService<SqliteRepairRepository>());
            services.AddSingleton<HubEvents>();services.AddSingleton<DeviceSessions>();
            services.AddSingleton<IRepairRepository>(p=>new ObservableRepository(p.GetRequiredService<SqliteRepairRepository>(),p.GetRequiredService<HubEvents>()));
            services.AddSingleton<IAiRunStore>(p=>p.GetRequiredService<SqliteRepairRepository>());
            services.AddSingleton<IAttachmentService, AttachmentService>();
            services.AddSingleton<IProtectedConfigurationStore, ProtectedConfigurationStore>();
            services.AddSingleton<IAiConfiguration, AiConfiguration>();
            services.AddSingleton(new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan});
            services.AddSingleton<IAiProvider>(p=>new OpenAiProvider(p.GetRequiredService<HttpClient>()));
            services.AddSingleton<IAiProvider>(p=>new OpenRouterProvider(p.GetRequiredService<HttpClient>()));
            services.AddSingleton<CaseContextService>();services.AddSingleton<AiEngine>();services.AddSingleton<HubServer>();
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<MainWindow>();
        }).Build();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var culture = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            await host.StartAsync();
            var root = System.IO.Path.GetFullPath(host.Services.GetRequiredService<LocalDataOptions>().DirectoryPath).TrimEnd('\\', '/').ToUpperInvariant();
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root)));
            dataMutex = new Mutex(false, $"Local\\TechForge-{key}");
            try { ownsDataMutex = dataMutex.WaitOne(0); } catch (AbandonedMutexException) { ownsDataMutex = true; }
            if (!ownsDataMutex) throw new StorageException("Questa directory dati è già aperta in TechForge. Chiudere l'altra istanza prima di continuare.");
            await host.Services.GetRequiredService<MainViewModel>().InitializeAsync();
            var window = host.Services.GetRequiredService<MainWindow>();
            MainWindow = window; ShutdownMode = ShutdownMode.OnMainWindowClose; window.Show();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"{exception.Message}\n\nAvvio interrotto per proteggere i dati. Correggere LocalData__DirectoryPath o ripristinare il database da un backup. Nessun database è stato ricreato.", "Avvio TechForge non riuscito"); Shutdown(1);
        }
    }
    protected override async void OnExit(ExitEventArgs e)
    {
        await host.Services.GetRequiredService<HubServer>().StopAsync();
        if (ownsDataMutex) dataMutex?.ReleaseMutex();
        dataMutex?.Dispose();
        using (host) { await host.StopAsync(TimeSpan.FromSeconds(3)); }
        base.OnExit(e);
    }
}
