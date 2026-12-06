using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
namespace TechForge.Mobile;

public sealed class HubNetworkOptions
{
    public string BindAddress { get; set; }="127.0.0.1";
    public int Port { get; set; }=8787;
    public int RepairSessionMinutes { get; set; }=240;
    public bool EnableLan { get; set; }
    public bool EnableLoopbackHttps { get; set; }
    public string HostName { get; set; }="127.0.0.1";
    public string CertificateThumbprint { get; set; }="";
    public bool CertificateInLocalMachine { get; set; }
    public IPAddress ValidateAddress()
    {
        if(Port is <1 or >65535||!IPAddress.TryParse(BindAddress,out var address))throw new ArgumentException("Indirizzo IP o porta (1-65535) non valido.");
        if(!EnableLan)
        {
            if(!address.Equals(IPAddress.Loopback)|| (EnableLoopbackHttps ? HostName is not ("localhost" or "127.0.0.1") : HostName!="127.0.0.1"))
                throw new ArgumentException("Modalità locale: IP 127.0.0.1; nome localhost o 127.0.0.1 per HTTPS, 127.0.0.1 per HTTP.");
        }
        else
        {
            if(EnableLoopbackHttps)throw new ArgumentException("Scegliere HTTPS locale oppure LAN, non entrambi.");
            if(!IsPrivateAddress(address)||!NetworkInterface.GetAllNetworkInterfaces().SelectMany(n=>n.GetIPProperties().UnicastAddresses).Any(a=>a.Address.Equals(address)))throw new ArgumentException("LAN: scegliere un indirizzo privato assegnato a questa macchina, non wildcard, pubblico o loopback.");
            if(Uri.CheckHostName(HostName)==UriHostNameType.Unknown||HostName.Contains(':')||HostName.Contains('/'))throw new ArgumentException("Nome HTTPS non valido; usare DNS o IPv4 senza schema, porta o percorso.");
        }
        return address;
    }
    public static bool IsPrivateAddress(IPAddress address)
    {
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();var bytes=address.GetAddressBytes();
        return bytes.Length==4&&(bytes[0]==10||bytes[0]==172&&bytes[1] is >=16 and <=31||bytes[0]==192&&bytes[1]==168)||bytes.Length==16&&(bytes[0]&0xfe)==0xfc;
    }
    public static void ValidateCertificate(X509Certificate2 certificate,string host,DateTimeOffset now)
    {
        if(!certificate.HasPrivateKey)throw new ArgumentException("Il certificato HTTPS non contiene una chiave privata accessibile.");
        if(certificate.NotBefore.ToUniversalTime()>now.UtcDateTime||certificate.NotAfter.ToUniversalTime()<=now.UtcDateTime)throw new ArgumentException("Certificato HTTPS scaduto o non ancora valido.");
        if(!certificate.MatchesHostname(host,allowWildcards:true,allowCommonName:false))throw new ArgumentException("Il SAN del certificato non corrisponde al nome DNS/indirizzo HTTPS.");
        using var chain=new X509Chain();chain.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1"));chain.ChainPolicy.RevocationMode=X509RevocationMode.Online;chain.ChainPolicy.UrlRetrievalTimeout=TimeSpan.FromSeconds(5);
        if(!chain.Build(certificate))throw new ArgumentException("Catena HTTPS non attendibile o revoca non verificabile su Hub. Configurare certificato e CA del laboratorio; non ignorare gli avvisi.");
    }
    public X509Certificate2 LoadCertificate()
    {
        if(string.IsNullOrWhiteSpace(CertificateThumbprint))throw new ArgumentException("HTTPS bloccato: configurare un certificato server attendibile con chiave privata e SAN appropriato.");
        using var store=new X509Store(StoreName.My,CertificateInLocalMachine?StoreLocation.LocalMachine:StoreLocation.CurrentUser);store.Open(OpenFlags.ReadOnly);
        var found=store.Certificates.Find(X509FindType.FindByThumbprint,CertificateThumbprint.Replace(" ",""),false);
        if(found.Count!=1)throw new ArgumentException("Certificato non trovato in Personal/My nello store selezionato.");
        var certificate=found[0];try{ValidateCertificate(certificate,HostName,DateTimeOffset.UtcNow);return certificate;}catch{certificate.Dispose();throw;}
    }
}
