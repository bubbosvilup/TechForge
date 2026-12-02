using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using TechForge.AI;
namespace TechForge.App;
public sealed class OutgoingReviewWindow : Window
{
    public OutgoingReviewWindow(PreparedTurn turn)
    {
        Title="Rivedi contenuto in uscita · "+turn.Settings.Provider;Width=820;Height=800;MinWidth=600;MinHeight=500;Owner=Application.Current.MainWindow;WindowStartupLocation=WindowStartupLocation.CenterOwner;Style=(Style)FindResource(typeof(Window));DataContext=turn;
        var root=new DockPanel{Margin=new Thickness(24)};Content=root;var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var confirmImages=new CheckBox{Content="Ho verificato le immagini selezionate: i pixel saranno inviati senza oscuramento automatico.",Foreground=System.Windows.Media.Brushes.LightSalmon,Margin=new Thickness(0,12,0,12),Visibility=turn.Images.Count>0?Visibility.Visible:Visibility.Collapsed};bottom.Children.Add(confirmImages);
        var status=new TextBlock{Foreground=System.Windows.Media.Brushes.LightSalmon};bottom.Children.Add(status);var buttons=new WrapPanel();bottom.Children.Add(buttons);
        var send=new Button{Content="Conferma e invia all'AI"};buttons.Children.Add(send);buttons.Children.Add(new Button{Content="Annulla invio (messaggio locale conservato)",IsCancel=true});
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};root.Children.Add(scroll);var form=new StackPanel();scroll.Content=form;
        var policy=turn.Settings.Provider=="OpenRouter"
            ? $"{(turn.Settings.FreeOnly?"SOLO GRATUITI":"A CONSUMO")} ? tetti unitari USD: input/output per 1M token {(turn.Settings.FreeOnly?0:turn.Settings.MaxPromptPrice)} / {(turn.Settings.FreeOnly?0:turn.Settings.MaxCompletionPrice)}, richiesta {(turn.Settings.FreeOnly?0:turn.Settings.MaxRequestPrice)}, immagine {(turn.Settings.FreeOnly?0:turn.Settings.MaxImagePrice)}. Non rappresentano un budget totale."
            : "OpenAI API opzionale a consumo, separata da ChatGPT Plus. TechForge non applica tetti di prezzo USD a questo adapter.";
        form.Children.Add(new TextBlock{Text=$"Provider: {turn.Settings.Provider} ? Modello: {turn.Settings.Model}\n{policy}\nMemoria: {(turn.Settings.AutomaticMemory?turn.Settings.EffectiveMemoryModel:"disattivata")}.\n{turn.ProviderNotice}\nUn modello memoria solo testo non riceve immagini.\n{turn.BudgetNotice}\n\nPuoi modificare o rimuovere il testo prima dell'invio. I dati originali locali restano invariati. Il filtro testuale non oscura le immagini e non garantisce anonimizzazione completa.",Margin=new Thickness(0,0,0,12)});
        Add("Evidenze e storia selezionate (modificabili)","EvidenceText",300);Add("Messaggio corrente (modificabile)","UserText",120);
        if(turn.HistoricalItems.Count>0) Add("Estratti tecnici storici (modificabili)","HistoricalText",180);
        var instructions=new Expander{Header="Istruzioni e preferenze effettivamente inviate",Margin=new Thickness(0,12,0,12),Content=new TextBox{Text=turn.Instructions,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=180,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};form.Children.Add(instructions);
        foreach(var image in turn.Images)
        {
            using var stream=new System.IO.MemoryStream(image.Bytes);var bitmap=new System.Windows.Media.Imaging.BitmapImage();bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=260;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
            form.Children.Add(new TextBlock{Text=$"Immagine selezionata: {image.AttachmentId} · {image.MediaType}",Margin=new Thickness(0,12,0,8)});form.Children.Add(new Image{Source=bitmap,Height=160,HorizontalAlignment=HorizontalAlignment.Left});
        }
        send.Click+=(_,_)=>{if(turn.Images.Count>0&&confirmImages.IsChecked!=true){status.Text="Confermare esplicitamente la selezione delle immagini, oppure annullare e deselezionarle.";return;}turn.ImagesReviewed=turn.Images.Count==0||confirmImages.IsChecked==true;turn.Approved=true;DialogResult=true;};
        void Add(string label,string path,int height){form.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,12,0,8)});var box=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=height,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};box.SetBinding(TextBox.TextProperty,new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});form.Children.Add(box);}
    }
}
