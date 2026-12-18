using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DisplayProfiles;

/// <summary>Panel integrado simulado. El lector de Windows y el bus DDC/CI se inyectan juntos.</summary>
public static class PanelChecks
{
    private static readonly Display Screen = new("TEST-INTERNO-001", "TEST0001", "Panel de prueba",
        "eDP", "Simulado", "TEST1", @"DISPLAY\TEST0001\4&ABC&0&UID123", true, "EDID-PRUEBA")
        { IsInternal = true };

    private sealed class Rig : IPanelBrightness, IBus
    {
        public bool DdcAvailable, Blocked, Offline, IgnoreWrite, KeyboardChange;
        public int Level = 40, Reads, Writes, BusOpens, DdcWrites;
        public int[] Levels = [0, 15, 40, 75, 100];
        public string Instance = Screen.Instance + "_0";
        public uint Contrast = 55;
        public Action? BeforeWrite;
        public readonly System.Collections.Generic.Queue<int> Delayed=[];
        public MonitorService Service => new(_ =>
        {
            BusOpens++;
            if (!DdcAvailable) throw new IOException("No hay DDC/CI en el panel simulado.");
            return this;
        }, panel: this);

        public PanelState Read(Display d)
        {
            Reads++;
            Check(d == Screen, "pantalla de destino incorrecta");
            if (Offline) throw new IOException("El proveedor de Windows no respondió.");
            // Cada consulta de Windows devuelve su propio array, incluso sin cambios de nivel.
            return new PanelState(Delayed.TryDequeue(out int delayed)?delayed:Level, [.. Levels], !Blocked) { InstanceName = Instance };
        }
        public void Set(Display d, int percent, PanelState expected,Action beforeWrite)
        {
            if(KeyboardChange)throw new IOException("Cambio de brillo antes de escribir.");
            beforeWrite();
            Writes++;
            Check(d == Screen && expected.InstanceName == Instance && expected.Percent == Level &&
                !Offline && !Blocked && Levels.Contains(percent), "escritura en una instancia o nivel inválido");
            BeforeWrite?.Invoke();
            if (!IgnoreWrite) Level = percent;
        }
        public string Capabilities() => "(vcp(10 12))";
        public Vcp Read(byte code, uint[] options) => new(code, code == 0x12 ? Contrast : 61u, 100, options);
        public void Set(byte code, uint value)
        {
            DdcWrites++;
            Check(code == 0x12, "el brillo del panel se envió por DDC/CI");
            BeforeWrite?.Invoke();
            Contrast = value;
        }
        public void Dispose() { }
    }

    private static Profile Plan(int? brightness, uint? contrast = null)
    {
        var profile = new Profile { Name = "Panel simulado", MonitorId = Screen.Id, PanelBrightness = brightness };
        if (contrast.HasValue) profile.Values[0x12] = contrast.Value;
        return profile;
    }

    private static void Check(bool valid, string reason)
    {
        if (!valid) throw new Exception("Prueba de brillo integrado · " + reason);
    }

