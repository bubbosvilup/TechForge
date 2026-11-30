using Microsoft.Data.Sqlite;
using TechForge.Core;
using TechForge.Infrastructure;
using Xunit;

namespace TechForge.Core.Tests;

public sealed class ConversationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "TechForge.Tests", Guid.NewGuid().ToString("N"));
    private SqliteRepairRepository Repository => new(new LocalDataOptions { DirectoryPath = root });
    [Fact] public async Task MinimalCasesCanConverseWithoutAnyStructuredRecords()
    {
        var repository = Repository; await repository.InitializeAsync();
        var first = await repository.SaveAsync(new RepairCase { Title = "Portatile" });
        var second = await repository.SaveAsync(new RepairCase { Title = "Desktop" });
        first.AddTechnicianMessage("Si spegne dopo il logo.");
        second.AddTechnicianMessage("Nessun segnale video.");
        await repository.SaveAsync(first); await repository.SaveAsync(second);
        var restarted = Repository;
        var a = (await restarted.GetAsync(first.Id))!; var b = (await restarted.GetAsync(second.Id))!;
        Assert.Equal("Si spegne dopo il logo.", Assert.Single(a.Messages).Content);
        Assert.Equal("Nessun segnale video.", Assert.Single(b.Messages).Content);
        Assert.Empty(a.Tests); Assert.Empty(a.Hardware); Assert.Empty(a.Classifications);
        Assert.Equal("", a.Manufacturer); Assert.Equal(RepairOutcome.Unknown, a.Outcome);
    }
    [Fact] public async Task CodeAndDiagnosticOutputsRemainTechnicianContentAfterRestart()
    {
        var repository = Repository; await repository.InitializeAsync();
        var item = await repository.SaveAsync(new RepairCase { Title = "Output" });
        item.AddTechnicianMessage("Get-Disk\n# solo testo", contentType: MessageContentType.Command);
        item.AddTechnicianMessage("Disco non rilevato", contentType: MessageContentType.DiagnosticResult);
        item.AddTechnicianMessage("Da ricontrollare", MessageKind.TechnicalNote);
        await repository.SaveAsync(item);
        var loaded = (await Repository.GetAsync(item.Id))!;
        Assert.Equal(new[]{MessageContentType.Command,MessageContentType.DiagnosticResult,MessageContentType.Text}, loaded.Messages.Select(m=>m.ContentType));
        Assert.All(loaded.Messages,m=>Assert.Equal(ChatRole.Technician,m.Role));
        Assert.All(loaded.Messages,m=>Assert.Equal(EvidenceKind.UnverifiedObservation,m.Evidence));
        Assert.Empty(loaded.Tests); Assert.Equal(RepairOutcome.Unknown,loaded.Outcome);
        loaded.ChangeStatus(RepairStatus.Completed); loaded = await repository.SaveAsync(loaded);
        Assert.Equal(RepairOutcome.Unknown,loaded.Outcome);
        loaded.ChangeStatus(RepairStatus.Archived); loaded = await repository.SaveAsync(loaded);
        Assert.Throws<InvalidOperationException>(()=>loaded.AddTechnicianMessage("Not while archived"));
        loaded.Reopen(); loaded = await repository.SaveAsync(loaded);
        Assert.Equal(3,(await Repository.GetAsync(loaded.Id))!.Messages.Count);
    }
    [Fact] public async Task LegacyMessageJsonLoadsWithoutContentMetadataOrSchemaRecreation()
    {
        var repository = Repository; await repository.InitializeAsync();
        var item = await repository.SaveAsync(new RepairCase { Title = "Legacy" });
        item.AddTechnicianMessage("Legacy note",MessageKind.TechnicalNote);
        item = await repository.SaveAsync(item);
        using(var db = new SqliteConnection($"Data Source={Path.Combine(root,"techforge.db")}"))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE Records SET Payload=json_remove(Payload,'$.ContentType') WHERE Kind='Message'"; command.ExecuteNonQuery();
            command.CommandText = "PRAGMA user_version"; Assert.Equal(2L,command.ExecuteScalar());
        }
        await Repository.InitializeAsync();
        var loaded = (await Repository.GetAsync(item.Id))!;
        Assert.Equal(item.Reference,loaded.Reference); Assert.Equal(MessageContentType.Text,Assert.Single(loaded.Messages).ContentType);
        loaded.Title = "Legacy retained"; await repository.SaveAsync(loaded);
        Assert.Equal("Legacy note",Assert.Single((await Repository.GetAsync(item.Id))!.Messages).Content);
    }
    [Fact] public async Task OriginalMessagesCannotBeSilentlyRewritten()
    {
        var repository = Repository; await repository.InitializeAsync(); var item = await repository.SaveAsync(new RepairCase());
        item.AddTechnicianMessage("Original observation"); item = await repository.SaveAsync(item);
        var original = item.Messages[0];
        item.Messages[0] = new ChatMessage { Id = original.Id, RepairCaseId = item.Id, CreatedAtUtc = original.CreatedAtUtc, Sequence = original.Sequence, Content = "Overwritten finding" };
        await Assert.ThrowsAsync<ArgumentException>(()=>repository.SaveAsync(item));
        Assert.Equal("Original observation",Assert.Single((await Repository.GetAsync(item.Id))!.Messages).Content);
    }
    [Fact] public void CodeFencesArePresentedAsDataAndUnclosedBlocksRemainVisible()
    {
        var segments = ConversationContent.Parse("Eseguito manualmente:\n```powershell\nGet-Disk\n```\nNessun disco",MessageContentType.Text);
        Assert.Equal(3,segments.Count); Assert.False(segments[0].IsCode); Assert.True(segments[1].IsCode); Assert.Equal("Get-Disk",segments[1].Text);
        Assert.Equal("Nessun disco",segments[2].Text);
        var unclosed = ConversationContent.Parse("```\nRemove-Item example",MessageContentType.ImportedContent);
        Assert.True(Assert.Single(unclosed).IsCode); Assert.Contains("Remove-Item",unclosed[0].Text);
        Assert.Equal("a\n\nb",Assert.Single(ConversationContent.Parse("a\n\nb",MessageContentType.Command)).Text);
        Assert.Equal("\n  Get-Disk",Assert.Single(ConversationContent.Parse("```powershell\n\n  Get-Disk\n```",MessageContentType.Text)).Text);
    }
    [Fact] public void BlankMessagesAndAssistantImpersonationAreRejected()
    {
        var item = new RepairCase();
        Assert.Throws<ArgumentException>(()=>item.AddTechnicianMessage("  "));
        Assert.Throws<ArgumentException>(()=>item.AddTechnicianMessage("Fake reply",MessageKind.AssistantMessage));
        Assert.Throws<ArgumentException>(()=>item.AddTechnicianMessage("execute",contentType:MessageContentType.ToolRequest));
        Assert.Empty(item.Messages);
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); if(Directory.Exists(root))Directory.Delete(root,true); }
}
