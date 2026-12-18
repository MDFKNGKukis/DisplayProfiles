using System.Text;

namespace DisplayProfiles;
public record Delta(string Vcp,uint? Initial,uint? Changed,uint? Restored,string Confidence);
public static class Diagnostics
{
    public static List<Delta> Compare(Snapshot a,Snapshot b,Snapshot? c=null)
    {
        if(a.Monitor.Id!=b.Monitor.Id || c!=null && a.Monitor.Id!=c.Monitor.Id)
            throw new InvalidDataException(Lang.Tr("These snapshots are from different displays."));
        var changes=new List<Delta>();
        foreach(var code in a.Values.Concat(b.Values).Concat(c?.Values??[]).Select(v=>v.Code).Distinct())
        {
            var f=a.Find(code)??new Vcp(code,null,null,[]);
            var v=b.Find(f.Code)?.Value;
            var r=c?.Find(f.Code)?.Value;
            if(v==f.Value && (c==null || r==f.Value)) continue;
            var confidence=f.Code is 2 or 0x52 or 0xac or 0xae ? Lang.Tr("Variable, unattributed")
                : v==null || f.Value==null || c!=null && r==null ? Lang.Tr("Incomplete reading")
                : c==null ? Lang.Tr("Candidate") : r!=f.Value ? Lang.Tr("Not restored") : Lang.Tr("Reversible");
            changes.Add(new(f.Hex,f.Value,v,r,confidence));
        }
        var multiple=changes.Count(x=>x.Confidence==Lang.Tr("Reversible"))>1;
        return changes.Select(x=>x.Confidence!=Lang.Tr("Reversible")?x:x with
            {Confidence=multiple?Lang.Tr("Medium · possible dependency"):Lang.Tr("High · A-B-A correlation")}).ToList();
    }
    public static void Export(string prefix,Snapshot s)
    {
        Files.Save(prefix+".json",s);
        string Quote(string text)=>"\""+text.Replace("\"","\"\"")+"\"";
        var csv=new StringBuilder(Lang.Tr("VCP,Setting,Value,Maximum,Options,Status,Error\r\n"));
        var md=new StringBuilder($"# {s.Monitor.Model} · {s.Time:g}\n\n{s.Monitor.Mode} · {s.Monitor.Port} · {s.Monitor.Product}\n\n{s.Error}\n\n")
            .AppendLine(Lang.Tr("| VCP | Setting | Current | Raw max | Options | Status |"))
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
                md.AppendLine(Lang.Format($"- {ColorLevel.Name(key)} · {v.Value} ({v.Min} to {v.Max})"));
                csv.AppendLine(Lang.Format($",{Quote(ColorLevel.Name(key))},{v.Value},{v.Max},{v.Min} to {v.Max},Reading,"));
            }
        }
        if(s.Panel is { } panel)
        {
            var number=panel.Percent is >=0 and <=100 ? panel.Percent.ToString() : "";
            var levels=string.Join(" ",panel.Levels);
            var access=panel.CanWrite?Lang.Tr("Available"):number==""?Lang.Tr("No reading"):Lang.Tr("Read only");
            csv.AppendLine(Lang.Format($",Windows brightness (%),{number},100,{Quote(levels)},{access},{Quote(panel.Error??"")}"));
            md.AppendLine(Lang.Format($"\n## Built-in display · Windows brightness\n\n{(number==""?"":number+" % · ")}{access}. {panel.Error}"));
            if(levels!="")md.AppendLine(Lang.Format($"\nSupported WMI levels · {levels}"));
        }
        if(s.Vibrance is { } nv)
        {
            var number=nv.Percent is >=0 and <=100 ? nv.Percent.ToString() : "";
            var access=nv.CanWrite?Lang.Tr("Available"):number==""?Lang.Tr("No reading"):Lang.Tr("Read only");
            csv.AppendLine(Lang.Format($",{(s.Monitor.Gpu=="AMD"?Lang.Tr("AMD Saturation"):"NVIDIA Digital Vibrance")} (%),{number},100,0–100,{access},{Quote(nv.Error??"")}"));
            md.AppendLine(Lang.Format($"\n## {(s.Monitor.Gpu=="AMD"?Lang.Tr("AMD Saturation"):"NVIDIA Digital Vibrance")}\n\n{(number==""?"":number+" % · ")}{access}. {nv.Error}"));
        }
        md.AppendLine(Lang.Format($"\n## Capabilities\n\n```\n{s.Capabilities}\n```"));
        File.WriteAllText(prefix+".csv",csv.ToString(),new UTF8Encoding(true));
        File.WriteAllText(prefix+".md",md.ToString());
    }
}
