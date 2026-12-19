using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

internal static partial class Ui
{
    // Keep the persisted indices of the existing themes stable.
    internal const int DefaultThemeIndex=3; // OLED with its native green accent.
    internal record Theme(string Name,string Base,string Rail,string Surface,string Field,string Raised,
        string Edge,string Track,string Ink,string Muted,string Highlight,string Success,string Warning);
    internal static readonly Theme[] Themes=[
        new(Lang.Tr("Graphite"),"#131615","#101211","#1B1F1D","#131714","#292F2C","#323A35","#515E56","#EDF2ED","#A6B3AA","#83E7A0","#87E8AC","#FCC879"),
        new(Lang.Tr("Porcelain"),"#F3F5F9","#E9EDF5","#FFFFFF","#F6F8FC","#E6EBF5","#CFD6E2","#B2BFD4","#152439","#53647B","#2157B9","#17704D","#8C510C"),
        new(Lang.Tr("Copper"),"#1B1817","#161413","#25211F","#1D1917","#382F2C","#473D38","#685952","#FFF2E6","#C8B7AA","#FFA678","#B5DB93","#FFD173"),
        new("OLED","#000000","#000000","#000000","#060806","#121612","#26342B","#3A5143","#F3FFF6","#A8B9AE","#00FF66","#70ECA4","#FFD166")
    ];
    internal static readonly (string Name,string Dark,string Light)[] Accents=[
        (Lang.Tr("Green"),"#83E7A0","#146644"),(Lang.Tr("Blue"),"#84B6FF","#2157B9"),(Lang.Tr("Copper"),"#FFA678","#993D19"),
        (Lang.Tr("Turquoise"),"#60DDD3","#086860"),(Lang.Tr("Pink"),"#F2A9CF","#943368"),(Lang.Tr("Amber"),"#F2CF74","#865B06")];
    static readonly Dictionary<string,SolidColorBrush> palette=[];

    internal static Button IconButton(string name,string icon,Action click)
    {
        var b=Btn("",click);
        b.ToolTip=name;
        AutomationProperties.SetName(b,name);
        var symbol=Glyph(icon,Muted,15);
        symbol.Margin=new(0);
        b.Content=symbol;
        b.Background=Brushes.Transparent;
        b.Width=34;b.Height=34;b.Padding=new(0);
        return b;
    }
}

public partial class Shell
{
    Theme CurrentTheme=>WithBackground(Themes[prefs.ThemeIndex],prefs.CustomBackground);

    bool ApplyTheme()
    {
        if(prefs.ThemeIndex<0 || prefs.ThemeIndex>=Themes.Length)prefs.ThemeIndex=DefaultThemeIndex;
        if(!IsHex(prefs.CustomBackground))prefs.CustomBackground=null;
        if(prefs.AccentIndex<0 || prefs.AccentIndex>Accents.Length &&
           (prefs.AccentIndex!=Accents.Length+1 || !IsHex(prefs.CustomAccent)))
            prefs.AccentIndex=0;
        prefs.ScrollSpeed=Math.Clamp(prefs.ScrollSpeed,0,2);
        bool adjusted=LoadColors(Resources,CurrentTheme,prefs.AccentIndex,prefs.CustomAccent);
        if(IsLoaded)SetTitleBar(this);
        return adjusted;
    }

