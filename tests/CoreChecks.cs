using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayProfiles;

/// <summary>No test in this class opens a physical monitor. All buses are injected.</summary>
public static class CoreChecks
{
    private static readonly Display Panel = new("TEST-PANEL-001", "LEN66AA", "Y25-25", "Simulado",
        "Modo ficticio", "TEST1", "SIMULADO", true, "SIMULADO");
    private static readonly Display Other = Panel with { Product = "TEST", Model = "Otro", Id = "TEST-PANEL-002" };
    private static readonly byte[] Forbidden = [0x01,0x04,0x05,0x06,0x08,0x0A,0x60,0xB0,0xB7,0xCA,0xD6,0xF7,0xF8];
    private const string Capabilities = "(prot(monitor)vcp(10 12 14(01 05 06 08 0B) 16 18 1A 87 8A " +
        "02 AC AE DF E0(00 01 02) EA EB EF F9 01 04 05 06 08 0A 60 B0 B7 CA D6 F7 F8))";

    private sealed class Simulated
    {
        public readonly Dictionary<byte, uint> Values = new()
        {
            [0x10] = 40, [0x12] = 55, [0x14] = 6, [0x16] = 32, [0x18] = 33, [0x1A] = 34,
            [0x87] = 5, [0x8A] = 50, [0x02] = 1, [0xAC] = 6, [0xAE] = 9, [0xE0] = 2
        };
        public string? Caps = Capabilities;
        public int TransientFailures, CapsRequests;
        public readonly List<byte> Reads = [];
        public readonly List<(byte Code, uint Value)> Writes = [];
        public int Opened, Closed;
        public bool IgnoreSet;
        public Action<byte>? BeforeSet, AfterSet, BeforeRead;
        public MonitorService Service => new(_ => new Bus(this));
        public Snapshot Capture() => Service.Capture(Panel);

        private sealed class Bus : IBus
        {
            private readonly Simulated state;
            public Bus(Simulated state)
            {
                this.state = state;
                state.Opened++;
            }
            public string Capabilities()
            {
                if(++state.CapsRequests <= state.TransientFailures) throw new IOException("0xC0262589 · Simulado");
                return state.Caps ?? throw new IOException("Sin respuesta simulada.");
            }
            public Vcp Read(byte code, uint[] options)
            {
                state.Reads.Add(code);
                state.BeforeRead?.Invoke(code);
                return state.Values.TryGetValue(code, out var n)
                    ? new(code, n, 100, options)
                    : new(code, null, null, options, "Simulado, \"sin respuesta\"");
            }
            public void Set(byte code, uint value)
            {
                state.Writes.Add((code, value));
                state.BeforeSet?.Invoke(code);
                if (!state.IgnoreSet) state.Values[code] = value;
                state.AfterSet?.Invoke(code);
            }
            public void Dispose() => state.Closed++;
        }
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Prueba simulada fallida · " + reason);
    }

    private static void Reject<T>(Action run, string reason) where T : Exception
    {
        try { run(); }
        catch (T) { return; }
        throw new InvalidOperationException("Se aceptó una operación inválida · " + reason);
    }

    private static Profile Plan(params (byte Code, uint Value)[] values) =>
        new() { Name = "Prueba ñ", MonitorId = Panel.Id, Values = values.ToDictionary(v => v.Code, v => v.Value) };

