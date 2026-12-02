using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using TechForge.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace TechForge.Infrastructure;

/// <summary>Desktop adapter for explicitly selected streams. No files are extracted to the filesystem.</summary>
public sealed partial class ConversationImportParser
{
    internal const int FileLimit=48*1024*1024, EntryLimit=24*1024*1024, ExpandedLimit=160*1024*1024, EntryCount=4000;
    private const int MessageLimit=100000, ConversationLimit=5000;
    private static readonly UTF8Encoding StrictUtf8=new(false,true);

    public async Task<ImportBatch> StageAsync(string selectedName,Stream source,IConversationImportStore store,
        IProgress<int>? progress=null,CancellationToken token=default)
    {
        var name=Path.GetFileName(selectedName);
        if(string.IsNullOrWhiteSpace(name)||name.Length>240)throw new ArgumentException("Nome sorgente non valido.");
        var bytes=await ReadBounded(source,FileLimit,token);
        progress?.Report(20);
        var extension=Path.GetExtension(name).ToLowerInvariant();
        var parsed=await Task.Run(()=>Parse(name,extension,bytes,progress,token),token);
        var batch=new ImportBatch(Guid.NewGuid(),name,extension,Hash(bytes),DateTimeOffset.UtcNow,parsed.Conversations);
        await store.StoreImportAsync(batch,parsed.Original,parsed.Assets,token);
        progress?.Report(100);
        return batch;
    }

    private sealed record Parsed(ImportConversation[] Conversations,byte[]? Original,IReadOnlyDictionary<string,byte[]> Assets);

    private static Parsed Parse(string name,string extension,byte[] bytes,IProgress<int>? progress,CancellationToken token)
    {
        if(extension==".zip")return ParseZip(bytes,progress,token);
        if(extension==".json")return new(ParseJson(bytes,token).ToArray(),null,new Dictionary<string,byte[]>());
        if(bytes.Length>EntryLimit)throw new InvalidDataException("Documento oltre il limite di 24 MiB.");
        var texts=extension switch
        {
            ".md" or ".txt" => [Decode(bytes)],
            ".htm" or ".html" => [HtmlText(Decode(bytes))],
            ".pdf" => PdfPages(bytes,token),
            _=>throw new NotSupportedException("Formato non supportato.")
        };
        var parts=texts.SelectMany(text=>Chunk(text.Replace("\r\n","\n"),token)).ToArray();
        if(parts.Length==0)throw new InvalidDataException("Nessun testo leggibile. I PDF scansiti richiedono OCR.");
        var messages=parts.Select((text,i)=>new ImportMessage($"section-{i+1}",null,null,null,text,[])).ToArray();
        return new([new("document:"+HashText(string.Join('\n',parts)),name,null,messages,Notice:"Documento senza autori o orari verificabili.")],
            bytes,new Dictionary<string,byte[]>());
    }

    private static Parsed ParseZip(byte[] bytes,IProgress<int>? progress,CancellationToken token)
    {
        using var buffer=new MemoryStream(bytes,false);
        using var zip=new ZipArchive(buffer,ZipArchiveMode.Read);
        if(zip.Entries.Count is <1 or >EntryCount)throw new InvalidDataException("Numero di voci ZIP non valido.");
        var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total=0;
        foreach(var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name=entry.FullName.TrimEnd('/');
            if(!SafeEntry(name)||(entry.ExternalAttributes>>16&0xF000)==0xA000 || entry.Length>EntryLimit ||
                entry.Length>1024*1024 && (entry.CompressedLength==0 || entry.Length/entry.CompressedLength>500) ||
                !entries.TryAdd(name,entry))throw new InvalidDataException("Voce ZIP non sicura, duplicata o oltre i limiti.");
            total+=entry.Length;
            if(total>ExpandedLimit)throw new InvalidDataException("Dimensione ZIP espansa oltre il limite.");
        }

        var conversationEntries=entries.Where(x=>ConversationFile().IsMatch(Path.GetFileName(x.Key)))
            .OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray();
        var conversations=new List<ImportConversation>();
        var loadedAssets=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[]? original=null;
        if(conversationEntries.Length==0)
        {
            var html=entries.SingleOrDefault(x=>Path.GetFileName(x.Key).Equals("chat.html",StringComparison.OrdinalIgnoreCase));
            if(html.Value is null)throw new InvalidDataException("Conversazioni JSON o chat.html non trovati nel ZIP.");
            var document=Parse("chat.html",".html",ReadEntry(html.Value,token),null,token);
            return document;
        }
        foreach(var (path,entry) in conversationEntries)
        {
            token.ThrowIfCancellationRequested();
            conversations.AddRange(ParseJson(ReadEntry(entry,token),token));
            if(conversations.Count>ConversationLimit)throw new InvalidDataException("Troppe conversazioni.");
            progress?.Report(20+60*conversations.Count/(conversations.Count+conversationEntries.Length));
        }
        if(conversations.Select(x=>x.SourceId).Distinct(StringComparer.Ordinal).Count()!=conversations.Count)
            throw new InvalidDataException("Identificatori conversazione duplicati.");
        long assetBytes=0;
        for(var i=0;i<conversations.Count;i++)
        {
            var conv=conversations[i];
            conversations[i]=conv with { Messages=conv.Messages.Select(m=>m with
            {
                Assets=m.Assets.Select(asset=>
                {
                    var requested=asset.ArchivePath??ResolveImagePointer(asset.SourcePointer,entries.Keys);
                    if(requested is null||!entries.TryGetValue(requested,out var found)||
                        !IsImage(requested))return asset with{ArchivePath=null};
                    if(!loadedAssets.ContainsKey(requested))
                    {
                        assetBytes+=found.Length;
                        if(assetBytes>FileLimit)throw new InvalidDataException("Allegati referenziati oltre il limite di staging.");
                        loadedAssets.Add(requested,ReadEntry(found,token));
                    }
                    return asset with{ ArchivePath=requested,Name=Path.GetFileName(requested) };
                }).ToArray()
            }).ToArray() };
        }
        return new(conversations.ToArray(),original,loadedAssets);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry,CancellationToken token)
    {
        using var stream=entry.Open();
        var bytes=ReadBounded(stream,checked((int)entry.Length),token).GetAwaiter().GetResult();
        if(bytes.LongLength!=entry.Length)throw new InvalidDataException("Dimensione della voce ZIP diversa da quella dichiarata.");
        return bytes;
    }

