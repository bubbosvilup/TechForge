using System.Windows;
using System.Windows.Controls;

namespace TechForge.Workbench;

internal sealed class ReviewWindow : Window
{
    private readonly TextBox evidence;
    private readonly TextBox prompt;
    private readonly CheckBox imagesApproved;
    public string Evidence => evidence.Text;
    public string UserText => prompt.Text;
    public bool ImagesApproved => imagesApproved.IsChecked == true;

    public ReviewWindow(ReviewInfo review, IReadOnlyList<(string Name, byte[] Bytes)> previews)
    {
        Title = "Revisione prima dell'invio esterno";
        Width = 740;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"{review.Provider} / {review.Model}\nMemoria: {review.MemoryModel}\n{review.Prices}",
            TextWrapping = TextWrapping.Wrap
        });
        var instructions = new Expander { Header = "Istruzioni inviate", Margin = new Thickness(0, 10, 0, 4) };
        instructions.Content = Editor(review.Instructions, 150, "Istruzioni inviate", true);
        panel.Children.Add(instructions);
        panel.Children.Add(new TextBlock { Text = "Evidenze inviate" });
        evidence = Editor(review.EvidenceText, 190, "Evidenze inviate");
        panel.Children.Add(evidence);
        panel.Children.Add(new TextBlock { Text = "Messaggio inviato" });
        prompt = Editor(review.UserText, 100, "Messaggio inviato");
        panel.Children.Add(prompt);
        foreach (var (name, bytes) in previews)
        {
            panel.Children.Add(new TextBlock { Text = name });
            panel.Children.Add(new Image { Source = ImageEntry.Decode(bytes), MaxHeight = 210 });
        }
        imagesApproved = new CheckBox
        {
            Content = "Approvo anche le immagini mostrate. L'oscuramento del testo non modifica i pixel.",
            Visibility = previews.Count == 0 ? Visibility.Collapsed : Visibility.Visible
        };
        panel.Children.Add(imagesApproved);
        var approve = new Button { Content = "Approva invio esterno", IsEnabled = previews.Count == 0 };
        imagesApproved.Checked += (_, _) => approve.IsEnabled = true;
        imagesApproved.Unchecked += (_, _) => approve.IsEnabled = false;
        approve.Click += (_, _) => DialogResult = true;
        panel.Children.Add(approve);
        panel.Children.Add(new Button { Content = "Annulla", IsCancel = true });
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBox Editor(string text, int height, string label, bool readOnly = false)
    {
        var editor = new TextBox
        {
            Text = text, Height = height, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            IsReadOnly = readOnly, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(editor, label);
        return editor;
    }
}
