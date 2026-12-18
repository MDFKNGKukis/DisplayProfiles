using System.Text;

namespace DisplayProfiles;
public record Delta(string Vcp,uint? Initial,uint? Changed,uint? Restored,string Confidence);
public static class Diagnostics
{
    public static List<Delta> Compare(Snapshot a,Snapshot b,Snapshot? c=null)
    {
        if(a.Monitor.Id!=b.Monitor.Id || c!=null && a.Monitor.Id!=c.Monitor.Id)
            throw new InvalidDataException("Las capturas corresponden a pantallas distintas.");
        var changes=new List<Delta>();
        foreach(var code in a.Values.Concat(b.Values).Concat(c?.Values??[]).Select(v=>v.Code).Distinct())
        {
            var f=a.Find(code)??new Vcp(code,null,null,[]);
            var v=b.Find(f.Code)?.Value;
            var r=c?.Find(f.Code)?.Value;
            if(v==f.Value && (c==null || r==f.Value)) continue;
            var confidence=f.Code is 2 or 0x52 or 0xac or 0xae ? "Volátil, sin atribuir"
                : v==null || f.Value==null || c!=null && r==null ? "Lectura incompleta"
                : c==null ? "Candidato" : r!=f.Value ? "No restaurado" : "Reversible";
            changes.Add(new(f.Hex,f.Value,v,r,confidence));
        }
        var multiple=changes.Count(x=>x.Confidence=="Reversible")>1;
        return changes.Select(x=>x.Confidence!="Reversible"?x:x with
            {Confidence=multiple?"Media · posible dependencia":"Alta · correlación A-B-A"}).ToList();
    }
    public static void Export(string prefix,Snapshot s)
    {
        Files.Save(prefix+".json",s);
        string Quote(string text)=>"\""+text.Replace("\"","\"\"")+"\"";
        var csv=new StringBuilder("VCP,Ajuste,Valor,Máximo,Opciones,Estado,Error\r\n");
        var md=new StringBuilder($"# {s.Monitor.Model} · {s.Time:g}\n\n{s.Monitor.Mode} · {s.Monitor.Port} · {s.Monitor.Product}\n\n{s.Error}\n\n")
            .AppendLine("| VCP | Ajuste | Actual | Máx. bruto | Opciones | Estado |")
            .AppendLine("|---|---|---|---|---|---|");
        foreach(var f in s.Values)
        {
            string opts=string.Join(" ",f.Options), name=Catalog.Label(s.Monitor,f.Code);
            string state=Catalog.State(s,f);
            csv.AppendLine($"0x{f.Hex},{Quote(name)},{f.Value},{f.Max},{Quote(opts)},{Quote(state)},{Quote(f.Error??"")}");
            md.AppendLine($"| {f.Hex} | {name} | {f.Value} | {f.Max} | {opts} | {state} {f.Error} |");
        }
        if(s.Colors.Count>0 || s.ColorInfo!=""){
            md.AppendLine($"\n## GPU · {s.Monitor.Gpu}\n\n{s.ColorInfo}\n");
            foreach(var (key,v) in s.Colors){
                md.AppendLine($"- {ColorLevel.Name(key)} · {v.Value} ({v.Min} a {v.Max})");
                csv.AppendLine($",{Quote(ColorLevel.Name(key))},{v.Value},{v.Max},{v.Min} a {v.Max},Lectura,");
            }
        }
        if(s.Panel is { } panel)
        {
            var number=panel.Percent is >=0 and <=100 ? panel.Percent.ToString() : "";
            var levels=string.Join(" ",panel.Levels);
            var access=panel.CanWrite?"Disponible":number==""?"Sin lectura":"Solo lectura";
            csv.AppendLine($",Brillo de Windows (%),{number},100,{Quote(levels)},{access},{Quote(panel.Error??"")}");
            md.AppendLine($"\n## Pantalla integrada · Brillo de Windows\n\n{(number==""?"":number+" % · ")}{access}. {panel.Error}");
            if(levels!="")md.AppendLine($"\nNiveles WMI admitidos · {levels}");
        }
        if(s.Vibrance is { } nv)
        {
            var number=nv.Percent is >=0 and <=100 ? nv.Percent.ToString() : "";
            var access=nv.CanWrite?"Disponible":number==""?"Sin lectura":"Solo lectura";
            csv.AppendLine($",{(s.Monitor.Gpu=="AMD"?"AMD Saturación":"NVIDIA Digital Vibrance")} (%),{number},100,0–100,{access},{Quote(nv.Error??"")}");
            md.AppendLine($"\n## {(s.Monitor.Gpu=="AMD"?"AMD Saturación":"NVIDIA Digital Vibrance")}\n\n{(number==""?"":number+" % · ")}{access}. {nv.Error}");
        }
        md.AppendLine($"\n## Capacidades\n\n```\n{s.Capabilities}\n```");
        File.WriteAllText(prefix+".csv",csv.ToString(),new UTF8Encoding(true));
        File.WriteAllText(prefix+".md",md.ToString());
    }
}
