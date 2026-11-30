using System.Security.Cryptography;
using System.Text;
using TechForge.Core;
namespace TechForge.Infrastructure;

public sealed class ProtectedConfigurationStore(LocalDataOptions options) : IProtectedConfigurationStore
{
    private readonly string path=Path.Combine(Path.GetFullPath(options.DirectoryPath),"Settings","ai-hub.dpapi");
    private static readonly byte[] Entropy=Encoding.UTF8.GetBytes("TechForge.Hub.AI.v1");
    public async Task<string?> ReadAsync(CancellationToken token=default)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Le credenziali Hub richiedono Windows DPAPI CurrentUser.");
        if(!File.Exists(path))return null;
        var protectedBytes=await File.ReadAllBytesAsync(path,token).ConfigureAwait(false);
        try { var plain=ProtectedData.Unprotect(protectedBytes,Entropy,DataProtectionScope.CurrentUser);try{return Encoding.UTF8.GetString(plain);}finally{CryptographicOperations.ZeroMemory(plain);} }
        catch(CryptographicException ex){throw new StorageException("Configurazione AI non decifrabile dall'utente Windows corrente. I casi restano disponibili; riconfigurare le credenziali su questo Hub.",ex);}
    }
    public async Task WriteAsync(string content,CancellationToken token=default)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Le credenziali Hub richiedono Windows DPAPI CurrentUser.");
        var bytes=Encoding.UTF8.GetBytes(content);byte[] encrypted;
        try{encrypted=ProtectedData.Protect(bytes,Entropy,DataProtectionScope.CurrentUser);}finally{CryptographicOperations.ZeroMemory(bytes);}
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{await File.WriteAllBytesAsync(temp,encrypted,token).ConfigureAwait(false);token.ThrowIfCancellationRequested();File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
