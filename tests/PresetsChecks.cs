using System;
using System.IO;
using System.Linq;
using DisplayProfiles;

internal static class PresetsChecks
{
    static void Check(bool result, string detail)
    {
        if (!result) throw new Exception("Starter profiles · " + detail);
    }

    internal static void Run()
    {
        var external = new Display("SCREEN-001","TEST","Screen","DP","1080p","TEST","TEST",true,"TEST"){Gpu="NVIDIA"};
        var snapshot = new Snapshot(external,DateTimeOffset.Now,"(vcp(10 12 16 8A))",
            [new(0x10,100,200,[]),new(0x12,50,100,[]),new(0x16,99,100,[]),new(0x8A,70,100,[])])
            { Vibrance = new(61,true) };
        var original = new Profile { Name="Original", MonitorId=external.Id, DigitalVibrance=53,
            Values={{0x10,170},{0x12,58},{0x16,97}} };
        var prefs = new Preferences();
        Check(Presets.AddTo(prefs,snapshot,original,_=>false,false,false),"external display");
        prefs.Validate();
        Check(prefs.Profiles.Select(p=>p.Name).SequenceEqual(["FPS","MOBA","Multimedia",Lang.Tr("Reading"),Lang.Tr("Neutral")]),
            "five names");
        Check(prefs.Profiles.All(p=>p.Conflict(snapshot)==null && p.Values.Count==2 &&
            p.Values.ContainsKey(0x10) && p.Values.ContainsKey(0x12)),"no RGB or duplicate hardware saturation");
        var fps = prefs.Profiles[0];
        var reading = prefs.Profiles[3];
        var neutral = prefs.Profiles[4];
        Check(fps.Values[0x10]==194 && reading.Values[0x10]==130 && fps.DigitalVibrance==63,"scaled deltas");
        Check(neutral.Values[0x10]==170 && neutral.Values[0x12]==58 && neutral.DigitalVibrance==53,"original baseline");
        fps.Values[0x10]=120;
        Check(neutral.Values[0x10]==170 && original.Values[0x10]==170,"independent edits");

        var panel = external with { Id="SCREEN-002", IsInternal=true, Sdr=true, Gpu="AMD" };
        var notebook = new Snapshot(panel,DateTimeOffset.Now,"",[],"No DDC/CI") {
            Panel=new(60,[0,10,30,60,70,100],true), Vibrance=new(96,true),
            Colors = new() { [101]=new(100,80,120,1,100), [106]=new(0,-20,20,1,0), [2]=new(100,0,200,5,100) }
        };
        Check(Presets.AddTo(prefs,notebook,original,_=>false,false,false),"second screen");
        var mobile = prefs.Profiles.Where(p=>p.MonitorId==panel.Id).ToArray();
        Check(mobile.Length==5 && mobile.All(p=>p.Conflict(notebook)==null && p.Values.Count==0),
            "built-in panel without DDC/CI");
        Check(mobile[0].PanelBrightness==70 && mobile[0].DigitalVibrance==100 && mobile[0].Colors[101]>100 &&
            mobile[3].PanelBrightness==30 && mobile[3].Colors[106]>0 && mobile[4].Matches(notebook),
            "discrete levels, GPU limits, SDR, wrong-screen backup ignored");

        var retry = new Preferences();
        Check(!Presets.AddTo(retry,snapshot,null,_=>true,false,true) && retry.PresetDisplays.Count==0,"blocked controls");
        Check(!Presets.AddTo(retry,snapshot with { Monitor=external with { Unique=false } },null,_=>false,false,false),
            "ambiguous identity");
        Check(Presets.AddTo(retry,snapshot,null,code=>code!=0x8A,false,true)
            && retry.Profiles.All(p=>p.DigitalVibrance==null && p.Values.Count==1 && p.Values.ContainsKey(0x8A)),
            "retry after recovery and monitor saturation fallback");

        var custom = new Profile { MonitorId=external.Id, Name="fps", DigitalVibrance=49 };
        var saved = new Preferences { Profiles=[custom], DefaultId=custom.Id, Auto=false,
            Rules=[new AppRule { ProfileId=custom.Id, Exe="game.exe" }] };
        Check(Presets.AddTo(saved,snapshot,null,_=>false,false,false) && saved.Profiles.Count==5 &&
            ReferenceEquals(saved.Profiles[0],custom) && custom.DigitalVibrance==49,"custom name retained");
        saved.Profiles.RemoveAt(1);
        saved.Profiles[1].Name="Custom";
        string file = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
        try
        {
            Files.Save(file,saved);
            saved=Files.Load<Preferences>(file);
            Check(!Presets.AddTo(saved,snapshot,original,_=>false,false,false) && saved.Profiles.Count==4 &&
                saved.Profiles[1].Name=="Custom" && !saved.Auto && saved.DefaultId==custom.Id &&
                saved.Rules.Single().ProfileId==custom.Id,"renames, deletions, default and rules persist");
        }
        finally { File.Delete(file); }
        Console.WriteLine("[SIMULADO] OK · Cinco perfiles por pantalla, límites, bloqueo, edición y migración.");
    }
}
