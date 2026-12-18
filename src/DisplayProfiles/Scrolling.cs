using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    readonly DispatcherTimer scrollTimer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    double remaining;
    void StopScroll(){scrollTimer.Stop();remaining=0;}

    void ConfigureScrolling()
    {
        Scroll.PreviewMouseWheel+=(_,e)=>{
            if(e.Handled || e.Delta==0)return;
            // WPF normally turns any nonzero high-resolution delta into three whole lines.
            e.Handled=true;
            QueueScroll(e.Delta);
        };
        Scroll.PreviewMouseDown+=(_,_)=>StopScroll();
        Scroll.PreviewKeyDown+=(_,_)=>StopScroll();
        scrollTimer.Tick+=(_,_)=>{
            if(!IsVisible || Scroll.ScrollableHeight==0){StopScroll();return;}
            double step=Math.Abs(remaining)<1?remaining:remaining*.36;
            double next=Math.Clamp(Scroll.VerticalOffset+step,0,Scroll.ScrollableHeight);
            Scroll.ScrollToVerticalOffset(next);
            remaining-=step;
            if(Math.Abs(remaining)<.01 || next<=0 || next>=Scroll.ScrollableHeight)StopScroll();
        };
        Closed+=(_,_)=>StopScroll();
    }

    void QueueScroll(int delta)
    {
        if(Scroll.ScrollableHeight==0)return;
        double distance=prefs.ScrollSpeed switch {0=>17,2=>50,_=>29};
        double change=-delta*distance/120d;
        if(Math.Sign(remaining)!=Math.Sign(change))remaining=0;
        // Limit accumulated travel even when the trackpad reports many events per frame.
        remaining=Math.Clamp(remaining+change,-distance*1.8,distance*1.8);
        if(!scrollTimer.IsEnabled)scrollTimer.Start();
    }

    void EditorLink(string title,FrameworkElement? section=null)
    {
        var link=Btn(title,()=>{
            StopScroll();
            if(section==null){Scroll.ScrollToTop();return;}
            double y=section.TranslatePoint(new Point(),Body).Y;
            Scroll.ScrollToVerticalOffset(Math.Max(0,y*(prefs.Compact ? .92 : 1)-8));
        });
        link.HorizontalContentAlignment=HorizontalAlignment.Left;
        link.Background=Brushes.Transparent;
        link.Foreground=Paint(Muted);
        link.Padding=new(15,6,5,6);
        EditorLinks.Children.Add(link);
    }

    TextBlock EditorSection(string title,string shortcut)
    {
        var label=Subtitle(title);
        EditorLink(shortcut,label);
        return label;
    }

    static FrameworkElement FineSlider(Slider slider,TextBlock label)
    {
        string name=AutomationProperties.GetName(slider);
        slider.ToolTip=Lang.Tr("Shift + drag for fine adjustments. You can also use ← and →.");
        double? anchor=null;
        double start=0;
        slider.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))return;
            e.Handled=true;
            slider.Focus();
            if(!slider.CaptureMouse())return;
            anchor=e.GetPosition(slider).X;
            start=slider.Value;
        };
        slider.PreviewMouseMove+=(_,e)=>{
            if(anchor is not double x || e.LeftButton!=MouseButtonState.Pressed)return;
            double span=slider.Maximum-slider.Minimum;
            double v=start+(e.GetPosition(slider).X-x)*span/(4*Math.Max(1,slider.ActualWidth));
            double snapped=slider.Ticks.Count>0?slider.Ticks.MinBy(n=>Math.Abs(n-v)):
                slider.Minimum+Math.Round((v-slider.Minimum)/slider.TickFrequency)*slider.TickFrequency;
            slider.Value=Math.Clamp(snapped,slider.Minimum,slider.Maximum);
            e.Handled=true;
        };
        slider.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(!anchor.HasValue)return;
            slider.ReleaseMouseCapture();anchor=null;e.Handled=true;
        };
        slider.LostMouseCapture+=(_,_)=>anchor=null;
        Button Step(int direction){
            var b=Btn(direction<0?"−":"+",()=>{
                if(slider.Ticks.Count>0)
                    slider.Value=direction>0?slider.Ticks.FirstOrDefault(n=>n>slider.Value,slider.Maximum):
                        slider.Ticks.LastOrDefault(n=>n<slider.Value,slider.Minimum);
                else slider.Value=Math.Clamp(slider.Value+direction*slider.SmallChange,slider.Minimum,slider.Maximum);
            });
            b.Width=28;b.Height=28;b.FontSize=16;b.Padding=new(0);b.Margin=new(6,0,6,0);
            b.ToolTip=(direction<0?Lang.Tr("Decrease "):Lang.Tr("Increase "))+name;
            AutomationProperties.SetName(b,(string)b.ToolTip);
            return b;
        }
        label.VerticalAlignment=VerticalAlignment.Center;
        return Line(Step(-1),slider,Step(1),label);
    }
}
