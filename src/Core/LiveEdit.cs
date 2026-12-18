namespace DisplayProfiles;

public sealed partial class MonitorService
{
    // One control at a time. Restore only values still owned by this edit.
    public sealed class LiveEdit(MonitorService service,Snapshot initial,string history)
    {
        public const int Panel=-1, Saturation=-2;
        public static int Ddc(byte code)=>256+code;
        readonly Dictionary<int,int> original=[];
        readonly Dictionary<int,int> last=[];
        readonly string backup=Path.Combine(history,$"edicion-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}-antes.json");
        public bool HasChanges=>last.Count!=0;
        public bool Used {get;private set;}

        Profile Plan(IEnumerable<KeyValuePair<int,int>> entries)
        {
            var p=new Profile{Name="Antes de la edición",MonitorId=initial.Monitor.Id};
            foreach(var (key,v) in entries)
            {
                if(key==Panel)p.PanelBrightness=v;
                else if(key==Saturation)p.DigitalVibrance=v;
                else if(key>=256)p.Values[checked((byte)(key-256))]=checked((uint)v);
                else p.Colors[key]=v;
            }
            p.Validate();
            return p;
        }

        (Snapshot,int) Read(int key)
        {
            var d=initial.Monitor;
            if(key==Panel)
            {
                var panel=service.ReadPanelCore(d);
                if(panel==null || !panel.Supports(panel.Percent))throw new IOException("Brillo no disponible.");
                return (initial with {Panel=panel},panel.Percent);
            }
            if(key==Saturation)
            {
                var gpu=service.ReadGpu(d);
                if(gpu is not {CanWrite:true,Error:null})throw new IOException("Color de GPU no disponible.");
                if(gpu is {Raw:int raw,Min:int lo,Max:int hi} && raw!=lo+gpu.Percent*((hi-lo)/100))
                    throw new IOException("El nivel de GPU original no se puede recuperar con precisión.");
                return (initial with {Vibrance=gpu},gpu.Percent);
            }
            if(key>=256)
            {
                byte code=checked((byte)(key-256));
                if(code is not (0x10 or 0x12 or 0x16 or 0x18 or 0x1A or 0x87 or 0x8A) ||
                    initial.Find(code) is not {Options.Length:0} expected)throw new IOException("Control no continuo.");
                using var bus=service.open(d);
                var actual=bus.Read(code,expected.Options);
                if(actual.Value is not uint value || actual.Max!=expected.Max || actual.Momentary)
                    throw new IOException("El monitor no confirmó la lectura.");
                return (initial with {Values=initial.Values.Select(v=>v.Code==code?actual:v).ToList()},checked((int)value));
            }
            var (levels,error)=PanelColor.Capture(d,key);
            if(!levels.TryGetValue(key,out var level))throw new IOException("Color no disponible. "+error);
            return (initial with {Colors=levels},level.Value);
        }

        public void Change(int key,int? value,CancellationToken token=default)
        {
            if(value==null && !last.ContainsKey(key))return;
            Locked(()=>{
                var (current,now)=Read(key);
                if(last.TryGetValue(key,out int sent) && sent!=now)
                {
                    last.Remove(key);
                    original.Remove(key);
                    throw new IOException("Se detectó un cambio externo y se conservó su valor.");
                }
                int target=value??original[key];
                if(now!=target)
                {
                    var request=Plan([new(key,target)]);
                    if(request.Conflict(current) is string reason)throw new IOException(reason);
                    if(!original.ContainsKey(key)){
                        var baseline=Plan([new(key,now)]);
                        if(baseline.Conflict(current)!=null)throw new IOException("No se puede restaurar el valor actual.");
                        var saved=new Dictionary<int,int>(original){[key]=now};
                        Files.Save(backup,Plan(saved));
                        original.Add(key,now);
                    }
                    Used=true;
                    var report=service.ApplyCore(current,request,history,token,false,true);
                    if(!report.Success)
                        throw new IOException(report.Panel?.Status??report.Vibrance?.Status??report.ColorResult??
                            report.Results.FirstOrDefault()?.Status??"El dispositivo rechazó la vista previa.");
                    last[key]=target;
                }
                if(value==null || (original.TryGetValue(key,out int old) && old==target))
                {
                    last.Remove(key);
                    original.Remove(key);
                }
                return true;
            },token);
        }

        public void Restore(CancellationToken token,Profile? keep=null)
        {
            List<string> errors=[];
            foreach(int key in last.Keys.ToArray())
            {
                token.ThrowIfCancellationRequested();
                bool kept=keep!=null && (key==Panel?keep.PanelBrightness.HasValue:
                    key==Saturation?keep.DigitalVibrance.HasValue:
                    key>=256?keep.Values.ContainsKey((byte)(key-256)):keep.Colors.ContainsKey(key));
                if(kept)continue;
                try{Change(key,null,token);}
                catch(Exception ex) when(ex is not OperationCanceledException){errors.Add(ex.Message);}
            }
            if(errors.Count>0)throw new IOException(string.Join(" ",errors.Distinct())+" Copia en Historial · "+Path.GetFileName(backup));
        }
    }
}
