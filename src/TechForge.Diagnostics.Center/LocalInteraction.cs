using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace TechForge.Diagnostics.Center;

public sealed class LocalInteraction : ILocalInteraction
{
    public bool ConfirmMonitoring(string scope) => MessageBox.Show(scope, "Autorizzazione monitoraggio", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    public bool ConfirmSensorAccess(string scope) => MessageBox.Show(scope, "Autorizzazione sensori avanzati", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    public bool ConfirmStorageAccess(string scope) => MessageBox.Show(scope, "Autorizzazione lettura disco", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    public async Task ExportAsync(byte[] json)
    {
        var dialog = new SaveFileDialog { Filter = "Risultato JSON (*.json)|*.json", FileName = "diagnostica.json", DefaultExt = ".json", AddExtension = true };
        if (dialog.ShowDialog() == true) await File.WriteAllBytesAsync(dialog.FileName, json);
    }
}
