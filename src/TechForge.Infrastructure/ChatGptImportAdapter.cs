using System.Text.Json;
using TechForge.Core;

namespace TechForge.Infrastructure;

public sealed partial class ConversationImportParser
{
    private static List<ImportConversation> ParseJson(byte[] bytes,CancellationToken token)
    {
        using var doc=JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith(new byte[]{239,187,191})?3:0),
            new JsonDocumentOptions{MaxDepth=48});
        var root=doc.RootElement;
        if(root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("conversations",out var contained))root=contained;
        var entries=root.ValueKind switch
        {
            JsonValueKind.Array=>root.EnumerateArray().ToArray(),
            JsonValueKind.Object=>[root],
            _=>throw new InvalidDataException("Struttura JSON non supportata.")
        };
        if(entries.Length is <1 or >ConversationLimit)throw new InvalidDataException("Numero di conversazioni non valido.");
        var result=new List<ImportConversation>(entries.Length);
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var id=String(entry,"conversation_id")??String(entry,"id");
            if(id is null||id.Length>256||!ids.Add(id)||entry.ValueKind!=JsonValueKind.Object||
                !entry.TryGetProperty("mapping",out var mapping)||mapping.ValueKind!=JsonValueKind.Object)
                throw new InvalidDataException("Struttura conversazione ChatGPT sconosciuta o identificatore mancante/duplicato.");
            var title=String(entry,"title")??"Conversazione senza titolo";
            var date=Timestamp(entry,"create_time");
            try
            {
                result.Add(ParseBranch(entry,mapping,id,title,date,token));
            }
            catch(InvalidDataException ex){result.Add(new(id,title,date,[],Notice:ex.Message));}
        }
        if(result.All(x=>x.MessageCount==0))
            throw new InvalidDataException("Nessuna conversazione utilizzabile. "+result[0].Notice);
        if(result.Sum(x=>(long)x.MessageCount)>MessageLimit)throw new InvalidDataException("Troppe sezioni o messaggi.");
        return result;
    }

    private static ImportConversation ParseBranch(JsonElement conversation,JsonElement mapping,string id,string title,
        DateTimeOffset? date,CancellationToken token)
    {
        var nodes=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var prop in mapping.EnumerateObject())
        {
            token.ThrowIfCancellationRequested();
            if(prop.Name.Length>256||prop.Value.ValueKind!=JsonValueKind.Object||!nodes.TryAdd(prop.Name,prop.Value)||
                nodes.Count>MessageLimit)throw new InvalidDataException("Mappa conversazione non valida.");
        }
        var active=String(conversation,"current_node");
        if(active is null)
        {
            var parents=nodes.Values.Select(x=>String(x,"parent")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var leaves=nodes.Keys.Where(x=>!parents.Contains(x)).Take(2).ToArray();
            if(leaves.Length!=1)throw new InvalidDataException("Ramo attivo non indicato e più percorsi possibili.");
            active=leaves[0];
        }
        var traversed=new HashSet<string>(StringComparer.Ordinal);
        var messages=new List<ImportMessage>();
        var missing=0;
        var seenIds=new HashSet<string>(StringComparer.Ordinal);
        while(active is not null)
        {
            token.ThrowIfCancellationRequested();
            if(!nodes.TryGetValue(active,out var node)||!traversed.Add(active))
                throw new InvalidDataException("Percorso attivo incompleto o ciclico.");
            var parent=String(node,"parent");
            if(node.TryGetProperty("message",out var message)&&message.ValueKind==JsonValueKind.Object)
            {
                var messageId=String(message,"id")??active;
                if(messageId.Length>256||!seenIds.Add(messageId))throw new InvalidDataException("Identificatore messaggio non valido.");
                var role=message.TryGetProperty("author",out var author)?String(author,"role"):null;
                var textParts=new List<string>();
                var assets=new List<ImportAsset>();
                if(message.TryGetProperty("content",out var content)&&content.ValueKind==JsonValueKind.Object&&
                    content.TryGetProperty("parts",out var parts)&&parts.ValueKind==JsonValueKind.Array)
                {
                    foreach(var part in parts.EnumerateArray())
                    {
                        if(part.ValueKind==JsonValueKind.String)textParts.Add(part.GetString()!);
                        else if(part.ValueKind==JsonValueKind.Object&&assets.Count<20)
                        {
                            var path=String(part,"filename")??String(part,"file_name")??String(part,"path");
                            var pointer=String(part,"asset_pointer");
                            if(path is not null||pointer is not null)
                                assets.Add(new(Path.GetFileName(path??"Immagine sorgente"),path is not null&&SafeEntry(path)&&IsImage(path)?path:null,pointer));
                            else missing++;
                        }
                        else missing++;
                    }
                }
                else missing++;
                var text=string.Join('\n',textParts);
                if(text.Length>100000)throw new InvalidDataException("Messaggio sorgente oltre 100.000 caratteri.");
                if(string.IsNullOrWhiteSpace(text)&&assets.Count==0)
                {
                    if(textParts.Count==0)messages.Add(new(messageId,parent,role,Timestamp(message,"create_time"),"[Contenuto sorgente non disponibile]",[],active));
                }
                else messages.Add(new(messageId,parent,role,Timestamp(message,"create_time"),
                    text.Length==0?"[Allegati della conversazione]":text,assets.ToArray(),active));
            }
            active=parent;
        }
        messages.Reverse();
        return new(id,title,date,messages.ToArray(),nodes.Count-traversed.Count,
            missing==0?null:"Alcune parti del ramo non sono supportate.");
    }

    private static string? String(JsonElement item,string key)=>
        item.ValueKind==JsonValueKind.Object&&item.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;

    private static DateTimeOffset? Timestamp(JsonElement item,string key)
    {
        if(item.ValueKind!=JsonValueKind.Object||!item.TryGetProperty(key,out var value))return null;
        if(value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out var number)&&double.IsFinite(number))
        {
            try { return DateTimeOffset.UnixEpoch.AddSeconds(number); }
            catch(ArgumentOutOfRangeException) { return null; }
        }
        if(value.ValueKind==JsonValueKind.String&&value.GetString() is { } raw &&
            (raw.EndsWith('Z')||raw.Length>6&&(raw[^6]=='+'||raw[^6]=='-'))&&
            DateTimeOffset.TryParse(raw,System.Globalization.CultureInfo.InvariantCulture,out var parsed))
            return parsed.ToUniversalTime();
        return null;
    }
}
