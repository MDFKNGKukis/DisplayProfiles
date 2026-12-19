using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    // One frozen vector image per theme. A new accent replaces the previous image.
    static readonly (Color Color,DrawingImage? Art)[] prints=new (Color,DrawingImage?)[Themes.Length];
    static Viewbox Contour(int style,SolidColorBrush ink)
    {
        ref var item=ref prints[style];
        if(item.Art==null || item.Color!=ink.Color)item=(ink.Color,Print(style,ink.Color));
        var art=new Image{Source=item.Art,Width=380,Height=174,Stretch=Stretch.Fill,IsHitTestVisible=false};
        return new Viewbox{Child=art,Stretch=Stretch.Fill};
    }

    static DrawingImage Print(int style,Color color)
    {
        var bounds=new Rect(0,0,380,174);
        var group=new DrawingGroup{
            ClipGeometry=new RectangleGeometry(bounds),
            OpacityMask=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,0),
                GradientStops={new(Colors.Transparent,0),new(Colors.Black,.38)}}};
        var dc=group.Open();
        dc.DrawRectangle(Brushes.Transparent,null,bounds);
        void Stroke(Geometry path,double opacity,double width=1)
        {
            var brush=new SolidColorBrush(color){Opacity=opacity};
            dc.DrawGeometry(null,new Pen(brush,width){LineJoin=PenLineJoin.Round},path);
        }
        if(style==0)
        {
            for(int i=0;i<31;i++){
                double k=i/30d;
                var g=new StreamGeometry();
                using(var pen=g.Open()){
                    pen.BeginFigure(new(-2,116+65*k),false,false);
                    pen.BezierTo(new(102,145-121*k),new(115,23+162*k),new(213,60+79*k),true,true);
                    pen.BezierTo(new(281,87+22*k),new(298,-62+193*k),new(402,5+142*k),true,true);
                }
                Stroke(g,.25+.57*(1-k),1.12);
            }
        }
        else if(style==1)
        {
            for(int i=0;i<28;i++)
                Stroke(new EllipseGeometry(new(270+1.65*i,64+1.9*i),38+5.7*i,38+5.7*i),.76-i*.017,1.35);
        }
        else if(style==2)
        {
            for(int i=0;i<23;i++){
                double y=20+3.8*i;
                double x=Math.Sqrt(Math.Max(0,62*62-(y-82)*(y-82)));
                Stroke(new LineGeometry(new(256-x,y),new(256+x,y)),.98-i*.022,3.5-i*.08);
            }
            for(int i=0;i<17;i++){
                var g=new StreamGeometry();
                using(var p=g.Open()){
                    p.BeginFigure(new(-1,136+i*3),false,false);
                    p.LineTo(new(138,80+4*i),true,true);p.LineTo(new(226,130+2*i),true,true);
                    p.LineTo(new(338,82+5*i),true,true);p.LineTo(new(385,101+5*i),true,true);
                }
                Stroke(g,.82-.031*i,1.1);
            }
        }
        else
        {
            for(int i=0;i<32;i++){
                double t=i/31d;
                var g=new StreamGeometry();
                using(var p=g.Open()){
                    p.BeginFigure(new(-1,118+65*t),false,false);
                    p.BezierTo(new(74,117+66*t),new(98,78+49*t),new(149+36*t,93+44*t),true,true);
                    p.BezierTo(new(208+38*t,111+31*t),new(203+70*t,21+125*t),new(262+62*t,21+125*t),true,true);
                    p.BezierTo(new(312+62*t,21+125*t),new(336,111+55*t),new(381,75+97*t),true,true);
                }
                Stroke(g,.94-.78*t,1.25);
            }
        }
        dc.Close();
        var drawing=new DrawingImage(group);
        drawing.Freeze();
        return drawing;
    }

    Button NewProfile()
    {
        var b=Btn(Lang.Tr("New profile"),()=>Edit(null),true,"\uE710");
        b.IsEnabled=CanCaptureProfile;
        if(!b.IsEnabled) b.ToolTip=Lang.Tr("Select a display with available controls.");
        return b;
    }

    void Home()
    {
        var match=active==null?prefs.Profiles.FirstOrDefault(p=>p.Matches(snap) && Usable(p)):null;
        var current=active??match;
        var title=Text(current?.Name??(target==null?Lang.Tr("No display"):Lang.Tr("Current settings")),26,White,true);
        title.TextWrapping=TextWrapping.NoWrap;
        title.TextTrimming=TextTrimming.CharacterEllipsis;
        title.ToolTip=title.Text;
        var line=Row(title,current==null?new Border():IconButton(Lang.Tr("Edit profile"),"\uE70F",()=>Edit(current)));
        line.HorizontalAlignment=HorizontalAlignment.Left;
        var state=Text(active!=null?Lang.Tr("ACTIVE PROFILE"):match!=null?Lang.Tr("MATCHES"):Lang.Tr("ON SCREEN"),11.5,Accent,true,6);
        var info=Text(target==null?Lang.Tr("Choose a display to get started."):string.Join("   ·   ",
            new[]{target.Mode,target.IsInternal?Lang.Tr("Built-in"):target.Port,target.Gpu}.Where(x=>x!="")),13,Muted,false,17);
        var data=Line();
        void Metric(string label,string value){
            var block=Stack(Text(label,12,Muted,false,2),Text(value,17,White,true));
            block.Margin=new(0,0,28,0);data.Children.Add(block);
        }
        if(snap!=null)
        {
            if(snap.Panel?.Percent is >=0 and <=100)Metric(Lang.Tr("Brightness"),PanelValue(snap.Panel.Percent));
            else if(snap.Find(16)?.Value is uint brightness)Metric(Lang.Tr("Brightness"),brightness+(snap.Find(16)?.Max==100?" %":""));
            if(snap.Vibrance?.Percent is >=0 and <=100)Metric(Lang.Tr("Saturation"),VibranceValue(snap.Vibrance.Percent));
            if(snap.Colors.TryGetValue(16,out var temp))Metric(Lang.Tr("Temperature"),temp.Value+" K");
            else if(snap.Find(18)?.Value is uint contrast)Metric(Lang.Tr("Contrast"),contrast.ToString());
        }
        var details=Stack(state,line,info,data);
        details.Margin=new(22,17,0,18);
        var header=new Grid{ClipToBounds=true,MinHeight=160};
        header.ColumnDefinitions.Add(new(){Width=new GridLength(1.12,GridUnitType.Star)});
        header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var art=Contour(prefs.ThemeIndex,Paint(Accent));
        Grid.SetColumn(art,1);header.Children.Add(art);
        header.Children.Add(details);
        var print=Card(header,0);
        print.Margin=new(0,0,0,prefs.Compact?10:18);
        Add(print);
        ExternalRgb();
        if(target?.IsInternal==true && !CanCaptureProfile)Add(Hint(PanelStatus()));
        var all=prefs.Profiles.Where(p=>p.MonitorId==target?.Id).OrderByDescending(p=>p.Favorite).ToList();
        var newButton=NewProfile();
        var section=Row(Subtitle(Lang.Tr("Profiles for this display")),newButton);
        section.Margin=new(0,0,0,9);
        Add(section);
        if(all.Count==0)
            Add(Card(Stack(Text(Lang.Tr("No profiles for this display yet"),15,White,true,6),
                Text(Lang.Tr("Create one using your current settings or import a file from My profiles."),13,Muted))));
        else Add(ProfileTable(all.Take(6)));
        if(all.Count>6 || prefs.Profiles.Count>all.Count)
            Add(Actions(Btn(Lang.Tr("View all profiles"),()=>Navigate(1))));
    }

    Border ProfileTable(System.Collections.Generic.IEnumerable<Profile> profiles)
    {
        var rows=Stack();
        foreach(var p in profiles){
            if(rows.Children.Count>0)rows.Children.Add(new Border{Height=1,Background=Paint("Edge"),Margin=new(15,0,15,0)});
            rows.Children.Add(Quick(p));
        }
        return Card(rows,0);
    }

    FrameworkElement Quick(Profile p)
    {
        var conflict=p.Conflict(snap) ?? (p.PanelBrightness.HasValue && PanelBlocked()?Lang.Tr("Windows brightness locked after verification")
            :p.ForDisplay(snap!.Monitor).Values.Keys.Any(IsBlocked) || p.DigitalVibrance.HasValue && VibranceBlocked()
            ?Lang.Tr("Locked after verification"):null);
        var apply=Btn(Lang.Tr("Apply"),()=>Apply(p));
        apply.IsEnabled=conflict==null;
        if(active?.Id==p.Id && conflict==null){
            apply.Content=Lang.Tr("In use");apply.ToolTip=Lang.Tr("Apply again");
            apply.Foreground=Paint(Accent);apply.Background=Paint("Selected");
        }
        apply.Width=82;apply.Padding=new(8,8,8,8);
        var preview=Btn(Lang.Tr("Preview"),()=>Preview(p));
        preview.ToolTip=Lang.Tr("15-second preview");
        preview.Background=Brushes.Transparent;preview.Foreground=Paint(Muted);
        preview.Padding=new(9,8,9,8);
        preview.IsEnabled=conflict==null;
        var edit=IconButton(Lang.Tr("Edit profile"),"\uE70F",()=>Edit(p));
        var actions=Line(edit,preview,apply);
        apply.Margin=new(9,0,0,0);
        var star=IconButton(p.Favorite?Lang.Tr("Remove from favorites"):Lang.Tr("Add to favorites"),p.Favorite?"\uE735":"\uE734",
            ()=>{p.Favorite=!p.Favorite;Save();Draw();});
        ((TextBlock)star.Content).Foreground=Paint(p.Favorite?Accent:Muted);
        star.Margin=new(0,0,10,0);
        var name=Text(p.Name+(p.Id==prefs.DefaultId?Lang.Tr("   ·   Default"):""),15,White,true,3);
        var desc=Text(conflict??Summary(p),12.5,conflict==null?Muted:Yellow);
        foreach(var text in new[]{name,desc}){
            text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;text.ToolTip=text.Text;
        }
        var label=Btn("",()=>Edit(p));
        label.Content=Stack(name,desc);label.ToolTip=Lang.Tr("Edit ")+p.Name;
        label.Background=Brushes.Transparent;label.Padding=new(0,4,6,4);
        label.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        AutomationProperties.SetName(label,Lang.Tr("Edit ")+p.Name);
        var left=new DockPanel{Margin=new(0,0,10,0)};
        left.Children.Add(star);left.Children.Add(label);
        var row=Row(left,actions);
        row.Margin=prefs.Compact?new(9,4,16,4):new(9,9,16,9);
        return row;
    }
    string Summary(Profile p)
    {
        if(target!=null)p=p.ForDisplay(target);
        var values=p.Values.OrderBy(x=>x.Key).Select(pair=>target==null?$"0x{pair.Key:X2}":
            Catalog.Label(target,pair.Key)+" "+Catalog.Option(target,pair.Key,pair.Value));
        if(p.DigitalVibrance is int n)
        {
            string label=p.MonitorId==snap?.Monitor.Id?ColorName:Lang.Tr("GPU saturation");
            values=values.Prepend($"{label} {n} %");
        }
        if(p.PanelBrightness is int level)values=values.Prepend(Lang.Format($"Brightness {level}%"));
        return string.Join("    ·    ",values.Concat(p.Colors.Select(x=>x.Key==16?x.Value+" K":ColorLevel.Name(x.Key)+" "+x.Value)));
    }
}
