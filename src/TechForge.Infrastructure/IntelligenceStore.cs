using System.Text.Json;
using Microsoft.Data.Sqlite;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class SqliteRepairRepository
{
    private static void MigrateIntelligence(SqliteConnection db,SqliteTransaction tx)
    {
        Execute(db,tx,"""
            CREATE TABLE IntelligenceThreads(Id TEXT PRIMARY KEY, CreatedAtUtc TEXT NOT NULL);
            CREATE TABLE IntelligenceMessages(Id TEXT PRIMARY KEY,
                ThreadId TEXT NOT NULL REFERENCES IntelligenceThreads(Id), Payload TEXT NOT NULL CHECK(json_valid(Payload)));
            CREATE INDEX IX_IntelligenceMessages_Thread ON IntelligenceMessages(ThreadId);
            INSERT INTO SchemaMigrations VALUES(4,$now);
            PRAGMA user_version=4;
            """,("$now",DateTimeOffset.UtcNow.ToString("O")));
    }
    public Task<IntelligenceThread> StartIntelligenceAsync(CancellationToken token=default)=>Work(db=>
    {
        var thread=new IntelligenceThread(Guid.NewGuid(),DateTimeOffset.UtcNow);
        Execute(db,null,"INSERT INTO IntelligenceThreads VALUES($id,$created)",("$id",thread.Id.ToString()),("$created",thread.CreatedAtUtc.ToString("O")));
        return thread;
    },token);
    public Task<IReadOnlyList<IntelligenceThread>> ListIntelligenceAsync(CancellationToken token=default)=>Work<IReadOnlyList<IntelligenceThread>>(db=>
    {
        using var command=Command(db,null,"SELECT Id,CreatedAtUtc FROM IntelligenceThreads ORDER BY CreatedAtUtc DESC,Id LIMIT 100");
        using var reader=command.ExecuteReader();
        var result=new List<IntelligenceThread>();
        while(reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)),DateTimeOffset.Parse(reader.GetString(1),System.Globalization.CultureInfo.InvariantCulture)));
        return result;
    },token);
    public Task<IReadOnlyList<IntelligenceMessage>> ReadIntelligenceAsync(Guid threadId,CancellationToken token=default)=>Work<IReadOnlyList<IntelligenceMessage>>(db=>
    {
        using var command=Command(db,null,"SELECT Payload FROM IntelligenceMessages WHERE ThreadId=$id ORDER BY rowid DESC LIMIT 200",("$id",threadId.ToString()));
        using var reader=command.ExecuteReader();
        var messages=new List<IntelligenceMessage>();
        while(reader.Read())
        {
            token.ThrowIfCancellationRequested();
            messages.Add(JsonSerializer.Deserialize<IntelligenceMessage>(reader.GetString(0))!);
        }
        messages.Reverse();
        return messages;
    },token);
    public Task AppendIntelligenceAsync(IntelligenceMessage message,CancellationToken token=default)=>Work(db=>
    {
        if(message.Id==Guid.Empty||message.ThreadId==Guid.Empty||message.CreatedAtUtc.Offset!=TimeSpan.Zero||
            message.Text.Length>200000||message.Sources.Count>100)throw new ArgumentException("Messaggio Intelligence non valido.");
        Execute(db,null,"INSERT INTO IntelligenceMessages VALUES($id,$thread,$payload)",("$id",message.Id.ToString()),
            ("$thread",message.ThreadId.ToString()),("$payload",JsonSerializer.Serialize(message)));
        return true;
    },token);
}
