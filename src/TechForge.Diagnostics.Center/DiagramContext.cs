using System.Collections.ObjectModel;
using System.ComponentModel;

namespace TechForge.Diagnostics.Center;

public interface IDiagramContext : INotifyPropertyChanged
{
    ObservableCollection<ComponentPresentation> Components { get; }
    ComponentPresentation? SelectedComponent { get; set; }
}
