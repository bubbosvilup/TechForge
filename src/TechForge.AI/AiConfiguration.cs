using System.Text.Json;
using TechForge.Core;
namespace TechForge.AI;
public sealed class AiConfiguration(IProtectedConfigurationStore store) : IAiConfiguration
{
    private readonly SemaphoreSlim gate=new(1,1);
    private sealed class Envelope
    {
        public AiSettings Settings { get; set; }=new();
        public Dictionary<string,string> Credentials { get; set; }=[];
    }
    private async Task<Envelope> Read(CancellationToken token)=>JsonSerializer.Deserialize<Envelope>(await store.ReadAsync(token).ConfigureAwait(false)??"{}")??new();
    public async Task<AiSettings> LoadAsync(CancellationToken token=default)
    {await gate.WaitAsync(token);try{return (await Read(token)).Settings;}finally{gate.Release();}}
    public async Task SaveAsync(AiSettings settings,CancellationToken token=default)
    {settings.Validate();await gate.WaitAsync(token);try{var e=await Read(token);e.Settings=settings;await store.WriteAsync(JsonSerializer.Serialize(e),token);}finally{gate.Release();}}
    public async Task<string?> GetCredentialAsync(string provider,CancellationToken token=default)
    {await gate.WaitAsync(token);try{return (await Read(token)).Credentials.GetValueOrDefault(provider);}finally{gate.Release();}}
    public async Task SaveCredentialAsync(string provider,string credential,CancellationToken token=default)
    {
        if(provider is not "OpenAI" and not "OpenRouter")throw new ArgumentException("Provider non supportato.");
        await gate.WaitAsync(token);try{var e=await Read(token);if(string.IsNullOrWhiteSpace(credential))e.Credentials.Remove(provider);else e.Credentials[provider]=credential.Trim();await store.WriteAsync(JsonSerializer.Serialize(e),token);}finally{gate.Release();}
    }
}
