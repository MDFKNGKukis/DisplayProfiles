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
        var initial = new Preferences();
        Check(initial.Auto && initial.Rules.Count == 0, "reglas activas por defecto con lista vacía");
        Check(System.Text.Json.JsonSerializer.Deserialize<Preferences>("""{"Auto":false}""")?.Auto == false,
            "respetar la desactivación guardada");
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

        var low = new AppRule { ProfileId = "eco", Battery = new(0, 20) };
        var mid = new AppRule { ProfileId = "standby", Battery = new(21, 70, false) };
        AppRule? Power(BatteryStatus state, AppRule? active = null) => state.Select([low, mid], active, _=>true);
        Check(!low.Battery.Overlaps(mid.Battery) && mid.Battery.Overlaps(new(70, 95)), "rangos inclusivos sin solaparse");
        Check(Power(new(true, 0, false)) == low && Power(new(true, 20, false)) == low, "límites de batería");
        Check(Power(new(true, 21, false)) == mid && Power(new(true, 21, true)) == mid, "rango con o sin cargador");
        Check(Power(new(true, 71, false)) == null && Power(new(true, 5, true), low) == null, "fin de rango y conexión");
        Check(Power(BatteryStatus.Decode(0, 255, 0), low) == low && Power(BatteryStatus.Decode(255, 0, 0)) == null,
            "lectura desconocida no inicia ni interrumpe una regla");
        Check(Power(BatteryStatus.Decode(0, 15, 255)) == null && Power(BatteryStatus.Decode(0, 15, 255), low) == low,
            "estado desconocido del cargador");
        Check(Power(BatteryStatus.Decode(128, 12, 0)) == null && Power(new(false, 15, false)) == null,
            "equipo sin batería o de escritorio");
        Check(BatteryStatus.Decode(0, 20, 0).Select([low], null, _=>false) == null, "perfil de otra pantalla");
        Check(RuleFilter.Select([low,a], running, "a.exe") == a, "batería no participa en la detección de procesos");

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
            var battery = own with { Exe = "", Battery = new(0,20) };
            Check(one.SetRules(true, []) == null && !one.IsPolling, "reposo sin reglas con interruptor activo");
            one.Pause();
            one.Resume();
            Check(!one.IsPolling, "reanudar sin reglas no inicia el muestreo");
            Check(one.SetRules(false,[battery]) == null, "regla sin ejecutable");
            Check(one.SetRules(false,[battery with { Battery = new(70,20) }]) != null &&
                one.SetRules(false,[battery with { Battery = new(-1,100) }]) != null &&
                one.SetRules(false,[battery with { Battery = new(0,101) }]) != null &&
                one.SetRules(false,[battery with { Exe = own.Exe }]) != null, "rechazar reglas de batería inválidas");
            Check(one.SetRules(true, [own with { Exe = "*.exe" }]) != null, "sin comodines");
            Check(one.SetRules(true, [own]) == null && one.IsPolling, "activar regla de prueba");
            one.Pause();
            one.Resume();
            guard.Start();
            Dispatcher.PushFrame(frame);
            Check(error == null && trace.Count == 1 && trace[0] == "self", error ?? "detectar el propio ejecutable");
            Check(one.SetRules(true, []) == null && !one.IsPolling && trace.Count == 2 && trace[1] == null,
                "retirar la última regla detiene el muestreo y restaura la sesión");
            Check(one.SetRules(false, [own]) == null && !one.IsPolling && trace.Count == 2, "sin restauración repetida ni muestreo al desactivar");
        }
        finally
        {
            guard.Stop();
            first.Close();
            second.Close();
        }
    }
}
