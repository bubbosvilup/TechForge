using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.AI;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class ConversationImportTests:IAsyncLifetime
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"TechForge.Import.Tests",Guid.NewGuid().ToString("N"));
    private SqliteRepairRepository database=null!;
    private ConversationImportService importer=null!;
    private readonly ConversationImportParser parser=new();
    private static readonly byte[] Png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
    public async Task InitializeAsync()
    {
        database=new(new(){DirectoryPath=root});
        await database.InitializeAsync();
        importer=new(database,new AttachmentService(database,new(){DirectoryPath=root}));
    }
    public Task DisposeAsync()
    {
        if(Directory.Exists(root))Directory.Delete(root,true);
        return Task.CompletedTask;
    }

    private static string Chat(string id="synthetic-chat",bool updated=false,bool attach=false,string user="Synthetic SSD test reported error E826.")
    {
        object Node(string? parent,string messageId,string role,object[] parts)=>new
        {
            parent,message=new{id=messageId,author=new{role},create_time=1739232000,
                content=new{parts}}
        };
        var mapping=new Dictionary<string,object>
        {
            ["root"]=new { parent=(string?)null,message=(object?)null },
            ["u"]=Node("root","source-u","user",attach?[user,new{asset_pointer="file-service://file-pic"},
                new{asset_pointer="file-service://file-missing"}]:[user]),
            ["a"]=Node("u","source-a","assistant",["Synthetic suggestion to replace the disk."]),
            ["abandoned"]=Node("u","source-abandoned","assistant",["Synthetic alternative which must not appear."])
        };
        if(updated)mapping["later"]=Node("a","source-later","user",["Synthetic follow-up E827."]);
        return JsonSerializer.Serialize(new[]{new{conversation_id=id,title="Synthetic title",create_time=1739231900,
            current_node=updated?"later":"a",mapping}});
    }
    private Task<ImportBatch> Stage(string file,string text,CancellationToken token=default)=>Stage(file,Encoding.UTF8.GetBytes(text),token);
    private async Task<ImportBatch> Stage(string file,byte[] bytes,CancellationToken token=default)
    {
        using var stream=new MemoryStream(bytes,false);
        return await parser.StageAsync(file,stream,database,token:token);
    }
    private static byte[] Zip(params (string Name,byte[] Content)[] entries)
    {
        using var result=new MemoryStream();
        using(var archive=new ZipArchive(result,ZipArchiveMode.Create,true))
        {
            foreach(var entry in entries)
            {
                using var output=archive.CreateEntry(entry.Name,CompressionLevel.Optimal).Open();
                output.Write(entry.Content);
            }
        }
        return result.ToArray();
    }
    private static ImportCommit Plan(ImportBatch batch,params ImportAssociation[] associations)=>
        new(Guid.NewGuid(),batch.Id,associations);

    [Fact]
    public async Task ActiveBranchAndTimestampRemainSeparateFromImportAndReceipt()
    {
        var batch=await Stage("conversation.json",Chat());
        var source=Assert.Single(batch.Conversations);
        Assert.Equal(1,source.OtherNodes);
        Assert.Collection(source.Messages,m=>Assert.Equal("source-u",m.SourceId),m=>Assert.Equal("source-a",m.SourceId));
        Assert.Empty((await database.AnalyzeAsync(new())).Cases.Items);
        var report=await importer.CommitAsync(Plan(batch,new ImportAssociation(source.SourceId,1,2)));
        var item=(await database.GetAsync(Assert.Single(report.Destinations).Id))!;
        Assert.True(item.CreatedByImport);
        Assert.Null(item.ConfirmedReceiptAtUtc);
        Assert.Equal(RepairOutcome.Unknown,item.Outcome);
        Assert.Collection(item.Messages,
            x=>{Assert.Equal(ChatRole.Technician,x.Role);Assert.Equal(MessageKind.ImportedMessage,x.Kind);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1739232000),x.Imported!.SourceAtUtc);
                Assert.Equal(source.SourceAtUtc,x.Imported.SourceConversationAtUtc);
                Assert.NotEqual(x.Imported.SourceAtUtc,x.CreatedAtUtc);},
            x=>{Assert.Equal(ChatRole.Assistant,x.Role);Assert.Equal("u",x.Imported!.ParentId);});
        Assert.Empty(item.Interventions);
        Assert.Empty((await database.SearchKnowledgeAsync(new())).Items);
        var all=await database.AnalyzeAsync(new());
        Assert.Equal(1,all.Cases.Count);
        Assert.Equal(0,all.Metrics.Single(x=>x.Key=="received").Count);
        Assert.Empty((await database.AnalyzeAsync(new(Through:DateOnly.FromDateTime(DateTime.UtcNow)))).Cases.Items);
    }

    [Fact]
    public async Task SplitsMergeIncrementalImportsReplayAndConflictAreIdempotent()
    {
        var batch=await Stage("conversation.json",Chat());
        var source=Assert.Single(batch.Conversations);
        var plan=Plan(batch,new ImportAssociation(source.SourceId,1,1,NewTitle:"Fixture one"),
            new ImportAssociation(source.SourceId,2,2,NewTitle:"Fixture two"));
        var initial=await importer.CommitAsync(plan);
        Assert.Equal(2,initial.Destinations.Length);
        Assert.Equal(initial.Destinations, (await importer.CommitAsync(plan)).Destinations);
        var original=initial.Destinations[0].Id;
        var added=await Stage("updated.zip",Zip(("conversations.json",Encoding.UTF8.GetBytes(Chat(updated:true)))));
        var updated=await importer.CommitAsync(Plan(added,new ImportAssociation(source.SourceId,1,3,ExistingCaseId:original)));
        Assert.Equal(2,Assert.Single(updated.Destinations).Added);
        Assert.Equal(1,Assert.Single(updated.Destinations).Duplicates);
        var changed=await Stage("changed.json",Chat(user:"Synthetic modified original."));
        var conflict=await importer.CommitAsync(Plan(changed,new ImportAssociation(source.SourceId,1,1,ExistingCaseId:original)));
        Assert.Equal(1,conflict.ConflictingDuplicates);
        Assert.Equal(source.Messages[0].Text,(await database.GetAsync(original))!.Messages[0].Content);
        Assert.Equal(3,await database.CountImportedSourcesAsync(source.SourceId));
        Assert.Equal(2,(await database.AnalyzeAsync(new())).Cases.Count);
    }

    [Fact]
    public async Task LocalAssetsUseOriginalImageIngestionAndMissingAssetsStayExplicit()
    {
        var batch=await Stage("synthetic.zip",Zip(("conversations-000.json",Encoding.UTF8.GetBytes(Chat(attach:true))),
            ("media/file-pic_fixture.png",Png)));
        var source=Assert.Single(batch.Conversations);
        var command=Plan(batch,new ImportAssociation(source.SourceId,1,2,IncludeAssets:true));
        var stored=await database.CommitImportAsync(command);
        var job=Assert.Single(await database.PendingImportAssetsAsync(batch.Id));
        Assert.Equal(0,await importer.ResumeAssetsAsync(batch.Id));
        var caseItem=(await database.GetAsync(job.CaseId))!;
        var attachment=Assert.Single(caseItem.Attachments);
        Assert.Equal(job.SubmissionId,attachment.Id);
        Assert.Equal("Import:"+job.MessageId,attachment.Source);
        Assert.Equal(Png,await new AttachmentService(database,new(){DirectoryPath=root}).ReadVerifiedAsync(caseItem.Id,attachment.Id));
        Assert.Equal(1,stored.Report.MissingAssets);
        Assert.Empty(await database.PendingImportAssetsAsync(batch.Id));
        Assert.Equal(1,(await importer.CommitAsync(command)).MissingAssets);
    }

    [Theory]
    [InlineData("notes.txt","Synthetic plain SSD note")]
    [InlineData("notes.md","# Synthetic markdown SSD")]
    [InlineData("notes.html","<script>FixtureDisallowedScript</script><p>Synthetic HTML SSD</p>")]
    public async Task GenericDocumentsRemainUnknownAndReferencesDoNotBecomeCases(string name,string text)
    {
        var batch=await Stage(name,text);
        var source=Assert.Single(batch.Conversations);
        var message=Assert.Single(source.Messages);
        Assert.Null(message.SourceRole);
        Assert.Null(message.SourceAtUtc);
        Assert.Contains("Synthetic",message.Text);
        Assert.DoesNotContain("FixtureDisallowedScript",message.Text);
        await importer.CommitAsync(Plan(batch,new ImportAssociation(source.SourceId,1,1,ReferenceOnly:true)));
        await database.DiscardImportAsync(batch.Id);
        Assert.Single(await database.SearchImportReferencesAsync("synthetic"));
        Assert.Equal(0,(await database.AnalyzeAsync(new())).Cases.Count);
    }

    [Fact]
    public async Task ExtractsTextFromSyntheticPdf()
    {
        using var memory=new MemoryStream();
        void Line(string text)=>memory.Write(Encoding.ASCII.GetBytes(text+"\n"));
        Line("%PDF-1.4");
        var commands="BT /F1 14 Tf 50 110 Td (Synthetic PDF SSD) Tj ET\n";
        string[] objects=["<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {commands.Length} >>\nstream\n{commands}endstream","<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"];
        var offsets=new List<long>();
        foreach(var value in objects)
        {
            offsets.Add(memory.Position);
            Line($"{offsets.Count} 0 obj\n{value}\nendobj");
        }
        var xref=memory.Position;
        Line("xref\n0 6\n0000000000 65535 f ");
        foreach(var offset in offsets)Line($"{offset:D10} 00000 n ");
        Line($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        var batch=await Stage("synthetic.pdf",memory.ToArray());
        var message=Assert.Single(Assert.Single(batch.Conversations).Messages);
        Assert.Contains("Synthetic PDF SSD",message.Text);
        Assert.Null(message.SourceAtUtc);
    }

    [Fact]
    public async Task RejectsUnsafeMalformedOrOverexpandedArchivesAndCancellationKeepsStagingEmpty()
    {
        var selected=Encoding.UTF8.GetBytes(Chat());
        await Assert.ThrowsAsync<InvalidDataException>(()=>Stage("unsafe.zip",Zip(("../conversations.json",selected))));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Stage("duplicate.zip",Zip(("conversations.json",selected),("Conversations.json",selected))));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Stage("large.zip",Zip(("conversations.json",selected),("fixture.tmp",new byte[2*1024*1024]))));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Stage("empty.zip",[1,2,3]));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Stage("unknown.json","{}"));
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Stage("conversation.json",Chat(),cancel.Token));
        Assert.Empty(await database.ListImportsAsync());
    }

    [Fact]
    public async Task FailedMultiCaseCommitRollsBackAndReviewedReportCanBecomeDocumentedKnowledge()
    {
        var batch=await Stage("conversation.json",Chat());
        var id=Assert.Single(batch.Conversations).SourceId;
        await Assert.ThrowsAsync<ArgumentException>(()=>importer.CommitAsync(Plan(batch,new ImportAssociation(id,1,1),
            new ImportAssociation(id,2,5))));
        Assert.Equal(0,(await database.AnalyzeAsync(new())).Cases.Count);
        var receipt=new DateTimeOffset(2025,2,10,0,0,0,TimeSpan.Zero);
        var report=await importer.CommitAsync(Plan(batch,new ImportAssociation(id,1,2,ConfirmedReceiptUtc:receipt,ReportedEvidenceIndex:1)));
        var item=(await database.GetAsync(Assert.Single(report.Destinations).Id))!;
        var note=Assert.Single(item.Memory);
        Assert.Equal(MemoryEvidence.TechnicianReported,note.Evidence);
        Assert.Equal(item.Messages[0].Id,Assert.Single(note.SourceMessageIds));
        Assert.Equal(1,(await database.AnalyzeAsync(new(From:DateOnly.FromDateTime(receipt.UtcDateTime),
            Through:DateOnly.FromDateTime(receipt.UtcDateTime)))).Cases.Count);
        Assert.Equal(0,(await database.AnalyzeAsync(new(From:DateOnly.FromDateTime(DateTime.UtcNow)))).Cases.Count);
        var precedent=Assert.Single(await database.RetrieveAsync(new(null,"E826",[],new())));
        Assert.Equal(KnowledgeStrength.Documented,precedent.Strength);
        Assert.Contains("E826",precedent.TechnicalExcerpt);
        Assert.Equal(RepairOutcome.Unknown,item.Outcome);
    }

    [Fact]
    public async Task ImportAnalysisRequiresReviewAndValidatesOnlySentIndices()
    {
        var batch=await Stage("conversation.json",Chat(user:"Synthetic SSD password=sample-private"));
        var config=new AiConfiguration(new SyntheticConfig());
        await config.SaveCredentialAsync("OpenAI","synthetic");
        await config.SaveAsync(new(){Provider="OpenAI",EnableOpenAiApi=true,Model="synthetic",AutomaticMemory=false,
            ExternalConsent=true,ModelSupportsStructuredOutputs=true});
        var provider=new SyntheticProvider();
        var service=new ImportAnalysisService(database,config,[provider]);
        var review=await service.PrepareAsync(batch.Id,batch.Conversations[0].SourceId,1,2,default);
        Assert.DoesNotContain("sample-private",review.Evidence);
        await Assert.ThrowsAsync<ProviderException>(()=>service.AnalyzeApprovedAsync(review,review.Evidence,false));
        Assert.Equal(0,provider.Calls);
        var result=await service.AnalyzeApprovedAsync(review,review.Evidence,true);
        Assert.Equal(1,Assert.Single(result).Start);
        Assert.Equal(1,provider.Calls);
        Assert.Empty((await database.AnalyzeAsync(new())).Cases.Items);
        Assert.Throws<ProviderException>(()=>ImportAnalysisService.Parse(
            """{"items":[{"kind":"outcome_report","summary":"Synthetic","start":1,"end":2,"sources":[2]}]}""",new HashSet<int>{1}));
    }

    [Fact]
    public async Task V4MigrationKeepsCaseKnowledgeAndIntelligenceRecords()
    {
        var item=await database.SaveAsync(new(){Title="Synthetic retained",ConfirmedFindings="Synthetic known observation"});
        var thread=await database.StartIntelligenceAsync();
        await database.AppendIntelligenceAsync(new(Guid.NewGuid(),thread.Id,DateTimeOffset.UtcNow,ChatRole.Technician,"Synthetic thread",[]));
        using(var connection=new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")};Pooling=False"))
        {
            connection.Open();
            using var command=connection.CreateCommand();
            command.CommandText="DROP TABLE ImportAnalysisRuns; DROP TABLE ImportReferences; DROP TABLE ImportLinks; DROP TABLE ImportCommits; DROP TABLE ImportOriginals; DROP TABLE ImportBatches; DELETE FROM SchemaMigrations WHERE Version=5; PRAGMA user_version=4;";
            command.ExecuteNonQuery();
        }
        await database.InitializeAsync();
        Assert.Equal(item.Id,(await database.GetKnowledgeAsync(item.Id))!.CaseId);
        Assert.Single(await database.ReadIntelligenceAsync(thread.Id));
        Assert.Empty(await database.ListImportsAsync());
    }

    private sealed class SyntheticConfig:IProtectedConfigurationStore
    {
        private string? data;
        public Task<string?> ReadAsync(CancellationToken token=default)=>Task.FromResult(data);
        public Task WriteAsync(string content,CancellationToken token=default){data=content;return Task.CompletedTask;}
    }
    private sealed class SyntheticProvider:IAiProvider
    {
        public int Calls {get;private set;}
        public string Id=>"OpenAI";
        public ProviderCapabilities Capabilities(AiSettings settings)=>new(false,true,false,false,false);
        public Task<string> TestConnectionAsync(AiSettings settings,string credential,CancellationToken token=default)=>Task.FromResult("synthetic");
        public async IAsyncEnumerable<ProviderEvent> StreamAsync(ProviderRequest request,string credential,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token=default)
        {
            Calls++;
            Assert.NotNull(request.JsonSchema);
            Assert.All(request.Input,item=>Assert.Empty(item.Images));
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return new("""{"items":[{"kind":"test_report","summary":"Synthetic proposal","start":1,"end":1,"sources":[1]}]}""");
            yield return new(Terminal:true,Complete:true,Usage:new(12,6,0));
        }
    }
}
