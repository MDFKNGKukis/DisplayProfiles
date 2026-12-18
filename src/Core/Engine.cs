using System.Text.Json;
using System.Text.Json.Serialization;

namespace DisplayProfiles;

public static class Files
{
    static readonly JsonSerializerOptions Options=new(){
        WriteIndented=true,RespectNullableAnnotations=true,MaxDepth=24,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,AllowDuplicateProperties=false
    };
    public static T Load<T>(string file)
    {
        using var s=File.OpenRead(file);
        if(s.Length>1_048_576) throw new InvalidDataException("Archivo demasiado grande.");
        return JsonSerializer.Deserialize<T>(s,Options) ?? throw new InvalidDataException("JSON vacío.");
    }
    public static void Save<T>(string file,T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(s,data,Options);
                if(s.Length>1_048_576) throw new InvalidDataException("El archivo superaría 1 MiB.");
                s.Flush(true);
            }
            if(File.Exists(file)) File.Replace(tmp,file,file+".bak");
            else File.Move(tmp,file);
        }
        finally {if(File.Exists(tmp)) File.Delete(tmp);}
    }
}

public sealed class Profile
{
    public string Id {get;set;}=Guid.NewGuid().ToString("N");
    public string Name {get;set;}="";
    public string MonitorId {get;set;}="";
    public Dictionary<byte,uint> Values {get;set;}=[];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? DigitalVibrance {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PanelBrightness {get;set;}
    public Dictionary<int,int> Colors {get;set;}=[];
    public bool Favorite {get;set;}
    public override string ToString()=>Name;
    public Profile Copy()=>new(){Name=Name[..Math.Min(52,Name.Length)]+" · copia",MonitorId=MonitorId,
        Colors=new(Colors),Values=new(Values),DigitalVibrance=DigitalVibrance,PanelBrightness=PanelBrightness};
    // Older files may include hardware presets. Leave the stored profile intact
    // until explicitly saved, but never send those options to a desktop display.
    public Profile ForDisplay(Display d)
    {
        if(!Values.ContainsKey(0xF9) && (d.IsInternal || (!Values.ContainsKey(0x14) && !Colors.ContainsKey(16))))return this;
        var next=Copy();
        next.Id=Id;next.Name=Name;next.Favorite=Favorite;
        next.Values.Remove(0xF9);
        if(!d.IsInternal){next.Values.Remove(0x14);next.Colors.Remove(16);}
        return next;
    }
    public bool HasSettings()=>Values.Count!=0 || Colors.Count!=0 || DigitalVibrance.HasValue || PanelBrightness.HasValue;
    public bool Matches(Snapshot? s)=>s!=null && s.Monitor.Id==MonitorId && ForDisplay(s.Monitor).MatchesCurrent(s);
    bool MatchesCurrent(Snapshot s)=>HasSettings()
        && Colors.All(x=>s.Colors.GetValueOrDefault(x.Key)?.Value==x.Value)
        && Values.All(x=>s.Find(x.Key)?.Value==x.Value)
        && (PanelBrightness==null || s.Monitor.IsInternal && s.Panel?.Percent==PanelBrightness)
        && (DigitalVibrance==null || s.Vibrance?.Percent==DigitalVibrance);
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Name) || Name.Length>64 || Name.Any(char.IsControl)
            || !Guid.TryParseExact(Id,"N",out _) || MonitorId.Length is <5 or >120
            || DigitalVibrance is <0 or >100 || PanelBrightness is <0 or >100
            || Colors.Any(x=>!ColorLevel.Valid(x.Key,x.Value))
            || (Colors.Count==0 && Values.Count==0 && DigitalVibrance==null && PanelBrightness==null)
            || (PanelBrightness!=null && Values.ContainsKey(0x10))
            || Values.Count>16 || Values.Any(v=>v.Value>65535 || !Catalog.UserCode(v.Key)))
            throw new InvalidDataException("Perfil inválido, vacío o con códigos no permitidos.");
    }
    public string? Conflict(Snapshot? snapshot)
    {
        if(snapshot==null || snapshot.Monitor.Id!=MonitorId) return "Otro monitor";
        if(!snapshot.Monitor.Unique) return "Identidad ambigua";
        var effective=ForDisplay(snapshot.Monitor);
        if(!ReferenceEquals(this,effective))return effective.HasSettings()?effective.Conflict(snapshot):"Edita el perfil para añadir ajustes compatibles.";
        foreach(var (key,value) in Colors)
            if(!snapshot.Colors.TryGetValue(key,out var state)||!state.Accepts(value))return ColorLevel.Name(key)+" no disponible o fuera de rango";
        if(PanelBrightness is int level)
        {
            if(!snapshot.Monitor.IsInternal || snapshot.Panel==null)return "No se detectó el control de brillo de Windows";
            if(Values.ContainsKey(0x10))return "El perfil incluye dos controles de brillo";
            if(!snapshot.Panel.Supports(level))return snapshot.Panel.Error ?? "Nivel de brillo de Windows no disponible";
        }
        if(DigitalVibrance is <0 or >100) return "Color de GPU debe estar entre 0 y 100 %";
        if(DigitalVibrance!=null && snapshot.Vibrance is not {CanWrite:true,Percent:>=0 and <=100,Error:null})
            return snapshot.Vibrance?.Error ?? "Color de GPU no está disponible para esta pantalla";
        if(Values.Keys.Any(Catalog.Rgb) && Catalog.RgbLocked(snapshot))
            return "Para usar RGB, desactiva el modo de juego y selecciona Usuario en el monitor.";
        foreach(var (code,value) in Values)
            if(!Catalog.Accepts(snapshot,code,value)) return $"VCP {code:X2} no disponible o fuera de rango";
        return null;
    }
}

