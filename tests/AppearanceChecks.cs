using DisplayProfiles;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal static partial class UiTests
{
    static async Task ExternalScreens(string data)
    {
        var panel=new Display("PANEL-EXTERNO-TEST","CMN1618","Notebook","eDP","1920 × 1200","DISPLAY1","TEST1",true,"TEST1"){IsInternal=true};
        var monitor=new Display("DISPLAY-TEST2","LEN66AA","Y25-25","DP","1920 × 1080","DISPLAY2","TEST2",true,"TEST2");
        var second=monitor with {Id="DISPLAY-TEST3",Device="DISPLAY3",Product="GEN1234",Model="Externo"};
        var screens=new System.Collections.Generic.List<Display>{panel};
        var bus=new Fake();
        var brightness=new FakePanel(panel);
        win=new Shell(new MonitorService(_=>bus,bus,brightness),()=>screens.ToList(),Path.Combine(data,"externos"))
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        win.Show();await Idle();
        bool Notice()=>Controls<Border>(win).Any(c=>AutomationProperties.GetName(c)=="Ayuda RGB de pantallas externas");
        Check(!Notice(),"sin aviso en notebook sin externos");
        screens.Add(monitor);screens.Add(second);
        Call("Detect");await Idle();win.UpdateLayout();
        Check(Notice() && Controls<TextBlock>(win).Any(t=>t.Text=="RGB en pantallas externas"),"aviso al conectar dos monitores externos");
        await Render(Path.Combine(data,"notebook-externos.png"));
        bus.Values[249]=1;
        Get<ComboBox>("Picker").SelectedItem=monitor;
        await Render(Path.Combine(data,"rgb-externo.png"));
        Check(Notice() && Controls<TextBlock>(win).Any(t=>t.Text=="RGB bloqueado"),"modo de juego en un monitor externo");
        Get<ComboBox>("Picker").SelectedItem=second;
        await Idle();win.UpdateLayout();
        Check(Notice() && Controls<TextBlock>(win).Any(t=>t.Text=="3 canales disponibles"),"otros fabricantes sin bloqueo por código Lenovo");
        Get<ComboBox>("Picker").SelectedItem=panel;
        await Idle();screens.Remove(monitor);screens.Remove(second);
        Call("Detect");await Idle();win.UpdateLayout();
        Check(!Notice() && bus.Written==0 && bus.GpuWrites==0 && brightness.Writes.Count==0,"desconexión sin cambiar hardware");
        win.Close();
    }

    static async Task AppearanceChecks(string data)
    {
        Color BrushColor(string key)=>((SolidColorBrush)win.Resources[key]).Color;
        void Click(string name){
            Controls<Button>(win).Single(b=>b.Content as string==name || AutomationProperties.GetName(b)==name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            win.UpdateLayout();
        }
        void Background(string hex){
            Controls<TextBox>(win).Single(b=>AutomationProperties.GetName(b)=="Color principal HEX").Text=hex;
            Click("Usar fondo");
        }
        Background("ABC");
        Check(BrushColor("Base")==Colors.Black,"fondo HEX inválido");
        Background("#142238");
        var saved=Files.Load<Preferences>(Path.Combine(data,"preferencias.json"));
        Check(saved.CustomBackground=="#142238" && saved.CustomAccent=="#00D9FF" &&
            BrushColor("Base")==Color.FromRgb(20,34,56) && BrushColor("Accent")==Color.FromRgb(0,217,255),"ambos colores se guardan");
        await Render(Path.Combine(data,"colores.png"));
        Click("Acento · Rosa");
        Check(BrushColor("Base")==Color.FromRgb(20,34,56),"acento conserva el fondo");
        Click("Fondo · Niebla");
        Check(BrushColor("Ink")==Colors.Black && BrushColor("Base")==Color.FromRgb(227,234,241),"fondo claro, texto oscuro");
        Click("Fondo · Del tema");
        Check(BrushColor("Base")==Colors.Black && BrushColor("Accent")==Color.FromRgb(242,169,207),"restablecer solo fondo");
        Click("Acento · Del tema");
        Check(BrushColor("Accent")==Color.FromRgb(0,255,102),"restablecer solo acento");
        Check(!Controls<Button>(win).Any(b=>AutomationProperties.GetName(b)=="Donar con PayPal"),"donaciones fuera de Preferencias");
        Call("Navigate",5);await Idle();win.UpdateLayout();
        Check(Controls<Button>(win).Any(b=>b.Content as string=="Buscar actualizaciones"),"comprobar la versión");
        var scroll=Get<ScrollViewer>("Scroll");
        scroll.ScrollToTop();
        await Render(Path.Combine(data,"donaciones.png"));
        var donateButton=Controls<Button>(win).Single(b=>AutomationProperties.GetName(b)=="Donar con PayPal");
        using var resource=typeof(Shell).Assembly.GetManifestResourceStream("DisplayProfiles.PayPal.txt")!;
        using var reader=new StreamReader(resource);
        string configured=reader.ReadToEnd().Trim();
        var shown=Controls<TextBox>(win).SingleOrDefault(c=>AutomationProperties.GetName(c)=="Destino de la donación");
        if(configured.Length>0){
            Check(donateButton.IsEnabled && shown is {IsReadOnly:true} && shown.Text==configured &&
                donateButton.ToolTip as string==configured,"enlace integrado y destino de la interfaz");
        }
        scroll.ScrollToTop();
        string? opened=null;
        var action=new Action<string>(s=>opened=s);
        Button Donate(string? url){
            var card=(Border)Call("DonationCard",url,action)!;
            card.Measure(new Size(680,180));
            card.Arrange(new Rect(0,0,680,180));
            return Controls<Button>(card).Single();
        }
        const string root="https://www.paypal.com/ncp/payment/";
        foreach(var s in new string?[]{null,"","http://paypal.me/abc","file:///abc","https://paypal.me.ejemplo.org/abc",
            "https://paypal.me/Usuario","https://www.paypal.com/paypalme/Usuario","https://paypal.me@ejemplo.org/abc",
            "https://www.paypal.com/donate?hosted_button_id=ABC&return=evil","https://www.paypal.com/otras",
            root,root+"XYZ?amount=2",root+"XY#abc",root+"ABC/25",root+"%2e%2e/XYZ",root+"ABC%2fDEF",
            root+"XYZ\nABC",root+"ABC&redirect=otro","https://www.paypal.com.ejemplo.org/ncp/payment/ABC",
            "http://www.paypal.com/ncp/payment/ABC","https://www.paypal.com@ejemplo.org/ncp/payment/ABC"}){
            Check(!Donate(s).IsEnabled && opened==null,"rechazar enlace de pago incorrecto");
        }
        string testLink=configured.Length>0?configured:root+"123ABC456DEF7";
        var active=Donate(testLink);
        Check(active.IsEnabled && opened==null,"PayPal solo por clic");
        active.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(opened==testLink,"enlace directo e idéntico al configurado sin abrir el navegador");
        const string button="https://www.paypal.com/donate?hosted_button_id=ABC123DEF4567";
        Check(DonationLink.Normalize(button)==button,"botón de donación alojado en PayPal");
        Call("Navigate",4);await Idle();
        Console.WriteLine("OK · Colores independientes y destino PayPal simulado.");
    }
}
