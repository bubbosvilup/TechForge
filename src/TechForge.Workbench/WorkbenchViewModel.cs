using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed partial class WorkbenchViewModel : ObservableObject
{
    [ObservableProperty] private string status = "Disconnesso";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CaseHeading))] private string caseTitle = "";
    public string CaseHeading => string.IsNullOrWhiteSpace(CaseTitle) ? "Nessuna lavorazione associata" : CaseTitle;
    [ObservableProperty] private string draft = "";
    [ObservableProperty] private string streaming = "";
    [ObservableProperty] private string proposalText = "";
    [ObservableProperty] private bool canApproveProposal;
    [ObservableProperty] private string investigationText = "";
    [ObservableProperty] private bool canStartInvestigation;
    [ObservableProperty] private bool canManageInvestigation;
    [ObservableProperty] private bool canAnswerInvestigation;
    [ObservableProperty] private bool canPair = true;
    [ObservableProperty] private bool hasSession;
    [ObservableProperty] private bool canWrite;
    [ObservableProperty] private bool canRunDiagnostics;
    [ObservableProperty] private bool canRunVerification;
    [ObservableProperty] private bool canStartMonitoring;
    [ObservableProperty] private bool canCancelVerification;
    [ObservableProperty] private string verificationStatus = "Nessuna verifica configurata avviata.";
    [ObservableProperty] private bool canCancelAi;
    [ObservableProperty] private bool canCancelDiagnostics;
    [ObservableProperty] private string catalogQuery = "";
    [ObservableProperty] private string catalogNotice = "Cerca il modello o la sigla nel catalogo pubblico del Hub. Nessun dato del PC viene inviato a motori di ricerca.";
    [ObservableProperty] private DeviceReferenceRecord? selectedReference;
    [ObservableProperty] private string referenceSources = "";
    [ObservableProperty] private string documentQuery = "memory";
    [ObservableProperty] private string documentPassages = "";
    [ObservableProperty] private bool canReadDocument = true;
    public ObservableCollection<DeviceReferenceHit> CatalogMatches { get; } = [];
    public ObservableCollection<TranscriptEntry> Transcript { get; } = [];
    public ObservableCollection<ImageEntry> Images { get; } = [];
    public ObservableCollection<CapabilityEntry> Capabilities { get; } =
        new(DiagnosticRegistry.Available.Select(x => new CapabilityEntry(x)));
}

internal sealed partial class CapabilityEntry(DiagnosticCapability capability) : ObservableObject
{
    [ObservableProperty] private bool selected;
    public DiagnosticCapability Capability => capability;
    public string Description => capability.Command is { } command
        ? $"{capability.Description} · {command.ExactCommand} · amministratore" : capability.Description;
}

internal sealed partial class ImageEntry(AttachmentInfo attachment) : ObservableObject
{
    [ObservableProperty] private bool selected;
    [ObservableProperty] private BitmapSource? bitmap;
    public Guid Id => attachment.Id;
    public string Name => attachment.OriginalName;

    public static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.DecodePixelWidth = 1000;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}

internal sealed partial class TranscriptEntry(ChatMessage message, string? diagnosticSummary = null)
{
    public Guid Id => message.Id;
    public bool IsDiagnostic => message.ContentType == MessageContentType.DiagnosticResult && message.Role == ChatRole.System;
    public string Header => $"#{message.Sequence} · " + (IsDiagnostic ? diagnosticSummary ?? "Osservazione del dispositivo" : message.Role switch
    {
        ChatRole.Assistant => message.Completion == MessageCompletion.Complete ? "Assistente" : "Assistente · risposta incompleta",
        ChatRole.Technician => "Tecnico",
        _ => "Sistema"
    });
    public string Content => message.Content;
    public Visibility TextVisibility => IsDiagnostic ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DiagnosticVisibility => IsDiagnostic ? Visibility.Visible : Visibility.Collapsed;
    public string[] Commands { get; } = message.Role == ChatRole.Assistant
        ? FencedCode().Matches(message.Content).Select(x => x.Groups[1].Value.TrimEnd()).ToArray() : [];

    [GeneratedRegex(@"(?ms)^```[^\r\n]*\r?\n(.*?)^```[ \t]*$")]
    private static partial Regex FencedCode();
}
