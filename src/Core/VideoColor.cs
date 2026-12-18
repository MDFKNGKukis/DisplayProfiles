using System.Runtime.InteropServices;
namespace DisplayProfiles;

internal sealed class VideoColor : IVibrance
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Device
    {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
    }
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? device,int index,ref Device entry,int flags);
    internal static string Vendor(string name)
    {
        Device e=new(){size=Marshal.SizeOf<Device>()};
        for(int i=0;EnumDisplayDevices(null,i,ref e,0);i++)
            if(string.Equals(name,e.name,StringComparison.OrdinalIgnoreCase))
                return e.id.ToUpperInvariant() switch {
                    var id when id.StartsWith(@"PCI\VEN_1002&")=>"AMD",
                    var id when id.StartsWith(@"PCI\VEN_10DE&")=>"NVIDIA",
                    var id when id.StartsWith(@"PCI\VEN_8086&")=>"Intel",
                    _=>Lang.Tr("Other")};
        return Lang.Tr("Unknown");
    }
    readonly NvidiaVibrance nv=new();
    public VibranceState Read(Display d)=>d.Gpu switch {
        "AMD"=>Amd.Access(d,4),
        "NVIDIA"=>nv.Read(d),
        _=>new(-1,false,Lang.Tr("This output has no compatible saturation control."))};
    public void Set(Display d,int percent,VibranceState expected)
    {
        if(d.Gpu=="AMD")Amd.Access(d,4,percent,expected);
        else if(d.Gpu=="NVIDIA")nv.Set(d,percent,expected);
        else throw new IOException(Lang.Tr("Incompatible GPU."));
    }
}

internal static class Amd
{
    const string dll="atiadlxx.dll";
    delegate nint Allocate(int bytes);
    static readonly Allocate allocator=Marshal.AllocHGlobal;
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Main_Control_Create(Allocate alloc,int connected,out nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Main_Control_Destroy(nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Adapter_NumberOfAdapters_Get(nint c,out int count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Adapter_AdapterInfo_Get(nint c,[Out] byte[] data,int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Display_DisplayInfo_Get(nint c,int adapter,out int count,out nint info,int force);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Display_Color_Get(nint c,int adapter,int display,int type,out int current,out int neutral,out int min,out int max,out int step);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(dll)] static extern int ADL2_Display_Color_Set(nint c,int adapter,int display,int type,int value);
    static void Check(int result)
    {
        if(result!=0)throw new IOException(Lang.Format($"Control unavailable in AMD ADL ({result})."));
    }
    static (int,int) Route(nint c,Display d)
    {
        Check(ADL2_Adapter_NumberOfAdapters_Get(c,out int count));
        if(count is <1 or >128)throw new IOException(Lang.Tr("No AMD adapters found."));
        // ADL SDK Windows AdapterInfo and ADLDisplayInfo contain inline ANSI buffers.
        const int adapterSize=1572,displaySize=552;
        byte[] data=new byte[count*adapterSize];
        Check(ADL2_Adapter_AdapterInfo_Get(c,data,data.Length));
        List<(int,int)> routes=[];
        for(int offset=0;offset<data.Length;offset+=adapterSize)
        {
            string name=System.Text.Encoding.ASCII.GetString(data,offset+536,256).Split('\0')[0];
            if(!name.Equals(d.Device,StringComparison.OrdinalIgnoreCase))continue;
            int adapter=BitConverter.ToInt32(data,offset+4);
            Check(ADL2_Display_DisplayInfo_Get(c,adapter,out int n,out var info,0));
            try
            {
                if(n is <1 or >128 || info==0)continue;
                for(int j=0;j<n;j++)
                {
                    var p=info+j*displaySize;
                    if((Marshal.ReadInt32(p,548)&3)==3 && Marshal.ReadInt32(p,8)==adapter)
                        routes.Add((adapter,Marshal.ReadInt32(p)));
                }
            }
            finally {Marshal.FreeHGlobal(info);}
        }
        if(routes.Count!=1)throw new IOException(Lang.Format($"AMD ADL reports {routes.Count} paths for this display."));
        return routes[0];
    }
    static T WithOutput<T>(Display d,Func<nint,int,int,T> operation)
    {
        Displays.Resolve(d);
        Check(ADL2_Main_Control_Create(allocator,1,out var c));
        try
        {
            var (a,i)=Route(c,d);
            return operation(c,a,i);
        }
        finally {ADL2_Main_Control_Destroy(c);}
    }

    // A read-only snapshot shares one short-lived driver context. No native handle
    // escapes the call and every subsequent write still revalidates its route.
    internal static Dictionary<int,VibranceState> ReadAll(Display d)
    {
        Dictionary<int,VibranceState> results=[];
        int[] types=d.IsInternal?[4,2,8,16,1]:[4,2,8,1];
        try{
            WithOutput(d,(c,a,i)=>{
                foreach(int type in types){
                    try{results[type]=AccessCore(d,type,null,null,c,a,i);}
                    catch(IOException ex){results[type]=new(-1,false,ex.Message);}
                }
                return true;
            });
        }
        catch(Exception ex) when(ex is not OperationCanceledException){
            foreach(int type in types)results[type]=new(-1,false,ex.Message);
        }
        return results;
    }

    internal static VibranceState Access(Display d,int type,int? percent=null,VibranceState? expected=null)
        =>WithOutput(d,(c,a,i)=>AccessCore(d,type,percent,expected,c,a,i));

    static VibranceState AccessCore(Display d,int type,int? percent,VibranceState? expected,nint c,int a,int i)
    {
        if(!d.IsInternal && type==16)throw new IOException(Lang.Tr("Setting only available on the built-in panel."));
        Check(ADL2_Display_Color_Get(c,a,i,type,out int raw,out int neutral,out int min,out int max,out int step));
        if(max<=min || raw<min || raw>max || (long)max-min>100000)
            throw new IOException(Lang.Tr("Invalid AMD range."));
        int range=max-min;
        int value=(int)Math.Round((raw-min)*100d/range);
        bool writable=d.Unique && step>0 && (type!=4 || step==1 && range>=100 && range%100==0);
        var state=new VibranceState(value,writable,writable?null:Lang.Tr("AMD read only."))
            {Step=step,Raw=raw,Neutral=neutral,Min=min,Max=max,Output=((uint)a<<16)|(uint)i};
        if(percent is int number)
        {
            if(!writable || state!=expected || (type==4 && number is <0 or >100))throw new IOException(Lang.Tr("The AMD setting changed."));
            Displays.Resolve(d);
            int next=type==4?min+(int)Math.Round(number*range/100d):number;
            if(next<min || next>max || (next-min)%step!=0)throw new IOException(Lang.Tr("Invalid AMD value."));
            Check(ADL2_Display_Color_Set(c,a,i,type,next));
        }
        return state;
    }

}

public sealed partial class MonitorService
{
    public VibranceState AmdColor(Display d,int type,int? raw=null,VibranceState? expected=null)=>Locked(()=>{
        if(d.Gpu!="AMD" || type is not (1 or 2 or 8 or 16))throw new IOException(Lang.Tr("Unsupported AMD control."));
        var state=Amd.Access(d,type,raw,expected);
        if(raw==null)return state;
        var after=Amd.Access(d,type);
        if(after.Raw!=raw || after.Output!=state.Output)throw new IOException(Lang.Tr("Could not verify the AMD change. Refresh the display."));
        return after;
    },default);
}
