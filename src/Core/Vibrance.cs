using System.Runtime.InteropServices;
using System.Text;

namespace DisplayProfiles;

// Percent=-1 means no valid reading. A driver that can only read is still useful for diagnostics.
public record VibranceState(int Percent, bool CanWrite, string? Error=null)
{
    public int Step {get;init;}
    public int? Raw { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public int? Neutral { get; init; }
    public uint? Output { get; init; }
}

public record VibranceChange(int? Before,int Requested,int? After,string Status,bool Ok);

public interface IVibrance
{
    VibranceState Read(Display d);
    void Set(Display d,int percent,VibranceState expected);
}

// The DVC extension isn't part of the public NVAPI ABI. Resolve it at runtime and
// require a reversible scale and a one-to-one output mapping before any write.
internal sealed class NvidiaVibrance : IVibrance
{
    [StructLayout(LayoutKind.Sequential)]
    struct Dvc
    {
        public uint Version;
        public int Current, Min, Max, Neutral;
        public static Dvc New(int raw=0)=>new(){Version=0x10000u | (uint)Marshal.SizeOf<Dvc>(),Current=raw};
    }

    [DllImport("nvapi64.dll",EntryPoint="nvapi_QueryInterface",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern nint Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Lifetime();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)] delegate int ByName(string device,out nint handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetName(nint handle,[Out] byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetOutput(nint handle,out uint output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DigitalControl(nint handle,uint output,ref Dvc info);

    static T Bind<T>(uint id) where T:Delegate
    {
        var ptr=Query(id);
        if(ptr==0)throw new NotSupportedException("NVAPI no ofrece Digital Vibrance compatible.");
        return Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }
    static void Check(int status,string operation)
    {
        if(status!=0)throw new IOException($"NVAPI · {operation} (código {status}).");
    }

    static VibranceState Access(Display d,int? requested,VibranceState? expected=null)
    {
        if(requested is <0 or >100)throw new ArgumentOutOfRangeException(nameof(requested));
        if(requested!=null && !d.Unique)throw new IOException("Identidad de pantalla ambigua.");
        Displays.Resolve(d);
        var init=Bind<Lifetime>(0x0150e828);
        var close=Bind<Lifetime>(0xd22bdd7e);
        Check(init(),"inicialización");
        try
        {
            Check(Bind<ByName>(0x35c29134)(d.Device,out var display),"salida NVIDIA no disponible");
            if(display==0)throw new IOException("La salida no se pudo identificar.");
            var name=new byte[64];
            Check(Bind<GetName>(0x22a78b05)(display,name),"identidad de pantalla");
            if(!d.Device.Equals(Encoding.ASCII.GetString(name).TrimEnd('\0'),StringComparison.OrdinalIgnoreCase))
                throw new IOException("La pantalla NVIDIA no coincide con la de Windows.");
            Check(Bind<GetOutput>(0xd995937e)(display,out var output),"conector");
            if(!System.Numerics.BitOperations.IsPow2(output))
                throw new IOException("La ruta de vídeo NVIDIA no es inequívoca.");
            var info=Dvc.New();
            Check(Bind<DigitalControl>(0x0e45002d)(display,output,ref info),"lectura de Digital Vibrance");
            if(info.Min < -65535 || info.Max > 65535 || info.Max<=info.Min ||
                info.Current<info.Min || info.Current>info.Max || info.Neutral<info.Min || info.Neutral>info.Max)
                throw new IOException("Intervalo de Digital Vibrance no válido.");
            var span=info.Max-info.Min;
            var value=(int)Math.Round(100d*(info.Current-info.Min)/span,MidpointRounding.AwayFromZero);
            bool exact=span%100==0 && info.Neutral==info.Min+span/2 && info.Current==info.Min+value*(span/100);
            bool writable=d.Unique && exact && Query(0x4a82c2b1)!=0;
            var reading=new VibranceState(value,writable,writable?null:"Digital Vibrance disponible solo para lectura.")
            {
                Min=info.Min,Max=info.Max,Raw=info.Current,Neutral=info.Neutral,Output=output
            };
            if(requested is int percent)
            {
                if(!writable)throw new IOException(reading.Error);
                if(reading!=expected)throw new IOException("La salida o Digital Vibrance cambió antes de escribir.");
                var next=Dvc.New(info.Min+percent*(span/100));
                Displays.Resolve(d);
                Check(Bind<DigitalControl>(0x4a82c2b1)(display,output,ref next),"escritura de Digital Vibrance");
                Thread.Sleep(120);
            }
            return reading;
        }
        finally {close();}
    }

    public VibranceState Read(Display d)=>Access(d,null);
    public void Set(Display d,int percent,VibranceState expected)=>Access(d,percent,expected);
}
