using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace DisplayProfiles;

internal static partial class Ui
{
    internal static readonly (string Name,string Color)[] Backgrounds=[
        (Lang.Tr("Black"),"#000000"),(Lang.Tr("Slate"),"#1C2127"),(Lang.Tr("Midnight blue"),"#101B32"),
        (Lang.Tr("Forest"),"#10221D"),(Lang.Tr("Plum"),"#251A2C"),(Lang.Tr("Mist"),"#E3EAF1")];

    internal static bool IsHex(string? text)=>text is {Length:7} && text[0]=='#' && text.Skip(1).All(Uri.IsHexDigit);
    internal static string Hex(Color c)=>$"#{c.R:X2}{c.G:X2}{c.B:X2}";
    static double Luminance(Color c)
    {
        static double Channel(byte b)=>b<=10?b/3294.6:Math.Pow((b/255d+.055)/1.055,2.4);
        return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);
    }
    static double Contrast(Color x,Color y)
    {
        double a=Luminance(x),b=Luminance(y);
        return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
    }
    static Color Mix(Color a,Color b,double part)
    {
        byte Blend(byte x,byte y)=>(byte)Math.Round(x+(y-x)*part);
        return Color.FromRgb(Blend(a.R,b.R),Blend(a.G,b.G),Blend(a.B,b.B));
    }
    internal static bool Light(Color c)=>Luminance(c)>.179;
    static Color InkFor(Color background)=>Light(background)?Colors.Black:Colors.White;
    static Color Readable(Color desired,Color background,double ratio)
    {
        if(Contrast(desired,background)>=ratio)return desired;
        var ink=InkFor(background);
        for(int i=1;i<20;i++){
            var next=Mix(desired,ink,i/20d);
            if(Contrast(next,background)>=ratio)return next;
        }
        return ink;
    }

    // Keep the chosen base exact. Secondary surfaces follow it, including when
    // a light background is used with one of the original dark illustrations.
    internal static Theme WithBackground(Theme t,string? hex)
    {
        if(!IsHex(hex) || hex==t.Base)return t;
        var bg=Paint(hex!).Color;
        bool light=Light(bg);
        var ink=InkFor(bg);
        var shade=light?Colors.White:Colors.Black;
        string Tone(double part)=>Hex(Mix(bg,shade,part));
        string Mark(double part)=>Hex(Mix(bg,ink,part));
        string Label(string color)=>Hex(Readable(Paint(color).Color,bg,4.5));
        return t with {
            Base=hex!,Rail=Tone(.12),Surface=Tone(.18),Field=Tone(.31),Raised=Tone(.38),
            Edge=Mark(.20),Track=Mark(.40),Ink=Hex(ink),Muted=Label(Mark(.68)),
            Success=Label(light?"#146644":"#8DE8AC"),Warning=Label(light?"#855000":"#FFD173")
        };
    }
    internal static string Swatch(Theme t,int index)
    {
        if(index==0)return t.Highlight;
        var choice=Accents[index-1];
        return Light(Paint(t.Base).Color)?choice.Light:choice.Dark;
    }
    static string ResolveAccent(Theme t,string requested)
    {
        var color=Paint(requested).Color;
        color=Readable(color,Paint(t.Base).Color,3);
        return Hex(Readable(color,Paint(t.Surface).Color,3));
    }
    internal static bool ValidAccent(Theme t,string? hex)=>IsHex(hex) &&
        string.Equals(ResolveAccent(t,hex!),hex,StringComparison.OrdinalIgnoreCase);
    internal static bool LoadColors(ResourceDictionary resources,Theme t,int custom,string? hexColor)
    {
        string requested=custom>Accents.Length?hexColor!:Swatch(t,custom);
        string accent=ResolveAccent(t,requested);
        var a=Paint(accent).Color;
        var b=Paint(t.Rail).Color;
        void Put(string key,string hex)=>resources[key]=palette[key]=Paint(hex);
        Put("Base",t.Base);Put("Sidebar",t.Rail);Put("Surface",t.Surface);Put("Field",t.Field);
        Put("Raised",t.Raised);Put("Edge",t.Edge);Put("Track",t.Track);Put(White,t.Ink);
        Put(Muted,t.Muted);Put("Outline",t.Muted);Put(Accent,accent);Put("Good",t.Success);
        Put("Warning",t.Warning);Put("OnAccent",Hex(InkFor(a)));
        var selected=Mix(b,a,.12);
        Put("Selected",Contrast(a,selected)>=3?Hex(selected):t.Rail);
        Put("Wash",Light(b)?"#110C294E":"#12FFFFFF");
        return !string.Equals(requested,accent,StringComparison.OrdinalIgnoreCase);
    }
}
