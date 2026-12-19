using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using DisplayProfiles;

internal static partial class UiTests
{
    static async Task BatteryRules(string data)
    {
        var storage = Directory.CreateDirectory(Path.Combine(data, "battery")).FullName;
        var config = Path.Combine(storage, "preferencias.json");
        var bus = new Fake();
        // A notebook can have its built-in panel turned off and use an external display.
        var display = new Display("LEN66AA-PRUEBA", "LEN66AA", "Y25-25", "DisplayPort",
            "1920 × 1080", "SIMULADO", "TEST", true, "TEST") { Gpu = "NVIDIA" };
        win = new Shell(new MonitorService(_=>bus, bus), ()=>[display], storage) {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000,
            ShowInTaskbar = false, ShowActivated = false
        };
        win.Show();
        await Idle();
        var prefs = Get<Preferences>("prefs");
        var service = Get<AutomationService>("automation");
        var desktop = prefs.Profiles.Single(p => p.Name.StartsWith("Original · "));
        desktop.Values.Remove(18);
        prefs.DefaultId = desktop.Id;
        var game = new Profile { Name = "Juego", MonitorId = display.Id, Values = {{16, 40}, {18, 30}}, DigitalVibrance = 78 };
        var eco = new Profile { Name = "Ahorro", MonitorId = display.Id, Values = {{16, 14}} };
        prefs.Profiles.AddRange([game, eco]);
        var power = default(BatteryStatus);
        service.ReadBattery = () => power;
        bool BatteryVisible() {
            Call("Navigate", 2);
            win.UpdateLayout();
            return Controls<TextBlock>(win).Any(t => t.Text == Lang.Tr("Add battery rule"));
        }
        Check(!BatteryVisible(), "reglas de batería ocultas en escritorio");
        CheckBox Toggle() => Controls<CheckBox>(win).Single(c => c.Content as string == Lang.Tr("Enable rules"));
        Check(Toggle().IsEnabled && Toggle().IsChecked == true && !service.IsPolling,
            "interruptor activo y disponible antes de crear reglas, sin sondeo");
        void Switch(bool enabled)
        {
            var toggle = Toggle();
            toggle.IsChecked = enabled;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            win.UpdateLayout();
            var saved = Files.Load<Preferences>(config);
            Check(saved.Auto == enabled && saved.Rules.Count == 0 && Toggle().IsChecked == enabled && !service.IsPolling,
                "guardar el interruptor sin reglas");
        }
        Switch(false);
        Switch(true);
        power = new(true, 20, false);
        Check(BatteryVisible(), "notebook con pantalla externa");

        // The dialog runs a nested dispatcher loop. Drive its actual fields and Save button.
        var automate = win.Dispatcher.InvokeAsync(() => {
            var dialog = win.OwnedWindows.OfType<Window>().Single();
            try {
                dialog.Left = -12000;
                dialog.UpdateLayout();
                var fields = Controls<TextBox>(dialog).ToList();
                var end = fields.Single(c => AutomationProperties.GetName(c) == Lang.Tr("To (%)"));
                var profile = Controls<ComboBox>(dialog).Single(c => AutomationProperties.GetName(c) == Lang.Tr("Profile"));
                var save = Controls<Button>(dialog).Single(c => c.Content as string == Lang.Tr("Save"));
                profile.SelectedItem = eco;
                SaveWindow(dialog,Path.Combine(data, "editar-bateria.png"));
                end.Text = "101";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(dialog.IsVisible && prefs.Rules.Count == 0, "rechazar rangos fuera de 0–100");
                end.Text = "20";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        Call("EditBatteryRule", -1);
        await automate;
        var battery = Files.Load<Preferences>(config).Rules.Single();
        Check(battery.Battery == new BatteryRange(0, 20) && battery.ProfileId == eco.Id && prefs.Auto && service.IsPolling,
            "guardar el primer rango, perfil y condición del cargador con detección automática");
        await Render(Path.Combine(data, "regla-bateria.png"));

        var runner = new AppRule { Exe = Path.GetFileName(Environment.ProcessPath!), ProfileId = game.Id, RestoreDefault = true };
        void Enable(params AppRule[] rules) {
            if (Call("ChangeRules", true, rules.ToList()) is string error) throw new Exception(error);
        }
        bool Applied(int brightness, int contrast, int gpu) => !Get<bool>("busy") &&
            bus.Values[16] == brightness && bus.Values[18] == contrast && bus.Vibrance == gpu;
        Enable(battery, runner);
        await WaitFor(() => Applied(40, 30, 78), "el ejecutable prevalece sobre la batería");
        Enable(battery);
        await WaitFor(() => Applied(14, 65, 50), "restaurar contraste y GPU omitidos al pasar del juego a la batería");
        power = new(true, 20, true);
        await WaitFor(() => Applied(80, 65, 50), "restaurar el escritorio al conectar el cargador");
        var stored = Files.Load<Preferences>(config);
        Check(stored.Profiles.Single(p => p.Id == eco.Id).Values.Count == 1 &&
            !stored.Profiles.Single(p => p.Id == desktop.Id).Values.ContainsKey(18), "conservar los perfiles guardados");
        Enable();
        Check(Files.Load<Preferences>(config).Auto && prefs.Rules.Count == 0 && !service.IsPolling,
            "borrar la última regla conserva el interruptor y detiene el sondeo");
        win.Close();
        Console.WriteLine("[SIMULADO] OK · Batería, rango, prioridad de juego, perfil de ahorro y restauración al conectar.");
        await BatteryOnInternalPanel(data);
    }

    static async Task BatteryOnInternalPanel(string data)
    {
        var storage = Directory.CreateDirectory(Path.Combine(data,"battery-panel")).FullName;
        var display = new Display("PANEL-TEST","PANEL","Panel","eDP","1920 × 1080","SIMULADO","PANEL",true,"TEST")
            { IsInternal=true };
        var panel = new FakePanel(display);
        var hardware = new MonitorService(_=>throw new IOException("Sin DDC/CI"),panel:panel);
        win = new Shell(hardware,()=>[display],storage) {
            WindowStartupLocation=WindowStartupLocation.Manual, Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false
        };
        win.Show();
        await Idle();
        var prefs=Get<Preferences>("prefs");
        var low=new Profile{Name="Ahorro",MonitorId=display.Id,PanelBrightness=10};
        var mid=new Profile{Name="Equilibrado",MonitorId=display.Id,PanelBrightness=30};
        prefs.Profiles.AddRange([low,mid]);
        prefs.Smooth=false;
        var power=new BatteryStatus(true,21,false);
        Get<AutomationService>("automation").ReadBattery=()=>power;
        if(Call("ChangeRules",true,new List<AppRule>{
            new(){ProfileId=low.Id,Battery=new(0,20)},
            new(){ProfileId=mid.Id,Battery=new(21,50)}
        }) is string error)throw new Exception(error);
        win.WindowState=WindowState.Minimized;
        bool At(int level)=>!Get<bool>("busy") && panel.Brightness==level;
        await WaitFor(()=>At(30),"21 % activa Equilibrado en bandeja");
        power=new(true,20,false);
        await WaitFor(()=>At(10),"20 % activa Ahorro en bandeja");
        power=new(true,20,true);
        await WaitFor(()=>At(60),"conectar el cargador restaura el brillo previo al primer rango");
        Check(panel.Writes.SequenceEqual([30,10,60]),"una escritura por cambio de rango y una al restaurar");
        win.Close();
        Console.WriteLine("[SIMULADO] OK · Panel sin DDC/CI en bandeja, batería 21 % → 20 % → cargador, brillo 60 → 30 → 10 → 60.");
    }
}
