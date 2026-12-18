using System.Management;

namespace DisplayProfiles;

public record PanelState(int Percent,int[] Levels,bool CanWrite,string? Error=null)
{
    public string InstanceName {get;init;}="";
    public bool Supports(int percent)=>CanWrite && Error==null && Levels.Length>=2 &&
        Levels.All(n=>n is >=0 and <=100) && Levels.Contains(Percent) && Levels.Contains(percent);
    public bool SameReading(PanelState? other,int? value=null)=>other!=null &&
        other.Percent==(value??Percent) && other.CanWrite==CanWrite && other.Error==Error &&
        InstanceName.Equals(other.InstanceName,StringComparison.OrdinalIgnoreCase) &&
        Levels.SequenceEqual(other.Levels);
}
public record PanelChange(int? Before,int Requested,int? After,string Status,bool Ok);

public interface IPanelBrightness
{
    PanelState Read(Display d);
    void Set(Display d,int percent,PanelState expected,Action beforeWrite);
}

// Only used for an internal target. Windows identifies the WMI object by the complete
// monitor PnP path, usually with an additional "_0" instance suffix.
internal sealed class WindowsPanelBrightness : IPanelBrightness
{
    internal static bool MatchesInstance(string instance,string name)
    {
        if(string.IsNullOrWhiteSpace(instance))return false;
        if(name.Equals(instance,StringComparison.OrdinalIgnoreCase))return true;
        if(!name.StartsWith(instance+"_",StringComparison.OrdinalIgnoreCase))return false;
        var suffix=name[(instance.Length+1)..];
        return suffix.Length>0 && suffix.All(char.IsAsciiDigit);
    }

    internal static ManagementObject? Find(Display d,string className,string? exact=null)
    {
        var scope=new ManagementScope(@"\\.\root\WMI");
        using var query=new ManagementObjectSearcher(scope,new ObjectQuery("SELECT * FROM "+className),
            new System.Management.EnumerationOptions{Timeout=TimeSpan.FromSeconds(3),ReturnImmediately=true,Rewindable=false});
        using var items=query.Get();
        ManagementObject? found=null;
        try
        {
            foreach(ManagementObject item in items)
            {
                using(item)
                {
                    if(item["Active"] is not true || item["InstanceName"] is not string name ||
                        !MatchesInstance(d.Instance,name) ||
                        exact!=null && !name.Equals(exact,StringComparison.OrdinalIgnoreCase))continue;
                    if(found!=null)throw new IOException("Windows informa varias instancias activas para esta pantalla.");
                    found=(ManagementObject)item.Clone();
                }
            }
            return found;
        }
        catch{found?.Dispose();throw;}
    }
    static PanelState Query(Display d)
    {
        if(!d.IsInternal)throw new IOException("Se requiere una pantalla integrada.");
        Displays.Resolve(d);
        using var reader=Find(d,"WmiMonitorBrightness");
        if(reader==null)return new(-1,[],false,"El controlador no ofrece brillo de Windows para esta pantalla.");
        string name=(string)reader["InstanceName"];
        if(reader["CurrentBrightness"] is not byte current || current>100)
            return new(-1,[],false,"Windows no informó un brillo válido."){InstanceName=name};
        int[] levels=reader["Level"] is byte[] steps
            ? steps.Select(x=>(int)x).Distinct().Order().ToArray() : [];
        string? reason=null;
        if(!d.Unique)reason="Hay varias rutas para la pantalla. Solo lectura.";
        else if(levels.Length<2 || levels[^1]>100 || !levels.Contains(current))
            reason="El controlador no confirmó los niveles de brillo disponibles. Solo lectura.";
        else
        {
            try
            {
                using var writer=Find(d,"WmiMonitorBrightnessMethods",name);
                if(writer==null)reason="Windows solo permite consultar el brillo de esta pantalla.";
            }
            catch(Exception ex) when(ex is ManagementException or UnauthorizedAccessException or IOException or System.Runtime.InteropServices.COMException)
            {
                reason="Brillo solo de lectura. "+ex.Message;
            }
        }
        return new(current,levels,reason==null,reason){InstanceName=name};
    }

    public PanelState Read(Display d)=>Query(d);

    public void Set(Display d,int percent,PanelState expected,Action beforeWrite)=>Write(d,percent,expected,beforeWrite,false,default);
    internal void SetGradual(Display d,int percent,PanelState expected,Action beforeWrite,CancellationToken token)=>Write(d,percent,expected,beforeWrite,true,token);
    internal static IEnumerable<int> Steps(PanelState state,int end)
    {
        int last=state.Percent;
        for(int i=1;i<6;i++){
            double target=state.Percent+(end-state.Percent)*i/6d;
            int next=state.Levels.MinBy(n=>Math.Abs(n-target));
            if(next!=last && next!=end)yield return next;
            last=next;
        }
    }
    static void Write(Display d,int percent,PanelState expected,Action beforeWrite,bool smooth,CancellationToken token)
    {
        if(!d.Unique || !d.IsInternal || !expected.Supports(percent) ||
            !MatchesInstance(d.Instance,expected.InstanceName))
            throw new IOException("El nivel o la identidad de la pantalla integrada no es válido.");
        using var writer=Find(d,"WmiMonitorBrightnessMethods",expected.InstanceName)
            ?? throw new IOException("Ya no se encuentra el control de brillo de la pantalla integrada.");
        using var input=writer.GetMethodParameters("WmiSetBrightness");
        input["Timeout"]=0u;
        if(!expected.SameReading(Query(d)))throw new IOException("El brillo o la pantalla cambió antes de aplicar.");
        Displays.Resolve(d);
        beforeWrite();
        void Send(int level)
        {
            input["Brightness"]=checked((byte)level);
            using var result=writer.InvokeMethod("WmiSetBrightness",input,
                new InvokeMethodOptions{Timeout=TimeSpan.FromSeconds(4)});
            if(result?.Properties.Cast<PropertyData>().FirstOrDefault(p=>p.Name=="ReturnValue")?.Value
                is uint status && status!=0)throw new IOException($"Windows rechazó la orden de brillo ({status}).");
        }
        if(smooth){
            foreach(int level in Steps(expected,percent)){
                token.ThrowIfCancellationRequested();
                var clock=System.Diagnostics.Stopwatch.StartNew();
                Send(level);
                if(clock.ElapsedMilliseconds>=55)break;
                token.WaitHandle.WaitOne(Math.Max(0,85-(int)clock.ElapsedMilliseconds));
                // Do not queue additional intermediate values behind a slow WMI provider.
                using var reading=Find(d,"WmiMonitorBrightness",expected.InstanceName);
                if(reading==null)throw new IOException("La pantalla se desconectó durante la transición.");
                if(reading["CurrentBrightness"] is not byte actual || actual!=level)break;
            }
            token.ThrowIfCancellationRequested();
            Displays.Resolve(d);
        }
        Send(percent);
        Thread.Sleep(150);
    }
}