    private static bool SafeEntry(string name)=>name.Length is >0 and <=512&&!name.Contains('\\')&&
        name.Split('/').All(part=>part.Length>0&&part is not "." and not ".."&&
            !part.Any(c=>c==':'||char.IsControl(c))&&!part.EndsWith('.')&&!part.EndsWith(' '));

    private static bool IsImage(string name)=>Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";
    private static string? ResolveImagePointer(string? pointer,IEnumerable<string> entries)
    {
        const string prefix="file-service://";
        if(pointer is null||!pointer.StartsWith(prefix,StringComparison.Ordinal))return null;
        var id=pointer[prefix.Length..];
        if(id.Length is <6 or >100 || !id.StartsWith("file-",StringComparison.Ordinal) ||
            id.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'))return null;
        var matches=entries.Where(IsImage).Where(path=>
        {
            var name=Path.GetFileNameWithoutExtension(path);
            return name==id||name.StartsWith(id+"_",StringComparison.Ordinal)||name.StartsWith(id+"-",StringComparison.Ordinal);
        }).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    private static async Task<byte[]> ReadBounded(Stream stream,int max,CancellationToken token)
    {
        using var output=new MemoryStream();
        var buffer=new byte[65536];
        while(true)
        {
            var read=await stream.ReadAsync(buffer,token).ConfigureAwait(false);
            if(read==0)break;
            if(output.Length+read>max)throw new InvalidDataException("Limite di lettura superato.");
            output.Write(buffer,0,read);
        }
        return output.ToArray();
    }
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    internal static string HashText(string text)=>Hash(Encoding.UTF8.GetBytes(text.Replace("\r\n","\n").Normalize().Trim()));
    private static string Decode(byte[] bytes)=>StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
    private static IEnumerable<string> Chunk(string text,CancellationToken token)
    {
        for(var i=0;i<text.Length;)
        {
            token.ThrowIfCancellationRequested();
            var length=Math.Min(8000,text.Length-i);
            if(length<text.Length-i && char.IsHighSurrogate(text[i+length-1]))length--;
            var part=text.Substring(i,length);
            if(!string.IsNullOrWhiteSpace(part))yield return part;
            i+=length;
        }
    }

    private static string[] PdfPages(byte[] bytes,CancellationToken token)
    {
        using var document=PdfDocument.Open(bytes);
        if(document.NumberOfPages>250)throw new InvalidDataException("PDF oltre 250 pagine.");
        var pages=new List<string>();
        var total=0;
        foreach(var page in document.GetPages())
        {
            token.ThrowIfCancellationRequested();
            var text=ContentOrderTextExtractor.GetText(page);
            total+=text.Length;
            if(total>2_000_000)throw new InvalidDataException("Testo PDF oltre il limite.");
            pages.Add(text);
        }
        return pages.ToArray();
    }

    private static string HtmlText(string html)
    {
        var noCode=ActiveHtml().Replace(html,"");
        return WebUtility.HtmlDecode(HtmlTag().Replace(noCode,"\n"));
    }

    [GeneratedRegex(@"^(?:conversations(?:[-_]\d+)?)\.json$",RegexOptions.IgnoreCase,matchTimeoutMilliseconds:150)]
    private static partial Regex ConversationFile();
    [GeneratedRegex(@"<!--.*?(?:-->|\z)|<(script|style|iframe|object|template|head|svg)\b[^>]*>.*?(?:</\1\s*>|\z)",RegexOptions.IgnoreCase|RegexOptions.Singleline,matchTimeoutMilliseconds:500)]
    private static partial Regex ActiveHtml();
    [GeneratedRegex(@"<[^>]{0,2048}>",RegexOptions.None,matchTimeoutMilliseconds:500)]
    private static partial Regex HtmlTag();
}