    void SetTitleBar(Window window)
    {
        int dark=Light(Paint("Base").Color)?0:1;
        DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,20,ref dark,sizeof(int));
    }

    void SelectTheme(int index,int accent)=>SetAppearance(index,accent,null,null);

    void SetAppearance(int index,int accent,string? hex,string? background)
    {
        var old=(prefs.ThemeIndex,prefs.AccentIndex,prefs.CustomAccent,prefs.CustomBackground);
        (prefs.ThemeIndex,prefs.AccentIndex,prefs.CustomAccent,prefs.CustomBackground)=(index,accent,hex,background);
        try{Save();}
        catch(Exception ex){
            (prefs.ThemeIndex,prefs.AccentIndex,prefs.CustomAccent,prefs.CustomBackground)=old;
            Warn(ex.Message);return;
        }
        bool adjusted=ApplyTheme();
        RefreshNav();
        Draw();
        SetStatus(adjusted?Lang.Tr("Background saved. The accent was adjusted for contrast."):Lang.Tr("Appearance saved."));
    }

    UIElement ColorEditor(bool primary)
    {
        string title=primary?Lang.Tr("Primary · Background"):Lang.Tr("Secondary · Accent");
        string name=primary?Lang.Tr("Background"):Lang.Tr("Accent");
        string current=Hex(Paint(primary?"Base":Accent).Color);
        var theme=CurrentTheme;
        void Change(int index,string? value)
        {
            if(primary)SetAppearance(prefs.ThemeIndex,prefs.AccentIndex,prefs.CustomAccent,value);
            else SetAppearance(prefs.ThemeIndex,index,value,prefs.CustomBackground);
        }
        var reset=Btn(Lang.Tr("Theme default"),()=>Change(0,null));
        reset.FontSize=12;reset.Padding=new(8,4,8,4);
        reset.Background=Brushes.Transparent;reset.Foreground=Paint(Muted);
        AutomationProperties.SetName(reset,name+Lang.Tr(" · Theme default"));
        var swatches=new WrapPanel{Margin=new(-3,6,0,10)};
        for(int i=0;i<(primary?Backgrounds.Length:Accents.Length);i++)
        {
            int n=i+1;
            string label=primary?Backgrounds[i].Name:Accents[i].Name;
            string color=primary?Backgrounds[i].Color:Swatch(theme,n);
            var b=Btn("",()=>Change(n,primary?color:null));
            b.ToolTip=label+"  "+color;
            AutomationProperties.SetName(b,name+" · "+label);
            b.Padding=new(4);b.Margin=new(0,0,3,0);b.BorderThickness=new(1);
            b.BorderBrush=(primary?prefs.CustomBackground==color:prefs.AccentIndex==n)?Paint(Accent):Brushes.Transparent;
            b.Background=Brushes.Transparent;
            b.Content=new Border{Background=Paint(color),Width=22,Height=22,CornerRadius=new(11),
                BorderThickness=new(1),BorderBrush=Paint("Outline")};
            swatches.Children.Add(b);
        }
        var hex=new TextBox{Width=104,MaxLength=7,Text=current,CharacterCasing=CharacterCasing.Upper,
            VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(hex,primary?Lang.Tr("Background HEX color"):Lang.Tr("Custom HEX color"));
        void Custom()
        {
            string value=hex.Text.Trim().ToUpperInvariant();
            if(!value.StartsWith('#'))value="#"+value;
            if(!IsHex(value)){Warn(Lang.Tr("Enter a six-digit HEX color such as #124536."));return;}
            if(!primary && !ValidAccent(theme,value)){
                Warn(Lang.Tr("Choose an accent with more contrast against the background."));
                return;
            }
            Change(Accents.Length+1,value);
        }
        hex.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Custom();}};
        var apply=Btn(primary?Lang.Tr("Use background"):Lang.Tr("Use color"),Custom);
        apply.Margin=new(8,0,0,0);
        return Stack(Row(Text(title,14,White,true),reset),swatches,Line(hex,apply));
    }

    void Appearance()
    {
        var choices=new UniformGrid{Rows=1,Margin=new(-5,0,-5,14)};
        for(int i=0;i<Themes.Length;i++)
        {
            int n=i;
            var t=Themes[i];
            var b=Btn("",()=>SelectTheme(n,0));
            b.Padding=new(0);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Margin=new(5,0,5,0);
            b.BorderThickness=new(1);
            b.BorderBrush=Paint(i==prefs.ThemeIndex?Accent:"Edge");
            b.Background=Paint(t.Surface);
            AutomationProperties.SetName(b,t.Name);
            var sample=new Grid{Height=90,ClipToBounds=true,Background=Paint(t.Base)};
            sample.Children.Add(Contour(n,Paint(t.Highlight)));
            var label=Row(Text(t.Name,14,t.Ink,true),Text(n==prefs.ThemeIndex?"✓":"",15,t.Highlight,true));
            label.Margin=new(12,8,12,9);
            b.Content=Stack(sample,label);
            choices.Children.Add(b);
        }
        Add(Subtitle(Lang.Tr("Theme")),choices);
        var colors=new UniformGrid{Columns=2};
        var background=ColorEditor(true);
        var foreground=ColorEditor(false);
        colors.Children.Add(new Border{Child=background,Padding=new(0,0,14,0),
            BorderBrush=Paint("Edge"),BorderThickness=new(0,0,1,0)});
        colors.Children.Add(new Border{Child=foreground,Padding=new(18,0,0,0)});
        var speed=Choose(new[]{Lang.Tr("Slow"),Lang.Tr("Medium"),Lang.Tr("Fast")},155,prefs.ScrollSpeed);
        AutomationProperties.SetName(speed,Lang.Tr("Scroll speed"));
        speed.SelectionChanged+=(_,_)=>{
            if(speed.SelectedIndex<0)return;
            int old=prefs.ScrollSpeed;
            prefs.ScrollSpeed=speed.SelectedIndex;
            try{Save();}
            catch(Exception ex){prefs.ScrollSpeed=old;Warn(ex.Message);Draw();}
        };
        Add(Card(Stack(colors,Divider(),
            Row(Stack(Text(Lang.Tr("Scroll speed"),14,White,true,3),
                Text(Lang.Tr("Applies to the trackpad and mouse wheel."),13,Muted)),speed))));
    }

    static Border Divider()=>new(){Background=Paint("Edge"),Height=1,Margin=new(0,12,0,12)};
}
