namespace TechForge.Core;

public enum NotebookOperationKind { RepairReview, FilesystemScan, CleanupReview, MediaOptimization, StartupReview, VisualReview, PowerReview, RebootReview }
public sealed record NotebookOptions(bool Baselines = true, bool Integrity = true, bool RepairReview = false,
    bool Filesystem = false, bool Cleanup = false, bool Optimize = false, bool Startup = true, bool Visual = false, bool Power = true,
    bool ReportedSlow = true);
public sealed record NotebookOperation(string Id, NotebookOperationKind Kind, string Label, bool RequiresAdministrator)
{
    public int Version => 1;
    public bool ProductionAvailable => false;
}

public static class NotebookOptimization
{
    public const string Id = "notebook-optimization";
    public const string BaselineOperation = DiagnosticRegistry.PerformanceSnapshot;
    public const string FirstBaseline = "notebook-before";
    public const string LastBaseline = "notebook-after";

    public static IReadOnlyList<NotebookOperation> Catalogue { get; } = Array.AsReadOnly(new[]
    {
        new NotebookOperation("notebook.repair.review", NotebookOperationKind.RepairReview, "Rivedi eventuali riparazioni DISM/SFC", true),
        new NotebookOperation("notebook.filesystem.scan", NotebookOperationKind.FilesystemScan, "Rivedi scansione online NTFS", true),
        new NotebookOperation("notebook.cleanup.review", NotebookOperationKind.CleanupReview, "Rivedi l’anteprima di pulizia dei soli file temporanei", false),
        new NotebookOperation("notebook.media.optimize", NotebookOperationKind.MediaOptimization, "Verifica ottimizzazione compatibile con il supporto", true),
        new NotebookOperation("notebook.startup.review", NotebookOperationKind.StartupReview, "Rivedi le app di avvio in Gestione attività", false),
        new NotebookOperation("notebook.visual.review", NotebookOperationKind.VisualReview, "Rivedi transizioni e animazioni del profilo corrente", false),
        new NotebookOperation("notebook.power.review", NotebookOperationKind.PowerReview, "Rivedi la modalità di alimentazione del notebook", false),
        new NotebookOperation("notebook.reboot.review", NotebookOperationKind.RebootReview, "Verifica se resta un riavvio pendente", false)
    });

    public static WorkflowPlan Plan(NotebookOptions options)
    {
        if (options.RepairReview && !options.Integrity)
            throw new InvalidDataException("La revisione riparazioni richiede una verifica di integrità.");

        var steps = new List<WorkflowStep>
        {
            new("confirm", "Conferma target, sintomo riferito e ambito della verifica", WorkflowStepKind.Operator),
            new("inventory", "Inventario di processore, RAM e Windows", WorkflowStepKind.RegisteredOperation, "system"),
            new("storage", "Inventario dischi e stato storage Windows", WorkflowStepKind.RegisteredOperation, "storage"),
            new("storage-review", "Rivedi spazio, associazione del volume Windows ed evidenze SMART/NVMe disponibili", WorkflowStepKind.Operator)
        };
        if (options.Baselines) steps.Add(new(FirstBaseline, "Misura iniziale · contatori aggregati", WorkflowStepKind.RegisteredOperation, BaselineOperation));
        if (options.Integrity)
        {
            steps.Add(new("check", "DISM CheckHealth", WorkflowStepKind.RegisteredOperation, "windows.dism.check"));
            steps.Add(new("scan", "DISM ScanHealth", WorkflowStepKind.RegisteredOperation, "windows.dism.scan", true));
            steps.Add(new("verify", "SFC VerifyOnly", WorkflowStepKind.RegisteredOperation, "windows.sfc.verify", true));
        }
        if (options.RepairReview) Add("notebook.repair.review");
        if (options.Filesystem) Add("notebook.filesystem.scan");
        if (options.Cleanup) Add("notebook.cleanup.review");
        if (options.Optimize) Add("notebook.media.optimize");
        if (options.Startup) Add("notebook.startup.review");
        if (options.Visual) Add("notebook.visual.review");
        if (options.Power) Add("notebook.power.review");
        Add("notebook.reboot.review");
        if (options.Baselines) steps.Add(new(LastBaseline, "Misura finale · stessi contatori aggregati", WorkflowStepKind.RegisteredOperation, BaselineOperation));
        steps.Add(new("notebook-summary", "Rivedi risultati, confrontabilità ed eventuali interventi rimanenti", WorkflowStepKind.Operator));
        return new(Id, 1, "Velocizzazione notebook", steps.AsReadOnly());

        void Add(string id) => steps.Add(new(id, Require(id).Label + " · manuale", WorkflowStepKind.ManualOptimization, id));
    }

    public static NotebookOperation Require(string? id) =>
        Catalogue.SingleOrDefault(x => x.Id == id) ?? throw new InvalidDataException("Operazione ottimizzazione non registrata.");

    public static bool IsBaseline(WorkflowStep step) => step.Id is FirstBaseline or LastBaseline && step.Operation == BaselineOperation;
}
