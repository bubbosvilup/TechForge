using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed class WmiDiagnosticSource : IWindowsDiagnosticSource
{
    public DiagnosticPrivilege GetExecutionPrivilege()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)
            ? DiagnosticPrivilege.Elevated : DiagnosticPrivilege.StandardUser;
    }

    public List<Dictionary<string, string>> Read(WindowsDiagnosticQuery query, CancellationToken token)
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new COMException();
        dynamic locator = Activator.CreateInstance(type) ?? throw new COMException();
        try
        {
            dynamic service = locator.ConnectServer(".", query.Namespace);
            try
            {
                var filter = query.Filter.Length == 0 ? "" : " WHERE " + query.Filter;
                dynamic records = service.ExecQuery($"SELECT {query.Fields} FROM {query.Class}{filter}", "WQL", 48);
                try
                {
                    var rows = new List<Dictionary<string, string>>();
                    foreach (var record in records)
                    {
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            var row = new Dictionary<string, string>();
                            foreach (var field in query.Fields.Split(','))
                            {
                                dynamic properties = record.Properties_;
                                try
                                {
                                    dynamic property = properties.Item(field, 0);
                                    try { row[field] = Format((object?)property.Value); }
                                    finally { Marshal.ReleaseComObject(property); }
                                }
                                finally { Marshal.ReleaseComObject(properties); }
                            }
                            rows.Add(row);
                            if (rows.Count == 24)
                                break;
                        }
                        finally { Marshal.ReleaseComObject(record); }
                    }
                    return rows;
                }
                finally { Marshal.ReleaseComObject(records); }
            }
            finally { Marshal.ReleaseComObject(service); }
        }
        finally { Marshal.ReleaseComObject(locator); }
    }

    private static string Format(object? value)
    {
        var text = value is Array items
            ? string.Join(", ", items.Cast<object>().Take(12).Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)))
            : Convert.ToString(value, CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(text) ? "Non disponibile" : text[..Math.Min(text.Length, 256)];
    }
}
