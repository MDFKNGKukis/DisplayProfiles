using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace DisplayProfiles;

public record Display(string Id, string Product, string Model, string Port, string Mode, string Device,
    string Instance, bool Unique, string EdidHash)
{
    public bool Sdr {get;init;}
    public string Gpu {get;init;}="";
    public bool IsInternal { get; init; }
    public override string ToString() => $"{Model}  ·  {Port}  ·  {Device.Replace(@"\\.\","")}";
}

public static unsafe class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Info
    {
        public int size;
        public fixed int rects[8];
        public uint flags;
        public fixed char device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Luid { public uint Low; public int High; }

    // Windows DISPLAYCONFIG_PATH_INFO, QDC_ONLY_ACTIVE_PATHS.
    [StructLayout(LayoutKind.Explicit, Size=72)]
    struct PathInfo
    {
        [FieldOffset(0)] public Luid source;
        [FieldOffset(8)] public uint sourceId;
        [FieldOffset(12)] public uint modeIndex;
        [FieldOffset(20)] public Luid target;
        [FieldOffset(28)] public uint targetId;
        [FieldOffset(36)] public uint technology;
        [FieldOffset(48)] public uint numerator;
        [FieldOffset(52)] public uint denominator;
    }
    [StructLayout(LayoutKind.Explicit, Size=64)]
    struct ModeInfo
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(16)] public uint width;
        [FieldOffset(20)] public uint height;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint type, size; public Luid adapter; public uint id; }
    struct Advanced { public Header header; public uint flags,encoding,bits; }
    static bool StandardColor(PathInfo p)
    {
        Advanced a=new(){flags=0,encoding=0,bits=0,header=new(){type=9,size=(uint)sizeof(Advanced),adapter=p.target,id=p.targetId}};
        return DisplayConfigGetDeviceInfo(&a.header)==0 && (a.flags&2)==0;
    }
    struct Source { public Header header; public fixed char name[32]; }
    struct Target
    {
        public Header header;
        public fixed uint data[4];
        public fixed char friendly[64];
        public fixed char path[128];
    }
    delegate bool Callback(nint handle,nint dc,nint rect,nint data);
    [DllImport("user32",SetLastError=true)] static extern bool EnumDisplayMonitors(nint dc,nint clip,Callback cb,nint data);
    [DllImport("user32",SetLastError=true)] static extern bool GetMonitorInfoW(nint handle,ref Info info);
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint flags,ref uint count,PathInfo* paths,ref uint n,ModeInfo* modes,nint topology);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(Header* info);

    static Dictionary<string,nint> Handles()
    {
        var result=new Dictionary<string,nint>(StringComparer.OrdinalIgnoreCase);
        if(!EnumDisplayMonitors(0,0,(h,_,_,_)=>{
            Info info=new(){size=sizeof(Info)};
            if(GetMonitorInfoW(h,ref info)) result[new string(info.device)]=h;
            return true;
        },0)) throw new Win32Exception();
        return result;
    }

    static string Descriptor(byte[] edid,byte type)
    {
        for(int i=54;i+18<=Math.Min(126,edid.Length);i+=18)
            if(edid[i]==0 && edid[i+1]==0 && edid[i+3]==type)
                return Encoding.ASCII.GetString(edid,i+5,13).Trim('\0',' ','\n','\r');
        return "";
    }

    internal static bool InternalOutput(uint technology)=>technology==0x80000000 ||
        (technology & 0x7fffffff) is 6 or 11 or 13;

    internal static bool Identifiable(bool hasSerial,bool builtIn,string instance)
    {
        if(hasSerial)return true;
        // A fixed internal connection is identified by its full PnP instance. External
        // monitors can be exchanged on a cable, so they still require the EDID serial.
        var parts=instance.Split('\\');
        return builtIn && parts.Length==3 && parts[0].Equals("DISPLAY",StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(parts[1]) && !string.IsNullOrWhiteSpace(parts[2]);
    }

    internal static List<Display> CheckRoutes(List<Display> result)=>
        result.Select(d=>result.Count(x=>x.Id==d.Id || x.Device==d.Device ||
            x.Instance.Equals(d.Instance,StringComparison.OrdinalIgnoreCase))>1
            ? d with {Unique=false,Id=d.Id+"-"+d.Device[^1]} : d)
            .OrderByDescending(d=>d.Product=="LEN66AA").ThenByDescending(d=>d.IsInternal).ToList();

    public static List<Display> List()
    {
        var handles=Handles();
        int err=GetDisplayConfigBufferSizes(2,out var np,out var nm);
        if(err!=0) throw new Win32Exception(err);
        if(np==0) return [];
        PathInfo[] paths=new PathInfo[np];
        ModeInfo[] modes=new ModeInfo[nm];
        fixed(PathInfo* p=paths) fixed(ModeInfo* m=modes)
            err=QueryDisplayConfig(2,ref np,p,ref nm,m,0);
        if(err!=0) throw new Win32Exception(err);
        List<Display> result=[];
        foreach(var path in paths.Take((int)np))
        {
            Source src=new(){header=new(){type=1,size=(uint)sizeof(Source),adapter=path.source,id=path.sourceId}};
            Target dst=new(){header=new(){type=2,size=(uint)sizeof(Target),adapter=path.target,id=path.targetId}};
            if(DisplayConfigGetDeviceInfo(&src.header)!=0 || DisplayConfigGetDeviceInfo(&dst.header)!=0) continue;
            string device=new(src.name);
            if(!handles.ContainsKey(device)) continue;
            string[] parts=new string(dst.path).Split('#');
            if(parts.Length<3) continue;
            string product=parts[1].ToUpperInvariant(), instance=$@"DISPLAY\{product}\{parts[2]}";
            using var key=Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instance}\Device Parameters");
            var edid=key?.GetValue("EDID") as byte[] ?? [];
            string model=Descriptor(edid,0xfc), serial=Descriptor(edid,0xff);
            if(model=="") model=new string(dst.friendly);
            bool valid=edid.Length>=128 && edid.Take(128).Sum(b=>(int)b)%256==0 && edid[0]==0 && edid[1]==255;
            bool hasSerial=valid && serial.Length>=4 && serial.Any(c=>c!='0') && serial!="12345678";
            bool builtIn=InternalOutput(path.technology);
            string hash=Convert.ToHexString(SHA256.HashData(edid))[..24];
            string id=product+"-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                hasSerial ? serial+hash : instance+hash)))[..24];
            string port=builtIn ? (path.technology & 0x7fffffff) switch {
                6=>Lang.Tr("Built-in (LVDS)"),11=>Lang.Tr("Built-in (eDP)"),13=>Lang.Tr("Built-in (UDI)"),_=>Lang.Tr("Built-in")
            } : path.technology switch {10=>"DisplayPort",5=>"HDMI",4=>"DVI",0=>"VGA",_=>Lang.Tr("Output ")+path.technology};
            string mode="";
            if(path.modeIndex<nm && modes[path.modeIndex].type==1)
            {
                var m=modes[path.modeIndex];
                mode=$"{m.width} × {m.height}";
            }
            if(path.denominator>0) mode+=$"  ·  {(double)path.numerator/path.denominator:0.##} Hz";
            result.Add(new Display(id,product,model==""?product:model,port,mode,device,instance,
                Identifiable(hasSerial,builtIn,instance),hash){IsInternal=builtIn,Sdr=StandardColor(path),Gpu=VideoColor.Vendor(device)});
        }
        return CheckRoutes(result);
    }

    internal static nint Resolve(Display expected)
    {
        if(!List().Contains(expected) || !Handles().TryGetValue(expected.Device,out nint handle))
            throw new IOException(Lang.Tr("The display or connection changed. Detect displays again."));
        return handle;
    }
}
