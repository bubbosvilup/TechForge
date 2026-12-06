using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TechForge.Diagnostics.Center;
using Xunit;

namespace TechForge.Diagnostics.Tests;

public sealed class VisualAcceptanceTests
{
    private static readonly string PreviewRoot = Environment.GetEnvironmentVariable("TECHFORGE_SYNTHETIC_PREVIEWS") ??
        Path.Combine(Path.GetTempPath(), "TechForge-UX-synthetic-previews", Guid.NewGuid().ToString("N"));
    [Fact] public async Task SyntheticWpfViewsRenderAtPracticalSizesAndScalingWithoutPrimaryHorizontalScroll()
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                Application? app = null; MainWindow? window = null;
                try
                {
                    // A production App schedules OnStartup on the dispatcher even without Application.Run.
                    // Render only the injected synthetic window with the same theme resources.
                    app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/TechForge.Diagnostics.Center;component/DiagnosticTheme.xaml", UriKind.Relative)
                    });
                    PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
                    var bindings = new BindingErrorListener(); PresentationTraceSources.DataBindingSource.Listeners.Add(bindings);
                    var discovery = new DesignStorageDiscovery(multiVolume: true);
                    var workspace = new StorageWorkspace(discovery, new FixtureReliability(), new FixtureProtocol(StorageProtocol.Nvme));
                    var storageEngine = new DiagnosticEngine(new(StorageTool.Create(workspace)), new TestEnvironment());
                    var interaction = new FixtureInteraction { Approve = true };
                    var storage = new StorageInspectorViewModel(storageEngine, interaction, new TestEnvironment());
                    var benchmark = new BenchmarkViewModel(storageEngine, new BenchmarkWorkspace(workspace), interaction);
                    var engine = new DiagnosticEngine(new([new InventoryTool(new SyntheticPresentationInventory()), new SensorsTool(new SyntheticPresentationSensorBackend(), false)]), new TestEnvironment());
                    var clock = new ThermalClock();
                    var vm = new DiagnosticCenterViewModel(engine, interaction, storage, benchmark, clock);
                    window = new MainWindow(vm) { Title = "SYNTHETIC DESIGN FIXTURE — NOT HARDWARE EVIDENCE", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
                    var content = (UIElement)window.Content; window.Content = null;
                    var wrapper = new DockPanel { Background = window.Background }; var banner = new TextBlock { Text = "DATI SINTETICI DI DESIGN · NESSUNA OSSERVAZIONE REALE", Background = Brushes.DarkOrange, Foreground = Brushes.Black, Padding = new Thickness(10) };
                    DockPanel.SetDock(banner, Dock.Top); wrapper.Children.Add(banner); wrapper.Children.Add(content); window.Content = wrapper;
                    window.Show(); await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    await Save(window, "empty");
                    await SaveCommandPreviews(window);
                    await SaveWorkflowPreviews(window);
                    await SavePreparationPreviews(window);
                    await SaveNotebookPreviews(window);
                    var settings = new MonitoringSettingsWindow(vm); settings.Show(); settings.UpdateLayout(); settings.Close();
                    await vm.InventoryCommand.ExecuteAsync(null); Assert.Equal(7, vm.Components.Count); Assert.Equal(4, vm.Components.Single(c => c.Category == "Memory").Modules.Count);
                    await vm.SnapshotCommand.ExecuteAsync(null);
                    await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var schematic = Descendants<ComponentTopology>(window).Single();
                    var memoryButton = Descendants<Button>(schematic).Single(b => b.DataContext is ComponentPresentation { HasModules: true });
                    memoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("Memory", vm.SelectedComponent?.Category); Assert.Equal(4, vm.SelectedComponent!.Modules.Count);
                    var module = vm.SelectedComponent.Modules[2];
                    var moduleButton = Descendants<Button>(schematic).Single(b => ReferenceEquals(b.DataContext, module));
                    moduleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Same(module, vm.SelectedComponent.SelectedModule);
                    await storage.EnumerateCommand.ExecuteAsync(null);
                    await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert.All(vm.Components.Where(component => component.IsStorage), disk =>
                        Assert.Single(Descendants<Button>(schematic), button => ReferenceEquals(button.DataContext, disk)));
                    vm.SelectedComponent = vm.Components.Single(c => c.Category == "Cpu");
                    foreach (var size in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
                    {
                        await SaveAtSize(window, wrapper, "overview-" + size.Item1 + "x" + size.Item2, size.Item1, size.Item2);
                    }
                    var selectedDisk = vm.Components.First(component => component.IsStorage);
                    Assert.Equal("E: F:", selectedDisk.VolumeLetters);
                    Assert.Equal(2, selectedDisk.Volumes.Count);
                    Descendants<Button>(schematic).Single(button => ReferenceEquals(button.DataContext, selectedDisk))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(selectedDisk.Id, storage.SelectedDisk?.Id);
                    await SaveAtSize(window, wrapper, "disk-context-1920x1080", 1920, 1080);
                    await VerifyThermal(window, wrapper, vm, schematic, selectedDisk, clock);
                    await VerifySequence(window, wrapper, vm, schematic, selectedDisk);
                    vm.SelectedComponent = vm.Components.Single(c => c.Category == "Cpu");
                    window.Width = 1440; window.Height = 960;
                    await Save(window, "overview");
                    foreach (var category in new[] { "Cpu", "Memory", "Gpu", "Motherboard" })
                    {
                        vm.SelectedComponent = vm.Components.First(c => c.Category == category); vm.Navigation = "Hardware";
                        window.UpdateLayout(); Assert.Equal(category, vm.SelectedComponent.Category);
                        await Save(window, category.ToLowerInvariant());
                    }
                    await vm.SnapshotCommand.ExecuteAsync(null);
                    vm.Navigation = "Hardware";
                    foreach (var expander in Descendants<Expander>(window).Where(e => e.Header?.ToString()?.Contains("Sensori:") == true)) expander.IsExpanded = true;
                    window.UpdateLayout(); await Save(window, "monitoring-details");
                    vm.Navigation = "Storage"; await storage.EnumerateCommand.ExecuteAsync(null); await storage.ReadSmartCommand.ExecuteAsync(null);
                    window.UpdateLayout(); await Save(window, "storage");
                    vm.Navigation = "Benchmark"; window.UpdateLayout(); await Save(window, "benchmark-unavailable");
                    foreach (var size in new[] { (780d, 580d), (980d, 720d), (1220d, 850d) })
                    foreach (double scale in new[] { 1d, 1.25, 1.5 })
                    foreach (string page in new[] { "Panoramica", "Hardware", "Storage", "Benchmark" })
                    {
                        window.Width = size.Item1; window.Height = size.Item2; wrapper.LayoutTransform = new ScaleTransform(scale, scale); vm.Navigation = page;
                        window.UpdateLayout();
                        foreach (var scroll in Descendants<ScrollViewer>(window).Where(s => s.IsVisible && !HasAncestor<DataGrid>(s)))
                            Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 1, $"Horizontal overflow: {page} {size} {scale}: {scroll.ExtentWidth}/{scroll.ViewportWidth}");
                    }
                    Assert.DoesNotContain(bindings.Errors, message => message.Contains("BindingExpression path error", StringComparison.Ordinal) || message.Contains("Cannot convert", StringComparison.Ordinal));
                    PresentationTraceSources.DataBindingSource.Listeners.Remove(bindings);
                    completed.TrySetResult();
                }
                catch (Exception ex) { completed.TrySetException(ex); }
                finally { window?.Close(); app?.Shutdown(); dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(60)); thread.Join(TimeSpan.FromSeconds(5));
    }
    private static async Task VerifyThermal(Window window, FrameworkElement wrapper,
        DiagnosticCenterViewModel vm, ComponentTopology schematic, ComponentPresentation disk, ThermalClock clock)
    {
        var mode = vm.Thermal;
        var cpu = vm.Components.Single(c => c.Category == "Cpu");
        var gpu = vm.Components.First(c => c.Category == "Gpu");
        var sameModel = new ComponentPresentation { Id = Guid.NewGuid().ToString(), Model = gpu.Model,
            Category = gpu.Category, Essentials = [], Evidence = [], ObservedAt = DateTimeOffset.UtcNow };
        var original = vm.Components.ToArray();
        var gpuButton = Descendants<Button>(schematic).Single(b => ReferenceEquals(b.DataContext, gpu));
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mode.PropertyChanged += (_, _) => { if (mode.Series.Count == 2) seen.TrySetResult(); };
        var calls = 0;
        var releases = 0;
        mode.Collect = async (interval, progress, token) =>
        {
            Assert.Equal(1, interval);
            calls++;
            try
            {
                progress.Report(ThermalFixture(gpu, disk, clock.GetUtcNow()));
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally { releases++; }
        };

        mode.Show(true);
        gpuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(0, calls);
        var monitoring = mode.StartAsync();
        await seen.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await mode.StartAsync();
        Assert.Equal(1, calls);
        Assert.Equal(original, vm.Components.ToArray());
        Assert.Same(gpuButton, Descendants<Button>(schematic).Single(b => ReferenceEquals(b.DataContext, gpu)));
        Assert.Single(mode.For(gpu, original.Append(sameModel)));
        Assert.Empty(mode.For(sameModel, original.Append(sameModel)));
        Assert.Empty(mode.For(gpu, original.Append(gpu)));
        Assert.Empty(mode.For(cpu, original));
        var diskSeries = Assert.Single(mode.For(disk, original));
        Assert.Contains("N/D", ThermalSeries.Format(diskSeries.Points[^2].Value));
        Assert.Equal(300, diskSeries.Points.Count);
        Assert.Equal("Min 30 °C · Max 34 °C · Media 32 °C", diskSeries.Range);
        Assert.True(mode.Running);
        Assert.Equal(0, releases);
        foreach (var size in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
            await SaveAtSize(window, wrapper, "thermal-active-gpu-" + size.Item1 + "x" + size.Item2, size.Item1, size.Item2);
        vm.SelectedComponent = disk;
        await Save(window, "thermal-storage");
        vm.SelectedComponent = cpu;
        await Save(window, "thermal-cpu-unavailable");
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(mode.IsCurrent(diskSeries.Reading));
        await Task.Delay(TimeSpan.FromMilliseconds(550));
        await Save(window, "thermal-stale-while-active");
        mode.Stop();
        await monitoring.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(1, releases);
        Assert.All(mode.Series, s => Assert.False(mode.IsCurrent(s.Reading)));
        Assert.Equal("Lettura precedente", mode.Availability(diskSeries));
        await Save(window, "thermal-stopped-stale");
        var history = Descendants<ThermalChart>(schematic).Single();
        ((FrameworkElement)history.Parent).BringIntoView();
        await Save(window, "thermal-history-two-series");
        mode.Show(false);
        Assert.False(mode.IsVisible);
        mode.Invalidate();
        Assert.Empty(mode.Series);
        Assert.Equal(original, vm.Components.ToArray());
    }

    private static async Task VerifySequence(Window window, FrameworkElement wrapper,
        DiagnosticCenterViewModel vm, ComponentTopology schematic, ComponentPresentation disk)
    {
        var sequence = vm.Sequence;
        var originalHealth = disk.Health;
        var historical = new ComponentPresentation
        {
            Id = Guid.NewGuid().ToString("D"), Category = "Storage", Model = "Disco sintetico con criticità precedente",
            Health = ComponentHealth.Critical, ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-12),
            Evidence = [], Essentials = [], Findings = ["Riscontro storico sintetico"]
        };
        vm.Components.Add(historical);
        var scope = new SequenceDisk(Guid.NewGuid(), disk.Id, disk.Model, true, false);
        var log = Descendants<Expander>(schematic).Single(e => Equals(e.Header, "Piano, copertura e registro"));
        log.IsExpanded = true;
        await Save(window, "sequence-plan");
        var approved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reachedPause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sequence.Changed += () => { if (sequence.State == SequenceState.Paused) reachedPause.TrySetResult(); };
        var task = sequence.RunAsync(new(Guid.NewGuid(), null, null), () => true,
            d => d == scope, () => [scope], async (step, token) =>
            {
                if (step.Operation == SequenceOperation.Inventory)
                {
                    await Save(window, "sequence-inventory");
                    sequence.Pause();
                }
                if (step.Operation == SequenceOperation.Smart)
                {
                    sequence.Waiting();
                    await Save(window, "sequence-waiting-authorization");
                    sequence.Executing();
                    await Save(window, "sequence-selected-disk-smart");
                    Assert.Equal(ComponentHealth.Critical, historical.Health);
                    await Save(window, "sequence-retained-critical-finding");
                    approved.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                return new(SequenceState.Completed, Evidence: Guid.NewGuid());
            });
        await reachedPause.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await Save(window, "sequence-paused");
        vm.SelectedComponent = disk;
        sequence.Resume();
        await approved.Task.WaitAsync(TimeSpan.FromSeconds(8));
        sequence.Stop();
        await task.WaitAsync(TimeSpan.FromSeconds(8));
        log.BringIntoView();
        await Save(window, "sequence-cancelled");
        Assert.Equal(originalHealth, disk.Health);
        await sequence.RunAsync(new(Guid.NewGuid(), null, null), () => true, _ => true,
            () => [scope with { Direct = false, Critical = true }], (step, _) => Task.FromResult(
                step.Operation == SequenceOperation.Temperature
                    ? new SequenceOutcome(SequenceState.Unavailable, "Sensore non disponibile.")
                    : new SequenceOutcome(SequenceState.Completed, Evidence: Guid.NewGuid())));
        Assert.Contains(sequence.Entries, x => x.Outcome.State == SequenceState.SafetyStopped);
        foreach (var size in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
            await SaveAtSize(window, wrapper, "sequence-summary-" + size.Item1 + "x" + size.Item2, size.Item1, size.Item2);
        var logScroll = Descendants<ScrollViewer>(log).Single();
        logScroll.ScrollToBottom();
        log.BringIntoView();
        await Save(window, "sequence-unsupported-coverage");
        log.IsExpanded = false;
        vm.Components.Remove(historical);
    }

    private sealed class ThermalClock : TimeProvider
    {
        private DateTimeOffset _time = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _time;
        public void Advance(TimeSpan span) => _time += span;
    }

    private static DiagnosticResult ThermalFixture(ComponentPresentation gpu, ComponentPresentation disk, DateTimeOffset now)
    {
        var readings = new[] { Reading(gpu, 45), Reading(disk, 34) };
        var statistics = readings.Select(r =>
        {
            var points = Enumerable.Range(0, 305).Select(i =>
            {
                double? value = i == 303 ? null : i % 2 == 0 ? r.Value : r.Value - 4;
                return new SensorPoint(now.AddMilliseconds((i - 304) * 950), value,
                    value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available);
            }).ToArray();
            return new SensorStatistics(r.Id, r.HardwareId, r.Category, r.Type, r.Label, r.Unit,
                r.Value, null, null, null, 304, 1, points[0].Timestamp, now, points);
        }).ToArray();
        return new("hardware.sensors.monitor", 1, Guid.NewGuid(), DiagnosticJson.Element(new { }), now, now,
            CompletionState.Partial, PrivilegeCategory.StandardUser, ["Fixture"],
            [new(gpu.Id, null, gpu.Category, gpu.Model), new(disk.Id, null, disk.Category, disk.Model)],
            [], readings, statistics, [], [], [], []);

        SensorReading Reading(ComponentPresentation component, double value) => new(Guid.NewGuid().ToString(),
            component.Id, component.Category, "Temperature", "Sensore " + component.Title, "°C", value,
            MeasurementAvailability.Available, now, "Fixture sintetica");
    }

    private static async Task SaveNotebookPreviews(Window owner)
    {
        var fixture = new TechForge.Workbench.WorkflowWindow { Owner = owner };
        fixture.SelectNotebook();
        fixture.Show();
        try
        {
            const string title = "DATI SINTETICI · Velocizzazione notebook";
            const string plan = "1. Conferma target e sintomo\n2. Inventario e riscontri storage\n" +
                "3. Istantanea iniziale aggregata\n4. DISM e SFC di sola verifica\n" +
                "5. Revisione avvio e alimentazione\n6. Istantanea finale e confronto.\n\n" +
                "Riparazioni e modifiche automatiche bloccate.";
            var states = new (string Name, string Label, string Details)[]
            {
                ("configuration", "Configura procedura", plan),
                ("plan", "Piano · Target sintetico", plan),
                ("baseline", "Misura iniziale · istantanea", "CPU 20% · RAM disponibile 512 MiB · alimentatore dichiarato."),
                ("critical-storage", "Sospesa per sicurezza", "Criticità storage riportata. Proteggere i dati e rivedere il disco prima di ulteriori operazioni."),
                ("integrity", "Verifica integrità Windows · simulazione", "CheckHealth in corso. L’approvazione non autorizza riparazioni."),
                ("cleanup", "Anteprima pulizia · simulazione", "File temporaneo del tool: 512 B stimati. File bloccati, sconosciuti o collegati esclusi."),
                ("startup", "Revisione avvio · simulazione", "Applicazione sintetica · editore non verificato · impatto N/D. Nessuna disattivazione."),
                ("repair-approval", "Revisione riparazione richiesta", "Danno riparabile riportato. Riparazione nativa bloccata; nessun consenso operativo raccolto."),
                ("interrupted", "Interrotta · esito incerto", "Consultare il checkpoint e le evidenze prima di proseguire. Nessuna ripetizione automatica."),
                ("comparison", "Prima/dopo · istantanee sintetiche", "CPU: 20 → 10% · Δ −10 punti. RAM: 512 → 768 MiB · Δ +256 MiB. Le differenze non provano la causa."),
                ("noncomparable", "Confronto incompleto", "Prima con alimentatore, dopo a batteria. Differenza N/D."),
                ("summary", "Sintesi · verifiche manuali rimanenti", "Controlli registrati. Riparazioni, pulizia e configurazioni non eseguite dal workflow.")
            };
            foreach (var (name, label, details) in states)
            {
                fixture.ShowMeasurementConditions(name == "baseline");
                fixture.ShowState(title, label, details, name == "configuration");
                await Save(fixture, "notebook-" + name);
            }
            fixture.ShowState(title, "Configura procedura", plan, true);
            fixture.AddAction("Salva e avvia procedura", () => Task.CompletedTask, _ => { });
            foreach (var (width, height) in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
            {
                var content = (UIElement)fixture.Content;
                fixture.Content = null;
                var surface = new Grid { Background = new SolidColorBrush(Color.FromRgb(18, 27, 38)) };
                var frame = new Border { Width = 660, Height = 520, Background = fixture.Background,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = content };
                frame.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.WhiteSmoke);
                surface.Children.Add(frame);
                surface.Measure(new Size(width, height));
                surface.Arrange(new Rect(0, 0, width, height));
                surface.UpdateLayout();
                Assert.InRange(frame.ActualWidth, 650, width);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(PreviewRoot);
                using var output = File.Create(Path.Combine(PreviewRoot, $"notebook-layout-{width}x{height}.png"));
                encoder.Save(output);
                frame.Child = null;
                fixture.Content = content;
            }
        }
        finally { fixture.Close(); }
    }

    private static async Task SavePreparationPreviews(Window owner)
    {
        var fixture = new TechForge.Workbench.WorkflowWindow { Owner = owner };
        fixture.SelectPreparation();
        fixture.Show();
        try
        {
            const string title = "DATI SINTETICI · Preparazione PC nuovo";
            const string plan = "1. Conferma target e alimentazione\n2. Inventario e riscontri storage\n" +
                "3. DISM CheckHealth e verifica dispositivi\n4. Windows Update e riavvio, con revisione separata\n" +
                "5. Chrome, Acrobat Reader e LibreOffice\n6. Browser predefinito e checklist\n\n" +
                "Aggiornamenti, installazioni e riavvio automatici bloccati in produzione.";
            var states = new (string Name, string Label, string Details)[]
            {
                ("configuration", "Configura procedura", plan),
                ("plan", "Piano · Target sintetico", plan),
                ("discovery", "Ricerca aggiornamenti · simulazione", "Un aggiornamento di sicurezza sintetico disponibile. Driver e anteprime esclusi."),
                ("update-progress", "Installazione aggiornamenti · simulazione", "Progresso indeterminato. In attesa dell’esito e della verifica."),
                ("software-progress", "Installazione Chrome · simulazione", "Identità di pacchetto controllata. Verifica registrazione in attesa."),
                ("reboot-approval", "Riavvio richiesto · consenso separato", "Nessun riavvio automatico. I passi successivi restano sospesi."),
                ("resume", "Checkpoint salvato · Ripresa esplicita", "Serve lo stesso target, lo stesso caso e un nuovo permesso."),
                ("office", "In attesa di intervento · Office", "Licenza e configurazione da verificare. Attivazione non verificata."),
                ("browser", "In attesa di intervento · Browser", "Impostazioni → App → App predefinite → Google Chrome."),
                ("summary-completed", "Riepilogo completato · esito simulato", "Controlli registrati. Installazioni verificate soltanto dal provider sintetico."),
                ("summary-incomplete", "Riepilogo · verifiche manuali rimanenti", "Riscontri storage revisionati. Chrome dichiarato dal tecnico. Windows Update e browser da verificare.")
            };
            foreach (var (name, label, details) in states)
            {
                fixture.ShowState(title, label, details, name == "configuration");
                await Save(fixture, "new-pc-" + name);
            }
            fixture.ShowState(title, "Configura procedura", plan, true);
            fixture.AddAction("Salva e avvia procedura", () => Task.CompletedTask, _ => { });
            foreach (var (width, height) in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
            {
                var content = (UIElement)fixture.Content;
                fixture.Content = null;
                var surface = new Grid { Background = new SolidColorBrush(Color.FromRgb(18, 27, 38)) };
                var frame = new Border { Width = 660, Height = 520, Background = fixture.Background,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = content };
                frame.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.WhiteSmoke);
                surface.Children.Add(frame);
                surface.Measure(new Size(width, height));
                surface.Arrange(new Rect(0, 0, width, height));
                surface.UpdateLayout();
                Assert.InRange(frame.ActualWidth, 650, width);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(PreviewRoot);
                using var output = File.Create(Path.Combine(PreviewRoot, $"new-pc-layout-{width}x{height}.png"));
                encoder.Save(output);
                frame.Child = null;
                fixture.Content = content;
            }
        }
        finally { fixture.Close(); }
    }

    private static async Task SaveWorkflowPreviews(Window owner)
    {
        var states = new (string Name, string Status, string Action)[]
        {
            ("catalogue", "Catalogo · Verifica preliminare Windows", "Salva e avvia procedura"),
            ("plan", "Piano · Target sintetico · 6 passi", "Salva e avvia procedura"),
            ("running", "In esecuzione · Inventario target", "Pausa dopo il passo"),
            ("authorization", "In attesa di autorizzazione · DISM CheckHealth", "Interrompi"),
            ("operator", "In attesa del tecnico · Conferma l’installazione", "Confermo l’installazione"),
            ("paused", "In pausa · 2/6", "Riprendi"),
            ("interrupted", "Interrotta · Ultimo checkpoint disponibile", "Riprendi"),
            ("resume", "Ripresa disponibile · Serve un nuovo permesso", "Riprendi"),
            ("reboot-simulated", "In attesa di riavvio · solo simulazione", "Conferma ambiente sintetico"),
            ("completed", "Completata entro lo scopo verificato", "Rivedi riepilogo per Hub"),
            ("unknown", "Interrotta · esito incerto · operazione non ripetibile", "Rivedi e chiudi con copertura incompleta")
        };
        var fixture = new TechForge.Workbench.WorkflowWindow { Owner = owner };
        fixture.Show();
        try
        {
            const string text = "1. Conferma l’installazione Windows del target\n2. Inventario del target\n" +
                "3. Inventario e stato storage riportato da Windows\n4. DISM CheckHealth\n5. DISM ScanHealth · facoltativo\n" +
                "6. SFC VerifyOnly · facoltativo\n\nOperazioni Windows soggette ad approvazione locale.";
            foreach (var (name, status, action) in states)
            {
                fixture.ShowState("DATI SINTETICI · Verifica preliminare Windows", status, text, name == "catalogue");
                fixture.AddAction(action, () => Task.CompletedTask, _ => { });
                await Save(fixture, "workflow-" + name);
            }
            foreach (var (width, height) in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
            {
                // Capture the real workflow controls in a desktop-sized synthetic viewport.
                var content = (UIElement)fixture.Content;
                fixture.Content = null;
                var surface = new Grid { Background = new SolidColorBrush(Color.FromRgb(18, 27, 38)) };
                var frame = new Border { Width = 660, Height = 520, Background = fixture.Background,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = content };
                frame.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.WhiteSmoke);
                surface.Children.Add(frame);
                surface.Measure(new Size(width, height));
                surface.Arrange(new Rect(0, 0, width, height));
                surface.UpdateLayout();
                Assert.InRange(frame.ActualWidth, 650, width);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(PreviewRoot);
                using var output = File.Create(Path.Combine(PreviewRoot, $"workflow-layout-{width}x{height}.png"));
                encoder.Save(output);
                frame.Child = null;
                fixture.Content = content;
            }
        }
        finally { fixture.Close(); }
    }

    private static async Task SaveCommandPreviews(Window owner)
    {
        foreach (var (name, state, exit, interpretation, termination) in new[]
        {
            ("completed", TechForge.Core.DiagnosticExecutionState.Completed, (int?)0,
                TechForge.Core.WindowsCommandInterpretation.NoComponentStoreCorruption, (bool?)null),
            ("failed", TechForge.Core.DiagnosticExecutionState.Failed, (int?)5, TechForge.Core.WindowsCommandInterpretation.Unknown, null),
            ("cancelled-unknown", TechForge.Core.DiagnosticExecutionState.Cancelled, null, TechForge.Core.WindowsCommandInterpretation.Unknown, false)
        })
        {
            var review = new TechForge.Workbench.CommandOutputWindow("DATI SINTETICI · Rivedi comando Windows", null) { Owner = owner };
            review.ShowOutput(false, "Scenario sintetico\r\nDISM /Online /Cleanup-Image /CheckHealth\r\nOutput dimostrativo");
            review.ShowOutput(true, exit == 5 ? "Errore sintetico di esempio" : "");
            review.Describe(new(state, exit, "", "", false, termination, interpretation));
            review.Show();
            await Save(review, "command-" + name);
            review.Close();
        }
        var running = new TechForge.Workbench.CommandOutputWindow("DATI SINTETICI · Diagnostica Windows", () => { }) { Owner = owner };
        running.Show();
        running.ShowOutput(false, "Output progressivo sintetico\r\nVerifica in corso…");
        await Save(running, "command-streaming");
        running.Finish();
        running.Close();

        var catalogue = new StackPanel { Width = 680, Margin = new(24), HorizontalAlignment = HorizontalAlignment.Center };
        catalogue.Children.Add(new TextBlock { Text = "DATI SINTETICI · Operazioni Windows",
            FontSize = 25, Foreground = Brushes.WhiteSmoke, Margin = new(0, 0, 0, 14) });
        foreach (var capability in TechForge.Core.DiagnosticRegistry.Available.Where(x => x.Command is not null))
            catalogue.Children.Add(new TextBlock { Text = capability.Description + "\n" + capability.Command!.ExactCommand,
                Foreground = Brushes.LightGray, Margin = new(0, 5, 0, 10) });
        catalogue.Children.Add(new TextBlock { Text = "Prerequisito: Workbench Windows x64 già avviato come amministratore.\n\n" +
            "Revisione proposta AI · Caso sintetico\n" +
            "Destinazione: questo Workbench · Directory di sistema Windows\n" +
            "DISM /Online /Cleanup-Image /CheckHealth\n" +
            "Può scrivere log · 45 s · Solo riepilogo dopo revisione.\n\n" +
            "Evidenza nel caso · osservazione non verificata\nCodice 0 · esito diagnostico sconosciuto.",
            Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) });
        foreach (var (width, height) in new[] { (1280,720), (1920,1080), (2560,1440), (3440,1440) })
        {
            var surface = new Border { Background = new SolidColorBrush(Color.FromRgb(22, 32, 42)), Child = catalogue };
            surface.Measure(new Size(width, height));
            surface.Arrange(new Rect(0, 0, width, height));
            surface.UpdateLayout();
            Assert.True(catalogue.ActualHeight <= height);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(PreviewRoot);
            using var file = File.Create(Path.Combine(PreviewRoot, $"command-catalogue-{width}x{height}.png"));
            encoder.Save(file);
            surface.Child = null;
        }
    }

    private static async Task SaveAtSize(Window window, FrameworkElement content, string name, int width, int height)
    {
        window.Width = width; window.Height = height; window.UpdateLayout();
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        // Render the content subtree at the requested size, independently of native window/monitor track limits.
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var panel = Descendants<AdaptiveOverviewPanel>(content).Single();
        Assert.Equal(panel.ActualWidth < AdaptiveOverviewPanel.StackedThreshold, panel.IsStacked);
        if (panel.IsStacked)
        {
            var top = (FrameworkElement)VisualTreeHelper.GetChild(panel, 0); var bottom = (FrameworkElement)VisualTreeHelper.GetChild(panel, 1);
            Assert.True(bottom.TranslatePoint(new Point(), panel).Y >= top.ActualHeight);
        }
        Assert.True(panel.ActualWidth <= 1760);
        if (!panel.IsStacked)
        {
            var left = (FrameworkElement)VisualTreeHelper.GetChild(panel, 0); var right = (FrameworkElement)VisualTreeHelper.GetChild(panel, 1);
            Assert.InRange(left.ActualWidth / (left.ActualWidth + right.ActualWidth), .679, .681);
            Assert.InRange(left.TranslatePoint(new Point(), panel).X, -.1, .1);
            Assert.True(right.TranslatePoint(new Point(), panel).X >= left.ActualWidth);
        }
        foreach (var scroll in Descendants<ScrollViewer>(content).Where(s => s.IsVisible && !HasAncestor<DataGrid>(s)))
            Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 1, "Primary horizontal overflow at " + name);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string root = PreviewRoot; Directory.CreateDirectory(root);
        using var output = File.Create(Path.Combine(root, name + ".png")); encoder.Save(output);
    }
    private static async Task Save(Window window, string name)
    {
        window.UpdateLayout(); await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(50); var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string root = PreviewRoot; Directory.CreateDirectory(root);
        using var output = File.Create(Path.Combine(root, name + ".png")); encoder.Save(output);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); if (child is T value) yield return value; foreach (var descendant in Descendants<T>(child)) yield return descendant; } }
    private static bool HasAncestor<T>(DependencyObject item) where T : DependencyObject
    { for (var parent = VisualTreeHelper.GetParent(item); parent is not null; parent = VisualTreeHelper.GetParent(parent)) if (parent is T) return true; return false; }
    private sealed class BindingErrorListener : TraceListener
    {
        public List<string> Errors { get; } = [];
        public override void Write(string? message) { if (message is not null) Errors.Add(message); }
        public override void WriteLine(string? message) => Write(message);
    }
}
