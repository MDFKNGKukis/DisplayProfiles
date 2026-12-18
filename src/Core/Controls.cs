namespace DisplayProfiles;

public static partial class Catalog
{
    public static bool Legion(Display d)=>d.Product=="LEN66AA" && d.Model=="Y25-25";
    public static string Label(Display d,byte code)=>code switch
    {
        0x02=>Lang.Tr("New value"),0x0B=>Lang.Tr("Color temperature increment"),0x0C=>Lang.Tr("Requested color temperature"),
        0x10=>Lang.Tr("Brightness"),0x12=>Lang.Tr("Contrast"),0x14=>Lang.Tr("Color temperature"),
        0x16=>Lang.Tr("Red gain"),0x18=>Lang.Tr("Green gain"),0x1A=>Lang.Tr("Blue gain"),
        0x52=>Lang.Tr("Active control"),0x62=>Lang.Tr("Volume"),0x6C=>Lang.Tr("Red black level"),0x6E=>Lang.Tr("Green black level"),0x70=>Lang.Tr("Blue black level"),
        0x72=>"Gamma",0x86=>Lang.Tr("Image scaling"),0x87=>Lang.Tr("Sharpness"),0x8A=>Lang.Tr("Saturation"),
        0xAC=>Lang.Tr("Horizontal frequency"),0xAE=>Lang.Tr("Vertical frequency"),0xB2=>Lang.Tr("Subpixels"),0xB6=>Lang.Tr("Panel technology"),
        0xC6=>Lang.Tr("Application key"),0xC8=>Lang.Tr("Driver"),0xC9=>Lang.Tr("Firmware version"),0xCC=>Lang.Tr("OSD language"),
        0xDC=>Lang.Tr("Application mode"),0xDF=>Lang.Tr("MCCS version"),
        0xE0 when Legion(d)=>"Overdrive",0xEA when Legion(d)=>Lang.Tr("Dynamic contrast"),
        0xEB when Legion(d)=>Lang.Tr("Picture mode family"),0xEF when Legion(d)=>Lang.Tr("Monitor HDR"),
        0xF9 when Legion(d)=>Lang.Tr("Game mode"),0xFA when Legion(d)=>Lang.Tr("Lenovo exclusions"),
        0xFD when Legion(d)=>Lang.Tr("Hardware ID"),_=>$"VCP {code:X2}"
    };

    public static string Option(Display d,byte code,uint value)
    {
        if(code==0x14 && Legion(d)) return value switch
        {
            1=>"sRGB",5=>Lang.Tr("Warm"),6=>"Normal",8=>Lang.Tr("Cool"),11=>Lang.Tr("User"),18=>Lang.Tr("Low blue light"),_=>value.ToString()
        };
        if(Legion(d) && code==0xF9 && value<7)
            return new[]{Lang.Tr("Off"),"FPS 1","FPS 2",Lang.Tr("Racing"),"RTS",Lang.Tr("Game 1"),Lang.Tr("Game 2")}[value];
        if(Legion(d) && code==0xE0 && value<3)
            return new[]{Lang.Tr("Off"),"Normal",Lang.Tr("Extreme")}[value];
        if(Legion(d) && code is 0xEA or 0xEF && value<=1)
            return value==0?Lang.Tr("Off"):code==0xEF?Lang.Tr("Automatic"):Lang.Tr("On");
        return value.ToString();
    }
    public static string State(Snapshot s,Vcp f)
    {
        if(f.Error!=null || !f.Value.HasValue) return Lang.Tr("No response");
        if(!s.Monitor.Unique || !Accepts(s,f.Code,f.Value.Value)) return Lang.Tr("Read only");
        return IsTestedFamily(s) && f.Code is 0x10 or 0x12 or 0x14 or 0x16 or 0x18 or 0x1A or 0xE0 or 0xF9
            ? Lang.Tr("Control available") : Lang.Tr("Write access untested");
    }
}
