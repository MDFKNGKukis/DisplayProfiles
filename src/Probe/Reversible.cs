namespace DisplayProfiles;

// No se incluye en la aplicación. Requiere consentimiento independiente en cada ejecución.
static class Reversible
{
    public static void Check(MonitorService service,Display monitor,Snapshot initial,string folder,string plan)
    {
        if(initial.Monitor!=monitor || initial.Find(0x10)?.Value!=80 || initial.Find(0x12)?.Value!=65)
            throw new Exception("No coinciden pantalla y copia de origen.");
        Directory.CreateDirectory(folder);
        using var log=new StreamWriter(Path.Combine(folder,"verificacion.txt"),false){AutoFlush=true};
        (byte code,uint original,uint test)[] tests=plan switch
        {
            "--authorized-14"=>[(0x14,11,6)],
            "--authorized-E0"=>[(0xE0,1,2)],
            "--authorized-F9"=>[(0xF9,0,1),(0xF9,0,2)],
            "--authorized-RGB"=>[(0x16,95,94),(0x18,94,93),(0x1A,93,92)],
            "--authorized-10-12"=>[(0x10,80,79),(0x12,65,64)],
            _=>throw new InvalidOperationException()
        };
        var fresh=service.Capture(monitor,plan=="--authorized-14");
        foreach(var (code,original,test) in tests)
        {
            foreach(uint value in new uint[]{test,original})
            {
                var expected=value==original?test:original;
                uint? Expected(byte c,uint setting)=> c==code ? setting :
                    code==0x14 && setting==6 && c==0x0C ? 45u :
                    code==0xF9 && setting!=0 && c==0x16 ? 94u :
                    code==0xF9 && setting!=0 && c==0xEB ? 2u : initial.Find(c)?.Value;
                if(fresh.Find(code)?.Value!=expected || fresh.Find(code)?.Max!=initial.Find(code)?.Max ||
                    fresh.Values.Any(v=>v.Value!=Expected(v.Code,expected)))
                    throw new Exception("Inconsistencia previa. Prueba detenida.");
                var p=new Profile{Name="Prueba reversible",MonitorId=monitor.Id,Values={{code,value}}};
                var r=service.Apply(fresh,p,folder);
                var line=$"{DateTimeOffset.Now:o} · 0x{code:X2} · {r.Results.Single()}";
                log.WriteLine(line);
                Console.WriteLine(line);
                if(!r.Success || r.Results.Single().Before!=expected || r.Results.Single().After!=value)
                    throw new Exception("Inconsistencia posterior. Prueba detenida.");
                fresh=service.Capture(monitor,plan=="--authorized-14");
                Files.Save(Path.Combine(folder,$"paso-{code:X2}-{test}-{value}.json"),fresh);
                foreach(var feature in fresh.Values.Where(v=>v.Value!=Expected(v.Code,value)))
                {
                    var problem=$"Dependencia no prevista {feature.Hex} · {feature.Value}, esperado {Expected(feature.Code,value)}";
                    log.WriteLine(problem);
                    throw new Exception(problem);
                }
            }
        }
        var final=service.Capture(monitor,true);
        Files.Save(Path.Combine(folder,"final.json"),final);
        foreach(var v in initial.Values.Where(x=>x.Value!=final.Find(x.Code)?.Value))
            log.WriteLine($"Delta final {v.Hex}: {v.Value} → {final.Find(v.Code)?.Value}");
    }
}
