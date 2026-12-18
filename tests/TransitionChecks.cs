using System;
using System.Diagnostics;
using System.Linq;
using DisplayProfiles;

internal static class TransitionChecks
{
    internal static void Run()
    {
        var panel=new PanelState(10,Enumerable.Range(0,101).ToArray(),true);
        var up=WindowsPanelBrightness.Steps(panel,100).ToArray();
        var down=WindowsPanelBrightness.Steps(panel with {Percent=100},10).ToArray();
        if(!up.SequenceEqual(new[]{25,40,55,70,85}) || !down.SequenceEqual(up.Reverse()))throw new Exception("Pasos de brillo");
        var sparse=new PanelState(0,[0,10,40,100],true);
        if(!WindowsPanelBrightness.Steps(sparse,100).SequenceEqual(new[]{10,40}))throw new Exception("Niveles discretos");
        var settings=new System.Collections.Generic.Dictionary<int,int>{{101,100},{102,100},{103,100},{104,100},{105,100},{106,0}};
        var neutral=PanelColor.Curve(settings);
        settings[101]=101;
        var changed=PanelColor.Curve(settings);
        if(!PanelColor.CloserToSaved(changed,changed,neutral) || PanelColor.CloserToSaved(neutral,changed,neutral))
            throw new Exception("Un paso de gamma debe distinguirse del valor inicial.");
        var a=new ushort[768];var b=Enumerable.Repeat(ushort.MaxValue,768).ToArray();var buffer=new ushort[768];
        const int count=5000;
        var clock=Stopwatch.StartNew();
        for(int n=0;n<count;n++){
            foreach(int k in WindowsPanelBrightness.Steps(panel,100))if(k>100)throw new Exception();
            for(int i=1;i<=8;i++)PanelColor.Blend(a,b,buffer,i);
        }
        clock.Stop();
        if(buffer[0]!=58253 || buffer[^1]!=58253)throw new Exception("Interpolación de curva");
        Console.WriteLine($"OK · {count} transiciones simuladas · {clock.Elapsed.TotalMicroseconds/count:F2} µs por cálculo, sin controlador.");
    }
}
