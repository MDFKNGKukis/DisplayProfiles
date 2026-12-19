using DisplayProfiles;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

internal static partial class UiTests
{
    static async Task QuitChecks(string root)
    {
        string data = Path.Combine(root, "quit");
        Directory.CreateDirectory(data);
        var bus = new Fake();
        var display = new Display("LEN66AA-EXIT","LEN66AA","Y25-25","DisplayPort","1920 × 1080","SIMULADO","EXIT",true,"EXIT");
        Shell Create() => new(new MonitorService(_ => bus, bus), () => [display], data, confirmExit:true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000, Top = -12000, ShowInTaskbar = false, ShowActivated = false
        };
        async Task Choose(string choice, bool remember, bool fromTray = false)
        {
            if (fromTray)
                Get<Forms.NotifyIcon>("tray").ContextMenuStrip!.Items.Cast<Forms.ToolStripItem>()
                    .Single(i => i.Text == Lang.Tr("Exit")).PerformClick();
            else win.Close();
            Window? dialog = null;
            await WaitFor(() => (dialog = Application.Current.Windows.Cast<Window>()
                .SingleOrDefault(w => w != win && w.IsLoaded && w.IsVisible)) != null, "aviso de salida");
            dialog!.UpdateLayout();
            var option = Controls<CheckBox>(dialog).Single();
            Check(option.IsChecked == false && option.Content as string == "No volver a mostrar", "aviso optativo");
            option.IsChecked = remember;
            if (choice == "Minimize") SaveWindow(dialog, Path.Combine(data,"aviso.png"));
            Controls<Button>(dialog).Single(b => b.Content as string == Lang.Tr(choice))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(() => !Get<bool>("exitPending"), "finalizar aviso de salida");
        }

        win = Create(); win.Show(); await Idle();
        Call("Navigate", 4); win.UpdateLayout();
        Check(!Controls<TextBlock>(win).Any(t => t.Text == "Salir de la aplicación"), "sin botón de salida en preferencias");
        await Choose("Cancel", true);
        Check(win.IsVisible && !Get<Preferences>("prefs").SkipExitWarning, "cancelar no cambia preferencias");
        await Choose("Minimize", true);
        Check(!win.IsVisible && Get<Forms.NotifyIcon>("tray").Visible && !Get<bool>("closed"), "minimizar conserva la bandeja");
        win.Close();
        Check(Get<bool>("closed"), "salida sin repetir el aviso");

        win = Create(); win.Show(); await Idle();
        Check(Get<Preferences>("prefs").SkipExitWarning, "aviso desactivado al volver a abrir");
        Call("Navigate", 4); win.UpdateLayout();
        var toggle = Controls<CheckBox>(win).Single(c => AutomationProperties.GetName(c) == Lang.Tr("Ask before quitting"));
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Check(!Get<Preferences>("prefs").SkipExitWarning, "reactivar aviso");
        win.WindowState = WindowState.Minimized;
        await Choose("Keep running", false, true);
        Check(!win.IsVisible && !Get<bool>("closed"), "salida cancelada desde la bandeja");
        Call("Open"); await Idle();
        Call("Edit", null, "Salida"); await Idle(); win.UpdateLayout();
        Controls<Slider>(win).Single(s => AutomationProperties.GetName(s) == "Brillo").Value = 41;
        await WaitFor(() => bus.Values[16] == 41, "vista previa antes de cerrar");
        await Choose("Cancel", false);
        Check(bus.Values[16] == 41 && Get<bool>("editing"), "cancelar mantiene la edición");
        await Choose("Exit", true);
        Check(Get<bool>("closed") && bus.Values[16] == 80, "salir restaura la vista previa antes de cerrar");
        Check(Files.Load<Preferences>(Path.Combine(data,"preferencias.json")).SkipExitWarning, "recordar al confirmar la salida");
        Console.WriteLine("[SIMULADO] OK · Aviso de salida, bandeja, preferencias y restauración al salir.");
    }
}
