using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DisplayProfiles;

public record Vcp(byte Code, uint? Value, uint? Max, uint[] Options, string? Error=null, bool Momentary=false)
{
    public string Hex => $"{Code:X2}";
}
public record Snapshot(Display Monitor, DateTimeOffset Time, string Capabilities, List<Vcp> Values, string? Error=null)
{
    public Dictionary<int,ColorLevel> Colors {get;init;}=[];
    public string ColorInfo {get;init;}="";
    public VibranceState? Vibrance {get; init;}
    public PanelState? Panel {get; init;}
    public Vcp? Find(byte code)
    {
        foreach(var value in Values)if(value.Code==code)return value;
        return null;
    }
}
public interface IBus:IDisposable
{
    string Capabilities();
    Vcp Read(byte code,uint[] options);
    void Set(byte code,uint value);
}

internal sealed class Ddc:IBus
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Physical
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
    }
    const string Lib="dxva2.dll";
    [DllImport(Lib,SetLastError=true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint h,out uint n);
    [DllImport(Lib,SetLastError=true)] static extern bool GetPhysicalMonitorsFromHMONITOR(nint h,uint n,[Out] Physical[] monitors);
    [DllImport(Lib,SetLastError=true)] static extern bool GetCapabilitiesStringLength(nint h,out uint size);
    [DllImport(Lib,SetLastError=true)] static extern bool CapabilitiesRequestAndCapabilitiesReply(nint h,[Out] byte[] caps,uint length);
    [DllImport(Lib,SetLastError=true)] static extern bool GetVCPFeatureAndVCPFeatureReply(nint h,byte code,out uint type,out uint value,out uint max);
    [DllImport(Lib,SetLastError=true)] static extern bool SetVCPFeature(nint h,byte code,uint value);
    [DllImport(Lib,SetLastError=true)] static extern bool DestroyPhysicalMonitor(nint h);
    [DllImport(Lib,SetLastError=true)] static extern bool DestroyPhysicalMonitors(uint n,Physical[] monitors);
    nint handle;
    readonly Display monitor;
    static string Error()
    {
        int err=Marshal.GetLastWin32Error();
        return $"0x{err:X8} · {new Win32Exception(err).Message}";
    }
    internal Ddc(Display d)
    {
        monitor=d;
        var h=Displays.Resolve(d);
        if(!GetNumberOfPhysicalMonitorsFromHMONITOR(h,out uint n)) throw new IOException(Error());
        if(n is 0 or >16) throw new IOException(Lang.Tr("No unique physical display found."));
        var monitors=new Physical[n];
        if(!GetPhysicalMonitorsFromHMONITOR(h,n,monitors)) throw new IOException(Error());
        if(n!=1)
        {
            DestroyPhysicalMonitors(n,monitors);
            throw new IOException(Lang.Tr("Multiple displays share the same logical output."));
        }
        handle=monitors[0].Handle;
    }
    public string Capabilities()
    {
        if(!GetCapabilitiesStringLength(handle,out uint n)) throw new IOException(Error());
        if(n is 0 or >65536) throw new IOException(Lang.Tr("Invalid capabilities length."));
        var buffer=new byte[n];
        if(!CapabilitiesRequestAndCapabilitiesReply(handle,buffer,n)) throw new IOException(Error());
        return Encoding.ASCII.GetString(buffer).TrimEnd('\0');
    }
    public Vcp Read(byte code,uint[] options)
    {
        Thread.Sleep(35);
        return GetVCPFeatureAndVCPFeatureReply(handle,code,out var type,out var value,out var max)
            ? new(code,value,max,options,null,type==0) : new(code,null,null,options,Error());
    }
    public void Set(byte code,uint value)
    {
        if(!monitor.Unique || !Catalog.Allowed(monitor,code)) throw new InvalidOperationException(Lang.Tr("Write blocked."));
        Displays.Resolve(monitor);
        Thread.Sleep(80);
        if(!SetVCPFeature(handle,code,value)) throw new IOException(Error());
        Thread.Sleep(180);
    }
    public void Dispose()
    {
        if(handle!=0) DestroyPhysicalMonitor(handle);
        handle=0;
    }
}