    private static Snapshot Replace(Snapshot s, byte code, uint? value) =>
        s with { Values = s.Values.Select(f => f.Code == code ? f with { Value = value } : f).ToList() };

    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("DisplayProfiles-Simulado-");
        try
        {
            void Group(string title, Action<string> run)
            {
                string path = Directory.CreateDirectory(Path.Combine(root.FullName, title)).FullName;
                run(path);
                Console.WriteLine("[SIMULADO] OK · " + title);
            }
            Group("Capacidades y lectura prudente", CapabilitiesChecks);
            Group("Perfil e identidad de pantalla", ProfileChecks);
            Group("JSON e importación", FileChecks);
            Group("Aplicación, verificación y restauración", ApplyChecks);
            Group("Fallos y bloqueo persistente", FailureChecks);
            Group("Cambios externos, dependencias y cancelación", RaceChecks);
            Group("Serialización del canal DDC simulado", SerializationChecks);
            Group("Comparación OSD y exportación", DiagnosisChecks);
        }
        finally
        {
            if (root.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) == true
                && root.Name.StartsWith("DisplayProfiles-Simulado-", StringComparison.Ordinal))
                root.Delete(recursive: true);
        }
    }

    private static void CapabilitiesChecks(string path)
    {
        var table = Catalog.Parse("(VCP(10 14(01 05 0b) 1a))");
        Check(table.Count == 3 && table[0x14].SequenceEqual(new uint[] { 1, 5, 11 }) && table[0x1A].Length == 0, "hexadecimal");
        foreach (var caps in new[] { "", "(model(x))", "vcp(10 12", "vcp(10 14(01 02", "vcp(10 zz)" })
            Check(Catalog.Parse(caps).Count == 0, "cadena truncada o con formato incorrecto");
        var sim = new Simulated();
        var s = sim.Service.Capture(Panel, full: true);
        Check(sim.Reads.Contains(0xDF) && !sim.Reads.Intersect(Forbidden).Any(), "excluir comandos sensibles");
        Check(s.Find(0xDF)?.Error != null && s.Find(0x10)?.Value == 40 && s.Find(0x10)?.Max == 100, "conservar errores y máximos");
        Check(Catalog.Accepts(s, 0x10, 0) && Catalog.Accepts(s, 0x10, 100) && !Catalog.Accepts(s, 0x10, 101), "rango continuo");
        Check(Catalog.Accepts(s, 0x14, 11) && !Catalog.Accepts(s, 0x14, 7), "valor discreto");
        var f = s.Find(0x10)!;
        foreach (var invalid in new[] { f with { Max = 0 }, f with { Max = 65536 }, f with { Max = null },
            f with { Value = null }, f with { Value = 101 }, f with { Momentary = true }, f with { Options = [1, 2] } })
            Check(!Catalog.Accepts(s with { Values = [invalid] }, 0x10, 1), "lectura incoherente o momentánea");
        Check(Catalog.Label(Panel, 0xE0) != Catalog.Label(Other, 0xE0) && !Catalog.Allowed(Other, 0xE0), "no generalizar Lenovo");
        sim.Reads.Clear();
        sim.Caps = null;
        var limited = sim.Capture();
        Check(limited.Error != null && sim.Reads.SequenceEqual(new byte[] { 0x10 }), "sin capacidades");
        Reject<InvalidOperationException>(() => sim.Service.Apply(limited, Plan((0x10, 41)), path), "sin capacidades");
        Check(sim.Opened == sim.Closed && sim.Writes.Count == 0, "cierre del bus y solo lectura");
        var transient = new Simulated { TransientFailures=1 };
        Check(transient.Capture().Error==null && transient.CapsRequests==2 && transient.Writes.Count==0, "recuperar lectura de capacidades");
        var persistent = new Simulated { TransientFailures=3 };
        Check(persistent.Capture().Error!=null && persistent.CapsRequests==2 && persistent.Writes.Count==0, "limitar reintentos de lectura");
        var missing = new MonitorService(_ => throw new IOException("Simulación de desconexión."));
        Reject<IOException>(() => missing.Capture(Panel), "desconexión");
    }

    private static void ProfileChecks(string path)
    {
        var sim = new Simulated();
        var s = sim.Capture();
        var p = Plan((0x10, 44));
        p.Favorite = true;
        p.Validate();
        var clone = p.Copy();
        clone.Values[0x10] = 33;
        clone.Validate();
        Check(clone.Id != p.Id && clone.Name != p.Name && clone.MonitorId == p.MonitorId && p.Values[0x10] == 44, "copia independiente");
        Check(p.Conflict(s) == null && p.Conflict(null) != null, "monitor presente");
        Check(p.Conflict(s with { Monitor = Panel with { Device = "TEST2" } }) == null, "identidad estable");
        foreach (var d in new[] { Other, Panel with { Unique = false }, Panel with { Id = "TEST-OTRO" } })
            Reject<InvalidOperationException>(() => sim.Service.Apply(s with { Monitor = d }, p, path), "monitor incompatible");
        Reject<InvalidOperationException>(() => sim.Service.Apply(s, Plan((0x10, 101)), path), "fuera de rango");
        foreach (byte code in Forbidden.Concat(new byte[] { 0x72, 0xEF, 0xFF }))
            Reject<InvalidDataException>(() => sim.Service.Apply(s, Plan((code, 1)), path), $"código 0x{code:X2}");
        Reject<InvalidDataException>(() => Plan().Validate(), "perfil vacío");
        Reject<InvalidDataException>(() => Plan((0x10, 65536)).Validate(), "valor de más de 16 bits");
        foreach (string name in new[] { " ", "ruta\n", new string('a', 65) })
        {
            clone.Name = name;
            Reject<InvalidDataException>(clone.Validate, "nombre");
        }
        clone.Name = "Prueba";
        clone.MonitorId = "";
        Reject<InvalidDataException>(clone.Validate, "ID de monitor vacío");
        clone.MonitorId = Panel.Id;
        clone.Id = "inválido";
        Reject<InvalidDataException>(clone.Validate, "ID de perfil");
        Check(sim.Opened == 1 && sim.Closed == 1 && sim.Writes.Count == 0, "rechazar antes de abrir el bus");
    }

    private static void FileChecks(string path)
    {
        string json = Path.Combine(path, "perfil.json");
        var p = Plan((0x10, 51), (0x12, 62));
        p.Favorite = true;
        Files.Save(json, p);
        var loaded = Files.Load<Profile>(json);
        loaded.Validate();
        Check(loaded.Favorite && loaded.Name == p.Name && loaded.Id == p.Id && loaded.Values[0x12] == 62, "importar JSON");
        loaded.Name = "Renombrado";
        Files.Save(json, loaded);
        Check(Files.Load<Profile>(json).Name == loaded.Name && Files.Load<Profile>(json + ".bak").Name == p.Name, "reemplazo seguro");
        string huge = new('X', 1_048_577);
        Reject<InvalidDataException>(() => Files.Save(json, huge), "escritura demasiado grande");
        Check(Files.Load<Profile>(json).Name == loaded.Name && Directory.GetFiles(path, "*.tmp").Length == 0, "conservar original al fallar");
        string bad = Path.Combine(path, "inválido.json");
        File.WriteAllText(bad, huge);
        Reject<InvalidDataException>(() => Files.Load<Profile>(bad), "lectura demasiado grande");
        foreach (string data in new[] { "{", """{"CampoAjeno":42}""", """{"Name":"1","Name":"2"}""",
            """{"Name":null}""", """{"Values":{"16":-1}}""", """{"Values":{"16":1,"16":2}}""" })
        {
            File.WriteAllText(bad, data);
            Reject<JsonException>(() => Files.Load<Profile>(bad), "JSON corrupto, repetido o desconocido");
        }
        Files.Save(bad, Plan((0xD6, 1)));
        Reject<InvalidDataException>(() => Files.Load<Profile>(bad).Validate(), "importar comando prohibido");
    }

    private static void ApplyChecks(string path)
    {
        var sim = new Simulated();
        var before = sim.Capture();
        var plan = Plan((0x12, 54), (0x10, 41));
        bool savedBefore = false;
        sim.BeforeSet = code =>
        {
            if (sim.Writes.Count == 1)
                savedBefore = Directory.GetFiles(path, "*-antes.json").Length == 1 && Directory.GetFiles(path, "blocked-*.txt").Length == 1;
        };
        var result = sim.Service.Apply(before, plan, path);
        Check(savedBefore && result.Success && result.Results.Count == 2, "guardar antes de escribir");
        Check(result.Results.All(x => x.Before != x.Requested && x.Requested == x.After && x.Ok), "lectura posterior");
        Check(sim.Writes.Count == 2 && sim.Values[0x10] == 41 && sim.Values[0x12] == 54, "aplicar selección");
        Check(Directory.GetFiles(path, "*-resultado.json").Length == 1 && Directory.GetFiles(path, "blocked-*").Length == 0, "informe y desbloqueo");
        var restore = Files.Load<Profile>(Directory.GetFiles(path, "*-antes.json").Single());
        Check(restore.Values.Count == 2 && restore.Values[0x10] == 40 && restore.Values[0x12] == 55, "respaldo exacto");
        var after = sim.Capture();
        var skip = sim.Service.Apply(after, plan, path);
        Check(skip.Success && sim.Writes.Count == 2 && Directory.GetFiles(path, "*-antes.json").Length == 1, "omitir escrituras redundantes");
        Check(sim.Service.Apply(after, restore, path).Success && sim.Values[0x10] == 40 && sim.Values[0x12] == 55, "restauración");
        Check(sim.Opened == sim.Closed && sim.Writes.Count == 4, "gestión del bus");
        Console.WriteLine($"[SIMULADO] Ciclo aplicar, repetir y restaurar · {sim.Reads.Count} lecturas, {sim.Writes.Count} escrituras, {sim.Closed}/{sim.Opened} cierres");
    }

    private static void FailureChecks(string path)
    {
        foreach (bool throws in new[] { false, true })
        {
            string dir = Path.Combine(path, throws ? "error" : "sin-efecto");
            var sim = new Simulated { IgnoreSet = true };
            if (throws) sim.BeforeSet = _ => throw new IOException("Error simulado.");
            var plan = Plan((0x10, 41), (0x12, 56));
            var s = sim.Capture();
            var result = sim.Service.Apply(s, plan, dir);
            Check(!result.Success && result.Results.Count == 2 && result.Results.All(x => !x.Ok), "registrar error y omisión");
            Check(sim.Writes.Count == 1 && Directory.GetFiles(dir, "blocked-*.txt").Length == 1, "detener lote y bloquear");
            Reject<IOException>(() => sim.Service.Apply(s, plan, dir), "reintento tras fallo");
            Check(sim.Writes.Count == 1 && sim.Opened == sim.Closed, "sin reintentos ocultos");
        }
        var unavailable = new Simulated();
        string file = Path.Combine(path, "archivo-no-directorio");
        File.WriteAllText(file, "Prueba");
        Reject<IOException>(() => unavailable.Service.Apply(unavailable.Capture(), Plan((0x10, 41)), file), "sin lugar para respaldo");
        Check(unavailable.Writes.Count == 0 && unavailable.Opened == unavailable.Closed, "no escribir sin respaldo");
        var lost = new Simulated();
        lost.BeforeRead = _ => { if (lost.Writes.Count > 0) throw new IOException("Desconexión simulada."); };
        var report = lost.Service.Apply(lost.Capture(), Plan((0x10, 41), (0x12, 56)), Path.Combine(path, "pérdida"));
        Check(!report.Success && report.Results[0].After == null && lost.Writes.Count == 1 && lost.Opened == lost.Closed,
            "abortar si la pantalla se desconecta durante la verificación");
    }

    private static void RaceChecks(string path)
    {
        var sim = new Simulated();
        var s = sim.Capture();
        var plan = Plan((0x10, 41), (0x12, 56));
        var differentMax = s with { Values = s.Values.Select(f => f.Code == 0x10 ? f with { Max = 90 } : f).ToList() };
        Reject<IOException>(() => sim.Service.Apply(differentMax, plan, path), "cambio del máximo antes de escribir");
        sim.Values[0x12]++;
        Reject<IOException>(() => sim.Service.Apply(s, plan, path), "captura obsoleta");
        sim.Values[0x12]--;
        Reject<InvalidOperationException>(() => sim.Service.Apply(s, Plan((0x16, 39)), path), "RGB sin modo usuario");
        using var cancel = new CancellationTokenSource();
        sim.BeforeRead = _ => cancel.Cancel();
        Reject<OperationCanceledException>(() => sim.Service.Capture(Panel, token: cancel.Token), "cancelar captura");
        sim.BeforeRead = null;
        Reject<OperationCanceledException>(() => sim.Service.Apply(s, plan, path, cancel.Token), "cancelar antes del lote");
        Check(sim.Writes.Count == 0 && sim.Opened == sim.Closed, "sin efectos al cancelar");
        int seen = 0;
        sim.BeforeRead = code => { if (code == 0x10 && ++seen == 2) sim.Values[code]++; };
        Check(!sim.Service.Apply(s, plan, path).Success && sim.Writes.Count == 0, "cambio de OSD tras prelectura");
        var next = new Simulated();
        using var stop = new CancellationTokenSource();
        next.AfterSet = _ => stop.Cancel();
        var interrupted = next.Service.Apply(next.Capture(), plan, path, stop.Token);
        Check(!interrupted.Success && next.Writes.Count == 1 && interrupted.Results.First().Ok && !interrupted.Results.Last().Ok,
            "verificar el primer cambio y cancelar el resto");
        var linked = new Simulated();
        linked.AfterSet = _ => linked.Values[0x12] = 60;
        var dependency = linked.Service.Apply(linked.Capture(), plan, path);
        Check(!dependency.Success && linked.Writes.Count == 1 && linked.Values[0x12] == 60, "no sobrescribir ajuste dependiente");
        var late = new Simulated();
        late.AfterSet = c => { if(c==0x12) late.Values[0x10]=39; };
        string sub=Path.Combine(path,"dependencia-tardia");
        var lateResult=late.Service.Apply(late.Capture(),plan,sub);
        Check(!lateResult.Success && lateResult.Results[0].After==39 && Directory.GetFiles(sub,"blocked-*.txt").Length==1,
            "verificar interacciones al final de la secuencia");
    }

    private static void SerializationChecks(string path)
    {
        using var entered = new ManualResetEventSlim();
        using var starting = new ManualResetEventSlim();
        using var inside = new ManualResetEventSlim();
        var first = new Simulated { Caps = "vcp(10)" };
        var second = new Simulated { Caps = "vcp(10)" };
        bool overlap = false;
        first.BeforeRead = _ =>
        {
            entered.Set();
            Check(starting.Wait(2000), "iniciar la segunda lectura");
            overlap = inside.Wait(80);
        };
        second.BeforeRead = _ => inside.Set();
        var contender = Task.Factory.StartNew(() =>
        {
            Check(entered.Wait(2000), "iniciar la primera lectura");
            starting.Set();
            return second.Capture();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try { first.Capture(); }
        finally { contender.GetAwaiter().GetResult(); }
        Check(!overlap && inside.IsSet && first.Closed == 1 && second.Closed == 1, "dos lecturas en serie");
    }

    private static void DiagnosisChecks(string path)
    {
        var sim = new Simulated();
        var a = sim.Service.Capture(Panel, full: true);
        var b = Replace(a, 0x10, 42);
        Check(Diagnostics.Compare(a, a).Count == 0 && Diagnostics.Compare(a, b).Single().Confidence == "Candidato", "A-B");
        var d = Diagnostics.Compare(a, b, a).Single();
        Check(d.Vcp == "10" && d.Initial == 40 && d.Changed == 42 && d.Restored == 40 && d.Confidence.StartsWith("Alta"), "A-B-A");
        var related = Diagnostics.Compare(a, Replace(b, 0x12, 52), a);
        Check(related.Count == 2 && related.All(x => x.Confidence.StartsWith("Media")), "dependencias");
        Check(Diagnostics.Compare(a, b, b).Single().Confidence == "No restaurado", "restauración fallida");
        Check(Diagnostics.Compare(a, Replace(a, 0x10, null), a).Single().Confidence == "Lectura incompleta", "lectura perdida");
        Check(Diagnostics.Compare(a, Replace(a, 0xAC, 12), a).Single().Confidence.StartsWith("Volátil"), "código volátil");
        Reject<InvalidDataException>(() => Diagnostics.Compare(a, b, a with { Monitor = Other }), "comparar monitores distintos");
        string prefix = Path.Combine(path, "captura");
        Diagnostics.Export(prefix, a);
        var imported = Files.Load<Snapshot>(prefix + ".json");
        Check(imported.Monitor == a.Monitor && imported.Capabilities == a.Capabilities && imported.Find(0x10)?.Value == 40,
            "recargar captura");
        Check(File.ReadAllText(prefix + ".csv").Contains("\"\"sin respuesta\"\"") &&
            File.ReadAllText(prefix + ".md").Contains(a.Capabilities), "CSV y Markdown");
    }
}
