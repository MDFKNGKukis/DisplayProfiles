using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;

namespace DisplayProfiles;

internal static partial class Ui
{
    static readonly FontFamily BodyFont=new("Segoe UI");
    public static void ApplyTypography(Window window)
    {
        window.FontFamily=BodyFont;
        window.UseLayoutRounding=true;
        window.SnapsToDevicePixels=true;
        TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(window,TextRenderingMode.ClearType);
        TextOptions.SetTextHintingMode(window,TextHintingMode.Fixed);
    }
    public const string Muted="Muted", Accent="Accent", Green="Good", Yellow="Warning", White="Ink";
    static readonly Dictionary<string,SolidColorBrush> colors=[];
    public static SolidColorBrush Paint(string hex)
    {
        if(palette.TryGetValue(hex,out var themed))return themed;
        if(!colors.TryGetValue(hex,out var brush))
        {
            brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            if(colors.Count>=128)colors.Clear();
            colors[hex]=brush;
        }
        return brush;
    }
    public static TextBlock Text(string text,double size=14,string color=White,bool strong=false,double after=0)
        =>new(){Text=text,Foreground=Paint(color),FontSize=Math.Max(13,Math.Round(size,MidpointRounding.AwayFromZero)),
            FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,0,after)};
    public static TextBlock Glyph(string code,string color=Accent,double size=17)
    {
        var t=Text(code,size,color);
        t.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        t.Margin=new(0,1,10,0);
        return t;
    }
    public static StackPanel Stack(params UIElement[] items)
    {
        var s=new StackPanel();
        foreach(var child in items) s.Children.Add(child);
        return s;
    }
    public static StackPanel Line(params UIElement[] items)
    {
        var s=Stack(items);s.Orientation=Orientation.Horizontal;return s;
    }
    public static WrapPanel Actions(params UIElement[] items)
    {
        var s=new WrapPanel();
        foreach(FrameworkElement child in items) {child.Margin=new(0,3,8,5);s.Children.Add(child);}
        return s;
    }
    public static DockPanel Row(UIElement left,UIElement right)
    {
        var d=new DockPanel();
        DockPanel.SetDock(right,Dock.Right);d.Children.Add(right);d.Children.Add(left);
        return d;
    }
    public static Button Btn(string name,Action click,bool primary=false,string? icon=null)
    {
        var b=new Button{Content=name,VerticalAlignment=VerticalAlignment.Center};
        if(primary) {b.Background=Paint(Accent);b.Foreground=Paint("OnAccent");}
        if(icon!=null) b.Content=Line(Glyph(icon,primary?"OnAccent":White,14),Text(name,13,primary?"OnAccent":White,true));
        b.Click+=(_,_)=>click();
        return b;
    }
    public static ComboBox Choose<T>(IEnumerable<T> list,double width,int index=0)
    {
        var c=new ComboBox{Width=width,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=list.ToArray(),VerticalAlignment=VerticalAlignment.Center};
        if(c.Items.Count>index) c.SelectedIndex=index;
        return c;
    }
    public static CheckBox Check(string name,bool initial,Action<bool>? action=null)
    {
        var c=new CheckBox{Content=name,IsChecked=initial,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,4,0,4)};
        if(action!=null)c.Click+=(_,_)=>action(c.IsChecked==true);
        return c;
    }
    public static TextBox Field(string value,double width,int max=64)=>new()
        {Width=width,Text=value,MaxLength=max,MinHeight=36,HorizontalAlignment=HorizontalAlignment.Left};
    public static TextBlock Subtitle(string title)
    {
        var text=Text(title,16,White,true,10);text.Margin=new(0,9,0,10);return text;
    }
    public static TextBlock Hint(string t)=>Text(t,13,Muted,false,10);
    public static void Reveal(UIElement element,bool motion)
    {
        if(motion && SystemParameters.ClientAreaAnimation)
            element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.55,1,TimeSpan.FromMilliseconds(160))
                {FillBehavior=FillBehavior.Stop});
    }
}

public partial class Shell
{
    // Keep type and controls at their native DPI. Only space between elements changes.
    Border Card(UIElement child,int padding=18)
    {
        int inset=prefs.Compact?Math.Max(0,padding-5):padding;
        return new Border{Background=Ui.Paint("Surface"),BorderBrush=Ui.Paint("Edge"),BorderThickness=new(1),
            CornerRadius=new(8),Margin=new(0,0,0,prefs.Compact?7:12),Padding=new(inset),Child=child};
    }
}
