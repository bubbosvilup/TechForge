using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using TechForge.AI;
namespace TechForge.App;

public sealed class AiSettingsWindow : Window
{
    public AiSettingsWindow(AiSettings settings,IAiConfiguration configuration,IEnumerable<IAiProvider> providers)
    {
        Title="Configurazione AI · solo Hub";Width=900;Height=850;MinWidth=650;MinHeight=500;Owner=Application.Current.MainWindow;WindowStartupLocation=WindowStartupLocation.CenterOwner;Style=(Style)FindResource(typeof(Window));DataContext=settings;
        var root=new DockPanel{Margin=new Thickness(24)};Content=root;
        var buttons=new WrapPanel();DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var status=new TextBlock{Foreground=System.Windows.Media.Brushes.LightSalmon,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};root.Children.Add(scroll);var form=new StackPanel();scroll.Content=form;
        Note("OpenRouter è il provider predefinito. Solo modelli gratuiti all'avvio; nessun passaggio automatico a modelli a pagamento. Chiavi protette con DPAPI CurrentUser esclusivamente su questo Hub.");
        var provider=new ComboBox{ItemsSource=new[]{new Choice<string>("OpenRouter","OpenRouter · catalogo dinamico"),new Choice<string>("OpenAI","OpenAI API · opzionale, inattiva senza abilitazione")},DisplayMemberPath="Label",SelectedValuePath="Value"};provider.SetBinding(ComboBox.SelectedValueProperty,new Binding("Provider"){Mode=BindingMode.TwoWay});Label("Provider");form.Children.Add(provider);
        Label("Nuova chiave del provider selezionato (vuoto = mantieni quella protetta)");var key=new PasswordBox{Padding=new Thickness(10),MinHeight=36};form.Children.Add(key);provider.SelectionChanged+=(_,_)=>key.Clear();
        var router=new StackPanel();form.Children.Add(router);var common=form;form=router;
        var free=Check("FreeOnly","Solo gratuiti (si applica a conversazione E memoria)");
        var deny=Check("DenyDataCollection","Escludi endpoint che raccolgono dati (può ridurre la disponibilità gratuita)");
        Label("Trasporto (Auto preferisce Chat Completions; nessun retry su un altro endpoint)");var transport=new ComboBox{ItemsSource=new[]{new Choice<string>("Auto","Auto"),new Choice<string>("ChatCompletions","Chat Completions"),new Choice<string>("Responses","Responses")},DisplayMemberPath="Label",SelectedValuePath="Value"};transport.SetBinding(ComboBox.SelectedValueProperty,new Binding("OpenRouterTransport"){Mode=BindingMode.TwoWay});form.Children.Add(transport);
        var refresh=new Button{Content="Aggiorna catalogo e prezzi",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,6)};form.Children.Add(refresh);
        Label("Ricerca catalogo");var search=new TextBox{MinHeight=36};form.Children.Add(search);
        Label("Filtro prezzo");var cost=new ComboBox{ItemsSource=new[]{new Choice<int>(0,"Tutti"),new Choice<int>(1,"Gratuiti"),new Choice<int>(2,"A pagamento / prezzo incerto")},DisplayMemberPath="Label",SelectedIndex=0};form.Children.Add(cost);
        var vision=new CheckBox{Content="Conversazione: solo modelli con visione",Margin=new Thickness(0,8,0,0)};var structured=new CheckBox{Content="Conversazione: solo modelli con schema strutturato",Margin=new Thickness(0,8,0,0)};form.Children.Add(vision);form.Children.Add(structured);
        Label("Modello conversazione (testo; filtri sopra)");var conversation=new ComboBox{DisplayMemberPath="Label",SelectedValuePath="Id",MaxDropDownHeight=320};form.Children.Add(conversation);
        Label("Modello memoria (testo e schema richiesti; visione opzionale)");var memory=new ComboBox{DisplayMemberPath="Label",SelectedValuePath="Id",MaxDropDownHeight=320};form.Children.Add(memory);
        foreach(var box in new[]{conversation,memory})
        {
            box.DisplayMemberPath="";
            box.ItemTemplate=(DataTemplate)System.Windows.Markup.XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding Label}' TextWrapping='Wrap' MaxWidth='550'/></DataTemplate>");
        }
        vision.Foreground=structured.Foreground=(System.Windows.Media.Brush)FindResource("Muted");
        var selected=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};form.Children.Add(selected);
        Note("openrouter/free è una scelta opzionale: il modello sottostante viene scelto dal router e può cambiare a ogni richiesta, anche fra risposta e memoria. Capacità disponibili e disponibilità non sono garantite. Nessun fallback verso modelli a pagamento.");
        Text("MaxPromptPrice","Massimo USD per 1M token in ingresso (ignorato in solo gratuiti: 0)");Text("MaxCompletionPrice","Massimo USD per 1M token in uscita (solo gratuiti: 0)");Text("MaxRequestPrice","Massimo USD per richiesta (solo gratuiti: 0)");Text("MaxImagePrice","Massimo USD per immagine (solo gratuiti: 0)");
        Note("Questi sono tetti di prezzo unitario inviati anche al provider, non un budget totale in USD. Per un limite di spesa complessivo configurare una chiave dedicata con limite nel pannello OpenRouter; il test mostra limite e residuo quando disponibili. Max token non limita con precisione i costi di input, immagini o reasoning. Nessuna ricarica o modifica del limite chiave viene eseguita da TechForge.");
        form=common;var advanced=new StackPanel();form.Children.Add(new Expander{Header="OpenAI API opzionale · separata da ChatGPT Plus",Content=advanced,Margin=new Thickness(0,16,0,8)});form=advanced;
        Check("EnableOpenAiApi","Abilita esplicitamente OpenAI API con fatturazione separata (non richiesta)");Text("Model","OpenAI: identificatore modello conversazione");Text("MemoryModel","OpenAI: modello memoria (vuoto = conversazione)");
        Check("ModelSupportsImages","OpenAI: modello compatibile con immagini");Check("ModelSupportsStructuredOutputs","OpenAI: entrambi i modelli compatibili con Structured Outputs");Check("ModelSupportsReasoning","OpenAI: conversazione compatibile con reasoning");Check("EnableWebSearch","Consenti ricerca web OpenAI (possibili costi aggiuntivi)");
        form=common;Text("MaxOutputTokens","Limite risposta (token)");Text("ContextCharacters","Budget contesto testuale (caratteri; non token esatti)");Text("TimeoutSeconds","Timeout richiesta (secondi)");Text("ReasoningEffort","Reasoning conversazione (vuoto / low / medium / high, solo modelli compatibili)");
        Check("AutomaticMemory","Memoria automatica: seconda richiesta al modello memoria");Check("ExternalConsent","Consento l'elaborazione esterna dei contenuti selezionati");
        Check("HistoricalAutomatic","Ricerca precedenti automaticamente su Hub (invio sempre revisionato)");
        Check("HistoricalPreferVerified","A pari pertinenza, preferisci esiti verificati");
        Text("HistoricalEntries","Massimo precedenti (1–8)");
        Text("HistoricalCharacters","Budget precedenti (200–10.000 caratteri)");
        Text("HistoricalMinimumScore","Soglia di pertinenza precedenti (1–40)");Check("ReviewEveryRequest","Rivedi ogni richiesta prima dell'invio");
        Text("RedactionTerms","Termini da oscurare (uno per riga)",true);Text("Preferences","Preferenze del tecnico",true);Text("AdditionalInstructions","Istruzioni aggiuntive",true);
        Note("Anche i modelli gratuiti elaborano dati fuori da Hub. OpenRouter e il fornitore finale hanno politiche distinte; esclusione raccolta dati non garantisce retention zero. Verificare politiche/account prima di usare dati cliente. I filtri non anonimizzano tutti i dati e non oscurano i pixel. Immagini: selezione e revisione obbligatorie. Un modello memoria solo testo non riceve immagini.\n\nChatGPT Plus / Sign in with ChatGPT: priorità futura, integrazione non attiva. Le condizioni OSS/private-client e la registrazione autorizzata vanno risolte; nessuna licenza, pubblicazione o registrazione è stata modificata. Gemini, Ollama ed endpoint compatibili sono previsti, non ancora configurabili.");
        var save=new Button{Content="Salva configurazione"};var test=new Button{Content="Test autenticazione / modelli"};buttons.Children.Add(save);buttons.Children.Add(test);buttons.Children.Add(new Button{Content="Chiudi",IsCancel=true});
        IReadOnlyList<AiModel> models=[];var filtering=false;var working=false;
        void UpdateSelection()
        {
            selected.Text=$"Conversazione: {settings.Model}\nMemoria: {settings.EffectiveMemoryModel}";
            foreach(var id in new[]{settings.Model,settings.EffectiveMemoryModel}.Distinct())if(models.FirstOrDefault(m=>m.Id==id) is {} m)selected.Text+=$"\n{m.Details}\nCatalogo UTC {m.RetrievedAt:O} · contesto {m.ContextLength}";
        }
        void Filter()
        {
            filtering=true;
            var candidates=models.Where(m=>m.Text&&(m.Endpoints is null||m.Endpoints.Contains("/api/v1/chat/completions")||m.Endpoints.Contains("/api/v1/responses"))&&(!settings.FreeOnly||m.Free)&&(cost.SelectedIndex!=1||m.Free)&&(cost.SelectedIndex!=2||!m.Free)&&(search.Text.Length==0||(m.Id+" "+m.Name).Contains(search.Text,StringComparison.OrdinalIgnoreCase))).ToArray();
            conversation.ItemsSource=candidates.Where(m=>(vision.IsChecked!=true||m.Vision)&&(structured.IsChecked!=true||m.Structured)).ToArray();conversation.SelectedValue=settings.Model;
            memory.ItemsSource=candidates.Where(m=>m.Structured).ToArray();memory.SelectedValue=settings.EffectiveMemoryModel;
            filtering=false;UpdateSelection();
        }
        conversation.SelectionChanged+=(_,_)=>{if(!filtering&&conversation.SelectedItem is AiModel m){settings.Model=m.Id;if(string.IsNullOrWhiteSpace(settings.MemoryModel)){filtering=true;memory.SelectedValue=settings.EffectiveMemoryModel;filtering=false;}UpdateSelection();}};
        memory.SelectionChanged+=(_,_)=>{if(!filtering&&memory.SelectedItem is AiModel m){settings.MemoryModel=m.Id;UpdateSelection();}};
        search.TextChanged+=(_,_)=>Filter();cost.SelectionChanged+=(_,_)=>Filter();free.Click+=(_,_)=>Filter();vision.Click+=(_,_)=>Filter();structured.Click+=(_,_)=>Filter();
        provider.SelectionChanged+=(_,_)=>{router.IsEnabled=settings.Provider=="OpenRouter";advanced.IsEnabled=settings.Provider=="OpenAI";};router.IsEnabled=settings.Provider=="OpenRouter";advanced.IsEnabled=settings.Provider=="OpenAI";UpdateSelection();
        Closing+=(_,e)=>{if(working)e.Cancel=true;};
        refresh.Click+=async(_,_)=>
        {
            working=true;root.IsEnabled=false;
            try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));models=await ((IModelCatalogProvider)providers.Single(p=>p.Id=="OpenRouter")).GetModelsAsync(timeout.Token);Filter();status.Text=$"Catalogo aggiornato: {models.Count} modelli. Nessuna inferenza; scegliere entrambi i modelli.";}
            catch{status.Text="Catalogo non disponibile. Nessun modello sostituito. Riprovare esplicitamente.";}finally{working=false;root.IsEnabled=true;}
        };
        async Task Validate()
        {
            if(HasError(common))throw new ArgumentException("Correggere i valori numerici evidenziati.");
            if(settings.Provider=="OpenRouter")
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));models=await ((IModelCatalogProvider)providers.Single(p=>p.Id=="OpenRouter")).GetModelsAsync(timeout.Token);OpenRouterModelCatalog.ApplyCapabilities(settings,models);
                OpenRouterModelCatalog.ValidateRequest(new(settings.Model,"",[],settings.MaxOutputTokens,settings.ReasoningEffort,false,RoutingSettings:settings),models);
                if(settings.AutomaticMemory)OpenRouterModelCatalog.ValidateRequest(new(settings.EffectiveMemoryModel,"",[],settings.MaxOutputTokens,"",false,MemorySchema.Create(),settings),models);
            }
            settings.Validate();
        }
        save.Click+=async(_,_)=>
        {
            working=true;root.IsEnabled=false;
            try{await Validate();if(key.Password.Length>0)await configuration.SaveCredentialAsync(settings.Provider,key.Password);await configuration.SaveAsync(settings);key.Clear();working=false;DialogResult=true;}
            catch(Exception ex) when(ex is ArgumentException or ProviderException){status.Text=ex.Message;}
            catch{status.Text="Salvataggio o catalogo non disponibile. Nessuna inferenza eseguita.";}finally{working=false;root.IsEnabled=true;}
        };
        test.Click+=async(_,_)=>
        {
            working=true;root.IsEnabled=false;
            try
            {
                await Validate();if(!settings.ExternalConsent)throw new ArgumentException("Confermare il consenso prima del test autenticazione.");
                var credential=key.Password.Length>0?key.Password:await configuration.GetCredentialAsync(settings.Provider);if(string.IsNullOrWhiteSpace(credential))throw new ArgumentException("Inserire una chiave del provider.");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));status.Text=await providers.Single(p=>p.Id==settings.Provider).TestConnectionAsync(settings,credential,timeout.Token);
            }
            catch(Exception ex) when(ex is ArgumentException or ProviderException){status.Text=ex.Message;}
            catch{status.Text="Connessione non riuscita o scaduta. Nessuna inferenza eseguita.";}finally{working=false;root.IsEnabled=true;}
        };
        void Label(string text)=>form.Children.Add(new TextBlock{Text=text,Margin=new Thickness(0,12,0,6)});
        void Note(string text)=>form.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,12,0,12)});
        void Text(string path,string label,bool multiline=false)
        {
            Label(label);var box=new TextBox{MinHeight=36,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,Height=multiline?85:double.NaN,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};box.SetBinding(TextBox.TextProperty,new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged,ValidatesOnExceptions=true});form.Children.Add(box);
        }
        CheckBox Check(string path,string label)
        {
            var check=new CheckBox{Content=label,Foreground=(System.Windows.Media.Brush)FindResource("Muted"),Margin=new Thickness(0,12,0,0)};check.SetBinding(CheckBox.IsCheckedProperty,new Binding(path){Mode=BindingMode.TwoWay});form.Children.Add(check);return check;
        }
    }
    private static bool HasError(DependencyObject node)
    {
        if(Validation.GetHasError(node))return true;
        for(var i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);i++)if(HasError(System.Windows.Media.VisualTreeHelper.GetChild(node,i)))return true;
        return false;
    }
}
