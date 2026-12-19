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
    static async Task BackAndTheme(string root)
    {
        var storage=Directory.CreateDirectory(Path.Combine(root,"back-and-theme")).FullName;
        var config=Path.Combine(storage,"preferencias.json");
        var bus=new Fake();
        var screen=new Display("LEN66AA-BACK","LEN66AA","Y25-25","DisplayPort","1920 × 1080",
            "SIMULADO","BACK",true,"BACK"){Gpu="NVIDIA"};
        Shell Create()=>new(new MonitorService(_=>bus,bus),()=>[screen],storage)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
        Color Brush(string name)=>((SolidColorBrush)win.Resources[name]).Color;
        win=Create();win.Show();await Idle();
        Check(Brush("Base")==Colors.Black && Brush("Accent")==Color.FromRgb(0,255,102),"OLED por defecto");
        var back=Get<Button>("EditorBack");
        Check(back.Visibility==Visibility.Collapsed,"sin botón de regreso fuera del editor");
        var saved=File.ReadAllText(config);
        var profile=Get<Preferences>("prefs").Profiles.First(p=>p.Values.ContainsKey(16));

        async Task GoBack(int page)
        {
            var title=Get<string[]>("titles")[page];
            Check(back.IsVisible && back.IsEnabled && AutomationProperties.GetName(back)==Lang.Format($"Return to {title}"),
                "botón accesible de regreso a "+title);
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Check(!Get<bool>("editing") && Get<int>("page")==page && Get<TextBlock>("Heading").Text==title &&
                back.Visibility==Visibility.Collapsed,"regresar a "+title);
            Check(File.ReadAllText(config)==saved,"volver sin guardar ni alterar los perfiles");
        }

        Call("Edit",profile,null);
        await Render(Path.Combine(storage,"editor.png"));
        Controls<Slider>(win).Single(s=>AutomationProperties.GetName(s)==Lang.Tr("Brightness")).Value=37;
        await WaitFor(()=>bus.Values[16]==37,"brillo de prueba en el editor");
        await GoBack(0);
        Check(bus.Values[16]==80,"restaurar cambios de vista previa al volver a Inicio");
        Call("Navigate",1);
        Call("Edit",null,"Borrador");
        await Idle();
        await GoBack(1);

        Call("SelectTheme",0,2);
        win.Close();
        win=Create();win.Show();await Idle();
        Check(Brush("Base")==Color.FromRgb(19,22,21) && Brush("Accent")==Color.FromRgb(132,182,255),
            "conservar el tema y acento de quien ya eligió Grafito");
        win.Close();
        Console.WriteLine("[SIMULADO] OK · OLED inicial, tema guardado, volver desde perfil nuevo o existente y restaurar la vista previa.");
    }
}
