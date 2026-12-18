using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    MonitorService.LiveEdit? live;
    CancellationTokenSource? liveStop;
    readonly Dictionary<int,int?> liveQueue=[];
    Task liveWorker=Task.CompletedTask;
    bool finishingLive;

    void StartLive()
    {
        if(live!=null || snap==null || finishingLive || !editing || suspended || !snap.Monitor.Unique)return;
        live=new(service,snap,history);
        liveStop=new();
        SetStatus(Lang.Tr("Live preview · Sliders temporarily change your display."),Accent);
    }

    void QueueLive(int key,int? value)
    {
        if(!editing || finishingLive || live==null || liveStop==null || liveStop.IsCancellationRequested)return;
        // Keep only the last position for each slider while the driver is busy.
        liveQueue[key]=value;
        if(liveWorker.IsCompleted)liveWorker=PumpLive(live,liveStop.Token);
    }

    async Task PumpLive(MonitorService.LiveEdit session,CancellationToken token)
    {
        try
        {
            while(liveQueue.Count>0 && !finishingLive)
            {
                await Task.Delay(75,token);
                if(finishingLive || liveQueue.Count==0)return;
                var (key,value)=liveQueue.First();
                liveQueue.Remove(key);
                try
                {
                    await Task.Run(()=>session.Change(key,value,token),token);
                    if(!finishingLive && !token.IsCancellationRequested)
                        SetStatus(session.HasChanges?Lang.Tr("Live preview · Temporary changes."):Lang.Tr("Live preview · Initial settings."),Accent);
                }
                catch(Exception ex) when(ex is not OperationCanceledException)
                {
                    liveQueue.Remove(key);
                    Warn(Lang.Tr("Preview · ")+ex.Message);
                }
            }
        }
        catch(OperationCanceledException){liveQueue.Clear();}
    }

    async Task<bool> FinishLive(Profile? keep=null)
    {
        if(live==null || liveStop==null)return true;
        if(finishingLive)return false;
        var session=live;
        var stop=liveStop;
        finishingLive=busy=writing=true;
        liveQueue.Clear();
        Nav.IsEnabled=BottomNav.IsEnabled=EditorBar.IsEnabled=Body.IsEnabled=Picker.IsEnabled=Refresh.IsEnabled=false;
        try
        {
            await liveWorker;
            if(session.Used && snap!=null && !stop.IsCancellationRequested){
                SetStatus(keep==null?Lang.Tr("Restoring display…"):Lang.Tr("Verifying settings…"),Accent);
                var d=snap.Monitor;
                var updated=await Task.Run(()=>{
                    session.Restore(stop.Token,keep);
                    return service.Capture(d,false,stop.Token);
                },stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                snap=updated;
                CheckActiveReading();
            }
            if(stop.IsCancellationRequested){
                Warn(Lang.Tr("Live preview interrupted. Check My profiles → Restore backup."));
                return false;
            }
            SetStatus(keep==null?Lang.Tr("Preview finished."):Lang.Tr("Settings verified."));
            return true;
        }
        catch(Exception ex)
        {
            active=null;
            snap=null;
            Warn(Lang.Tr("Could not confirm restoration. ")+ex.Message+Lang.Tr(" Refresh the display."));
            return false;
        }
        finally
        {
            stop.Dispose();
            liveStop=null;
            live=null;
            finishingLive=busy=writing=false;
            Nav.IsEnabled=BottomNav.IsEnabled=EditorBar.IsEnabled=Body.IsEnabled=Picker.IsEnabled=Refresh.IsEnabled=true;
            if(!closed)UpdateTray();
        }
    }
}
