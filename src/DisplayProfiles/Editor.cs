using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    static readonly string[] Suggestions=["Escritorio","Valorant","Counter-Strike 2","League of Legends","Juegos de un solo jugador","Películas y series","Lectura nocturna"];
    void Profiles()
    {
        var capture=NewProfile();
        var filter=Field("",205,64);
        filter.ToolTip="Buscar por nombre";
        System.Windows.Automation.AutomationProperties.SetName(filter,"Buscar perfiles");
        filter.Margin=new(0,0,12,0);
        var toolbar=Actions(capture,Btn("Importar JSON",()=>Import(false)),Btn("Recuperar copia",()=>Import(true)));
        Add(toolbar);
        if(!capture.IsEnabled && target?.IsInternal==true)Add(Hint(PanelStatus()));
        var list=Stack();
        var label=Text("Buscar",13,Muted,true);label.VerticalAlignment=VerticalAlignment.Center;
        label.Margin=new(0,0,8,0);
        var search=Line(label,filter);
        search.Margin=new(0,13,0,12);
        Add(search,list);
        void ShowResults(){
            list.Children.Clear();
            var result=prefs.Profiles.Where(p=>p.Name.Contains(filter.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(p=>p.MonitorId==target?.Id).ThenByDescending(p=>p.Favorite).ToList();
            list.Children.Add(result.Count==0?Hint(prefs.Profiles.Count==0?"Crea tu primer perfil o importa un archivo JSON.":"Sin resultados."):ProfileTable(result));
        }
        filter.TextChanged+=(_,_)=>ShowResults();
        ShowResults();
        Add(Subtitle("Crear con un nombre sugerido"));
        Add(Actions(Suggestions.Select(name=>{
            var b=Btn(name,()=>Edit(null,name));b.IsEnabled=capture.IsEnabled;return b;
        }).ToArray()));
    }
    void Import(bool backup)
    {
        var dlg=new OpenFileDialog{Filter=backup?"Copias de perfil|*-antes.json":"Perfiles JSON|*.json",Title=backup?"Recuperar un perfil anterior":"Importar perfil"};
        if(backup)
        {
            if(!Directory.Exists(history)) {Warn("Todavía no se han guardado copias de cambios.");return;}
            dlg.InitialDirectory=history;
        }
        if(dlg.ShowDialog(this)!=true)return;
        var p=Files.Load<Profile>(dlg.FileName);
        p.Validate();p.Id=Guid.NewGuid().ToString("N");p.Favorite=false;
        SaveProfile(p);
        SetStatus("Perfil importado. Revisa los valores antes de aplicar.");
    }
    void Export(Profile p)
    {
        var dlg=new SaveFileDialog{FileName=string.Concat(p.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))+".json",
            Filter="Perfil JSON|*.json",Title="Exportar perfil"};
        if(dlg.ShowDialog(this)==true){Files.Save(dlg.FileName,p);SetStatus("Perfil exportado.");}
    }
    void SaveProfile(Profile p)
    {
        PersistProfile(p);
        Navigate(1);UpdateTray();
    }
    void PersistProfile(Profile p)
    {
        p.Validate();
        var i=prefs.Profiles.FindIndex(x=>x.Id==p.Id);
        var old=i<0?null:prefs.Profiles[i];
        if(i<0) prefs.Profiles.Add(p); else prefs.Profiles[i]=p;
        try {Save();}
        catch {if(old==null)prefs.Profiles.Remove(p);else prefs.Profiles[i]=old;throw;}
        // Editing a saved game preset does not replace the settings applied for this session.
        if(active?.Id==p.Id && !ReferenceEquals(active,lastAutomatic)) active=p.Matches(snap)?p:null;
    }
    void Remove(Profile p)
    {
        if(MessageBox.Show(this,$"¿Eliminar «{p.Name}» y sus reglas y atajos?","Eliminar perfil",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        prefs.Profiles.Remove(p);
        if(prefs.DefaultId==p.Id)
        {
            prefs.DefaultId="";
            prefs.Keys.RemoveAll(k=>k.Action=="default");
            foreach(var rule in prefs.Rules)rule.RestoreDefault=false;
        }
        prefs.Rules.RemoveAll(r=>r.ProfileId==p.Id);
        if(prefs.Rules.Count==0) prefs.Auto=false;
        prefs.Keys.RemoveAll(k=>k.Action=="profile"&&k.ProfileId==p.Id);
        if(active?.Id==p.Id) active=null;
        Save();automation.SetHotkeys(prefs.Keys);automation.SetRules(prefs.Auto,prefs.Rules);
        Navigate(1);
    }
    async void Edit(Profile? source,string? suggestion=null)
    {
        if(source==null)
        {
            if(busy)return;
            await Detect();
            if(!CanCaptureProfile) {Warn(target?.IsInternal==true?PanelStatus():"Hace falta una lectura de un monitor identificable.");return;}
        }
        if(editing || finishingLive || busy)return;
        editing=true;
        page=1;
        StopScroll();
        RefreshNav();
        var jumpTitle=Text("EN ESTE PERFIL",11,Accent,true);
        jumpTitle.Margin=new(15,5,0,5);
        EditorLinks.Children.Add(jumpTitle);
        EditorLink("General");
        automation.Pause();
        Heading.Text=source==null?"Nuevo perfil":"Editar perfil";
        Body.Children.Clear();Scroll.ScrollToTop();
        if(source!=null && source.MonitorId==snap?.Monitor.Id)source=source.ForDisplay(snap.Monitor);
        var name=Field(source?.Name??suggestion??"Mi perfil",290);
        var favorite=Check("Favorito",source?.Favorite??false);
        var selected=new Dictionary<byte,uint>(source?.Values??[]);
        var colors=new Dictionary<int,int>(source?.Colors??[]);
        int? vibrance=source?.DigitalVibrance;
        bool compatible=source==null || source.MonitorId==snap?.Monitor.Id;
        bool canSetVibrance=compatible && VibranceReady && !VibranceBlocked();
        bool canSetPanel=compatible && PanelReady && !PanelBlocked();
        int? panel=source==null && canSetPanel?snap!.Panel!.Percent:source?.PanelBrightness;
        async void Commit(bool apply)
        {
            if(colors.Count==0 && selected.Count==0 && !vibrance.HasValue && !panel.HasValue){Warn("Selecciona al menos un ajuste.");return;}
            if(panel.HasValue && selected.ContainsKey(0x10)){Warn("Elige una sola opción de brillo. Desmarca el brillo de Windows o el de DDC/CI.");return;}
            var next=new Profile{Name=name.Text.Trim(),Favorite=favorite.IsChecked==true,MonitorId=source?.MonitorId??snap!.Monitor.Id,
                Colors=new(colors),Values=new(selected),DigitalVibrance=vibrance,PanelBrightness=panel};
            if(source!=null)next.Id=source.Id;
            // Keep saved settings if a driver is temporarily unavailable.
            var check=new Profile{MonitorId=next.MonitorId,Values=next.Values,
                DigitalVibrance=canSetVibrance || vibrance!=source?.DigitalVibrance?vibrance:null,
                PanelBrightness=canSetPanel || panel!=source?.PanelBrightness?panel:null};
            if(compatible && (check.Values.Count>0 || check.DigitalVibrance.HasValue || check.PanelBrightness.HasValue)
                && check.Conflict(snap) is string reason)
            {Warn(reason);return;}
            if(apply && !Usable(next)){Warn(next.Conflict(snap)??"Control bloqueado.");return;}
            try{PersistProfile(next);}
            catch(Exception ex){Warn(ex.Message);return;}
            bool ok=await FinishLive(apply?next:null);
            Navigate(1);
            if(ok && apply)Apply(next);
            else if(ok)SetStatus("Perfil guardado. La pantalla conserva su configuración.");
        }
        var toggle=Check("Vista previa en vivo",compatible && snap?.Monitor.Unique==true);
        toggle.IsEnabled=toggle.IsChecked==true;
        if(toggle.IsEnabled)StartLive();
        toggle.Unchecked+=async (_,_)=>await FinishLive();
        toggle.Checked+=(_,_)=>StartLive();
        var applyButton=Btn("Guardar y aplicar",()=>Commit(true),true);
        applyButton.IsEnabled=compatible;
        EditorBar.Child=Row(toggle,Actions(Btn("Cancelar",()=>Navigate(1)),Btn("Guardar",()=>Commit(false)),applyButton));
        EditorBar.Visibility=Visibility.Visible;
        Add(Card(Stack(Text("Nombre del perfil",13,Muted,true,7),Actions(name,favorite),
            Text("Mueve los deslizadores para probar los cambios. Guardar y Cancelar restauran la pantalla. Guardar y aplicar activa el perfil completo.",12,Muted))));
        if(source!=null)
        {
            var saved=ByProfileId(source.Id)??source;
            var duplicate=Btn("Duplicar",()=>SaveProfile(source.Copy()));
            var export=Btn("Exportar JSON",()=>Export(source));
            duplicate.IsEnabled=export.IsEnabled=source.HasSettings();
            Add(Actions(duplicate,export,Btn("Eliminar",()=>Remove(saved))));
            if(!source.HasSettings())Add(Hint("Este perfil solo tenía opciones retiradas. Selecciona al menos un ajuste antes de guardarlo."));
        }
        if((compatible && (snap?.Monitor.IsInternal==true || ShowVibrance)) || panel.HasValue || vibrance.HasValue)
            Add(EditorSection("Brillo y color","Brillo y color"));
        if((compatible && snap?.Monitor.IsInternal==true) || panel.HasValue)
            Add(PercentProfileCard("Brillo de Windows","Incluir brillo de Windows",
                canSetPanel,panel,snap?.Panel?.Percent,n=>panel=n,compatible?PanelStatus():"Este valor pertenece a otra pantalla.",snap?.Panel?.Levels));
        if((compatible && ShowVibrance) || vibrance.HasValue)
            Add(PercentProfileCard(ColorName+" · "+VendorName,"Incluir "+ColorName,
                canSetVibrance,vibrance,snap?.Vibrance?.Percent,n=>vibrance=n,compatible?VibranceStatus():"Este valor pertenece a otra pantalla."));
        if(!compatible || snap==null)
        {
            Add(Subtitle("Perfil de otra pantalla"),Hint("Conecta el monitor original para ajustar los valores."),Text(string.Join("   ",selected.Select(x=>$"0x{x.Key:X2} = {x.Value}"))));
            return;
        }
        var s=snap;
        ColorControls(s,colors);
        var toShow=s.Values.Where(f=>Catalog.ProfileControl(s.Monitor,f.Code) && f.Value.HasValue && Catalog.Accepts(s,f.Code,f.Value.Value) && !IsBlocked(f.Code))
            .OrderBy(f=>Catalog.Order(f.Code)).ToArray();
        var missing=selected.Where(x=>toShow.All(f=>f.Code!=x.Key)).ToArray();
        if(missing.Length>0)
        {
            Add(Subtitle("Ajustes guardados sin acceso"),Hint("Desmarca los ajustes que quieras quitar de este perfil. Mientras se incluyan, no podrás aplicarlo."));
            foreach(var (code,value) in missing)
            {
                var use=Check(Catalog.Label(s.Monitor,code)+" · DDC/CI",true,enabled=>{
                    if(enabled)selected[code]=value;else selected.Remove(code);
                });
                string cause=IsBlocked(code)?"Bloqueado":"No disponible";
                Add(Card(Row(use,Text($"{cause}   ·   {Catalog.Option(s.Monitor,code,value)}",13,Yellow)),13));
            }
        }
        if(toShow.Length>0 || !s.Monitor.IsInternal)Add(EditorSection("Controles DDC/CI","Controles DDC/CI"));
        if(!Ready && !s.Monitor.IsInternal)Add(Hint(canSetVibrance?"Sin lectura DDC/CI. Puedes guardar solo el color de la GPU.":"Sin lectura DDC/CI."));
        bool rgbLocked=Catalog.RgbLocked(s);
        ExternalRgb(editor:true);
        foreach(var f in toShow)
        {
            bool locked=rgbLocked && Catalog.Rgb(f.Code);
            if(locked && !selected.ContainsKey(f.Code))continue;
            bool enabled=source==null || selected.ContainsKey(f.Code);
            uint planned=selected.GetValueOrDefault(f.Code,f.Value!.Value);
            if(enabled) selected[f.Code]=planned;
            var use=Check(Catalog.Label(target!,f.Code),enabled);
            var editor=ValueEditor(f,planned,n=>{
                planned=n;
                if(use.IsChecked==true){
                    selected[f.Code]=n;
                    if(f.Options.Length==0)QueueLive(MonitorService.LiveEdit.Ddc(f.Code),(int)n);
                }

            });
            editor.IsEnabled=enabled && !locked;
            use.IsEnabled=!locked || enabled;
            void Toggle(object sender,RoutedEventArgs args){
                editor.IsEnabled=use.IsChecked==true;
                if(editor.IsEnabled)selected[f.Code]=planned;else selected.Remove(f.Code);
                if(f.Options.Length==0)QueueLive(MonitorService.LiveEdit.Ddc(f.Code),editor.IsEnabled?(int)planned:null);
                if(locked)use.IsEnabled=false;
            }
            use.Checked+=Toggle;use.Unchecked+=Toggle;
            use.VerticalAlignment=VerticalAlignment.Center;
            Add(Card(Row(use,editor),11));
        }

        
    }
    bool CanCaptureProfile=>target?.Unique==true && snap!=null && snap.Monitor.Id==target.Id &&
        (PanelReady && !PanelBlocked() || VibranceReady && !VibranceBlocked() ||
        snap.Colors.Count>0 || snap.Values.Any(f=>Catalog.ProfileControl(snap.Monitor,f.Code) && f.Value.HasValue && Catalog.Accepts(snap,f.Code,f.Value.Value) && !IsBlocked(f.Code)));
    bool ShowVibrance=>snap?.Monitor.Gpu is "NVIDIA" or "AMD" || snap?.Vibrance?.Percent is >=0 and <=100;
    string VendorName=>snap?.Monitor.Gpu=="AMD"?"AMD":"NVIDIA";
    string ColorName=>VendorName=="AMD"?"Saturación":"Digital Vibrance";
    string PanelStatus()
    {
        if(target?.Unique!=true)return "Windows no puede identificar la pantalla integrada de forma inequívoca. Solo lectura.";
        if(PanelBlocked())return "Brillo bloqueado tras un error de verificación. Consulta Diagnóstico.";
        if(snap?.Panel is not { } state)return "No hay lectura del brillo de Windows. Actualiza la detección o consulta Diagnóstico.";
        if(!string.IsNullOrWhiteSpace(state.Error))return state.Error;
        if(!PanelReady)return "El controlador de la pantalla integrada solo permite leer el brillo.";
        return $"Windows admite {state.Levels.Length} niveles de brillo en esta pantalla.";
    }
    string VibranceStatus()
    {
        if(snap?.Vibrance is not { } state)return ColorName+" no está disponible para esta pantalla.";
        if(!snap.Monitor.Unique)return "Solo lectura por identidad ambigua.";
        if(VibranceBlocked())return "Bloqueado tras un error de verificación. Consulta Diagnóstico.";
        if(!string.IsNullOrWhiteSpace(state.Error))return state.Error;
        if(VendorName=="AMD" && VibranceReady)return "Saturación AMD · Escala de 0 a 100 % del intervalo del controlador.";
        return VibranceReady?"Ajuste de color de la GPU. Es independiente del OSD y de RTX Dynamic Vibrance.":"Solo lectura.";
    }
    static string PercentValue(int? n)=>n is >=0 and <=100?$"{n} %":"Sin lectura";
    static string PanelValue(int? n)=>PercentValue(n);
    static string VibranceValue(int? n)=>PercentValue(n);
    Border PercentProfileCard(string label,string accessibleName,bool canSet,int? original,int? current,
        Action<int?> assign,string status,int[]? levels=null)
    {
        var include=Check(label,original.HasValue);
        System.Windows.Automation.AutomationProperties.SetName(include,accessibleName);
        include.IsEnabled=canSet || original.HasValue;
        FrameworkElement value;
        var help=Text(status,12,canSet || !original.HasValue?Muted:Yellow);
        if(canSet && current.HasValue)
        {
            bool outdated=original.HasValue && levels!=null && !levels.Contains(original.Value);
            int planned=outdated?current.Value:original??current.Value;
            string prompt=$"Inicial · {current} %   ·   "+(levels==null
                ?"Si dejas la casilla sin marcar, el perfil no modifica el color de la GPU."
                :"El deslizador usa los niveles que admite Windows.");
            help.Text=outdated?$"El nivel guardado de {original} % ya no está disponible. Elige otro nivel o desmarca el ajuste.":prompt;
            void Select(int? n){assign(n);help.Text=prompt;QueueLive(levels==null?MonitorService.LiveEdit.Saturation:MonitorService.LiveEdit.Panel,n);}
            var slider=PercentSlider(levels==null?ColorName:label,planned,n=>{planned=n;if(include.IsChecked==true)Select(n);},levels);
            slider.IsEnabled=original.HasValue;
            include.Checked+=(_,_)=>{slider.IsEnabled=true;Select(planned);};
            include.Unchecked+=(_,_)=>{slider.IsEnabled=false;Select(null);};
            value=slider;
        }
        else
        {
            value=Text(original.HasValue?$"Guardado · {original} %":PercentValue(current),14,Muted);
            include.Checked+=(_,_)=>assign(original);
            include.Unchecked+=(_,_)=>assign(null);
            if(original.HasValue)help.Text+=" Desmarca la casilla para quitarlo del perfil.";
        }
        help.Margin=new(0,3,0,0);
        include.VerticalAlignment=VerticalAlignment.Center;
        return Card(Stack(Row(include,value),help),12);
    }
    FrameworkElement PercentSlider(string label,int initial,Action<int> assign,int[]? levels=null)
    {
        var readout=Text(PercentValue(initial),15,Accent,true);
        readout.Width=64;readout.TextAlignment=TextAlignment.Right;
        var slider=new Slider{Minimum=levels?.Min()??0,Maximum=levels?.Max()??100,Width=215,Value=initial,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,TickFrequency=1,SmallChange=1,LargeChange=5,VerticalAlignment=VerticalAlignment.Center};
        if(levels!=null)slider.Ticks=new DoubleCollection(levels.Select(n=>(double)n));
        System.Windows.Automation.AutomationProperties.SetName(slider,label);
        slider.ValueChanged+=(_,_)=>{
            int v=levels==null?(int)Math.Round(slider.Value):levels.MinBy(n=>Math.Abs(slider.Value-n));
            if(slider.Value!=v){slider.Value=v;return;}
            readout.Text=PercentValue(v);assign(v);
        };
        return FineSlider(slider,readout);
    }
    FrameworkElement ValueEditor(Vcp f,uint initial,Action<uint> assign)
    {
        if(f.Options.Length>0)
        {
            var opts=f.Options.Where(n=>Catalog.Accepts(snap!,f.Code,n)).Distinct().ToList();
            var choose=Choose(opts.Select(n=>Catalog.Option(target!,f.Code,n)),190,opts.IndexOf(initial));
            choose.SelectionChanged+=(_,_)=>{if(choose.SelectedIndex>=0)assign(opts[choose.SelectedIndex]);};
            return choose;
        }
        var readout=Text(initial.ToString(),15,Accent,true);
        readout.Width=52;readout.TextAlignment=TextAlignment.Right;
        var slider=new Slider{Minimum=0,Maximum=f.Max!.Value,Width=215,Value=initial,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,TickFrequency=1,SmallChange=1,LargeChange=5,VerticalAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(slider,Catalog.Label(target!,f.Code));
        slider.ValueChanged+=(_,_)=>{
            var v=(uint)Math.Round(slider.Value);
            readout.Text=v.ToString();assign(v);
        };
        return FineSlider(slider,readout);
    }
}