    private static void Reject(Func<Report> action, string reason)
    {
        Report result;
        try { result = action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return; }
        Check(!result.Success, reason);
    }

    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("DisplayProfiles-Panel-Simulado-");
        try
        {
            void Group(string title, Action<string> test)
            {
                test(root.CreateSubdirectory(title).FullName);
                Console.WriteLine($"[SIMULADO] OK · Pantalla integrada · {title}");
            }
            Group("Perfiles y niveles discretos", Profiles);
            Group("Identidad, rutas y salida integrada", Routes);
            Group("Captura sin DDC y restauración", path => RoundTrip(path, false));
            Group("Brillo de Windows y contraste DDC", path => RoundTrip(path, true));
            Group("Cambio externo y pérdida de identidad", Preflight);
            Group("Proveedor ausente y solo lectura", Unavailable);
            Group("Verificación y bloqueo independiente", Failure);
            Group("Lecturas retrasadas 12-100-71-100 y recuperación selectiva", DelayedPanel);
            Group("Edición temporal y teclas de brillo", LivePanel);
        }
        finally
        {
            if (root.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) == true
                && root.Name.StartsWith("DisplayProfiles-Panel-Simulado-", StringComparison.Ordinal))
                root.Delete(recursive: true);
        }
    }

    private static void Routes(string path)
    {
        foreach (uint kind in new uint[] {6,11,13,0x80000000,0x8000000B})
            Check(Displays.InternalOutput(kind),"panel interno LVDS, eDP, UDI o interno");
        foreach (uint kind in new uint[] {0,4,5,10,12,16,17,18,uint.MaxValue})
            Check(!Displays.InternalOutput(kind),"un conector externo o virtual no debe usar WMI");
        var id = Screen.Instance;
        Check(Displays.Identifiable(false,true,id) && !Displays.Identifiable(false,false,id)
            && !Displays.Identifiable(false,true,@"DISPLAY\TEST\")
            && Displays.Identifiable(true,false,id),"excepción de serie solo para ruta interna completa");
        foreach (var name in new[] { id, id+"_0", id.ToLowerInvariant()+"_12" })
            Check(WindowsPanelBrightness.MatchesInstance(id,name),"correlación de instancia de Windows");
        foreach (var name in new[] { id+"4_0", id+"_", id+"_0_x", @"DISPLAY\TEST0001\otra_0", "" })
            Check(!WindowsPanelBrightness.MatchesInstance(id,name),"rechazar coincidencia parcial de la ruta");
        var external=Screen with { Id="EXTERNA-2",Device="TEST2",Instance="OTHER",IsInternal=false };
        Check(Displays.CheckRoutes([Screen,external]).All(x=>x.Unique),"dos monitores independientes");
        Check(Displays.CheckRoutes([Screen,external with { Device=Screen.Device }]).All(x=>!x.Unique),
            "no escribir con pantallas duplicadas");
        Check(Displays.CheckRoutes([Screen,external with { Instance=id }]).All(x=>!x.Unique),
            "no escribir con varias rutas hacia el mismo panel");
        var rig=new Rig();
        var snap=rig.Service.Capture(Screen);
        var prefix=Path.Combine(path,"lectura");
        Diagnostics.Export(prefix,snap);
        Check(Files.Load<Snapshot>(prefix+".json").Panel?.Percent==40 &&
            File.ReadAllText(prefix+".csv").Contains("Brillo de Windows (%),40") &&
            File.ReadAllText(prefix+".md").Contains("Niveles WMI"),"diagnóstico separado de los códigos VCP");
    }

    private static void Profiles(string path)
    {
        var rig = new Rig();
        var service = rig.Service;
        var snapshot = service.Capture(Screen);
        string file = Path.Combine(path, "perfil.json");
        foreach (int value in rig.Levels)
        {
            Files.Save(file, Plan(value));
            var loaded = Files.Load<Profile>(file);
            loaded.Validate();
            var copy = loaded.Copy();
            Check(copy.Id != loaded.Id && copy.PanelBrightness == value && copy.Conflict(snapshot) == null &&
                loaded.Matches(snapshot) == (rig.Level == value), "copia, coincidencia y valores admitidos");
        }
        foreach (int value in new[] { -1, 101 })
        {
            Files.Save(file, Plan(value, 58));
            try { Files.Load<Profile>(file).Validate(); throw new Exception("Se aceptó un porcentaje fuera de rango."); }
            catch (InvalidDataException) { }
        }
        File.WriteAllText(file, """{"PanelBrightness":14.5}""");
        try { Files.Load<Profile>(file); throw new Exception("Se aceptó un porcentaje fraccionario."); }
        catch (JsonException) { }
        var unsupported = Plan(41);
        Check(unsupported.Conflict(snapshot) != null, "nivel entre dos valores discretos");
        Reject(() => service.Apply(snapshot, unsupported, path), "no redondear en silencio un perfil importado");
        Check(rig.Writes == 0, "validación sin efectos");
    }

    private static void RoundTrip(string path, bool mixed)
    {
        var rig = new Rig { DdcAvailable = mixed };
        var service = rig.Service;
        var start = service.Capture(Screen);
        var plan = Plan(75, mixed ? 58u : null);
        Check(start.Panel is { Percent: 40, CanWrite: true } state && state.Levels.SequenceEqual(rig.Levels)
            && plan.Conflict(start) == null && rig.Writes == 0 && rig.DdcWrites == 0, "captura inicial utilizable");
        if (mixed)
        {
            var duplicate = Plan(null);
            duplicate.Values[0x10] = 41;
            Check(duplicate.Conflict(start) != null, "no ofrecer dos vías de brillo para la misma pantalla");
        }
        int opens = rig.BusOpens;
        Profile Backup() => Files.Load<Profile>(Directory.GetFiles(path, "*-antes.json").Single());
        rig.BeforeWrite = () =>
        {
            var old = Backup();
            Check(old.PanelBrightness == 40 && old.Values.Count == (mixed ? 1 : 0) &&
                (!mixed || old.Values[0x12] == 55), "copia anterior a la primera escritura");
        };
        var report = service.Apply(start, plan, path);
        rig.BeforeWrite = null;
        Check(report.Success && report.Panel is { Ok: true, Before: 40, Requested: 75, After: 75 } &&
            report.Results.Count == (mixed ? 1 : 0) && (mixed || rig.BusOpens == opens), "aplicación y verificación");
        var after = service.Capture(Screen);
        Check(plan.Matches(after) && service.Apply(after, plan, path).Success && rig.Writes == 1 &&
            rig.DdcWrites == (mixed ? 1 : 0), "omitir cambios duplicados");
        var restore = Backup();
        restore.Validate();
        Check(service.Apply(after, restore, path).Success && rig.Level == 40 && rig.Contrast == 55 &&
            rig.Writes == 2 && rig.DdcWrites == (mixed ? 2 : 0), "restaurar desde la copia JSON");
    }

    private static void Preflight(string path)
    {
        var rig = new Rig { DdcAvailable = true };
        var service = rig.Service;
        var initial = service.Capture(Screen);
        var plan = Plan(75, 58);
        foreach (var invalid in new[] { initial with { Panel = null },
            initial with { Monitor = Screen with { Unique = false } },
            initial with { Monitor = Screen with { IsInternal = false } },
            initial with { Monitor = Screen with { Id = "OTRO" } } })
            Reject(() => service.Apply(invalid, plan, path), "identidad o lectura no válida");
        rig.Level = 15;
        Reject(() => service.Apply(initial, plan, path), "cambio de brillo externo");
        rig.Level = 40;
        rig.Instance = Screen.Instance + "_1";
        Reject(() => service.Apply(initial, plan, path), "el proveedor cambió de instancia");
        rig.Instance = Screen.Instance + "_0";
        rig.Blocked = true;
        Reject(() => service.Apply(initial, plan, path), "pérdida de permisos");
        rig.Blocked = false;
        rig.Levels = [0, 40, 100];
        Reject(() => service.Apply(initial, plan, path), "el controlador ya no ofrece el nivel solicitado");
        Check(rig.Writes == 0 && rig.DdcWrites == 0, "la comprobación previa debe proteger todo el perfil");
    }

    private static void Unavailable(string path)
    {
        var rig = new Rig { DdcAvailable = true };
        var service = rig.Service;
        var external = Screen with { IsInternal = false, Port = "HDMI", Id = "TEST-EXTERNO-002" };
        var externalState = service.Capture(external);
        Check(rig.Reads == 0 && Catalog.Accepts(externalState, 0x10, 61), "mantener el brillo DDC del monitor externo");
        rig.Blocked = true;
        var locked = service.Capture(Screen);
        Check(locked.Panel is { Percent: 40, CanWrite: false } && Plan(75).Conflict(locked) != null, "solo lectura");
        Check(Catalog.Accepts(locked,0x10,61),"mantener el brillo DDC anunciado si Windows solo permite leer");
        rig.Offline = true;
        var missing = service.Capture(Screen);
        Check(Plan(75).Conflict(missing) != null && !Plan(40).Matches(missing), "no inventar niveles sin lectura");
        Check(service.Apply(missing, Plan(null, 57), path).Success && rig.Writes == 0 && rig.Contrast == 57,
            "un fallo de Windows no impide usar otros controles DDC disponibles");
    }

    static void DelayedPanel(string path)
    {
        var rig=new Rig{Level=12,Levels=Enumerable.Range(0,101).ToArray()};
        var service=rig.Service;
        var before=service.Capture(Screen);
        var reference=before.Panel!;
        rig.BeforeWrite=()=>{
            foreach(int v in new[]{100,71,85,100,100,100})rig.Delayed.Enqueue(v);
        };
        var applied=service.Apply(before,Plan(100),path,smooth:true);
        string marker=MonitorService.PanelMarker(path,Screen);
        Check(applied.Success && rig.Delayed.Count==0 && rig.Writes==1 && !File.Exists(marker),"no bloquear ni repetir una escritura aceptada");
        var late=reference with {Percent=71};
        Check(service.ConfirmPanel(Screen,reference,100,late,default)?.Percent==100 && rig.Writes==1,"revalidar la segunda lectura tardía");
        File.WriteAllText(marker,"Operación incompleta");
        Check(!service.RecoverLegacyPanel(Screen,path) && File.Exists(marker),"no quitar bloqueos de escritura");
        File.WriteAllText(marker,"La lectura final del brillo de Windows ya no coincide.");
        rig.Level=71;
        Check(!service.RecoverLegacyPanel(Screen,path) && File.Exists(marker),"nunca quitar bloqueo si el valor actual es diferente");
        rig.Level=100;
        Check(service.RecoverLegacyPanel(Screen,path) && !File.Exists(marker) && rig.Writes==1,"recuperar solo tras lecturas estables");
    }

    static void LivePanel(string path)
    {
        var rig=new Rig();
        var service=rig.Service;
        var start=service.Capture(Screen);
        var edit=new MonitorService.LiveEdit(service,start,path);
        rig.Level=15;
        edit.Change(MonitorService.LiveEdit.Panel,75);
        edit.Change(MonitorService.LiveEdit.Panel,100);
        Check(rig.Writes==2 && rig.Level==100,"vista previa sin pasos de transición");
        edit.Restore(default);
        Check(rig.Level==15 && rig.Writes==3,"restaura el valor real al comenzar la edición");
        Check(Directory.GetFiles(path,"*-antes.json").Length==1 && Directory.GetFiles(path,"*-resultado.json").Length==0,"no generar un historial por cada paso");
        edit.Change(MonitorService.LiveEdit.Panel,40);
        rig.Level=75;
        try{edit.Restore(default);throw new Exception("No se detectó el cambio con Fn");}
        catch(IOException){}
        Check(rig.Level==75 && rig.Writes==4,"no sobrescribir un cambio externo");
    }

    private static void Failure(string path)
    {
        var rig = new Rig { DdcAvailable = true, IgnoreWrite = true };
        var service = rig.Service;
        var start = service.Capture(Screen);
        var plan = Plan(75);
        rig.KeyboardChange=true;
        Reject(()=>service.Apply(start, plan, path),"interrumpir antes de invocar el controlador");
        Check(rig.Writes==0 && !File.Exists(MonitorService.PanelMarker(path,Screen)),
            "sin bloqueo persistente por un cambio previo de teclado");
        rig.KeyboardChange=false;
        var result = service.Apply(start, plan, path);
        Check(!result.Success && result.Panel is { Ok: false } && rig.Writes == 1 && rig.Level == 40,
            "una escritura ignorada se debe detectar");
        rig.IgnoreWrite = false;
        var restarted = rig.Service;
        Reject(() => restarted.Apply(start, plan, path), "bloqueo de brillo tras una verificación fallida");
        Check(restarted.Apply(start, Plan(null, 58), path).Success && rig.Writes == 1 && rig.Contrast == 58,
            "sin reintentos y sin bloquear el contraste");
    }
}
