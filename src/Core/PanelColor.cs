using System.Runtime.InteropServices;
namespace DisplayProfiles;

public record ColorLevel(int Value,int Min,int Max,int Step,int Default)
{
    public bool Accepts(int n)=>Step>0 && n>=Min && n<=Max && (n-Min)%Step==0;
    public static string Name(int k)=>k switch {
        1=>Lang.Tr("AMD color brightness"),2=>Lang.Tr("AMD contrast"),8=>Lang.Tr("AMD hue"),16=>Lang.Tr("AMD temperature (K)"),
        101=>"Gamma (×100)",102=>Lang.Tr("SDR contrast"),103=>Lang.Tr("Red"),104=>Lang.Tr("Green"),105=>Lang.Tr("Blue"),106=>Lang.Tr("Warmth"),_=>"Color"};
    public static bool Valid(int k,int n)=>k switch {
        1 or 2 or 8 or 16=>n is >=-10000 and <=30000,
        101 or 102=>n is >=80 and <=120,103 or 104 or 105=>n is >=70 and <=100,
        106=>n is >=-20 and <=20,_=>false};
}

internal static class PanelColor
{
    [DllImport("gdi32",CharSet=CharSet.Unicode)] static extern nint CreateDC(string driver,string device,nint output,nint init);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool GetDeviceGammaRamp(nint dc,[Out] ushort[] data);
    [DllImport("gdi32")] static extern bool SetDeviceGammaRamp(nint dc,ushort[] data);
    static string PathFor(Display d)=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DisplayProfiles","SDR-"+d.Id+".json");
    static Dictionary<int,int> Defaults()=>new(){{101,100},{102,100},{103,100},{104,100},{105,100},{106,0}};
    internal static ushort[] Curve(Dictionary<int,int> settings)
    {
        ushort[] ramp=new ushort[768];
        double exponent=100d/settings[101],contrast=settings[102]/100d;
        Span<double> intensity=stackalloc double[256];
        for(int i=0;i<256;i++){
            double x=exponent==1?i/255d:Math.Pow(i/255d,exponent);
            intensity[i]=Math.Clamp((x-.5)*contrast+.5,0,1);
        }
        double warmth=settings[106]/100d;
        for(int c=0;c<3;c++)
        {
            double gain=settings[103+c]/100d*(1-(c==0?Math.Max(0,-warmth):c==2?Math.Max(0,warmth):Math.Abs(warmth)*0.3));
            for(int i=0;i<256;i++)
            {
                ramp[c*256+i]=(ushort)Math.Round(65535*gain*intensity[i]);
            }
        }
        return ramp;
    }
    internal static void Blend(ushort[] start,ushort[] end,ushort[] frame,int step)
    {
        for(int j=0;j<frame.Length;j++)frame[j]=(ushort)((start[j]*(9-step)+end[j]*step+4)/9);
    }
    static ushort[] Read(nint dc)
    {
        ushort[] data=new ushort[768];
        if(dc==0 || !GetDeviceGammaRamp(dc,data))throw new IOException(Lang.Tr("The driver cannot read the SDR curve."));
        return data;
    }
    static bool Same(ushort[] a,ushort[] b){
        if(a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(Math.Abs(a[i]-b[i])>257)return false;
        return true;
    }
    static readonly ushort[] neutralRamp=Curve(Defaults());
    // One slider tick can fall inside the tolerance for both curves.
    internal static bool CloserToSaved(ushort[] data,ushort[] saved,ushort[] neutral)
    {
        if(!Same(data,saved))return false;
        if(!Same(data,neutral))return true;
        long errorSaved=0,errorNeutral=0;
        for(int i=0;i<data.Length;i++){
            errorSaved+=Math.Abs(data[i]-saved[i]);
            errorNeutral+=Math.Abs(data[i]-neutral[i]);
        }
        return errorSaved<errorNeutral;
    }
    static Dictionary<int,int> Identify(Display d,ushort[] data)
    {
        var normal=Defaults();
        var neutral=neutralRamp;
        if(data.AsSpan().SequenceEqual(neutral))return normal;
        if(File.Exists(PathFor(d))){
            var saved=Files.Load<Dictionary<int,int>>(PathFor(d));
            if(saved.Count==normal.Count && normal.Keys.All(k=>saved.TryGetValue(k,out int n)&&ColorLevel.Valid(k,n))
                && CloserToSaved(data,Curve(saved),neutral))return saved;
        }
        if(Same(data,neutral))return normal;
        throw new IOException(Lang.Tr("An external calibration is active. Its color curve will be preserved."));
    }
    internal static (Dictionary<int,ColorLevel>,string) Capture(Display d,int? only=null,Dictionary<int,VibranceState>? amd=null)
    {
        Dictionary<int,ColorLevel> levels=[];
        List<string> notes=[];
        if(!d.Unique || d.Gpu=="")return (levels,"");
        if(d.Gpu=="AMD")
        foreach(int k in new[]{2,8,16,1})
        {
            try{
                if((only.HasValue && only!=k) || (!d.IsInternal && k==16))continue;
                var x=amd==null?Amd.Access(d,k):amd[k];
                if(!x.Raw.HasValue){notes.Add(ColorLevel.Name(k)+" · "+x.Error);continue;}
                var level=new ColorLevel(x.Raw!.Value,x.Min!.Value,x.Max!.Value,x.Step,x.Neutral!.Value);
                if(x.CanWrite && level.Accepts(level.Value) && level.Accepts(level.Default))levels[k]=level;
                else notes.Add(ColorLevel.Name(k)+Lang.Tr(" · read only"));
            }catch(Exception ex){notes.Add(ColorLevel.Name(k)+" · "+ex.Message);}
        }
        if(d.IsInternal && (only==null || only>=100))
        {
            if(d.Gpu is not ("AMD" or "NVIDIA"))notes.Add(Lang.Format($"This output uses {d.Gpu}. Digital Vibrance requires an NVIDIA output."));
            if(!d.Sdr)notes.Add(Lang.Tr("Curves disabled because advanced color is active or SDR mode could not be confirmed."));
            else try{
                var dc=CreateDC("DISPLAY",d.Device,0,0);
                try{
                    foreach(var (k,v) in Identify(d,Read(dc)))
                        levels[k]=k switch {101 or 102=>new(v,80,120,1,100),106=>new(v,-20,20,1,0),_=>new(v,70,100,1,100)};
                }finally{if(dc!=0)DeleteDC(dc);}
            }catch(Exception ex){notes.Add(ex.Message);}
        }
        return (levels,string.Join(" ",notes));
    }
    internal static void Apply(Snapshot s,Dictionary<int,int> wanted,CancellationToken token,bool smooth)
    {
        var d=s.Monitor;
        foreach(var (k,v) in wanted.Where(x=>x.Key<100)){
            token.ThrowIfCancellationRequested();
            if(d.Gpu!="AMD")throw new IOException(Lang.Tr("AMD is required."));
            var current=Amd.Access(d,k);
            if(current.Raw!=s.Colors[k].Value)throw new IOException(Lang.Tr("Changed setting · ")+ColorLevel.Name(k));
            if(current.Raw!=v)Amd.Access(d,k,v,current);
            if(Amd.Access(d,k).Raw!=v)throw new IOException(Lang.Tr("Could not verify ")+ColorLevel.Name(k));
        }
        if(!wanted.Keys.Any(k=>k>=100))return;
        token.ThrowIfCancellationRequested();
        Displays.Resolve(d);
        if(!d.IsInternal || !d.Sdr || !d.Unique)throw new IOException(Lang.Tr("SDR output unavailable."));
        var dc=CreateDC("DISPLAY",d.Device,0,0);
        try{
            var original=Read(dc);
            var next=Identify(d,original);
            if(next.Any(x=>s.Colors[x.Key].Value!=x.Value))throw new IOException(Lang.Tr("The SDR curve changed. Refresh the display."));
            if(wanted.Where(x=>x.Key>=100).All(x=>next[x.Key]==x.Value))return;
            foreach(var (k,v) in wanted.Where(x=>x.Key>=100))next[k]=v;
            var ramp=Curve(next);

            try{
                if(smooth){
                    var frame=new ushort[768];
                    for(int i=1;i<9;i++){
                        token.ThrowIfCancellationRequested();
                        var clock=System.Diagnostics.Stopwatch.StartNew();
                        Blend(original,ramp,frame,i);
                        if(!SetDeviceGammaRamp(dc,frame) || clock.ElapsedMilliseconds>=30)break;
                        token.WaitHandle.WaitOne(Math.Max(0,42-(int)clock.ElapsedMilliseconds));
                    }
                    token.ThrowIfCancellationRequested();
                }
                if(!SetDeviceGammaRamp(dc,ramp))throw new IOException(Lang.Tr("The driver rejected the SDR curve."));
                var actual=Read(dc);
                if(!Same(actual,ramp) || actual.AsSpan().SequenceEqual(original))
                    throw new IOException(Lang.Tr("The driver did not confirm the SDR curve."));
                Files.Save(PathFor(d),next);
            }catch{
                if(!SetDeviceGammaRamp(dc,original)||!Same(Read(dc),original))throw new IOException(Lang.Tr("Could not verify SDR restoration."));
                throw;
            }
        }finally{if(dc!=0)DeleteDC(dc);}
    }
}
