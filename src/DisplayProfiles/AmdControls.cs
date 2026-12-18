using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using static DisplayProfiles.Ui;
namespace DisplayProfiles;

public partial class Shell
{
    void ColorControls(Snapshot s,Dictionary<int,int> selected)
    {

        if(s.ColorInfo!="")Add(Hint(s.ColorInfo));
        foreach(var k in selected.Keys.Except(s.Colors.Keys).ToArray()){
            int saved=selected[k];
            Add(Check(ColorLevel.Name(k)+" · sin acceso",true,on=>{
                if(on)selected[k]=saved;else selected.Remove(k);
            }));
        }
        foreach(var group in s.Colors.GroupBy(x=>x.Key>=100))
        {
            Add(EditorSection(group.Key?"Color por software · SDR":"Color personalizado AMD",group.Key?"Color SDR":"Color AMD"));
            Add(Hint(group.Key?"Gamma 100 equivale a 1,00. Calidez positiva reduce el azul. Windows o un juego pueden restablecer estos valores.":"El brillo de color modifica la imagen y se controla por separado del brillo de Windows."));
            foreach(var (key,level) in group)
            {
                var label=ColorLevel.Name(key);
                var initial=selected.GetValueOrDefault(key,level.Value);
                var slider=new Slider{Minimum=level.Min,Maximum=level.Max,Value=initial,Width=205,
                    IsSnapToTickEnabled=true,TickFrequency=level.Step,SmallChange=level.Step,LargeChange=level.Step*4,
                    VerticalAlignment=System.Windows.VerticalAlignment.Center};
                System.Windows.Automation.AutomationProperties.SetName(slider,label);
                var number=Text(initial.ToString(),15,Accent,true);
                number.Width=54;
                var use=Check(label,selected.ContainsKey(key));
                void Sync(){
                    int n=(int)Math.Round(slider.Value);
                    number.Text=n.ToString();
                    if(use.IsChecked==true)selected[key]=n;
                    else selected.Remove(key);
                    QueueLive(key,use.IsChecked==true?n:null);
                }
                use.Checked+=(_,_)=>Sync();
                use.Unchecked+=(_,_)=>Sync();
                slider.ValueChanged+=(_,_)=>{if(use.IsChecked!=true)use.IsChecked=true;else Sync();};
                number.TextAlignment=System.Windows.TextAlignment.Right;
                var reset=IconButton("Restaurar valor inicial · "+level.Value,"\uE7A7",()=>slider.Value=level.Value);
                var factory=IconButton("Predeterminado · "+level.Default,"\uE777",()=>slider.Value=level.Default);
                var value=Line(FineSlider(slider,number),reset,factory);
                use.VerticalAlignment=System.Windows.VerticalAlignment.Center;
                Add(Card(Row(use,value),10));
            }
        }
    }
}
