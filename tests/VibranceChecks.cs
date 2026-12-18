using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DisplayProfiles;

/// <summary>Pruebas aisladas. Tanto DDC/CI como NVIDIA usan dispositivos simulados.</summary>
public static class VibranceChecks
{
    private static readonly Display Panel = new("TEST-PANEL-NV", "TEST", "Pantalla de prueba",
        "Simulado", "Modo simulado", "TEST1", "SIMULADO", true, "TEST-EDID");

    private sealed class Rig : IVibrance, IBus
    {
        public readonly MonitorService Service;
        public int Level = 50, GpuWrites, DdcWrites;
        public uint Brightness = 40;
        public bool ReadOnly, Unavailable, IgnoreGpu, IgnoreDdc;
        public Action? BeforeMutation;

        public Rig() => Service = new MonitorService(_ => this, this);
        public Snapshot Capture() => Service.Capture(Panel);
        public string Capabilities() => "(vcp(10))";
        public Vcp Read(byte code, uint[] options)
        {
            Check(code == 0x10, "Digital Vibrance debe quedar fuera de la tabla VCP");
            return new(code, Brightness, 100, options);
        }
        public void Set(byte code, uint value)
        {
            Check(code == 0x10, "código VCP ajeno a la prueba");
            BeforeMutation?.Invoke();
            DdcWrites++;
            if (!IgnoreDdc) Brightness = value;
        }
        public void Dispose() { }

        public VibranceState Read(Display display)
        {
            Check(display == Panel, "la consulta GPU debe apuntar a la pantalla seleccionada");
            if (Unavailable) throw new IOException("Controlador simulado no disponible.");
            return new VibranceState(Level, !ReadOnly)
                { Raw=Level, Min=0, Max=100, Neutral=50, Output=8192 };
        }
        public void Set(Display display, int percent,VibranceState expected)
        {
            Check(expected==Read(display), "la última lectura debe coincidir con el original antes de escribir");
            Check(display == Panel && percent is >= 0 and <= 100, "destino y porcentaje de escritura GPU");
            BeforeMutation?.Invoke();
            GpuWrites++;
            if (!IgnoreGpu) Level = percent;
        }
    }

    private static Profile Plan(int? percent, uint? brightness = null)
    {
        var p = new Profile { MonitorId = Panel.Id, Name = "Prueba GPU", DigitalVibrance = percent };
        if (brightness is uint n) p.Values.Add(0x10, n);
        return p;
    }

