using System.Text;
using Microsoft.Data.Sqlite;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "TechForge.Tests", Guid.NewGuid().ToString("N"));
    private SqliteRepairRepository Repository => new(new LocalDataOptions { DirectoryPath = root });
    private AttachmentService Attachments(IRepairRepository repository) => new(repository,new LocalDataOptions { DirectoryPath = root });
    private static byte[] Png => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    private async Task<SqliteRepairRepository> Start()
    { var repository=Repository;await repository.InitializeAsync();return repository; }
    [Fact] public async Task InitializationIsIdempotentAndNonDestructive()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase{Title="Persisted"});
        await repository.InitializeAsync();var second=await Start();Assert.Equal("Persisted",(await second.GetAsync(item.Id))!.Title);
        Assert.Equal(31,(await second.GetClassificationsAsync()).Count);
        using var db=new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")}");db.Open();
        using var command=db.CreateCommand();command.CommandText="SELECT COUNT(*) FROM SchemaMigrations";Assert.Equal(5L,command.ExecuteScalar());
        Assert.False(Directory.Exists(Path.Combine(root,"Attachments")));Assert.False(Directory.Exists(Path.Combine(root,"Reports")));
    }
    [Fact] public async Task CasesAndEditsSurviveRepositoryInstances()
    {
        var first=await Start();var item=await first.SaveAsync(new RepairCase{Title="Laptop",Manufacturer="Produttore",ReportedIssue="Non si avvia"});
        Assert.StartsWith("TF-",item.Reference);var original=item.Reference;
        item.Model="Modello aggiornato";item.ObservedSymptoms="LED acceso";item=await first.SaveAsync(item);
        var loaded=(await Repository.GetAsync(item.Id))!;Assert.Equal(item.Model,loaded.Model);Assert.Equal(original,loaded.Reference);
        Assert.Equal("LED acceso",loaded.ObservedSymptoms);Assert.Equal(2,loaded.Revision);
        Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.MetadataUpdated);
    }
    [Fact] public async Task IsolationAndConversationOrderingDoNotDependOnTimestamps()
    {
        var repository=await Start();var one=await repository.SaveAsync(new RepairCase{Title="One"});var two=await repository.SaveAsync(new RepairCase{Title="Two"});
        var timestamp=DateTimeOffset.UtcNow;
        one.Messages.Add(new ChatMessage{RepairCaseId=one.Id,Content="First",CreatedAtUtc=timestamp,Kind=MessageKind.UserMessage});
        one.Messages.Add(new ChatMessage{RepairCaseId=one.Id,Content="Second",CreatedAtUtc=timestamp.AddDays(-1),Kind=MessageKind.ImportedMessage,Source="Plain text"});
        one.Tests.Add(new DiagnosticTest{RepairCaseId=one.Id,Name="RAM test",Result=DiagnosticResult.Failed,ObservedResult="Error",Interpretation="Da verificare"});
        await repository.SaveAsync(one);var loaded=(await Repository.GetAsync(one.Id))!;
        Assert.Equal(new[]{"First","Second"},loaded.Messages.Select(m=>m.Content));Assert.Equal(new long[]{1,2},loaded.Messages.Select(m=>m.Sequence));
        Assert.Empty((await repository.GetAsync(two.Id))!.Messages);Assert.Empty((await repository.GetAsync(two.Id))!.Tests);
        Assert.Equal(RepairOutcome.Unknown,loaded.Outcome);Assert.Equal(EvidenceConfidence.Unknown,Assert.Single(loaded.Tests).Confidence);
        loaded.Messages.Add(new ChatMessage{RepairCaseId=two.Id,Content="Wrong case"});
        await Assert.ThrowsAsync<ArgumentException>(()=>repository.SaveAsync(loaded));Assert.Equal(2,(await repository.GetAsync(one.Id))!.Messages.Count);
    }
    [Fact] public async Task CompletionArchiveReopeningAndOutcomesAreIndependent()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase{Title="Lifecycle"});
        item.ChangeStatus(RepairStatus.Completed);item=await repository.SaveAsync(item);Assert.Equal(RepairOutcome.Unknown,item.Outcome);
        var completed=item.CompletedAtUtc;item.Outcome=RepairOutcome.CustomerDeclined;item.ChangeStatus(RepairStatus.Archived);item=await repository.SaveAsync(item);
        Assert.Equal(completed,item.CompletedAtUtc);Assert.Empty(await repository.SearchAsync(new()));Assert.Single(await repository.SearchAsync(new(Archived:true)));
        item.Reopen();await repository.SaveAsync(item);var loaded=(await Repository.GetAsync(item.Id))!;
        Assert.Null(loaded.CompletedAtUtc);Assert.False(loaded.IsArchived);Assert.Equal(RepairOutcome.CustomerDeclined,loaded.Outcome);
        Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.Completed);Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.Archived);Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.Reopened);
        Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.OutcomeChanged);
    }
    [Fact] public async Task ClassificationsAndInterventionsRemainSeparate()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase{Title="Taxonomy"});
        item.Classifications.Add(new CaseClassification{ClassificationId="hardware.ram",Evidence=EvidenceKind.SuspectedDiagnosis,Provenance="Test da ripetere"});
        item.Classifications.Add(new CaseClassification{ClassificationId="software.drivers",Evidence=EvidenceKind.ConfirmedFact,Provenance="Versione controllata"});
        item.Interventions.Add(new RepairIntervention{RepairCaseId=item.Id,Description="Aggiornamento driver",Result="Da collaudare"});
        await repository.SaveAsync(item);var loaded=(await Repository.GetAsync(item.Id))!;
        Assert.Equal(2,loaded.Classifications.Count);Assert.Single(loaded.Interventions);Assert.Equal(RepairOutcome.Unknown,loaded.Outcome);
        loaded.Classifications[0].ClassificationId="not-a-classification";await Assert.ThrowsAsync<StorageException>(()=>repository.SaveAsync(loaded));
        Assert.Equal(2,(await repository.GetAsync(item.Id))!.Classifications.Count);
    }
    [Fact] public async Task DashboardAndSearchUseDurableRecords()
    {
        var repository=await Start();
        foreach(var status in new[]{RepairStatus.AwaitingDiagnosis,RepairStatus.AwaitingParts,RepairStatus.AwaitingAuthorization,RepairStatus.Completed,RepairStatus.Unrepairable,RepairStatus.Archived})
        {
            var item=new RepairCase{Title=$"Case {status}",Manufacturer="MARCA",Model="Test 100%",ReportedIssue="Schermo nero",Priority=RepairPriority.High};item.ChangeStatus(status);await repository.SaveAsync(item);
        }
        Assert.Equal(new DashboardCounts(3,1,2,2),await Repository.GetDashboardAsync());
        Assert.Equal(5,(await repository.SearchAsync(new("marca"))).Count);Assert.Equal(5,(await repository.SearchAsync(new("100%"))).Count);
        Assert.Single(await repository.SearchAsync(new("schermo",RepairStatus.Completed,RepairPriority.High)));
        Assert.Empty(await repository.SearchAsync(new("schermo",Priority:RepairPriority.Low)));
    }
    [Fact] public async Task ConcurrentEditsFailWithoutOverwritingOrDeletingAudit()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase{Title="Original"});
        var second=(await Repository.GetAsync(item.Id))!;item.Title="New title";item=await repository.SaveAsync(item);
        second.Title="Stale";await Assert.ThrowsAsync<StorageException>(()=>Repository.SaveAsync(second));
        item.Events.Clear();await repository.SaveAsync(item);var loaded=(await repository.GetAsync(item.Id))!;
        Assert.Equal("New title",loaded.Title);Assert.Contains(loaded.Events,e=>e.Type==CaseEventType.Created);
    }
    [Fact] public async Task AttachmentsPreserveOriginalBytesAndDuplicateNamesAreSafe()
    {
        var repository=await Start();var one=await repository.SaveAsync(new RepairCase());var two=await repository.SaveAsync(new RepairCase());var service=Attachments(repository);
        var first=await service.ImportAsync(one.Id,new MemoryStream(Png),"photo.png","image/png","Desktop");
        var second=await service.ImportAsync(one.Id,new MemoryStream(Png),"photo.png",null,"Desktop");
        var other=await service.ImportAsync(two.Id,new MemoryStream(Png),"photo.png",null,"Clipboard");
        Assert.NotEqual(first.RelativePath,second.RelativePath);Assert.Equal(Png,await service.ReadVerifiedAsync(one.Id,first.Id));Assert.Equal(64,first.Sha256.Length);
        Assert.Equal(2,(await Repository.GetAsync(one.Id))!.Attachments.Count);Assert.Single((await Repository.GetAsync(two.Id))!.Attachments);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ReadVerifiedAsync(one.Id,other.Id));
        Assert.Empty(await service.ReconcileAsync());
        await service.RemoveAsync(one.Id,first.Id);Assert.False(File.Exists(Path.Combine(root,first.RelativePath)));Assert.Single((await repository.GetAsync(one.Id))!.Attachments);
    }
    [Theory]
    [InlineData("../escape.png")][InlineData("..\\escape.png")][InlineData("file.exe")][InlineData("bad:photo.png")]
    public async Task InvalidNamesAndTypesCannotEscapeStorage(string filename)
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());
        await Assert.ThrowsAsync<ArgumentException>(()=>Attachments(repository).ImportAsync(item.Id,new MemoryStream(Png),filename,null,"Desktop"));
        Assert.Empty((await repository.GetAsync(item.Id))!.Attachments);
    }
    [Fact] public async Task SignatureAndMimeFailuresCleanUpFiles()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());var service=Attachments(repository);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ImportAsync(item.Id,new MemoryStream(Encoding.UTF8.GetBytes("This is not an image at all, regardless of filename.")),"fake.png",null,"Desktop"));
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ImportAsync(item.Id,new MemoryStream(Png),"wrong.jpg",null,"Desktop"));
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ImportAsync(item.Id,new MemoryStream(Png),"photo.png","image/jpeg","Desktop"));
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Attachments"),"*",SearchOption.AllDirectories));Assert.Empty((await repository.GetAsync(item.Id))!.Attachments);
    }
    [Fact] public async Task FailedDatabaseCommitCleansUpPromotedAttachment()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());
        var service=Attachments(new FailingSaveRepository(repository));
        await Assert.ThrowsAsync<StorageException>(()=>service.ImportAsync(item.Id,new MemoryStream(Png),"photo.png",null,"Desktop"));
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Attachments"),"*",SearchOption.AllDirectories));
        Assert.Empty((await repository.GetAsync(item.Id))!.Attachments);
    }
    [Fact] public async Task SizeLimitsAndArchivedCasesRejectImports()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());var service=Attachments(repository);
        using var tooLarge=new MemoryStream(new byte[AttachmentService.MaxFileBytes+1]);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ImportAsync(item.Id,tooLarge,"photo.png",null,"Desktop"));
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Attachments"),"*",SearchOption.AllDirectories));
        item.ChangeStatus(RepairStatus.Archived);await repository.SaveAsync(item);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ImportAsync(item.Id,new MemoryStream(Png),"photo.png",null,"Desktop"));
    }
    [Fact] public async Task CancelledAndFailedStreamsDoNotLeavePartialImports()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());var service=Attachments(repository);
        await Assert.ThrowsAsync<IOException>(()=>service.ImportAsync(item.Id,new FailingStream(),"photo.png",null,"Desktop"));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.ImportAsync(item.Id,new MemoryStream(Png),"photo.png",null,"Desktop",cancellation.Token));
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Attachments"),"*",SearchOption.AllDirectories));
    }
    [Fact] public async Task MissingAndCorruptAttachmentsProduceExplicitErrors()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());var service=Attachments(repository);
        var attachment=await service.ImportAsync(item.Id,new MemoryStream(Png),"photo.png",null,"Desktop");var path=Path.Combine(root,attachment.RelativePath);
        var bytes=Png;bytes[40]^=1;await File.WriteAllBytesAsync(path,bytes);
        await Assert.ThrowsAsync<StorageException>(()=>service.ReadVerifiedAsync(item.Id,attachment.Id));File.Delete(path);
        await Assert.ThrowsAsync<StorageException>(()=>service.ReadVerifiedAsync(item.Id,attachment.Id));Assert.Single(await service.ReconcileAsync());
    }
    [Fact] public async Task RecoveryPreservesUnassociatedFilesWithoutInventingMetadata()
    {
        var repository=await Start();var directory=Path.Combine(root,"Attachments",Guid.NewGuid().ToString());Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(Path.Combine(directory,"orphan.png.pending"),Png);
        Assert.Single(await Attachments(repository).ReconcileAsync());Assert.Single(Directory.GetFiles(Path.Combine(root,"Imports","Recovered")));
        Assert.Empty(await repository.SearchAsync(new()));
    }
    [Fact] public async Task UnsafeRelativePathsAndCrossCaseSourceReferencesAreRejected()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase());
        item.Attachments.Add(new Attachment{RepairCaseId=item.Id,RelativePath="../../escape.png"});
        await Assert.ThrowsAsync<ArgumentException>(()=>repository.SaveAsync(item));item.Attachments.Clear();
        item.Tests.Add(new DiagnosticTest{RepairCaseId=item.Id,Name="Test",SourceMessageId=Guid.NewGuid()});
        await Assert.ThrowsAsync<ArgumentException>(()=>repository.SaveAsync(item));Assert.Empty((await repository.GetAsync(item.Id))!.Tests);
    }
    [Fact] public async Task InitializationFailuresAndFutureSchemaNeverRecreateData()
    {
        var repository=await Start();var item=await repository.SaveAsync(new RepairCase{Title="Do not erase"});
        using(var db=new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")}")){db.Open();using var command=db.CreateCommand();command.CommandText="PRAGMA user_version=999";command.ExecuteNonQuery();}
        await Assert.ThrowsAsync<StorageException>(()=>Repository.InitializeAsync());Assert.Equal("Do not erase",(await repository.GetAsync(item.Id))!.Title);
        var blocked=Path.Combine(root,"not-directory");await File.WriteAllTextAsync(blocked,"keep");
        await Assert.ThrowsAsync<StorageException>(()=>new SqliteRepairRepository(new(){DirectoryPath=blocked}).InitializeAsync());Assert.Equal("keep",await File.ReadAllTextAsync(blocked));
    }
    public void Dispose() { SqliteConnection.ClearAllPools();if(Directory.Exists(root))Directory.Delete(root,true); }
    private sealed class FailingStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)=>throw new IOException("Simulated read failure");
    }
    private sealed class FailingSaveRepository(IRepairRepository inner) : IRepairRepository
    {
        public Task InitializeAsync(CancellationToken cancellationToken=default)=>inner.InitializeAsync(cancellationToken);
        public Task<IReadOnlyList<RepairCase>> SearchAsync(CaseQuery query,CancellationToken cancellationToken=default)=>inner.SearchAsync(query,cancellationToken);
        public Task<RepairCase?> GetAsync(Guid id,CancellationToken cancellationToken=default)=>inner.GetAsync(id,cancellationToken);
        public Task<RepairCase> SaveAsync(RepairCase item,CancellationToken cancellationToken=default)=>throw new StorageException("Simulated commit failure");
        public Task<DashboardCounts> GetDashboardAsync(CancellationToken cancellationToken=default)=>inner.GetDashboardAsync(cancellationToken);
        public Task<IReadOnlyList<Classification>> GetClassificationsAsync(CancellationToken cancellationToken=default)=>inner.GetClassificationsAsync(cancellationToken);
    }
}