public record Change(byte Code,uint? Before,uint Requested,uint? After,string Status,bool Ok);
public record Report(List<Change> Results)
{
    public VibranceChange? Vibrance {get;init;}
    public PanelChange? Panel {get;init;}
    public string? ColorResult {get;init;}
    public bool Success=>(ColorResult==null || ColorResult=="OK") && (ColorResult=="OK" || Results.Count>0 || Vibrance!=null || Panel!=null) &&
        Results.All(x=>x.Ok) && Vibrance?.Ok!=false && Panel?.Ok!=false;
}
public sealed partial class MonitorService
{
    public static string PanelMarker(string directory,Display d)=>
        Path.Combine(directory,$"blocked-{d.Id}-Windows.txt");

    PanelChange ApplyPanel(Display d,PanelState expected,int value,string directory,string stamp,CancellationToken token,bool smooth)
    {
        int before=expected.Percent;
        var current=ReadPanelCore(d);
        if(!expected.SameReading(current) || token.IsCancellationRequested)
            return new(before,value,current?.Percent,"Se interrumpió la operación o cambió el brillo. Actualiza la pantalla.",false);
        if(before==value)return new(before,value,before,"Ya coincidía",true);
        string block=PanelMarker(directory,d);
        int? after=null;
        try
        {
            void BeforeWrite(){
                // Fn key changes or display transitions during preflight must not leave a lock.
                token.ThrowIfCancellationRequested();
                File.WriteAllText(block,$"Operación incompleta {stamp}. Brillo de Windows {before} → {value} %.");
            }
            if(smooth && panel is WindowsPanelBrightness windows)
                windows.SetGradual(d,value,expected,BeforeWrite,token);
            else panel!.Set(d,value,expected,BeforeWrite);
            var check=SettlePanel(d,expected,value,ReadPanelCore(d),smooth,token);
            after=check?.Percent is >=0 and <=100 ? check.Percent : null;
            if(!expected.SameReading(check,value))
                throw new IOException($"No se estabilizó el brillo en {value} %. Última lectura {after} %. "+check?.Error);
            File.Delete(block);
            return new(before,value,after,"Verificado",true);
        }
        catch(Exception ex){return new(before,value,after,ex.Message,false);}
    }

    public static string VibranceMarker(string directory,Display d)=>
        Path.Combine(directory,$"blocked-{d.Product}-{d.EdidHash}-{(d.Gpu=="AMD"?"AMD":"NVIDIA")}.txt");

