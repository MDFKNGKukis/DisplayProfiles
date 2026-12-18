using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace DisplayProfiles;

public static class AutomationChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Automatización · " + reason);
    }

    public static void Run()
    {
        var a = new AppRule { Exe = "a.exe", ProfileId = "a", Priority = 2 };
        var b = new AppRule { Exe = "b.exe", ProfileId = "b", Priority = 2 };
        var c = b with { ForegroundOnly = true, ProfileId = "c" };
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "A.exe", "b.exe" };
        Check(RuleFilter.Select([a, b], running, null) == a, "orden de empate");
        Check(RuleFilter.Select([a, b], running, "B.exe") == b, "preferencia de primer plano");
        Check(RuleFilter.Select([a, b, c], running, "B.exe") == c, "regla más específica");
        Check(RuleFilter.Select([c], running, "A.exe") == null, "excluir aplicación en segundo plano");
        Check(RuleFilter.Select([a, c with { Priority = 1 }], running, "b.exe") == a, "prioridad explícita");
        Check(RuleFilter.Select([], running, null) == null, "sin reglas");

        var filter = new RuleFilter();
        Check(!filter.Observe(a) && !filter.Observe(null) && !filter.Observe(b), "ignorar destellos");
        Check(filter.Observe(b with { }) && filter.Active == b, "reconocer regla estable");
        Check(!filter.Observe(b) && !filter.Observe(null) && !filter.Observe(b), "sin duplicación");
        Check(!filter.Observe(a) && filter.Observe(a) && filter.Active == a, "relevo directo");
        Check(!filter.Observe(null), "esperar antes de restaurar");
        filter.ForgetPending();
        Check(!filter.Observe(null) && filter.Observe(null) && filter.Active == null, "restaurar tras pausa");
        Check(!filter.Observe(null), "restaurar solo una vez");

        Exception? failure = null;
        var sta = new Thread(() =>
        {
            try { NativeChecks(); }
            catch (Exception e) { failure = e; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Check(sta.Join(TimeSpan.FromSeconds(16)), "tiempo agotado en ventana de prueba");
        if (failure is not null) throw new InvalidOperationException("Validación nativa de automatización.", failure);
    }

    private static void NativeChecks()
    {
        // Only the test windows own these transient registrations. No keyboard input or hardware writes.
        var first = new Window { ShowInTaskbar = false };
        var second = new Window { ShowInTaskbar = false };
        var frame = new DispatcherFrame();
        var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        guard.Tick += (_, _) => frame.Continue = false;
        var trace = new List<string?>();
        string? error = null;
        int owner = Environment.CurrentManagedThreadId;
        void Changed(AppRule? rule)
        {
            if (Environment.CurrentManagedThreadId != owner) error = "Evento fuera del hilo de interfaz.";
            trace.Add(rule?.ProfileId);
            frame.Continue = false;
        }
        void Failed(string message) { error = message; frame.Continue = false; }
        try
        {
            using var one = new AutomationService(first, _ => { }, Changed, Failed);
            using var two = new AutomationService(second, _ => { }, Changed, Failed);
            var x = new HotkeyBinding { Gesture = "Ctrl+Alt+Shift+F23", Action = "next" };
            var y = x with { Gesture = "Ctrl+Alt+Shift+F22", Action = "previous" };
            Check(one.SetHotkeys([x with { Gesture = "Ctrl+F12" }]) != null, "proteger F12");
            Check(one.SetHotkeys([x, x with { Gesture = "Shift+alt+ctrl+f23" }]) != null, "duplicado normalizado");
            Check(one.SetHotkeys([x with { Action = "profile" }]) != null, "rechazar perfil vacío");
            Check(one.SetHotkeys([x]) == null, "registro global");
            Check(one.SetHotkeys([x with { Action = "default" }]) == null, "reasignación");
            Check(two.SetHotkeys([y, x]) != null, "conflicto entre ventanas");
            Check(one.SetHotkeys([x, y]) == null, "revertir lote incompleto");
            Check(one.SetHotkeys([]) == null && two.SetHotkeys([x]) == null, "liberar atajo");
            two.Dispose();
            Check(one.SetHotkeys([x]) == null && one.SetHotkeys([]) == null, "liberar al cerrar");

            var own = new AppRule { Exe = Path.GetFileName(Environment.ProcessPath!), ProfileId = "self" };
            Check(one.SetRules(true, [own with { Exe = "*.exe" }]) != null, "sin comodines");
            Check(one.SetRules(true, [own]) == null, "activar regla de prueba");
            one.Pause();
            one.Resume();
            guard.Start();
            Dispatcher.PushFrame(frame);
            Check(error == null && trace.Count == 1 && trace[0] == "self", error ?? "detectar el propio ejecutable");
            Check(one.SetRules(false, [own]) == null && trace.Count == 2 && trace[1] == null, "fin de sesión");
            Check(one.SetRules(false, []) == null && trace.Count == 2, "sin restauración repetida");
        }
        finally
        {
            guard.Stop();
            first.Close();
            second.Close();
        }
    }
}
