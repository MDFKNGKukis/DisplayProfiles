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
        if(s.Length>1_048_576) throw new InvalidDataException(Lang.Tr("File too large."));
        return JsonSerializer.Deserialize<T>(s,Options) ?? throw new InvalidDataException(Lang.Tr("Empty JSON."));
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
                if(s.Length>1_048_576) throw new InvalidDataException(Lang.Tr("This file would exceed 1 MiB."));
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
    public Profile Copy()=>new(){Name=Name[..Math.Min(52,Name.Length)]+Lang.Tr(" · copy"),MonitorId=MonitorId,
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
            throw new InvalidDataException(Lang.Tr("Invalid or empty profile, or unsupported control codes."));
    }
    public string? Conflict(Snapshot? snapshot)
    {
        if(snapshot==null || snapshot.Monitor.Id!=MonitorId) return Lang.Tr("Different display");
        if(!snapshot.Monitor.Unique) return Lang.Tr("Ambiguous display identity");
        var effective=ForDisplay(snapshot.Monitor);
        if(!ReferenceEquals(this,effective))return effective.HasSettings()?effective.Conflict(snapshot):Lang.Tr("Edit the profile to add compatible settings.");
        foreach(var (key,value) in Colors)
            if(!snapshot.Colors.TryGetValue(key,out var state)||!state.Accepts(value))return ColorLevel.Name(key)+Lang.Tr(" unavailable or out of range");
        if(PanelBrightness is int level)
        {
            if(!snapshot.Monitor.IsInternal || snapshot.Panel==null)return Lang.Tr("Windows brightness control was not detected");
            if(Values.ContainsKey(0x10))return Lang.Tr("The profile contains two brightness controls");
            if(!snapshot.Panel.Supports(level))return snapshot.Panel.Error ?? Lang.Tr("Windows brightness level unavailable");
        }
        if(DigitalVibrance is <0 or >100) return Lang.Tr("GPU color must be between 0 and 100%");
        if(DigitalVibrance!=null && snapshot.Vibrance is not {CanWrite:true,Percent:>=0 and <=100,Error:null})
            return snapshot.Vibrance?.Error ?? Lang.Tr("GPU color is unavailable on this display");
        if(Values.Keys.Any(Catalog.Rgb) && Catalog.RgbLocked(snapshot))
            return Lang.Tr("To adjust RGB, disable Game Mode and select User on your monitor.");
        foreach(var (code,value) in Values)
            if(!Catalog.Accepts(snapshot,code,value)) return Lang.Format($"VCP {code:X2} unavailable or out of range");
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
            return new(before,value,current?.Percent,Lang.Tr("The operation was interrupted or brightness changed. Refresh the display."),false);
        if(before==value)return new(before,value,before,Lang.Tr("Already matched"),true);
        string block=PanelMarker(directory,d);
        int? after=null;
        try
        {
            void BeforeWrite(){
                // Fn key changes or display transitions during preflight must not leave a lock.
                token.ThrowIfCancellationRequested();
                File.WriteAllText(block,Lang.Format($"Incomplete operation {stamp}. Windows brightness {before} → {value}%."));
            }
            if(smooth && panel is WindowsPanelBrightness windows)
                windows.SetGradual(d,value,expected,BeforeWrite,token);
            else panel!.Set(d,value,expected,BeforeWrite);
            var check=SettlePanel(d,expected,value,ReadPanelCore(d),smooth,token);
            after=check?.Percent is >=0 and <=100 ? check.Percent : null;
            if(!expected.SameReading(check,value))
                throw new IOException(Lang.Format($"Brightness did not settle at {value}%. Last reading {after}%. ")+check?.Error);
            File.Delete(block);
            return new(before,value,after,Lang.Tr("Verified"),true);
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
            return new(before,value,current?.Percent,Lang.Tr("The output or GPU color changed. Refresh the display."),false);
        if(before==value)return new(before,value,before,Lang.Tr("Already matched"),true);
        string block=VibranceMarker(directory,d);
        File.WriteAllText(block,Lang.Format($"Incomplete operation {stamp}. GPU color {before} → {value}%."));
        int? after=null;
        try
        {
            gpu!.Set(d,value,expected);
            var check=ReadGpu(d);
            after=check?.Percent is >=0 and <=100 ? check.Percent : null;
            int? raw=expected.Min+value*((expected.Max-expected.Min)/100);
            if(check!=(expected with {Percent=value,Raw=raw}))
                throw new IOException(Lang.Tr("Could not verify GPU color. ")+check?.Error);
            File.Delete(block);
            return new(before,value,after,Lang.Tr("Verified"),true);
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
                throw new IOException(Lang.Tr("Windows brightness was locked after a previous mismatch. Check Diagnostics."));
            if(!integrated.SameReading(ReadPanelCore(d)))throw new IOException(Lang.Tr("Brightness or the panel changed. Refresh the display."));
        }
        var nv=profile.DigitalVibrance.HasValue?snapshot.Vibrance:null;
        if(nv!=null)
        {
            if(File.Exists(VibranceMarker(directory,d)))
                throw new IOException(Lang.Tr("GPU color was locked after a previous mismatch. Check Diagnostics."));
            if(ReadGpu(d)!=nv)throw new IOException(Lang.Tr("GPU color or the video output changed. Refresh the display."));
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
            if(File.Exists(marker(code))) throw new IOException(Lang.Format($"VCP {code:X2} was locked after a previous mismatch. Check Diagnostics."));
            var reference=snapshot.Find(code)!;
            var current=bus.Read(code,reference.Options);
            if(current.Value==null || current.Value!=reference.Value || current.Momentary || current.Max!=reference.Max || !Catalog.Accepts(snapshot,code,current.Value.Value))
                wrong=Lang.Format($"0x{code:X2} returned an inconsistent reading. {current.Error}");
            else original[code]=current.Value.Value;
        }
        if(wrong!=null) throw new IOException(wrong);
        if(d.Product=="LEN66AA" && plan.Any(p=>Catalog.Rgb(p.Key)))
        {
            if(bus.Read(0x14,[]).Value!=11)throw new IOException(Lang.Tr("Select User in your monitor menu to adjust RGB."));
            if(Catalog.Legion(d) && bus.Read(0xF9,[]).Value!=0)
                throw new IOException(Lang.Tr("Turn off your monitor's game presets to adjust RGB."));
        }
        string stamp=DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..6];
        string prefix=Path.Combine(directory,stamp);
        var previousColors=profile.Colors.Keys.ToDictionary(k=>k,k=>snapshot.Colors[k].Value);
        if(!temporary && (previousColors.Any(x=>profile.Colors[x.Key]!=x.Value) || plan.Any(p=>p.Value!=original[p.Key]) || nv?.Percent!=profile.DigitalVibrance ||
            integrated?.Percent!=profile.PanelBrightness))
        {
            Files.Save(prefix+"-lectura.json",snapshot);

            Files.Save(prefix+"-antes.json",new Profile{Name=Lang.Tr("Restore ")+stamp,MonitorId=d.Id,Values=original,Colors=previousColors,
                DigitalVibrance=nv?.Percent,PanelBrightness=integrated?.Percent});
        }
        bool stopped=false;
        foreach(var (code,value) in plan)
        {
            uint before=original[code];
            if(stopped || token.IsCancellationRequested)
            {
                changes.Add(new(code,before,value,null,Lang.Tr("Skipped for safety"),false));
                continue;
            }
            var feature=snapshot.Find(code)!;
            var now=bus.Read(code,feature.Options);

            if(now.Value!=before || now.Momentary || now.Max!=feature.Max)
            {
                stopped=true;
                changes.Add(new(code,before,value,now.Value,Lang.Tr("The value changed during the operation. Remaining changes were stopped."),false));
                continue;
            }
            if(before==value) {changes.Add(new(code,before,value,before,Lang.Tr("Already matched"),true));continue;}
            token.ThrowIfCancellationRequested();
            // El marcador sobrevive a interrupciones del proceso tras Set.
            string block=marker(code);
            File.WriteAllText(block,Lang.Format($"Incomplete operation {stamp}. 0x{code:X2} {before} → {value}."));
            uint? readback=null;
            try
            {
                bus.Set(code,value);
                var verified=bus.Read(code,feature.Options);
                readback=verified.Value;
                if(readback!=value || verified.Max!=feature.Max || verified.Momentary)
                    throw new IOException(Lang.Tr("Verification failed. ")+verified.Error);
                File.Delete(block);
                changes.Add(new(code,before,value,readback,Lang.Tr("Verified"),true));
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
                string reason=Lang.Tr("An indirect change was detected during verification. ")+end.Error;
                changes[i]=change with {After=end.Value,Status=reason,Ok=false};
                File.WriteAllText(marker(change.Code),stamp+" · "+reason);
            }
        }
        if(integrated!=null && profile.PanelBrightness is int level)
        {
            var result=token.IsCancellationRequested || changes.Any(c=>!c.Ok)
                ? new PanelChange(integrated.Percent,level,null,Lang.Tr("Skipped for safety"),false)
                : ApplyPanel(d,integrated,level,directory,stamp,token,smooth);
            report=report with {Panel=result};
        }
        if(nv!=null && profile.DigitalVibrance is int percent)
        {
            var result=token.IsCancellationRequested || changes.Any(c=>!c.Ok) || report.Panel?.Ok==false
                ? new VibranceChange(nv.Percent,percent,null,Lang.Tr("Skipped for safety"),false)
                : ApplyVibrance(d,nv,percent,directory,stamp);
            report=report with {Vibrance=result};
        }
        if(profile.Colors.Count>0)
        {
            try{
                if(changes.Any(c=>!c.Ok)||report.Panel?.Ok==false||report.Vibrance?.Ok==false)throw new IOException(Lang.Tr("Skipped color after an earlier failure."));
                PanelColor.Apply(snapshot,profile.Colors,token,smooth);
                report=report with {ColorResult="OK"};
            }catch(Exception ex){report=report with {ColorResult=ex.Message};}
        }
        if(!temporary)Files.Save(prefix+"-resultado.json",new{d.Id,profile.Name,report});
        return report;
    },token);
}