    VibranceChange ApplyVibrance(Display d,VibranceState expected,int value,string directory,string stamp)
    {
        int before=expected.Percent;
        var current=ReadGpu(d);
        if(current!=expected)
            return new(before,value,current?.Percent,"Cambió la salida o el valor de Color de GPU. Vuelve a leer la pantalla.",false);
        if(before==value)return new(before,value,before,"Ya coincidía",true);
        string block=VibranceMarker(directory,d);
        File.WriteAllText(block,$"Operación incompleta {stamp}. Color de GPU {before} → {value} %.");
        int? after=null;
        try
        {
            gpu!.Set(d,value,expected);
            var check=ReadGpu(d);
            after=check?.Percent is >=0 and <=100 ? check.Percent : null;
            int? raw=expected.Min+value*((expected.Max-expected.Min)/100);
            if(check!=(expected with {Percent=value,Raw=raw}))
                throw new IOException("No se pudo verificar Color de GPU. "+check?.Error);
            File.Delete(block);
            return new(before,value,after,"Verificado",true);
        }
        catch(Exception ex){return new(before,value,after,ex.Message,false);}
    }

    public Report Apply(Snapshot snapshot, Profile profile,string directory,CancellationToken token=default,bool smooth=false) =>
        ApplyCore(snapshot,profile,directory,token,smooth,false);

