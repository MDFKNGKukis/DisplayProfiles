using DisplayProfiles;
using System.Text.Json;
var displays=Displays.List();
foreach(var display in displays) Console.WriteLine($"{display} · {display.Gpu} · {display.Mode} · {display.Id} · {display.Unique}");
if(args is ["--colors"]){
 foreach(var screen in displays){
 var s=new MonitorService().Capture(screen);
 Console.WriteLine($"SDR={screen.Sdr} {s.ColorInfo} {s.Vibrance}");
 foreach(var x in s.Colors)Console.WriteLine($"{ColorLevel.Name(x.Key)} {x.Value}");
 }
 return;
}
if(args is ["--amd"]){
 foreach(var amd in displays.Where(x=>x.Gpu=="AMD"))
 foreach(int t in new[]{1,2,4,8,16})try{Console.WriteLine($"{t} {Amd.Access(amd,t)}");}catch(Exception ex){Console.WriteLine(ex.Message);}
 return;
}
if(args.Length==0) return;
if(args is ["--recover-legacy-panel",var id,var history]){
 var selected=displays.Single(x=>x.Id==id && x.Unique && x.IsInternal);
 var reader=new MonitorService();
 Console.WriteLine(reader.RecoverLegacyPanel(selected,history)?"Bloqueo archivado":"Sin recuperación");
 Console.WriteLine(reader.ReadPanel(selected));
 return;
}
if(args is ["--panel-info"])
{
    // Read-only. Check device paths and the local WMI schema without invoking any method.
    using var schema=new System.Management.ManagementClass(@"\\.\root\WMI:WmiMonitorBrightnessMethods");
    var method=schema.Methods["WmiSetBrightness"];
    Console.WriteLine($"WMI · Timeout {method.InParameters.Properties["Timeout"].Type} · Brillo {method.InParameters.Properties["Brightness"].Type} · Salida {method.OutParameters?.ClassPath.ClassName ?? "void"}");
    var reader=new MonitorService();
    foreach(var item in displays)
    {
        using var connection=WindowsPanelBrightness.Find(item,"WmiMonitorConnectionParams");
        Console.WriteLine($"{item.Model} · interna={item.IsInternal} · ruta WMI identificada={connection!=null} · conector={connection?["VideoOutputTechnology"]}");
        if(item.IsInternal)Console.WriteLine(reader.ReadPanel(item));
    }
    return;
}
if(args is ["--vibrance"])
{
    var nv=new MonitorService();
    foreach(var item in displays) Console.WriteLine($"{item.Model} · {nv.ReadVibrance(item)}");
    return;
}
var d=displays.Single(x=>x.Product=="LEN66AA" && x.Model=="Y25-25" && x.Unique);
var service=new MonitorService();
if(args is ["--authorized-vibrance",var folder])
{
    // Explicitly authorised, single reversible trial. No DDC backend is opened.
    if(Directory.Exists(folder))throw new IOException("Selecciona una carpeta nueva para la prueba.");
    var other=displays.Single(x=>x.Model=="T22C301");
    var initial=service.ReadVibrance(d);
    var second=service.ReadVibrance(other);
    if(displays.Count!=2 || initial is not {CanWrite:true,Percent:50,Raw:50,Min:0,Max:100,Neutral:50,Output:8192}
        || second is not {Percent:50,Output:256})throw new IOException("Configuración distinta de la autorizada.");
    Files.Save(Path.Combine(folder,"inicial.json"),new{d.Id,initial,second});
    void Step(VibranceState before,int percent)
    {
        var start=new Snapshot(d,DateTimeOffset.Now,"",[]){Vibrance=before};
        var profile=new Profile{MonitorId=d.Id,Name="Prueba Digital Vibrance",DigitalVibrance=percent};
        var report=service.Apply(start,profile,folder);
        Console.WriteLine(report.Vibrance);
        if(report.Results.Count!=0 || !report.Success || report.Vibrance?.After!=percent)
            throw new IOException("Verificación fallida. No se realizarán más escrituras.");
    }
    if(service.ReadVibrance(other)!=second)throw new IOException("Cambió la otra salida.");
    Step(initial,51);
    var middle=service.ReadVibrance(d);
    var alternate=service.ReadVibrance(other);
    if(middle!=(initial with {Percent=51,Raw=51}) || alternate!=second)
        throw new IOException("Discrepancia de lectura. Se detuvo la prueba.");
    Step(middle,50);
    var final=service.ReadVibrance(d);
    var secondary=service.ReadVibrance(other);
    Files.Save(Path.Combine(folder,"verificacion.json"),new{middle,alternate,final,secondary});
    if(final!=initial || secondary!=second)throw new IOException("No se pudo verificar el retorno.");
    Console.WriteLine("Y25-25 · 50 → 51 → 50 %. T22C301 · 50 → 50 → 50 %.");
    return;
}
if(args.Length==3 && args[0] is "--authorized-10-12" or "--authorized-E0" or "--authorized-RGB" or "--authorized-F9" or "--authorized-14")
{
    if(Directory.Exists(args[2])) throw new IOException("Selecciona una carpeta nueva para la prueba.");
    Reversible.Check(service,d,Files.Load<Snapshot>(args[1]),args[2],args[0]);
    return;
}
if(args.Length!=1) return;
var snap=service.Capture(d,true);
using var file=new FileStream(args[0],FileMode.CreateNew,FileAccess.Write);
JsonSerializer.Serialize(file,snap,new JsonSerializerOptions{WriteIndented=true});
Console.WriteLine(snap.Capabilities);
Console.WriteLine(snap.Error);
foreach(var v in snap.Values) Console.WriteLine($"{v.Hex}  {v.Value}/{v.Max}   {string.Join(',',v.Options)} {v.Error} {(v.Momentary?"Momentáneo":"")}");
