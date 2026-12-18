namespace DisplayProfiles;

public static partial class Catalog
{
    public static bool Legion(Display d)=>d.Product=="LEN66AA" && d.Model=="Y25-25";
    public static string Label(Display d,byte code)=>code switch
    {
        0x02=>"Nuevo valor",0x0B=>"Incremento de temperatura",0x0C=>"Temperatura solicitada",
        0x10=>"Brillo",0x12=>"Contraste",0x14=>"Temperatura de color",
        0x16=>"Ganancia roja",0x18=>"Ganancia verde",0x1A=>"Ganancia azul",
        0x52=>"Control activo",0x62=>"Volumen",0x6C=>"Nivel de negro rojo",0x6E=>"Nivel de negro verde",0x70=>"Nivel de negro azul",
        0x72=>"Gamma",0x86=>"Escala de imagen",0x87=>"Nitidez",0x8A=>"Saturación",
        0xAC=>"Frecuencia horizontal",0xAE=>"Frecuencia vertical",0xB2=>"Subpíxeles",0xB6=>"Tecnología del panel",
        0xC6=>"Clave de aplicación",0xC8=>"Controlador",0xC9=>"Versión interna",0xCC=>"Idioma del OSD",
        0xDC=>"Modo de aplicación",0xDF=>"Versión MCCS",
        0xE0 when Legion(d)=>"Overdrive",0xEA when Legion(d)=>"Contraste dinámico",
        0xEB when Legion(d)=>"Familia de imagen",0xEF when Legion(d)=>"HDR del monitor",
        0xF9 when Legion(d)=>"Modo de juego",0xFA when Legion(d)=>"Exclusiones Lenovo",
        0xFD when Legion(d)=>"ID de hardware",_=>$"VCP {code:X2}"
    };

    public static string Option(Display d,byte code,uint value)
    {
        if(code==0x14 && Legion(d)) return value switch
        {
            1=>"sRGB",5=>"Cálido",6=>"Normal",8=>"Frío",11=>"Usuario",18=>"Luz azul reducida",_=>value.ToString()
        };
        if(Legion(d) && code==0xF9 && value<7)
            return new[]{"Desactivado","FPS 1","FPS 2","Carreras","RTS","Juego 1","Juego 2"}[value];
        if(Legion(d) && code==0xE0 && value<3)
            return new[]{"Desactivado","Normal","Extremo"}[value];
        if(Legion(d) && code is 0xEA or 0xEF && value<=1)
            return value==0?"Desactivado":code==0xEF?"Automático":"Activado";
        return value.ToString();
    }
    public static string State(Snapshot s,Vcp f)
    {
        if(f.Error!=null || !f.Value.HasValue) return "Sin respuesta";
        if(!s.Monitor.Unique || !Accepts(s,f.Code,f.Value.Value)) return "Solo lectura";
        return IsTestedFamily(s) && f.Code is 0x10 or 0x12 or 0x14 or 0x16 or 0x18 or 0x1A or 0xE0 or 0xF9
            ? "Control disponible" : "Sin prueba de escritura";
    }
}