    Report ApplyCore(Snapshot snapshot,Profile profile,string directory,CancellationToken token,bool smooth,bool temporary) => Locked(()=>{
        profile.Validate();
        if(profile.Conflict(snapshot) is string problem) throw new InvalidOperationException(problem);
        var d=snapshot.Monitor;
        profile=profile.ForDisplay(d);
        var integrated=profile.PanelBrightness.HasValue?snapshot.Panel:null;
        if(integrated!=null)
        {
            if(File.Exists(PanelMarker(directory,d)))
                throw new IOException("Brillo de Windows bloqueado por una incoherencia previa. Revisa el diagnóstico.");
            if(!integrated.SameReading(ReadPanelCore(d)))throw new IOException("Cambió el brillo o el panel. Actualiza la pantalla.");
        }
        var nv=profile.DigitalVibrance.HasValue?snapshot.Vibrance:null;
        if(nv!=null)
        {
            if(File.Exists(VibranceMarker(directory,d)))
                throw new IOException("Color de GPU bloqueado por una incoherencia previa. Revisa el diagnóstico.");
            if(ReadGpu(d)!=nv)throw new IOException("Cambió Color de GPU o la salida de vídeo. Vuelve a leer la pantalla.");
        }
        using var hardware=profile.Values.Count==0?null:open(d);
        var bus=hardware!;
        var plan=profile.Values.OrderBy(p=>Catalog.Order(p.Key)).ToList();

        List<Change> changes=[];
        Dictionary<byte,uint> original=[];
        string? wrong=null;
        Directory.CreateDirectory(directory);
        string marker(byte code)=>Path.Combine(directory,$"blocked-{d.Product}-{d.EdidHash}-{code:X2}.txt");
        foreach(var (code,value) in plan)
        {
            token.ThrowIfCancellationRequested();
            if(File.Exists(marker(code))) throw new IOException($"VCP {code:X2} bloqueado por una incoherencia previa. Revisa el diagnóstico.");
            var reference=snapshot.Find(code)!;
            var current=bus.Read(code,reference.Options);
            if(current.Value==null || current.Value!=reference.Value || current.Momentary || current.Max!=reference.Max || !Catalog.Accepts(snapshot,code,current.Value.Value))
                wrong=$"0x{code:X2} sin lectura coherente. {current.Error}";
            else original[code]=current.Value.Value;
        }
        if(wrong!=null) throw new IOException(wrong);
        if(d.Product=="LEN66AA" && plan.Any(p=>Catalog.Rgb(p.Key)))
        {
            if(bus.Read(0x14,[]).Value!=11)throw new IOException("Selecciona Usuario en el menú físico para usar RGB.");
            if(Catalog.Legion(d) && bus.Read(0xF9,[]).Value!=0)
                throw new IOException("Desactiva los preajustes de juego del monitor para modificar RGB.");
        }
        string stamp=DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..6];
        string prefix=Path.Combine(directory,stamp);
        var previousColors=profile.Colors.Keys.ToDictionary(k=>k,k=>snapshot.Colors[k].Value);
        if(!temporary && (previousColors.Any(x=>profile.Colors[x.Key]!=x.Value) || plan.Any(p=>p.Value!=original[p.Key]) || nv?.Percent!=profile.DigitalVibrance ||
            integrated?.Percent!=profile.PanelBrightness))
        {
            Files.Save(prefix+"-lectura.json",snapshot);

            Files.Save(prefix+"-antes.json",new Profile{Name="Restaurar "+stamp,MonitorId=d.Id,Values=original,Colors=previousColors,
                DigitalVibrance=nv?.Percent,PanelBrightness=integrated?.Percent});
        }
        bool stopped=false;
        foreach(var (code,value) in plan)
        {
            uint before=original[code];
            if(stopped || token.IsCancellationRequested)
            {
                changes.Add(new(code,before,value,null,"Omitido por seguridad",false));
                continue;
            }
            var feature=snapshot.Find(code)!;
            var now=bus.Read(code,feature.Options);

            if(now.Value!=before || now.Momentary || now.Max!=feature.Max)
            {
                stopped=true;
                changes.Add(new(code,before,value,now.Value,"Cambió durante la operación. Se detuvo el lote.",false));
                continue;
            }
            if(before==value) {changes.Add(new(code,before,value,before,"Ya coincidía",true));continue;}
            token.ThrowIfCancellationRequested();
            // El marcador sobrevive a interrupciones del proceso tras Set.
            string block=marker(code);
            File.WriteAllText(block,$"Operación incompleta {stamp}. 0x{code:X2} {before} → {value}.");
            uint? readback=null;
            try
            {
                bus.Set(code,value);
                var verified=bus.Read(code,feature.Options);
                readback=verified.Value;
                if(readback!=value || verified.Max!=feature.Max || verified.Momentary)
                    throw new IOException("Verificación fallida. "+verified.Error);
                File.Delete(block);
                changes.Add(new(code,before,value,readback,"Verificado",true));
            }
            catch(Exception ex)
            {
                stopped=true;
                changes.Add(new(code,before,value,readback,ex.Message,false));
            }
        }
        var report=new Report(changes);
        // Un ajuste posterior puede invalidar la lectura de otro control del mismo lote.
        if(report.Success && changes.Count>1 && changes.Any(c=>c.Before!=c.Requested))
        {
            for(int i=0;i<changes.Count && !token.IsCancellationRequested;i++)
            {
                var change=changes[i];
                var feature=snapshot.Find(change.Code)!;
                var end=bus.Read(change.Code,feature.Options);
                if(end.Value==change.Requested && end.Max==feature.Max && !end.Momentary) continue;
                string reason="Cambio indirecto al verificar el lote. "+end.Error;
                changes[i]=change with {After=end.Value,Status=reason,Ok=false};
                File.WriteAllText(marker(change.Code),stamp+" · "+reason);
            }
        }
        if(integrated!=null && profile.PanelBrightness is int level)
        {
            var result=token.IsCancellationRequested || changes.Any(c=>!c.Ok)
                ? new PanelChange(integrated.Percent,level,null,"Omitido por seguridad",false)
                : ApplyPanel(d,integrated,level,directory,stamp,token,smooth);
            report=report with {Panel=result};
        }
        if(nv!=null && profile.DigitalVibrance is int percent)
        {
            var result=token.IsCancellationRequested || changes.Any(c=>!c.Ok) || report.Panel?.Ok==false
                ? new VibranceChange(nv.Percent,percent,null,"Omitido por seguridad",false)
                : ApplyVibrance(d,nv,percent,directory,stamp);
            report=report with {Vibrance=result};
        }
        if(profile.Colors.Count>0)
        {
            try{
                if(changes.Any(c=>!c.Ok)||report.Panel?.Ok==false||report.Vibrance?.Ok==false)throw new IOException("Color omitido por un fallo previo.");
                PanelColor.Apply(snapshot,profile.Colors,token,smooth);
                report=report with {ColorResult="OK"};
            }catch(Exception ex){report=report with {ColorResult=ex.Message};}
        }
        if(!temporary)Files.Save(prefix+"-resultado.json",new{d.Id,profile.Name,report});
        return report;
    },token);
}
