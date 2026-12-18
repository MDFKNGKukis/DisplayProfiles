using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public partial class Shell
{
    // The physical presets are advisory for unknown manufacturers. Only the
    // tested Legion family has a verified meaning for the vendor game code.
    void ExternalRgb(bool editor=false)
    {
        bool selected=target is {IsInternal:false};
        if(!selected && (editor || !Picker.Items.OfType<Display>().Any(d=>!d.IsInternal)))return;

        const string instructions="En el menú físico del monitor, desactiva el modo de juego y elige Usuario en Temperatura de color para ver y editar los canales RGB.";
        var s=selected && snap?.Monitor.Id==target?.Id?snap:null;
        bool known=s!=null && Catalog.Legion(s.Monitor);
        bool locked=known && Catalog.RgbLocked(s!);
        int channels=s is {Monitor.Unique:true} && !locked
            ?s.Values.Count(f=>Catalog.Rgb(f.Code) && f.Value is uint n && Catalog.Accepts(s,f.Code,n) && !IsBlocked(f.Code)):0;
        string status=selected?channels switch{
            3=>"3 canales disponibles",
            >0=>$"{channels} de 3 canales disponibles",
            _ when locked=>"RGB bloqueado",
            _=>"RGB sin confirmar"
        }:"";
        string detail;
        if(!selected)detail="Selecciona el monitor externo en la lista superior para comprobar sus controles.";
        else if(s==null)detail="Actualiza la lectura para comprobar los controles del monitor.";
        else if(!s.Monitor.Unique)detail="Windows no identifica esta pantalla de forma inequívoca. Solo se permite la lectura.";
        else if(locked){
            string game=s.Find(0xF9)?.Value switch{
                null=>"No se pudo leer el modo de juego.",0=>"El modo de juego está desactivado.",_=>"El modo de juego sigue activo."};
            string temp=s.Find(0x14)?.Value switch{
                null=>"No se pudo leer la temperatura de color.",11=>"El modo Usuario ya está seleccionado.",_=>"Falta seleccionar Usuario."};
            detail=game+" "+temp;
        }
        else if(channels<3)detail="Activa DDC/CI si está disponible. El monitor debe permitir el acceso a cada canal.";
        else detail="";
        if(selected && editor && channels<3)detail+="  Guarda o cancela la edición antes de actualizar.";
        var heading=Row(Text(selected?"RGB del monitor externo":"RGB en pantallas externas",14,White,true),
            Text(status,12.5,channels==3?Green:Yellow,true));
        heading.Margin=new(0,0,0,5);
        var info=Stack(heading,Text(instructions,13,White));
        if(detail.Length>0){
            var note=Text(detail,12.5,Muted);
            note.Margin=new(0,5,0,0);
            info.Children.Add(note);
        }
        if(selected && !editor && channels<3){
            var refresh=Btn("Actualizar lectura",async ()=>await Detect(),false,"\uE72C");
            refresh.HorizontalAlignment=HorizontalAlignment.Left;
            refresh.Margin=new(0,10,0,0);
            info.Children.Add(refresh);
        }
        var card=Card(info,15);
        AutomationProperties.SetName(card,"Ayuda RGB de pantallas externas");
        Add(card);
    }
}
