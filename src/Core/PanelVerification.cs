using System.Diagnostics;
using System.Text.Json;

namespace DisplayProfiles;

public sealed partial class MonitorService
{
    // WMI may publish both the requested level and an earlier step before settling.
    // Wait for independent matching samples. Never repeat the hardware write.
    PanelState? SettlePanel(Display d,PanelState reference,int goal,PanelState? reading,
        bool requireStable,CancellationToken token)
    {
        int matches=0;
        var timer=Stopwatch.StartNew();
        for(int attempt=0;;attempt++)
        {
            token.ThrowIfCancellationRequested();
            if(reading==null || !reference.SameReading(reading,reading.Percent) || !reading.Supports(reading.Percent))
                return null;
            if(reading.Percent==goal)
            {
                if(!requireStable || ++matches>=3)return reading;
            }
            else {matches=0;requireStable=true;}
            if(attempt>=14 || timer.ElapsedMilliseconds>=2200)return null;
            if(token.WaitHandle.WaitOne(125))token.ThrowIfCancellationRequested();
            reading=ReadPanelCore(d);
        }
    }

    public PanelState? ConfirmPanel(Display d,PanelState reference,int goal,PanelState? reading,CancellationToken token)
        =>Locked(()=>SettlePanel(d,reference,goal,reading,true,token),token);

    // 1.5 recorded a permanent lock on one late sample even after a successful
    // verification. Only retire that exact marker, with the matching operation.
    public bool RecoverLegacyPanel(Display d,string directory,CancellationToken token=default)=>Locked(()=>{
        var marker=PanelMarker(directory,d);
        const string oldReason="La lectura final del brillo de Windows ya no coincide.";
        if(!d.Unique || !d.IsInternal || !File.Exists(marker))return false;
        try
        {
            if(File.ReadAllText(marker).Trim()!=oldReason)return false;
            var time=File.GetLastWriteTimeUtc(marker);
            var result=new DirectoryInfo(directory).EnumerateFiles("*-resultado.json")
                .Where(f=>f.LastWriteTimeUtc<=time && (time-f.LastWriteTimeUtc).TotalSeconds<30)
                .MaxBy(f=>f.LastWriteTimeUtc);
            if(result==null || result.Length>1048576)return false;
            using var json=JsonDocument.Parse(File.ReadAllBytes(result.FullName));
            var root=json.RootElement;
            if(root.GetProperty("Id").GetString()!=d.Id)return false;
            var change=root.GetProperty("report").GetProperty("Panel").Deserialize<PanelChange>();
            if(change is not {Ok:true,Requested:>=0 and <=100} || change.After!=change.Requested)return false;
            var first=ReadPanelCore(d);
            if(first==null || !first.Supports(change.Requested) || first.Percent!=change.Requested ||
                !WindowsPanelBrightness.MatchesInstance(d.Instance,first.InstanceName) ||
                SettlePanel(d,first,change.Requested,first,true,token)==null)return false;
            if(time!=File.GetLastWriteTimeUtc(marker) || File.ReadAllText(marker).Trim()!=oldReason)return false;
            File.Move(marker,marker+"."+DateTime.UtcNow.Ticks+".recuperado");
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException
            or KeyNotFoundException or InvalidOperationException){return false;}
    },token);
}
