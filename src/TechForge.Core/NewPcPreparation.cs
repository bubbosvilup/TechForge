namespace TechForge.Core;

public enum PreparationOffice { None, LibreOffice, LicensedMicrosoftOffice }
public enum PreparationOperationKind { UpdateReadiness, UpdateDiscovery, UpdateSelection, UpdateDownload, UpdateInstall,
    UpdateVerification, PendingReboot, PackageInstall, OfficeDeployment, BrowserChoice, Reboot }
public sealed record PreparationOptions(bool Updates = true, bool Drivers = true, bool AllowReviewedReboot = false,
    bool Chrome = true, bool Reader = true, bool ChromeDefault = true, PreparationOffice Office = PreparationOffice.LibreOffice,
    bool OfficeConfigurationReviewed = false, int MaximumUpdateCycles = 3);

public sealed record PreparationOperation(string Id, PreparationOperationKind Kind, string Label, string? PackageId = null,
    string? Publisher = null, string? Source = null)
{
    public int Version => 1;
    public bool ProductionAvailable => false;
    public bool RequiresAdministrator => Kind is PreparationOperationKind.UpdateDownload or PreparationOperationKind.UpdateInstall
        or PreparationOperationKind.PackageInstall or PreparationOperationKind.OfficeDeployment or PreparationOperationKind.Reboot;
    public string? Scope => Kind == PreparationOperationKind.PackageInstall ? "machine" : null;
}

public static class NewPcPreparation
{
    public const string Id = "new-pc-preparation";
    public static IReadOnlyList<PreparationOperation> Catalogue { get; } = Array.AsReadOnly(new[]
    {
        new PreparationOperation("prep.update.readiness", PreparationOperationKind.UpdateReadiness, "Controlla criteri e disponibilità di Windows Update"),
        new PreparationOperation("prep.update.discover", PreparationOperationKind.UpdateDiscovery, "Esamina aggiornamenti applicabili"),
        new PreparationOperation("prep.update.select", PreparationOperationKind.UpdateSelection, "Rivedi solo aggiornamenti ordinari di qualità e sicurezza"),
        new PreparationOperation("prep.update.download", PreparationOperationKind.UpdateDownload, "Controlla il download degli aggiornamenti approvati"),
        new PreparationOperation("prep.update.install", PreparationOperationKind.UpdateInstall, "Completa gli aggiornamenti da Impostazioni di Windows"),
        new PreparationOperation("prep.update.verify", PreparationOperationKind.UpdateVerification, "Verifica esiti degli aggiornamenti in Windows"),
        new PreparationOperation("prep.update.pending-reboot", PreparationOperationKind.PendingReboot, "Verifica se Windows richiede un riavvio"),
        new PreparationOperation("prep.install.chrome", PreparationOperationKind.PackageInstall, "Google Chrome", "Google.Chrome", "Google LLC", "winget"),
        new PreparationOperation("prep.install.reader", PreparationOperationKind.PackageInstall, "Adobe Acrobat Reader x64", "Adobe.Acrobat.Reader.64-bit", "Adobe", "winget"),
        new PreparationOperation("prep.install.libreoffice", PreparationOperationKind.PackageInstall, "LibreOffice", "TheDocumentFoundation.LibreOffice", "The Document Foundation", "winget"),
        new PreparationOperation("prep.install.office", PreparationOperationKind.OfficeDeployment, "Office con licenza e configurazione approvata"),
        new PreparationOperation("prep.browser.chrome", PreparationOperationKind.BrowserChoice, "Impostazioni → App → App predefinite → Google Chrome"),
        new PreparationOperation("prep.reboot", PreparationOperationKind.Reboot, "Revisione del riavvio richiesto; eventuale riavvio manuale separato")
    });

    public static WorkflowPlan Plan(PreparationOptions options)
    {
        if (!Enum.IsDefined(options.Office) || options.ChromeDefault && !options.Chrome ||
            options.OfficeConfigurationReviewed && options.Office != PreparationOffice.LicensedMicrosoftOffice ||
            options.MaximumUpdateCycles is < 1 or > 3)
            throw new InvalidDataException("Opzioni preparazione non valide.");

        var steps = new List<WorkflowStep>
        {
            new("confirm", "Conferma installazione Windows e alimentazione di rete se portatile", WorkflowStepKind.Operator),
            new("inventory", "Inventario del target", WorkflowStepKind.RegisteredOperation, "system"),
            new("storage", "Inventario e stato storage Windows", WorkflowStepKind.RegisteredOperation, "storage"),
            new("storage-review", "Rivedi i riscontri storage e conferma lo spazio sul volume Windows effettivo", WorkflowStepKind.Operator),
            new("check", "DISM CheckHealth", WorkflowStepKind.RegisteredOperation, "windows.dism.check")
        };
        if (options.Drivers)
        {
            steps.Add(new("drivers", "Rileva dispositivi con problemi", WorkflowStepKind.RegisteredOperation, "drivers", true));
            steps.Add(new("driver-review", "Rivedi i dispositivi segnalati e gli eventuali driver da verificare", WorkflowStepKind.Operator));
        }
        if (options.Updates)
            foreach (var operation in Catalogue.Where(x => x.Kind is >= PreparationOperationKind.UpdateReadiness and <= PreparationOperationKind.UpdateVerification))
                Add(operation);
        if (options.AllowReviewedReboot) Add(Require("prep.reboot"));
        if (options.Updates || options.Chrome || options.Reader || options.Office != PreparationOffice.None)
            Add(Require("prep.update.pending-reboot"));
        if (options.Chrome) Add(Require("prep.install.chrome"));
        if (options.Reader) Add(Require("prep.install.reader"));
        if (options.Office == PreparationOffice.LibreOffice) Add(Require("prep.install.libreoffice"));
        if (options.Office == PreparationOffice.LicensedMicrosoftOffice)
            Add(Require("prep.install.office"), options.OfficeConfigurationReviewed
                ? "Office: verifica installazione e stato della licenza separatamente"
                : "Office: licenza e configurazione da verificare prima dell’installazione manuale");
        if (options.ChromeDefault) Add(Require("prep.browser.chrome"));
        if (options.Chrome || options.Reader || options.Office != PreparationOffice.None)
            Add(Require("prep.update.pending-reboot"), "Ricontrolla eventuale riavvio richiesto dopo le installazioni",
                stepId: "delivery-reboot-status");
        steps.Add(new("delivery-review", "Rivedi la checklist e conferma le verifiche di consegna disponibili", WorkflowStepKind.Operator));
        return new(Id, 1, "Preparazione PC nuovo", steps.AsReadOnly());

        void Add(PreparationOperation definition, string? title = null, string? stepId = null) =>
            steps.Add(new(stepId ?? definition.Id, (title ?? definition.Label) + " · manuale", WorkflowStepKind.ManualPreparation, definition.Id));
    }

    public static PreparationOperation Require(string? id) =>
        Catalogue.SingleOrDefault(x => x.Id == id) ?? throw new InvalidDataException("Operazione preparazione non registrata.");

    public static bool CanReplace(WorkflowCheckpoint checkpoint) => checkpoint.Intent is null &&
        checkpoint.RebootMarker is null && checkpoint.State is
            (WorkflowState.Completed or WorkflowState.Incomplete or WorkflowState.ManualRemaining or WorkflowState.Cancelled or WorkflowState.Failed);
}
