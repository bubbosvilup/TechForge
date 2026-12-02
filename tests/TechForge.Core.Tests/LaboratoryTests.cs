using Microsoft.Data.Sqlite;
using System.Text.Json;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class LaboratoryTests : IAsyncLifetime
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"TechForge.Lab.Tests",Guid.NewGuid().ToString("N"));
    private SqliteRepairRepository store=null!;
    public async Task InitializeAsync()
    {
        store=new(new(){DirectoryPath=root});
        await store.InitializeAsync();
    }
    public Task DisposeAsync()
    {
        if(Directory.Exists(root)) Directory.Delete(root,true);
        return Task.CompletedTask;
    }

    private static RepairCase Case(string title,RepairOutcome outcome=RepairOutcome.Unknown)
    {
        return new RepairCase
        {
            Title=title, CreatedAtUtc=new(2025,2,10,23,59,59,TimeSpan.Zero),
            Manufacturer="Synthetic Apple", Model="Synthetic MacBook", Category=DeviceCategory.Laptop,
            OperatingSystem="Synthetic OS", ReportedIssue="Avvio lento SSD E42", Outcome=outcome
        };
    }

    [Fact]
    public async Task RatesUseExplicitOutcomesAndDrillDownUsesTheSameCaseScope()
    {
        var repaired=Case("Synthetic repaired",RepairOutcome.Repaired);
        repaired.ChangeStatus(RepairStatus.Completed);
        repaired.Classifications.Add(new(){ClassificationId="hardware.storage",Evidence=EvidenceKind.ConfirmedFact});
        repaired.Classifications.Add(new(){ClassificationId="hardware.ram",Evidence=EvidenceKind.ConfirmedFact});
        var partial=Case("Synthetic partial",RepairOutcome.PartiallyResolved);
        partial.ChangeStatus(RepairStatus.Completed);
        partial.Classifications.Add(new(){ClassificationId="hardware.storage",Evidence=EvidenceKind.SuspectedDiagnosis});
        var failed=Case("Synthetic failed",RepairOutcome.NotRepaired);
        failed.ChangeStatus(RepairStatus.Unrepairable);
        var unknown=Case("Synthetic unknown");
        unknown.ChangeStatus(RepairStatus.Completed);
        var cancelled=Case("Synthetic declined",RepairOutcome.CustomerDeclined);
        cancelled.ChangeStatus(RepairStatus.Completed);
        foreach(var item in new[]{repaired,partial,failed,unknown,cancelled}) await store.SaveAsync(item);
        await store.SaveAsync(Case("Synthetic open",RepairOutcome.Repaired));
        var range=new LabQuery(new DateOnly(2025,2,10),new DateOnly(2025,2,10));
        var snapshot=await store.AnalyzeAsync(range);
        Assert.Equal(6,snapshot.Cases.Count);
        Assert.Equal(1,snapshot.Metrics.Single(x=>x.Key=="unknown").Count);
        Assert.Equal(1,snapshot.Metrics.Single(x=>x.Key=="confirmed").Count);
        Assert.Equal(0,snapshot.Metrics.Single(x=>x.Key=="verified").Count);
        var rate=snapshot.Metrics.Single(x=>x.Denominator.HasValue);
        Assert.Equal(1,rate.Count);
        Assert.Equal(3,rate.Denominator);
        var filtered=await store.AnalyzeAsync(range with
        {
            Filters=[rate.Source,new(LabDimension.Device,"Laptop"),new(LabDimension.Manufacturer,"SYNTHETIC APPLE"),
                new(LabDimension.ConfirmedFault,"hardware.storage")], Symptom="boot SSD"
        });
        Assert.Equal(repaired.Id,Assert.Single(filtered.Cases.Items).Id);
        Assert.Equal(1,snapshot.Buckets.Single(x=>x.Dimension==LabDimension.SuspectedFault).Cases);
        Assert.Equal(0,(await store.AnalyzeAsync(range with{From=null,Through=new DateOnly(2025,2,9)})).Cases.Count);
    }

    [Fact]
    public async Task ReopeningExcludesCalendarDurationUntilNewClosure()
    {
        var archived=Case("Synthetic archived active");
        archived.ChangeStatus(RepairStatus.Archived);
        await store.SaveAsync(archived);
        var item=Case("Synthetic concluded");
        item.ChangeStatus(RepairStatus.Completed);
        item.ChangeStatus(RepairStatus.Archived);
        item=await store.SaveAsync(item);
        var metric=(await store.AnalyzeAsync(new())).Metrics.Single(x=>x.Key=="duration");
        Assert.Equal(1,metric.Count);
        var expected=(item.CompletedAtUtc!.Value-item.CreatedAtUtc).TotalDays;
        Assert.Equal(expected,metric.CalendarDays!.Value,6);
        item.Reopen();
        await store.SaveAsync(item);
        metric=(await store.AnalyzeAsync(new())).Metrics.Single(x=>x.Key=="duration");
        Assert.Equal(0,metric.Count);
        Assert.Null(metric.CalendarDays);
    }

    [Fact]
    public async Task KnowledgeKeepsRealSourcesAndRevisionedCorrectionsWithoutRewritingConversation()
    {
        var item=Case("Synthetic source",RepairOutcome.Repaired);
        var message=item.AddTechnicianMessage("Fixture observation E42.");
        var intervention=new RepairIntervention{RepairCaseId=item.Id,Description="Sostituzione SSD synthetic",Result="Improvement reported"};
        item.Interventions.Add(intervention);
        item.Tests.Add(new(){RepairCaseId=item.Id,Name="Synthetic E42 test",ObservedResult="Failure E42",Result=DiagnosticResult.Failed,SourceMessageId=message.Id});
        item=await store.SaveAsync(item);
        var original=Assert.Single((await store.SearchKnowledgeAsync(new(Search:"e42"))).Items);
        Assert.Equal(KnowledgeStrength.Documented,original.Strength);
        Assert.Contains(original.Sources,x=>x.Id==message.Id);
        Assert.Contains(original.Sources,x=>x.Id==intervention.Id);
        Assert.DoesNotContain("caus",original.Summary,StringComparison.OrdinalIgnoreCase);
        var correction=await store.CorrectKnowledgeAsync(new(original.Id,original.Revision,"Synthetic remediation marker NVME999",false));
        Assert.Equal(original.Revision+1,correction.Revision);
        Assert.Equal(original.Id,Assert.Single((await store.SearchKnowledgeAsync(new(Search:"nvme999"))).Items).Id);
        Assert.Single((await store.GetAsync(item.Id))!.Messages);
        Assert.Equal(message.Content,Assert.Single((await store.GetAsync(item.Id))!.Messages).Content);
        await Assert.ThrowsAsync<StorageException>(()=>store.CorrectKnowledgeAsync(new(original.Id,original.Revision,"Stale",false)));
        await store.CorrectKnowledgeAsync(new(correction.Id,correction.Revision,"",true));
        Assert.Empty((await store.SearchKnowledgeAsync(new())).Items);
        Assert.Equal(3,(await store.KnowledgeHistoryAsync(original.Id)).Count);
        item.Title="Synthetic updated";
        await store.SaveAsync(item);
        Assert.Empty((await store.SearchKnowledgeAsync(new())).Items);
    }

    [Fact]
    public async Task OnlySourceReviewedMatchingOutcomeStrengthensKnowledge()
    {
        var item=Case("Synthetic documented",RepairOutcome.Repaired);
        var note=item.AddTechnicianMessage("Synthetic technician verified outcome.");
        item.Memory.Add(new()
        {
            RepairCaseId=item.Id,Kind=MemoryKind.RepairOutcome,State=MemoryState.Applied,
            Value=RepairOutcome.Repaired.ToString(),Evidence=MemoryEvidence.VerifiedOutcome,
            SourceMessageIds=[note.Id],ReviewedAtUtc=DateTimeOffset.UtcNow
        });
        item=await store.SaveAsync(item);
        Assert.Equal(KnowledgeStrength.VerifiedOutcome,(await store.GetKnowledgeAsync(item.Id))!.Strength);
        item.Outcome=RepairOutcome.PartiallyResolved;
        await store.SaveAsync(item);
        Assert.Empty((await store.SearchKnowledgeAsync(new())).Items);
    }

    [Fact]
    public async Task FullTextUpdatesAndPaginatesSyntheticArchive()
    {
        Assert.Empty((await store.AnalyzeAsync(new())).Cases.Items);
        var special=Case("Synthetic memory défaillance");
        special.ObservedSymptoms="Codice ESPR441";
        special=await store.SaveAsync(special);
        Assert.Equal(special.Id,Assert.Single((await store.AnalyzeAsync(new(Search:"defaillance espr441"))).Cases.Items).Id);
        special.ObservedSymptoms="Codice CORR445";
        special.Tests.Add(new(){RepairCaseId=special.Id,Name="Synthetic recorded test",ObservedResult="Synthetic documented failure",Result=DiagnosticResult.Failed});
        await store.SaveAsync(special);
        Assert.Empty((await store.AnalyzeAsync(new(Search:"espr441"))).Cases.Items);
        Assert.Single((await store.AnalyzeAsync(new(Search:"corr445"))).Cases.Items);
        for(var i=0;i<1000;i++) await store.SaveAsync(Case($"Synthetic batch {i:D4}"));
        var first=await store.AnalyzeAsync(new(Search:"synthetic batch"));
        var second=await store.AnalyzeAsync(new(Search:"synthetic batch",Page:1));
        Assert.Equal(1000,first.Cases.Count);
        Assert.Equal(30,first.Cases.Items.Count);
        Assert.Empty(first.Cases.Items.Select(x=>x.Id).Intersect(second.Cases.Items.Select(x=>x.Id)));
        var historical=await store.RetrieveAsync(new(null,"corr445",[],new()));
        Assert.Equal(special.Id,Assert.Single(historical).Reference.CaseId);
    }

    [Fact]
    public async Task PatternsRequireDistinctVerifiedCasesAndResolveToTheirSources()
    {
        var ids=new List<Guid>();
        for(var i=0;i<2;i++)
        {
            var item=Case($"Synthetic recurring {i}",RepairOutcome.Repaired);
            item.ChangeStatus(RepairStatus.Completed);
            item.Classifications.Add(new(){ClassificationId="hardware.storage",Evidence=EvidenceKind.ConfirmedFact});
            item.Interventions.Add(new(){RepairCaseId=item.Id,Description="Sostituzione SSD"});
            item.Interventions.Add(new(){RepairCaseId=item.Id,Description="Sostituzione cavo"});
            var message=item.AddTechnicianMessage("Synthetic technician verified the result.");
            item.Memory.Add(new()
            {
                RepairCaseId=item.Id,Kind=MemoryKind.RepairOutcome,State=MemoryState.Applied,
                Value=RepairOutcome.Repaired.ToString(),Evidence=MemoryEvidence.VerifiedOutcome,
                SourceMessageIds=[message.Id],ReviewedAtUtc=DateTimeOffset.UtcNow
            });
            await store.SaveAsync(item);
            ids.Add(item.Id);
            if(i==0) Assert.Empty(await store.SearchPatternsAsync(new()));
        }
        var pattern=Assert.Single(await store.SearchPatternsAsync(new()));
        Assert.Equal(2,pattern.Cases);
        var sources=await store.AnalyzeAsync(new(Filters:pattern.Sources));
        Assert.Equal(ids.Order(),sources.Cases.Items.Select(x=>x.Id).Order());
        var action=Assert.Single(sources.Buckets,x=>x.Dimension==LabDimension.Intervention);
        Assert.Equal(2,action.Cases);
        Assert.Equal(4,action.Occurrences);
    }

    [Fact]
    public async Task DiagnosticUsageCountsExecutionsAndIndexesTechnicalFieldsOnly()
    {
        var item=Case("Synthetic diagnostics");
        var session=Guid.NewGuid();
        var now=DateTimeOffset.UtcNow;
        var operation=new DiagnosticSelection("events",1,JsonSerializer.SerializeToElement(new { }));
        for(var i=0;i<2;i++)
        {
            var permit=new DiagnosticPermit(Guid.NewGuid(),item.Id,session,operation,now,now.AddMinutes(1));
            var output=JsonSerializer.SerializeToElement(new
            {
                SystemErrors=new[]{new { EventCode="ERRDOC321", IPAddress="FixturePrivateIdentifierZZZ" }}
            });
            var submission=new DiagnosticSubmission(permit.Id,now,now,DiagnosticExecutionState.Completed,output,DiagnosticPrivilege.StandardUser);
            item.Messages.Add(new()
            {
                Id=permit.Id,RepairCaseId=item.Id,Role=ChatRole.System,ContentType=MessageContentType.DiagnosticResult,
                Source=$"Workbench:{session}",Content=DiagnosticRegistry.Evidence(permit,submission)
            });
        }
        await store.SaveAsync(item);
        var results=await store.AnalyzeAsync(new(Search:"errdoc321",Filters:[new(LabDimension.Capability,"events")]));
        Assert.Equal(item.Id,Assert.Single(results.Cases.Items).Id);
        Assert.Equal(2,Assert.Single(results.Buckets,x=>x.Dimension==LabDimension.Capability).Occurrences);
        Assert.Empty((await store.AnalyzeAsync(new(Search:"FixturePrivateIdentifierZZZ"))).Cases.Items);
        Assert.Empty((await store.SearchKnowledgeAsync(new())).Items);
    }

    [Fact]
    public async Task AdditiveV2MigrationPreservesAuthoritativeSourcesAndBackfillsIndex()
    {
        var item=Case("Synthetic old archive");
        var message=item.AddTechnicianMessage("Synthetic original.");
        item.Tests.Add(new(){RepairCaseId=item.Id,Name="Synthetic imported fixture",Result=DiagnosticResult.Failed,
            ObservedResult="Legacy ERR825",SourceMessageId=message.Id});
        item=await store.SaveAsync(item);
        using(var db=new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")}"))
        {
            db.Open();
            using var command=db.CreateCommand();
            command.CommandText="DROP TABLE ImportAnalysisRuns; DROP TABLE ImportReferences; DROP TABLE ImportLinks; DROP TABLE ImportCommits; DROP TABLE ImportOriginals; DROP TABLE ImportBatches; DROP TABLE IntelligenceMessages; DROP TABLE IntelligenceThreads; DROP TABLE LabKnowledgeCurrent; DROP TABLE LabKnowledge; DROP TABLE LabTags; DROP TABLE LabCases; DROP TABLE LabSearch; DELETE FROM SchemaMigrations WHERE Version>=3; PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }
        await store.InitializeAsync();
        Assert.Equal(message.Content,Assert.Single((await store.GetAsync(item.Id))!.Messages).Content);
        Assert.Equal(item.Id,Assert.Single((await store.AnalyzeAsync(new(Search:"err825"))).Cases.Items).Id);
        Assert.Contains((await store.GetKnowledgeAsync(item.Id))!.Sources,x=>x.Id==message.Id);
    }
}
