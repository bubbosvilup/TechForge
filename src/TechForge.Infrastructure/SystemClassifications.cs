using TechForge.Core;
namespace TechForge.Infrastructure;

internal static class SystemClassifications
{
    // Stable string keys are database identifiers, not enum ordinals. User-defined rows can be added later.
    public static IReadOnlyList<Classification> All { get; } = Build();
    private static List<Classification> Build()
    {
        var result = new List<Classification>();
        Add("hardware", "Hardware", [("power-supply","Alimentatore"),("motherboard","Scheda madre"),("cpu","CPU"),("gpu","GPU"),("ram","RAM"),("storage","Archiviazione"),("cooling","Raffreddamento"),("display","Schermo"),("battery","Batteria"),("connectivity","Connettività"),("peripherals","Periferiche")]);
        Add("software", "Software", [("os","Sistema operativo"),("drivers","Driver"),("updates","Aggiornamenti"),("applications","Applicazioni"),("malware","Malware"),("authentication","Autenticazione"),("filesystem","Filesystem")]);
        Add("firmware", "Firmware", [("bios","BIOS / UEFI"),("apple","Firmware Apple"),("peripheral","Firmware periferiche")]);
        Add("network", "Rete", [("wifi","Wi-Fi"),("ethernet","Ethernet"),("ip","Configurazione IP"),("router","Router"),("internet","Connettività Internet")]);
        Add("other", "Altro", [("maintenance","Manutenzione"),("upgrade","Aggiornamento hardware"),("recovery","Recupero dati"),("configuration","Configurazione"),("unknown","Sconosciuto")]);
        return result;
        void Add(string prefix, string group, (string Key, string Label)[] values)
        { foreach (var (key, label) in values) result.Add(new Classification { Id = $"{prefix}.{key}", Group = group, Label = label }); }
    }
}