    private sealed class AssertionFailure(string reason) : Exception("Digital Vibrance simulado · " + reason) { }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new AssertionFailure(reason);
    }

    // El motor puede rechazar en la validación previa o comunicar un fallo en el informe.
    private static void Reject(Func<Report> apply, string reason)
    {
        Report report;
        try { report = apply(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException) { return; }
        Check(!report.Success, reason);
    }

    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("DisplayProfiles-Vibrance-Simulado-");
        try
        {
            void Group(string name, Action<string> test)
            {
                test(root.CreateSubdirectory(name).FullName);
                Console.WriteLine($"[SIMULADO] OK · Digital Vibrance · {name}");
            }
            Group("Perfiles antiguos y controlador ausente", Legacy);
            Group("Importación, copia y límites", Profiles);
            Group("Solo GPU y restauración", path => RoundTrip(path, false));
            Group("Perfil combinado y restauración", path => RoundTrip(path, true));
            Group("DDC ausente y diagnóstico separado", NoMonitorBus);
            Group("Identidad y comprobaciones previas", Preflight);
            Group("Fallos de verificación y bloqueo", Failures);
        }
        finally
        {
            if (root.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) == true
                && root.Name.StartsWith("DisplayProfiles-Vibrance-Simulado-", StringComparison.Ordinal))
                root.Delete(recursive: true);
        }
    }

    private static void Legacy(string path)
    {
        string file = Path.Combine(path, "anterior.json");
        File.WriteAllText(file, """
            {"Id":"123456781234123412341234567890ab","MonitorId":"TEST-PANEL-NV","Name":"Anterior","Values":{"16":41},"Favorite":true}
            """);
        var legacy = Files.Load<Profile>(file);
        legacy.Validate();
        Check(legacy.DigitalVibrance == null && legacy.Copy().DigitalVibrance == null, "no inyectar un valor predeterminado");
        var rig = new Rig { Unavailable = true };
        var snapshot = rig.Capture();
        Check(legacy.Conflict(snapshot) == null && Plan(70).Conflict(snapshot) != null, "controlador ausente");
        var result = rig.Service.Apply(snapshot, legacy, path);
        Check(result.Success && rig.Brightness == 41 && rig.GpuWrites == 0, "aplicar perfil antiguo sin NVIDIA");
        rig.Unavailable = false;
        rig.Level = 89;
        Check(legacy.Matches(rig.Capture()), "un perfil sin vibrance ignora el valor actual de GPU");
        Check(rig.Service.Apply(rig.Capture(), legacy, path).Success && rig.Level == 89 && rig.GpuWrites == 0,
            "un perfil sin vibrance no modifica el controlador disponible");
    }

    private static void Profiles(string path)
    {
        var rig = new Rig();
        string file = Path.Combine(path, "perfil.json");
        foreach (int level in new[] { 0, 37, 100 })
        {
            var p = Plan(level);
            p.Validate();
            Files.Save(file, p);
            var loaded = Files.Load<Profile>(file);
            loaded.Validate();
            var copy = loaded.Copy();
            Check(loaded.DigitalVibrance == level && loaded.Values.Count == 0 && copy.Id != p.Id && copy.DigitalVibrance == level,
                "porcentaje opcional, exportación y copia");
            copy.DigitalVibrance = null;
            Check(loaded.DigitalVibrance == level, "copia independiente");
        }
        foreach (int invalid in new[] { -1, 101, int.MaxValue })
        {
            Files.Save(file, Plan(invalid, 42));
            var imported = Files.Load<Profile>(file);
            try { imported.Validate(); throw new InvalidOperationException("Porcentaje fuera del rango aceptado."); }
            catch (InvalidDataException) { }
        }
        File.WriteAllText(file, """{"DigitalVibrance":47.5}""");
        try { Files.Load<Profile>(file); throw new InvalidOperationException("El porcentaje debe ser entero."); }
        catch (JsonException) { }
        var snapshot = rig.Capture();
        var changed = snapshot with { Vibrance = new VibranceState(51, true) };
        Check(Plan(50).Matches(snapshot) && !Plan(50).Matches(changed) && !Plan(50, 41).Matches(snapshot),
            "la coincidencia debe comprobar cada ajuste incluido");
    }

    private static void RoundTrip(string path, bool mixed)
    {
        var rig = new Rig();
        var initial = rig.Capture();
        Check(initial.Vibrance is { Percent: 50, CanWrite: true } && rig.GpuWrites == 0 && rig.DdcWrites == 0,
            "captura de solo lectura");
        var p = Plan(mixed ? 72 : 0, mixed ? 41u : null);
        rig.BeforeMutation = () =>
        {
            var original = Files.Load<Profile>(Directory.GetFiles(path, "*-antes.json").Single());
            Check(original.DigitalVibrance == 50 && original.Values.Count == (mixed ? 1 : 0)
                && (!mixed || original.Values[0x10] == 40), "respaldo previo a la primera escritura");
        };
        var result = rig.Service.Apply(initial, p, path);
        rig.BeforeMutation = null;
        Check(result.Success && result.Vibrance is { Ok: true, Before: 50 } change && change.Requested == p.DigitalVibrance
            && change.After == p.DigitalVibrance && result.Results.Count == (mixed ? 1 : 0), "informe y relectura");
        var after = rig.Capture();
        Check(p.Matches(after) && rig.GpuWrites == 1 && rig.DdcWrites == (mixed ? 1 : 0), "escribir solo los campos elegidos");
        Check(rig.Service.Apply(after, p, path).Success && rig.GpuWrites == 1 && rig.DdcWrites == (mixed ? 1 : 0),
            "omitir duplicados");
        var backup = Files.Load<Profile>(Directory.GetFiles(path, "*-antes.json").Single());
        backup.Validate();
        Check(rig.Service.Apply(after, backup, path).Success && rig.Level == 50 && rig.Brightness == 40
            && rig.GpuWrites == 2 && rig.DdcWrites == (mixed ? 2 : 0), "restaurar desde JSON");
    }

    private static void NoMonitorBus(string path)
    {
        var rig = new Rig();
        int opens = 0;
        var gpu = new MonitorService(_ => { opens++; throw new IOException("Sin DDC/CI"); }, rig);
        var initial = gpu.Capture(Panel);
        Check(initial.Values.Count == 0 && initial.Error != null && Plan(72).Conflict(initial) == null,
            "no depender del bus del monitor para un ajuste exclusivo de la GPU");
        var result = gpu.Apply(initial, Plan(72), path);
        Check(result.Success && rig.Level == 72 && opens == 1 && rig.DdcWrites == 0,
            "aplicar sin volver a abrir el bus DDC");
        string output = Path.Combine(path, "diagnostico");
        Diagnostics.Export(output, initial);
        Check(Files.Load<Snapshot>(output + ".json").Vibrance == initial.Vibrance &&
            File.ReadAllText(output + ".csv").Contains(",NVIDIA Digital Vibrance (%),50,100") &&
            File.ReadAllText(output + ".md").Contains("## NVIDIA Digital Vibrance"),
            "identificar el origen del valor en los tres formatos");
    }

    private static void Preflight(string path)
    {
        var rig = new Rig();
        var snapshot = rig.Capture();
        var p = Plan(65, 42);
            var moved = snapshot with { Vibrance = snapshot.Vibrance! with { Output=256 } };
            Reject(() => rig.Service.Apply(moved, p, path), "la salida NVIDIA debe ser la misma aunque el porcentaje coincida");
        foreach (var bad in new[]
        {
            snapshot with { Monitor = Panel with { Id = "OTRO" } },
            snapshot with { Monitor = Panel with { Unique = false } },
            snapshot with { Vibrance = null },
            snapshot with { Vibrance = new VibranceState(50, false) }
        })
        {
            Check(p.Conflict(bad) != null, "pantalla equivocada o acceso de GPU insuficiente");
            Reject(() => rig.Service.Apply(bad, p, path), "rechazar incompatibilidad");
        }
        rig.Level = 59;
        Reject(() => rig.Service.Apply(snapshot, p, path), "detectar modificación externa del nivel");
        rig.Level = 50;
        rig.ReadOnly = true;
        Reject(() => rig.Service.Apply(snapshot, p, path), "detectar pérdida de acceso de escritura");
        rig.ReadOnly = false;
        rig.Unavailable = true;
        Reject(() => rig.Service.Apply(snapshot, p, path), "controlador perdido tras la captura");
        Check(rig.DdcWrites == 0 && rig.GpuWrites == 0, "no tocar DDC si la GPU falla en la comprobación previa");
    }

    private static void Failures(string path)
    {
        var rig = new Rig { IgnoreDdc = true };
        var failed = rig.Service.Apply(rig.Capture(), Plan(65, 41), Path.Combine(path, "ddc"));
        Check(!failed.Success && rig.DdcWrites == 1 && rig.GpuWrites == 0, "omitir la GPU tras fallo DDC");

        rig = new Rig { IgnoreGpu = true };
        var snapshot = rig.Capture();
        var result = rig.Service.Apply(snapshot, Plan(75), path);
        Check(!result.Success && result.Vibrance is { Ok: false } && rig.GpuWrites == 1 && rig.Level == 50,
            "detenerse ante discrepancia GPU");
        var restarted = new MonitorService(_ => rig, rig);
        Reject(() => restarted.Apply(snapshot, Plan(75), path), "bloqueo tras discrepancia de lectura");
        Check(rig.GpuWrites == 1, "sin reintento de escritura tras discrepancia");
        Check(restarted.Apply(snapshot, Plan(null, 41), path).Success && rig.Brightness == 41,
            "el bloqueo de GPU no debe impedir perfiles DDC");
    }
}
