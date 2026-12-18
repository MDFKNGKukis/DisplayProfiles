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

        string instructions=Lang.Tr("In your monitor menu, disable Game Mode and set Color Temperature to User to view and edit the RGB channels.");
        var s=selected && snap?.Monitor.Id==target?.Id?snap:null;
        bool known=s!=null && Catalog.Legion(s.Monitor);
        bool locked=known && Catalog.RgbLocked(s!);
        int channels=s is {Monitor.Unique:true} && !locked
            ?s.Values.Count(f=>Catalog.Rgb(f.Code) && f.Value is uint n && Catalog.Accepts(s,f.Code,n) && !IsBlocked(f.Code)):0;
        string status=selected?channels switch{
            3=>Lang.Tr("All 3 channels available"),
            >0=>Lang.Format($"{channels} of 3 channels available"),
            _ when locked=>Lang.Tr("RGB locked"),
            _=>Lang.Tr("RGB unconfirmed")
        }:"";
        string detail;
        if(!selected)detail=Lang.Tr("Select the external monitor above to check its controls.");
        else if(s==null)detail=Lang.Tr("Refresh the display to check the monitor controls.");
        else if(!s.Monitor.Unique)detail=Lang.Tr("Windows cannot uniquely identify this display. Read only.");
        else if(locked){
            string game=s.Find(0xF9)?.Value switch{
                null=>Lang.Tr("Could not read Game Mode."),0=>Lang.Tr("Game Mode is off."),_=>Lang.Tr("Game Mode is still on.")};
            string temp=s.Find(0x14)?.Value switch{
                null=>Lang.Tr("Could not read Color Temperature."),11=>Lang.Tr("User is already selected."),_=>Lang.Tr("Select User.")};
            detail=game+" "+temp;
        }
        else if(channels<3)detail=Lang.Tr("Enable DDC/CI if available. Your monitor must allow access to each channel.");
        else detail="";
        if(selected && editor && channels<3)detail+=Lang.Tr("  Save or cancel your edits before refreshing.");
        var heading=Row(Text(selected?Lang.Tr("External monitor RGB"):Lang.Tr("RGB on external displays"),14,White,true),
            Text(status,12.5,channels==3?Green:Yellow,true));
        heading.Margin=new(0,0,0,5);
        var info=Stack(heading,Text(instructions,13,White));
        if(detail.Length>0){
            var note=Text(detail,12.5,Muted);
            note.Margin=new(0,5,0,0);
            info.Children.Add(note);
        }
        if(selected && !editor && channels<3){
            var refresh=Btn(Lang.Tr("Refresh readings"),async ()=>await Detect(),false,"\uE72C");
            refresh.HorizontalAlignment=HorizontalAlignment.Left;
            refresh.Margin=new(0,10,0,0);
            info.Children.Add(refresh);
        }
        var card=Card(info,15);
        AutomationProperties.SetName(card,Lang.Tr("External display RGB help"));
        Add(card);
    }
}
