namespace DisplayProfiles;

public sealed partial class MonitorService
{
    readonly Func<Display,IBus> open;
    readonly IVibrance? gpu;
    readonly IPanelBrightness? panel;
    public MonitorService(Func<Display,IBus>? factory=null,IVibrance? vibrance=null,IPanelBrightness? panel=null)
    {
        open=factory ?? (d=>new Ddc(d));
        gpu=vibrance ?? (factory==null ? new VideoColor() : null);
        this.panel=panel ?? (factory==null ? new WindowsPanelBrightness() : null);
    }

    PanelState? ReadPanelCore(Display d)
    {
        if(!d.IsInternal || panel==null)return null;
        try {return panel.Read(d);}
        catch(Exception ex) when(ex is not OperationCanceledException)
        {return new(-1,[],false,Lang.Tr("Could not read Windows brightness. ")+ex.Message);}
    }
    public PanelState? ReadPanel(Display d,CancellationToken token=default)=>Locked(()=>ReadPanelCore(d),token);

    VibranceState? ReadGpu(Display d)
    {
        try {return gpu?.Read(d);}
        catch(DllNotFoundException){return new(-1,false,Lang.Tr("Video driver not found."));}
        catch(Exception ex) when(ex is not OperationCanceledException){return new(-1,false,ex.Message);}
    }
    public VibranceState? ReadVibrance(Display d,CancellationToken token=default) => Locked(()=>ReadGpu(d),token);

    static T Locked<T>(Func<T> job,CancellationToken token)
    {
        using var mutex=new Mutex(false,@"Local\DisplayProfiles.Native.v1");
        try { if(!mutex.WaitOne(1000)) throw new IOException(Lang.Tr("Display busy. Wait and try again.")); }
        catch(AbandonedMutexException) {}
        try {token.ThrowIfCancellationRequested(); return job();} finally {mutex.ReleaseMutex();}
    }
    public Snapshot Capture(Display d, bool full=false, CancellationToken token=default) => Locked(()=>{
        var integrated=ReadPanelCore(d);
        token.ThrowIfCancellationRequested();
        var amd=d.Gpu=="AMD" && d.Unique && gpu is VideoColor ? Amd.ReadAll(d) : null;
        var nv=amd==null?ReadGpu(d):amd[4];
        var (colors,info)=PanelColor.Capture(d,amd:amd);
        token.ThrowIfCancellationRequested();
        try
        {
            var snapshot=CaptureMonitor(d,full,integrated!=null && integrated.Supports(integrated.Percent),token);
            return snapshot with {Vibrance=nv,Panel=integrated,Colors=colors,ColorInfo=info};
        }
        catch(IOException ex) when(d.IsInternal || colors.Count>0 || nv is {Percent:>=0 and <=100})
        {
            return new Snapshot(d,DateTimeOffset.Now,"",[],ex.Message){Vibrance=nv,Panel=integrated,Colors=colors,ColorInfo=info};
        }
    },token);
    Snapshot CaptureMonitor(Display d,bool full,bool windowsBrightness,CancellationToken token)
    {
        using var bus=open(d);
        string caps="",error="";
        try {caps=bus.Capabilities();}
        catch(IOException e) when(e.Message.StartsWith("0xC0262589",StringComparison.OrdinalIgnoreCase))
        {
            // The display can return a malformed capabilities reply just after a mode switch.
            // Repeat the read once. No writes are retried.
            if(token.WaitHandle.WaitOne(500))token.ThrowIfCancellationRequested();
            try {caps=bus.Capabilities();} catch(IOException retry){error=retry.Message;}
        }
        catch(IOException e){error=e.Message;}
        var table=Catalog.Parse(caps);
        if(table.Count==0)
        {
            if(!windowsBrightness)table[0x10]=[];
            error+=windowsBrightness?Lang.Tr(" No DDC/CI controls reported."):Lang.Tr(" No VCP list. Reading brightness only.");
        }
        if(Catalog.Legion(d) && caps.Length>0)
        {
            table.TryAdd(0x87,[]);
            if(full) foreach(byte c in new byte[]{0x0B,0x0C,0x6C,0x6E,0x70,0x8A,0x72,0xDC,0x62}) table.TryAdd(c,[]);
        }
        List<Vcp> values=[];
        foreach(var (code,options) in table)
        {
            token.ThrowIfCancellationRequested();
            if(windowsBrightness && code==0x10)continue;
            if(code is 0x01 or 0x04 or 0x05 or 0x06 or 0x08 or 0x0A or 0xB0 or 0xB7 or 0x60 or 0xD6 or 0xCA or 0xF7 or 0xF8)
                continue;
            if(!full && !Catalog.Allowed(d,code) && !(d.Product=="LEN66AA" && code is 0xE0 or 0xEA or 0xEB or 0xEF or 0xF9)) continue;
            values.Add(bus.Read(code,options));
        }
        return new Snapshot(d,DateTimeOffset.Now,caps,values,error==""?null:error);
    }
}
