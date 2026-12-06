using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using TechForge.Core;

namespace TechForge.Workbench;

public partial class MainWindow
{
    private CancellationTokenSource? referenceSelection;

    private async void SearchDeviceReferences_Click(object sender, RoutedEventArgs e) => await SearchReferencesAsync();

    private async void SearchDetectedModel_Click(object sender, RoutedEventArgs e)
    {
        model.CatalogQuery = TechForge.Diagnostics.Center.HardwareDisplay.IsUsefulName(diagram.ProductModel)
            ? diagram.ProductModel : diagram.Components.FirstOrDefault(component => component.Category == "Motherboard")?.Model ?? "";
        await SearchReferencesAsync();
    }

    private Task SearchReferencesAsync() => RunAsync(async (hub, token) =>
    {
        var result = await hub.SearchDevicesAsync(model.CatalogQuery.Trim(), token);
        model.CatalogMatches.Clear();
        model.SelectedReference = null;
        model.ReferenceSources = "";
        model.DocumentPassages = "";
        foreach (var hit in result.Items) model.CatalogMatches.Add(hit);
        model.CatalogNotice = $"{result.Items.Count} risultati · {result.Notice}";
    });

    private async void DeviceReferenceSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: DeviceReferenceHit hit } || client is not { } hub || connection is not { } lifetime) return;
        referenceSelection?.Cancel();
        using var selection = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        referenceSelection = selection;
        model.DocumentPassages = "";
        try
        {
            var detail = await hub.DeviceReferenceAsync(hit.Id, selection.Token);
            if (ReferenceEquals(referenceSelection, selection) && ReferenceEquals(client, hub) && !selection.IsCancellationRequested)
            {
                model.SelectedReference = detail.Record;
                model.ReferenceSources = string.Join("\n\n", detail.Sources.Select(source =>
                    $"{source.Uri}\nAcquisita {source.RetrievedAtUtc:u} · {source.Role}\nSHA-256 {source.Sha256}"));
            }
        }
        catch (OperationCanceledException) when (selection.IsCancellationRequested) { }
        catch (Exception ex) when (IsOperationError(ex)) { if (ReferenceEquals(referenceSelection, selection)) model.CatalogNotice = Describe(ex); }
        finally { if (ReferenceEquals(referenceSelection, selection)) referenceSelection = null; }
    }

    private async void ReadManufacturerDocument_Click(object sender, RoutedEventArgs e)
    {
        if (!model.CanReadDocument || sender is not Button { Tag: DeviceReferenceDocument document } ||
            model.SelectedReference is not { } selected || client is not { } hub || connection is not { } lifetime) return;
        model.CanReadDocument = false;
        model.DocumentPassages = "Recupero esplicito del PDF pubblico sul Hub. Viene trasmesso solo l’indirizzo del manuale; nessun dato della lavorazione e nessuna richiesta IA.";
        try
        {
            var result = await hub.ReadManufacturerDocumentAsync(new(selected.Id, document.Id, model.DocumentQuery), lifetime.Token);
            if (ReferenceEquals(client, hub) && model.SelectedReference?.Id == selected.Id)
                model.DocumentPassages = $"{result.Notice}\n{result.SourceUri}\nSHA-256 {result.Sha256}\nAcquisito {result.RetrievedAtUtc:u}\n\n" +
                    string.Join("\n\n", result.Passages.Select(passage => $"PDF p. {passage.PdfPage}\n{passage.Text}"));
        }
        catch (OperationCanceledException) { if (model.SelectedReference?.Id == selected.Id) model.DocumentPassages = "Consultazione interrotta. Nessun tentativo automatico."; }
        catch (Exception ex) when (IsOperationError(ex)) { if (model.SelectedReference?.Id == selected.Id) model.DocumentPassages = Describe(ex); }
        finally { model.CanReadDocument = true; }
    }

    private void OpenReferenceSource_Click(object sender, RoutedEventArgs e)
    {
        var uri = sender is Button { Tag: DeviceReferenceDocument document }
            ? document.Uri + (document.FirstPdfPage is { } page ? "#page=" + page : "") : model.SelectedReference?.SourceUri;
        if (!DeviceReferenceLinks.IsManufacturerHttps(uri)) { model.CatalogNotice = "Fonte esterna non valida o non appartenente ai produttori supportati."; return; }
        try { Process.Start(new ProcessStartInfo(uri!) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { model.CatalogNotice = "Impossibile aprire il browser. La fonte resta consultabile e copiabile qui sotto."; }
    }
}
