using System.Globalization;
using System.Windows.Data;

namespace TechForge.Workbench;

public sealed class CatalogLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string) switch
    {
        "SourceListed" => "Elencato dalla fonte", "PageVerified" => "Pagina verificata", "DocumentVerified" => "Identità documentata",
        "Desktop" => "Fisso", "AllInOne" => "Tutto in uno", "Motherboard" => "Scheda madre", "UnknownComputer" => "Tipologia da verificare",
        "ManufacturerSpecifications" => "Specifiche del produttore", "ServiceManualCandidate" => "Possibile manuale di manutenzione",
        "DocumentationCandidate" => "Possibile documentazione", "LinkedNotFetched" => "Collegamento da verificare", "Fetched" => "Documento acquisito",
        "HardwareMaintenanceManual" => "Manuale di manutenzione", "Layout profile" => "Profilo dello schema",
        "Memory Slots" => "Slot memoria", "Max Memory" => "Memoria massima", "Memory Type" => "Tipo memoria",
        "Storage Slot" or "Storage Slots" => "Slot archiviazione", "Storage Support" => "Supporto archiviazione",
        null => "", var text => text
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
