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
        SetStatus("Vista previa en vivo · Los deslizadores modifican temporalmente la pantalla.",Accent);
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
                        SetStatus(session.HasChanges?"Vista previa en vivo · Cambios temporales.":"Vista previa en vivo · Valores iniciales.",Accent);
                }
                catch(Exception ex) when(ex is not OperationCanceledException)
                {
                    liveQueue.Remove(key);
                    Warn("Vista previa · "+ex.Message);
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
                SetStatus(keep==null?"Restaurando la pantalla…":"Verificando los ajustes…",Accent);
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
                Warn("Vista previa interrumpida. Revisa la copia de edición en Mis perfiles → Recuperar copia.");
                return false;
            }
            SetStatus(keep==null?"Vista previa finalizada.":"Ajustes verificados.");
            return true;
        }
        catch(Exception ex)
        {
            active=null;
            snap=null;
            Warn("No se pudo confirmar la restauración. "+ex.Message+" Actualiza la pantalla.");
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
