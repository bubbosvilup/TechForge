using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TechForge.Core;
using TechForge.Diagnostics;
using TechForge.Diagnostics.Center;
using TechForge.Workbench;
using Xunit;

namespace TechForge.Workbench.Tests;

public sealed class WorkspaceLayoutTests
{
    [Fact]
    public async Task ActualWorkbenchKeepsCaseChatDraftAndDiagramWhileSwitchingPanelsAndResizing()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                Application? app = null;
                MainWindow? window = null;
                var errors = new BindingErrors();
                PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
                try
                {
                    // Generic Application prevents production startup and pairing. This is the actual Workbench window.
                    app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    window = new MainWindow { Title = "DATI SINTETICI · verifica layout · nessuna connessione" };
                    var model = Assert.IsType<WorkbenchViewModel>(window.DataContext);
                    var workspace = Assert.IsType<Grid>(window.FindName("DiagramWorkspace"));
                    var diagram = Assert.IsType<ConnectedDiagram>(workspace.DataContext);
                    int collections = 0;
                    diagram.Thermal.Collect = (_, _, _) => { collections++; return Task.CompletedTask; };
                    int analyses = 0;
                    diagram.StartSequence = () => { analyses++; return Task.CompletedTask; };
                    window.Show();
                    await Idle();
                    Assert.False(model.CanWrite);
                    Assert.False(model.HasSession);
                    Assert.Empty(model.Transcript);
                    Assert.False(((TextBox)window.FindName("MessageComposer")).IsEnabled);
                    Save(window, "workspace-disconnected");

                    // Presentation fixture only: no Hub, client, permit, local collector or AI provider exists.
                    model.HasSession = true;
                    model.CanPair = false;
                    model.Status = "Anteprima sintetica · nessuna connessione";
                    model.CaseTitle = "DATI SINTETICI · TF-DEMO / Avvio intermittente";
                    model.Draft = "Bozza sintetica da conservare passando fra i pannelli.";
                    model.Transcript.Add(new(new ChatMessage { Role = ChatRole.Technician,
                        Content = "DATI SINTETICI. Il PC talvolta non si avvia; verificare prima le osservazioni.", Sequence = 1 }));
                    foreach (var (category, label) in new[] { ("Motherboard", "Scheda sintetica · modello da verificare"),
                        ("Cpu", "CPU sintetica · 8 core"), ("Memory", "32 GiB DDR4"), ("Storage", "SSD sintetico") })
                        diagram.Components.Add(new() { Id = Guid.NewGuid().ToString(), Category = category, Model = label,
                            Essentials = [], Evidence = [], ObservedAt = DateTimeOffset.UtcNow,
                            Modules = category == "Memory" ? Enumerable.Range(0, 4).Select(index => new ComponentPresentation {
                                Id = Guid.NewGuid().ToString(), Category = "Memory", Model = "Modulo sintetico " + index,
                                CapacityText = "8 GiB", Essentials = [], Evidence = [], ObservedAt = DateTimeOffset.UtcNow }).ToArray() : [] });
                    diagram.SelectedComponent = diagram.Components.Single(c => c.Category == "Memory");
                    var selected = diagram.SelectedComponent;
                    var tabs = (TabControl)window.FindName("WorkspaceTabs");
                    var topology = (ComponentTopology)window.FindName("DeviceDiagram");
                    Assert.True(topology.DiagramOnly);

                    foreach (var (width, height) in new[] { (960, 640), (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440) })
                    {
                        window.Width = width;
                        window.Height = height;
                        await Idle();
                        var root = (FrameworkElement)window.Content;
                        root.Margin = new Thickness(0);
                        // Render the content independently of native window size limits on the host monitor.
                        root.Width = width;
                        root.Height = height;
                        root.Measure(new Size(width, height));
                        root.Arrange(new Rect(0, 0, width, height));
                        root.UpdateLayout();
                        foreach (var tab in Enumerable.Range(0, tabs.Items.Count))
                        {
                            tabs.SelectedIndex = tab;
                            await Idle();
                            root.Measure(new Size(width, height));
                            root.Arrange(new Rect(0, 0, width, height));
                            root.UpdateLayout();
                            var left = Bounds(window, "CaseRail", root);
                            var device = Bounds(window, "DevicePanel", root);
                            var modular = Bounds(window, "ModularPanel", root);
                            var chat = Bounds(window, "ChatPanel", root);
                            Assert.True(left.Right < device.Left && device.Right < chat.Left);
                            Assert.True(device.Bottom < modular.Top);
                            Assert.True(chat.Bottom <= height && modular.Bottom <= height);
                            Assert.True(chat.Width >= 300 && device.Width >= 360);
                            Assert.Same(selected, diagram.SelectedComponent);
                            Assert.Same(topology, window.FindName("DeviceDiagram"));
                            Assert.Single(model.Transcript);
                            Assert.StartsWith("Bozza sintetica", model.Draft);
                            Assert.All(Descendants<ScrollViewer>(root), scroll =>
                                Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 2 || scroll.ViewportWidth == 0,
                                    $"Horizontal overflow: {scroll.Name}"));
                            Save(root, $"workspace-{width}x{height}-tab-{tab}");
                        }
                    }
                    var content = (FrameworkElement)window.Content;
                    content.Width = 1920;
                    content.Height = 1080;
                    foreach (double scale in new[] { 1.0, 1.25, 1.5 })
                    {
                        content.LayoutTransform = new ScaleTransform(scale, scale);
                        content.Measure(new Size(1920 * scale, 1080 * scale));
                        content.Arrange(new Rect(0, 0, 1920 * scale, 1080 * scale));
                        content.UpdateLayout();
                        Assert.True(((TextBox)window.FindName("MessageComposer")).ActualWidth >= 200);
                    }
                    content.LayoutTransform = Transform.Identity;
                    var board = diagram.Components.Single(component => component.Category == "Motherboard");
                    var manufacturer = new TechForge.Diagnostics.Observation("synthetic-manufacturer", board.Id, "Motherboard",
                        "Manufacturer", TechForge.Diagnostics.DiagnosticJson.Element("ASUSTeK COMPUTER INC."), null,
                        TechForge.Diagnostics.ValueOrigin.Reported, TechForge.Diagnostics.MeasurementAvailability.Available,
                        TechForge.Diagnostics.EvidenceQuality.ProviderReported, "SYNTHETIC FIXTURE", DateTimeOffset.UtcNow);
                    diagram.Components[diagram.Components.IndexOf(board)] = new() { Id = board.Id, Category = board.Category,
                        Model = "ROG STRIX B560-A GAMING WIFI", Evidence = [manufacturer], Essentials = [], ObservedAt = board.ObservedAt };
                    tabs.SelectedIndex = 0;
                    await Idle();
                    content.Measure(new Size(1920, 1080));
                    content.Arrange(new Rect(0, 0, 1920, 1080));
                    content.UpdateLayout();
                    Assert.Contains(Descendants<TextBlock>(topology), text => text.Text.Contains("E17906", StringComparison.Ordinal));
                    foreach (var module in selected.Modules)
                    {
                        var button = Assert.Single(Descendants<Button>(topology), button => ReferenceEquals(button.DataContext, module));
                        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Assert.Same(module, selected.SelectedModule);
                    }
                    Save(content, "workspace-documented-board");
                    var caption = Descendants<TextBlock>(topology).Single(text => text.Text.Contains("E17906", StringComparison.Ordinal));
                    Assert.True(caption.TranslatePoint(new Point(0, caption.ActualHeight), topology).Y <= topology.ActualHeight + 1);
                    topology.Zoom = 2;
                    await Idle();
                    content.Measure(new Size(1920, 1080));
                    content.Arrange(new Rect(0, 0, 1920, 1080));
                    content.UpdateLayout();
                    Assert.Contains(Descendants<ScrollViewer>(topology), scroll => scroll.ExtentHeight > scroll.ViewportHeight + 1);
                    Save(content, "workspace-documented-board-zoom");
                    topology.Zoom = 1;
                    // This isolated view fixture exercises the actual documented notebook renderer, not hardware detection.
                    var notebook = new NotebookPresentationFixture();
                    topology.DataContext = notebook;
                    await Idle();
                    content.Measure(new Size(1920, 1080));
                    content.Arrange(new Rect(0, 0, 1920, 1080));
                    content.UpdateLayout();
                    Assert.Contains(Descendants<TextBlock>(topology), text => text.Text.Contains("21ML / 21MM", StringComparison.Ordinal));
                    Assert.Contains(Descendants<TextBlock>(topology), text => text.Text.Contains("PDF p. 63", StringComparison.Ordinal));
                    Assert.Contains(Descendants<TextBlock>(topology), text => text.Text == "SO-DIMM · rif. 4");
                    Assert.DoesNotContain(Descendants<TextBlock>(topology), text => text.Text.Contains("DIMM_A1", StringComparison.Ordinal));
                    Save(content, "workspace-documented-notebook");
                    Assert.All(Descendants<GridSplitter>(content), splitter => Assert.True(splitter.Focusable));
                    Assert.Equal(0, collections);
                    Assert.Equal(0, analyses);
                    foreach (bool memory in new[] { true, false })
                    {
                        var settings = new HardwareVerificationWindow(memory, new MemoryAvailability(8192L * 1048576, 4096L * 1048576), 4)
                            { Owner = window, Width = 480, Height = 400 };
                        Exception? settingsError = null;
                        settings.Loaded += (_, _) => dispatcher.BeginInvoke(() =>
                        {
                            try
                            {
                                var fields = Descendants<TextBox>(settings).ToArray();
                                var first = fields[0];
                                if (memory)
                                {
                                    var backend = Descendants<ComboBox>(settings).Single(combo => AutomationProperties.GetName(combo) == "Backend memoria");
                                    backend.SelectedIndex = 1;
                                    Descendants<Button>(settings).Single(button => button.Content is string text && text.StartsWith("Usa tutta", StringComparison.Ordinal))
                                        .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                                    long approvedBytes = long.Parse(first.Text, System.Globalization.CultureInfo.InvariantCulture) * 1048576;
                                    long reserve = 8192L * 1048576 / 10;
                                    Assert.True(approvedBytes + approvedBytes / Environment.SystemPageSize * IntPtr.Size <= 4096L * 1048576 - reserve);
                                    backend.SelectedIndex = 0;
                                }
                                Assert.True(first.Focus());
                                Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(first)));
                                first.Text = "0";
                                var confirm = Descendants<Button>(settings).Single(button => button.IsDefault);
                                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                                Assert.Null(settings.Selection);
                                Assert.True(settings.IsVisible);
                                Assert.Contains(Descendants<TextBlock>(settings), text => text.Text.StartsWith("Piano non valido", StringComparison.Ordinal));
                                first.Text = memory ? "16" : "1";
                                Save((FrameworkElement)settings.Content, memory ? "synthetic-memory-settings-480" : "synthetic-cpu-settings-480");
                                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            }
                            catch (Exception error) { settingsError = error; settings.Close(); }
                        });
                        Assert.True(settings.ShowDialog());
                        if (settingsError is not null) throw settingsError;
                        Assert.Equal(memory ? "memory.verify" : "cpu.verify", settings.Selection!.Id);
                        Assert.True(DiagnosticRegistry.Require(settings.Selection).IsManualOnly);
                    }
                    // Synthetic controller state only: verify compatible monitoring/load controls and chat remain available.
                    var fieldsForWindow = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    void Set(string name, object? value) => typeof(MainWindow).GetField(name, fieldsForWindow)!.SetValue(window, value);
                    void RefreshActions() => typeof(MainWindow).GetMethod("UpdateActions", fieldsForWindow)!.Invoke(window, null);
                    Set("current", new CaseInfo(Guid.NewGuid(), "SYNTHETIC action gates", "DEMO", 1, false, [], [], false, null));
                    RefreshActions();
                    Assert.True(model.CanRunDiagnostics && model.CanRunVerification && model.CanStartMonitoring && model.CanWrite);
                    Set("verificationPending", true); RefreshActions();
                    Assert.False(model.CanRunDiagnostics || model.CanRunVerification);
                    Assert.True(model.CanStartMonitoring && model.CanWrite);
                    Set("verificationPending", false);
                    using var syntheticVerification = new CancellationTokenSource();
                    Set("verificationDiagnostic", syntheticVerification); RefreshActions();
                    Assert.True(model.CanCancelVerification && model.CanStartMonitoring && model.CanWrite);
                    diagram.Thermal.Collect = async (_, _, token) => await Task.Delay(Timeout.Infinite, token);
                    diagram.Thermal.Show(true);
                    var syntheticMonitoring = diagram.Thermal.StartAsync();
                    Assert.True(diagram.Thermal.Busy && model.CanWrite);
                    Assert.False(model.CanRunVerification || model.CanRunDiagnostics || model.CanStartMonitoring);
                    Set("verificationDiagnostic", null); RefreshActions();
                    Assert.True(model.CanRunVerification && model.CanWrite);
                    Assert.False(model.CanRunDiagnostics);
                    diagram.Thermal.Stop(); await syntheticMonitoring; RefreshActions();
                    Assert.True(model.CanRunDiagnostics && model.CanStartMonitoring);
                    Set("current", null); RefreshActions();
                    var metadata = new SyntheticWindowsMetadata();
                    var memoryEvents = await new WindowsDiagnostics(metadata).CollectAsync("memory.events", CancellationToken.None);
                    Assert.Empty(memoryEvents.GetProperty("MemoryAndWheaEvents").EnumerateArray());
                    Assert.Contains("Microsoft-Windows-MemoryDiagnostics-Results", metadata.Query!.Filter, StringComparison.Ordinal);
                    Assert.Contains("Microsoft-Windows-WHEA-Logger", metadata.Query.Filter, StringComparison.Ordinal);
                    Assert.DoesNotContain("Message", metadata.Query.Fields, StringComparison.Ordinal);
                    Assert.Empty(errors.Messages);
                    completion.SetResult();
                }
                catch (Exception ex) { completion.SetException(ex); }
                finally
                {
                    PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
                    window?.Close();
                    app?.Shutdown();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    private static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
    private static Rect Bounds(MainWindow window, string name, Visual root)
    {
        var element = (FrameworkElement)window.FindName(name);
        return element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T value) yield return value;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static readonly string PreviewRoot = Environment.GetEnvironmentVariable("TECHFORGE_WORKSPACE_PREVIEWS") ??
        Path.Combine(Path.GetTempPath(), "TechForge-Workspace-synthetic", Guid.NewGuid().ToString("N"));
    private static void Save(FrameworkElement element, string name)
    {
        var image = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(13, 19, 29)), null,
                new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            context.DrawRectangle(new VisualBrush(element) { AutoLayoutContent = false,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(element.RenderSize), Stretch = Stretch.Fill },
                null, new Rect(element.RenderSize));
        }
        image.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory(PreviewRoot);
        using var output = File.Create(Path.Combine(PreviewRoot, name + ".png"));
        encoder.Save(output);
    }
    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = [];
        public override void Write(string? message) { if (message is not null) Messages.Add(message); }
        public override void WriteLine(string? message) => Write(message);
    }
    private sealed class SyntheticWindowsMetadata : IWindowsDiagnosticSource
    {
        public WindowsDiagnosticQuery? Query { get; private set; }
        public DiagnosticPrivilege GetExecutionPrivilege() => DiagnosticPrivilege.StandardUser;
        public List<Dictionary<string, string>> Read(WindowsDiagnosticQuery query, CancellationToken token)
        { Query = query; return []; }
    }

    private sealed class NotebookPresentationFixture : IDiagramContext
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public System.Collections.ObjectModel.ObservableCollection<ComponentPresentation> Components { get; } =
            new(new[] { "Cpu", "Memory", "Storage" }.Select(category => new ComponentPresentation
            {
                Id = Guid.NewGuid().ToString(), Category = category, Model = "DATI SINTETICI · " + category,
                Essentials = [], Evidence = [], ObservedAt = DateTimeOffset.UtcNow
            }));
        public ThermalMode Thermal { get; } = new();
        public DiagnosticSequence Sequence { get; } = new();
        public Task StartSequenceAsync() => Task.CompletedTask;
        public ComponentPresentation? SelectedComponent { get; set; }
        public DeviceProductIdentity ProductIdentity => new("LENOVO", "21ML00ABIX");
    }
}
