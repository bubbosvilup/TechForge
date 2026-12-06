using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;
using TechForge.Mobile;
namespace TechForge.App;
public sealed class HubControlWindow:Window
{
    private static readonly HubNetworkOptions options=new();
    public HubControlWindow(HubServer server,DeviceSessions sessions,Func<Guid?> selectedCase)
    {
        Title="Hub / dispositivi";Width=850;Height=830;MinWidth=650;MinHeight=500;Owner=Application.Current.MainWindow;WindowStartupLocation=WindowStartupLocation.CenterOwner;Style=(Style)FindResource(typeof(Window));DataContext=options;
        var root=new DockPanel{Margin=new Thickness(24)};Content=root;
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(status,Dock.Top);root.Children.Add(status);
        var bottom=new WrapPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);var start=new Button{Content="Avvia Hub"};var stop=new Button{Content="Arresta Hub"};var copy=new Button{Content="Copia indirizzo"};bottom.Children.Add(start);bottom.Children.Add(stop);bottom.Children.Add(copy);bottom.Children.Add(new Button{Content="Chiudi controlli",IsCancel=true});
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};root.Children.Add(scroll);var form=new StackPanel();scroll.Content=form;
        var settings=new StackPanel();form.Children.Add(settings);
        settings.Children.Add(new TextBlock{Text="Predefinito: loopback HTTP per il browser locale. Per Workbench sullo stesso PC: HTTPS locale, IP 127.0.0.1, nome localhost e certificato attendibile. Per altri dispositivi: LAN HTTPS esplicita. Nessuna modifica automatica di firewall o fiducia certificati.",Margin=new Thickness(0,0,0,10)});
        Text("BindAddress","IP dell'interfaccia (non wildcard)");Text("Port","Porta");Text("RepairSessionMinutes","Durata sessione PC in minuti (30–480)");Text("HostName","Nome DNS / IPv4 per HTTPS (deve risolvere verso IP scelto)");
        Check("EnableLan","Abilita esplicitamente la LAN HTTPS");var thumbprint=Text("CertificateThumbprint","Thumbprint certificato server in Personal / My (con chiave privata)");var machineStore=Check("CertificateInLocalMachine","Certificato nello store LocalMachine (altrimenti CurrentUser)");
        Check("EnableLoopbackHttps","HTTPS locale per Workbench sullo stesso PC (IP 127.0.0.1, nome localhost; LAN disattivata)");
        var pairing=new WrapPanel{Margin=new Thickness(0,18,0,8)};var technician=new Button{Content="Associa dispositivo tecnico"};var phone=new Button{Content="Associa telefono · chat e foto"};var repair=new Button{Content="Associa PC alla lavorazione corrente"};pairing.Children.Add(technician);pairing.Children.Add(phone);pairing.Children.Add(repair);form.Children.Add(pairing);
        var grantText=new TextBlock{Margin=new Thickness(0,8,0,8),TextWrapping=TextWrapping.Wrap};form.Children.Add(grantText);var qr=new Image{Height=220,Width=220,HorizontalAlignment=HorizontalAlignment.Left};form.Children.Add(qr);
        form.Children.Add(new TextBlock{Text="Dispositivi: controlla il nome dichiarato e l'indirizzo, poi approva solo quello presente davanti a te. La chiusura del browser non revoca la sessione: usa Disconnetti o Revoca.",Margin=new Thickness(0,16,0,8)});
        var devices=new StackPanel();form.Children.Add(devices);var problem=new TextBlock{Foreground=System.Windows.Media.Brushes.LightSalmon,TextWrapping=TextWrapping.Wrap};form.Children.Add(problem);
        var localCertificate=new Button{Content="Seleziona certificato localhost attendibile"};settings.Children.Add(localCertificate);
        localCertificate.Click+=(_,_)=>
        {
            try
            {
                using var store=new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My,System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
                store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
                foreach(var candidate in store.Certificates.OrderByDescending(c=>c.NotAfter))
                {
                    try{HubNetworkOptions.ValidateCertificate(candidate,"localhost",DateTimeOffset.UtcNow);}
                    catch(ArgumentException){continue;}
                    machineStore.IsChecked=false;thumbprint.Text=candidate.Thumbprint;problem.Text="Certificato localhost selezionato da CurrentUser / Personal. Impostare nome localhost, HTTPS locale e LAN disattivata.";return;
                }
                problem.Text="Nessun certificato localhost attendibile con chiave privata. La fiducia va configurata manualmente; l’app non installa né rende attendibili certificati.";
            }
            catch(System.Security.Cryptography.CryptographicException){problem.Text="Archivio certificati non disponibile.";}
        };
        form.Children.Add(new TextBlock{Text="Diagnostica: porta gia occupata -> scegli una porta libera. Loopback non e raggiungibile da un telefono. LAN -> verifica rete privata, DNS, certificato/SAN/scadenza/fiducia su ogni client e regola firewall manuale limitata alla subnet. Nessun bypass degli avvisi TLS. Ridurre a icona mantiene Hub nella notifica Windows; i controlli possono essere riaperti dalla finestra principale. Arresta Hub revoca tutte le sessioni e annulla le richieste AI avviate dal web.",FontSize=12,Margin=new Thickness(0,14,0,8)});
        var busy=false;var signature="";PairingGrant? grant=null;
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        var copyCode=new Button{Content="Copia codice temporaneo"};pairing.Children.Add(copyCode);copyCode.Click+=(_,_)=>{if(grant is not null&&grant.ExpiresAt>DateTimeOffset.UtcNow)Clipboard.SetText(grant.Code);};
        void Refresh()
        {
            status.Text=server.Status+"\n"+server.Endpoint;settings.IsEnabled=!server.Running&&!busy;start.IsEnabled=!server.Running&&!busy;stop.IsEnabled=server.Running&&!busy;copy.IsEnabled=server.Running;technician.IsEnabled=phone.IsEnabled=repair.IsEnabled=server.Running&&!busy;
            copyCode.IsEnabled=server.Running&&grant is not null&&grant.ExpiresAt>DateTimeOffset.UtcNow;
            if(!server.Running){grant=null;grantText.Text="";qr.Source=null;}
            if(grant is not null&&grant.ExpiresAt<=DateTimeOffset.UtcNow){grantText.Text="Codice scaduto. Generarne uno nuovo.";qr.Source=null;grant=null;}
            var list=sessions.List();var next=string.Join(";",list.Select(s=>$"{s.Id}/{s.Approved}/{s.Revoked}"));if(signature==next)return;signature=next;devices.Children.Clear();
            foreach(var device in list)
            {
                var row=new StackPanel{Margin=new Thickness(0,6,0,10)};row.Children.Add(new TextBlock{Text=$"{device.Name} · {device.Address}\n{device.Profile} · caso {device.CaseId?.ToString()??"elenco autorizzato"} · scade {device.ExpiresAt.ToLocalTime():g}\n{(device.Approved?"AUTORIZZATO":"IN ATTESA DI APPROVAZIONE")}",TextWrapping=TextWrapping.Wrap});
                var actions=new WrapPanel();if(!device.Approved){var approve=new Button{Content="Approva questo dispositivo"};approve.Click+=(_,_)=>{try{sessions.Approve(device.Id);signature="";Refresh();}catch(Exception ex){problem.Text=ex.Message;}};actions.Children.Add(approve);}
                var revoke=new Button{Content="Revoca / rifiuta"};revoke.Click+=(_,_)=>{sessions.Revoke(device.Id);signature="";Refresh();};actions.Children.Add(revoke);row.Children.Add(actions);devices.Children.Add(row);
            }
        }
        async Task Work(Func<Task> action){busy=true;problem.Text="";Refresh();try{await action();}catch(Exception ex){problem.Text=ex.Message+"\n"+server.Status;}finally{busy=false;Refresh();}}
        start.Click+=async(_,_)=>await Work(async()=>{foreach(var child in settings.Children.OfType<DependencyObject>())if(Validation.GetHasError(child))throw new ArgumentException("Correggere indirizzo/porta.");await server.StartAsync(options);});
        stop.Click+=async(_,_)=>await Work(()=>server.StopAsync());copy.Click+=(_,_)=>Clipboard.SetText(server.Endpoint);
        phone.Click+=(_,_)=>Pair(DeviceProfile.ChatPhoto);technician.Click+=(_,_)=>Pair(DeviceProfile.Technician);repair.Click+=(_,_)=>Pair(DeviceProfile.Repair);
        void Pair(DeviceProfile profile)
        {
            try{grant=sessions.CreateGrant(profile,selectedCase(),options.RepairSessionMinutes);grantText.Text=$"Codice una tantum: {string.Join("-",Enumerable.Range(0,5).Select(i=>grant.Code.Substring(i*4,4)))}\nScade {grant.ExpiresAt.ToLocalTime():T}. Profilo {profile}. Dopo l'inserimento, approvare il dispositivo qui sotto.";
                using var generator=new QRCodeGenerator();using var data=generator.CreateQrCode(server.Endpoint+(profile==DeviceProfile.ChatPhoto?"/capture/#pair=":"/#pair=")+grant.Code,QRCodeGenerator.ECCLevel.Q);using var code=new PngByteQRCode(data);using var stream=new System.IO.MemoryStream(code.GetGraphic(6));
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();qr.Source=bitmap;
            }catch(Exception ex){problem.Text=ex.Message;}
        }
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};timer.Tick+=(_,_)=>Refresh();timer.Start();Closed+=(_,_)=>timer.Stop();Refresh();
        TextBox Text(string path,string label){settings.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,4)});var box=new TextBox();box.SetBinding(TextBox.TextProperty,new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged,ValidatesOnExceptions=true});settings.Children.Add(box);return box;}
        CheckBox Check(string path,string label){var box=new CheckBox{Content=label,Foreground=(System.Windows.Media.Brush)FindResource("Muted"),Margin=new Thickness(0,10,0,8)};box.SetBinding(CheckBox.IsCheckedProperty,new Binding(path){Mode=BindingMode.TwoWay});settings.Children.Add(box);return box;}
    }
}
