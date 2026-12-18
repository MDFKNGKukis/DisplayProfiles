using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    Snapshot? compareA,compareB;
    string comparison="",session="",comparisonResult="";
    void ClearComparison()
    {
        compareA=compareB=null;
        comparison="";session="";
        automation?.Resume();
    }
    async void Scan(bool compare,string setting)
    {
        var monitor=target;
        if(monitor==null)return;
        bool start=compare && compareA==null;
        if(start)automation.Pause();
        await Work("Leyendo los ajustes de pantalla…",async token=>{
            var full=await Task.Run(()=>service.Capture(monitor,true,token),token);
            token.ThrowIfCancellationRequested();
            if(!full.Values.Any(v=>v.Value!=null) && (compare || !monitor.IsInternal && full.Vibrance?.Percent is not (>=0 and <=100)))
                throw new IOException(full.Error??"La pantalla no responde.");
            snap=full;
            CheckActiveReading();
            string folder=Path.Combine(captures,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            if(start){session=folder;comparison=setting;comparisonResult="";}
            string dir=compare?session:folder;
            string part=!compare?"captura":start?"A":compareB==null?"B":"Retorno";
            Diagnostics.Export(Path.Combine(dir,part),full);
            if(start) compareA=full;
            else if(compare && compareA!=null)
            {
                bool final=compareB!=null;
                var list=Diagnostics.Compare(compareA,compareB??full,final?full:null);
                Files.Save(Path.Combine(dir,"comparacion-"+part+".json"),new{Ajuste=comparison,Diferencias=list});
                comparisonResult=comparison+"   ·   "+(list.Count==0?"Sin diferencias en los códigos leídos.":string.Join("\n",list.Select(x=>
                    $"0x{x.Vcp}    {x.Initial} → {x.Changed}"+(final?$" → {x.Restored}":"")+"    "+x.Confidence)));
                if(final)ClearComparison();else compareB=full;
            }
            SetStatus(compare?"Captura "+part+" guardada.":"Diagnóstico guardado en JSON, CSV y Markdown.");
        });
        if(start && compareA==null && !closed)automation.Resume();
    }
    void OpenFolder(string directory)
    {
        Directory.CreateDirectory(directory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory){UseShellExecute=true});
    }
    void Diagnose()
    {
        if(target==null){Add(Hint("Selecciona una pantalla conectada para iniciar el diagnóstico."));return;}
        var export=Btn("Leer y exportar",()=>Scan(false,""),true,"\uE896");
        string identity=!target.Unique?"Solo lectura por identidad ambigua":target.IsInternal?"Pantalla integrada":"Identidad por EDID";
        Add(Card(Stack(Text(target.Model+"   ·   "+target.Product,18,White,true,5),
            Hint(target.Mode+"   ·   "+target.Port+"   ·   "+identity),
            Actions(export,Btn("Ver capturas",()=>OpenFolder(captures)),Btn("Ver historial",()=>OpenFolder(history))))));
        if(snap!=null){
            Add(Subtitle("GPU · "+target.Gpu));
            if(snap.ColorInfo!="")Add(Hint(snap.ColorInfo));
            foreach(var (key,v) in snap.Colors)Add(Text($"{ColorLevel.Name(key)}   ·   {v.Value}    ({v.Min} a {v.Max})",13,Muted,false,5));
        }
        if(target.IsInternal)
        {
            bool writable=PanelReady && !PanelBlocked();
            string status=PanelStatus();
            if(snap?.Panel?.Levels is {Length:>0} levels)
                status+=levels.Length<=16?"   ·   "+string.Join(" · ",levels)+" %":$"   ·   {levels.Min()} % a {levels.Max()} %";
            Add(Card(Stack(Row(Text("Brillo de Windows",15,White,true,4),
                Text(PanelValue(snap?.Panel?.Percent),15,writable?Green:Muted,true)),
                Text("WMI  ·  "+status,12,writable?Muted:Yellow))));
        }
        if(snap!=null && ShowVibrance)
        {
            bool writable=VibranceReady && !VibranceBlocked();
            Add(Card(Stack(Row(Text(VendorName+" "+ColorName,15,White,true,4),
                Text(VibranceValue(snap.Vibrance?.Percent),15,writable?Green:Muted,true)),
                Text((writable?VendorName+" · Control disponible. ":"")+VibranceStatus(),12,Muted))));
        }
        bool showComparison=!target.IsInternal || Ready || compareA!=null;
        if(showComparison)Add(Subtitle("Comparación asistida del OSD"));
        if(!Ready && compareA==null)
        {
            if(showComparison)Add(Hint("Se necesita una lectura DDC/CI para comparar los ajustes físicos."));
        }
        else if(compareA==null)
        {
            var choice=Choose(new[]{"Realce de oscuros","Overdrive","Brillo","Contraste","Saturación","Nitidez","Gamma",
                "Ganancia roja","Ganancia verde","Ganancia azul","Luz azul reducida","Contraste dinámico","Otro ajuste de imagen"},205);
            Add(Card(Stack(Hint("Elige un ajuste. El asistente registra tres lecturas y pausa las reglas y los atajos durante la prueba."),
                Actions(choice,Btn("Capturar inicio",()=>Scan(true,(string)choice.SelectedItem))))));
        }
        else
        {
            var change=compareB==null;
            Add(Card(Stack(Text(comparison,15,Accent,true,6),Hint(change?
                "Cambia solo ese ajuste desde el menú físico. Cierra el menú y confirma el cambio.":
                "Restaura el valor inicial desde el menú físico y cierra el menú antes de confirmar."),
                Actions(Btn(change?"Ya lo cambié":"Ya lo restauré",()=>Scan(true,comparison),true),
                    Btn("Cancelar prueba",()=>{ClearComparison();Draw();SetStatus("Comparación cancelada. Revisa el OSD.",Yellow);})))));
        }
        if(comparisonResult!="")Add(Card(Text(comparisonResult,13)));
        if(report!=null)
        {
            Add(Subtitle("Última aplicación"));
            if(report.Panel is { } panel)
                Add(Text($"Brillo de Windows   {PanelValue(panel.Before)} → {PanelValue(panel.Requested)}   ·   Lectura final {PanelValue(panel.After)}   ·   {panel.Status}",
                    13,panel.Ok?Green:Yellow,false,6));
            if(report.Vibrance is { } gpu)
                Add(Text($"{ColorName}   {VibranceValue(gpu.Before)} → {VibranceValue(gpu.Requested)}   ·   Lectura final {VibranceValue(gpu.After)}   ·   {gpu.Status}",
                    13,gpu.Ok?Green:Yellow,false,6));
            foreach(var item in report.Results)Add(Text($"0x{item.Code:X2}   {item.Before} → {item.Requested}   ·   {item.Status}",13,item.Ok?Green:Yellow,false,6));
        }
        if(snap!=null && (!target.IsInternal || snap.Values.Count>0))
        {
            var visible=snap.Values.Where(f=>Catalog.ProfileControl(target,f.Code)).ToArray();
            Add(Subtitle($"Lecturas VCP  ·  {visible.Length}"));
            if(snap.Error!=null) Add(Hint(snap.Error));
            var grid=Stack();
            foreach(var f in visible)
            {
                var state=IsBlocked(f.Code)?"Bloqueado":Catalog.State(snap,f);
                var values=f.Value==null?"—":$"{f.Value} / {f.Max}";
                var details=Text($"0x{f.Hex}    {Catalog.Label(snap.Monitor,f.Code)}    ·    {values}",13,White,true);
                var row=Row(details,Text(state,12,state=="Control disponible"?Green:Muted));
                row.Margin=new(0,5,0,6);grid.Children.Add(row);
                if(f.Error!=null)grid.Children.Add(Text(f.Error,12,Yellow,false,5));
                if(f.Options.Length>0)grid.Children.Add(Text("Descriptor   "+string.Join("   ",f.Options),12,Muted,false,5));
            }
            Add(Card(grid));
            if(!string.IsNullOrWhiteSpace(snap.Capabilities))
                Add(Subtitle("Capacidades DDC/CI"),Card(Text(snap.Capabilities,12,Muted)));
        }
        else if(snap!=null && target.IsInternal)
            Add(Hint(snap.Error??"No se detectaron controles DDC/CI adicionales."));
        Add(Subtitle("Registro local"),Btn("Abrir datos de la aplicación",()=>OpenFolder(dataRoot)));
        string path=Path.Combine(dataRoot,"eventos.log");
        if(File.Exists(path)) Add(Card(Text(string.Join("\n",File.ReadLines(path).TakeLast(8)),12,Muted)));
    }
}
