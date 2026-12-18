using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using static DisplayProfiles.Ui;

namespace DisplayProfiles;

public static class DonationLink
{
    // Accept only a direct hosted payment or donation link. Construct a new URL
    // without passing arbitrary arguments, tracking parameters or redirects on.
    public static string? Normalize(string? input)
    {
        string text=input?.Trim()??"";
        const string payment="https://www.paypal.com/ncp/payment/";
        const string donation="https://www.paypal.com/donate?hosted_button_id=";
        string? prefix=text.StartsWith(payment,StringComparison.Ordinal)?payment:
            text.StartsWith(donation,StringComparison.Ordinal)?donation:null;
        if(prefix==null)return null;
        string id=text[prefix.Length..];
        return id.Length is >0 and <=40 && id.All(char.IsAsciiLetterOrDigit)?prefix+id:null;
    }

    internal static string? Read()
    {
        try{
            using var stream=typeof(DonationLink).Assembly.GetManifestResourceStream("DisplayProfiles.PayPal.txt");
            if(stream!=null){
                using var reader=new StreamReader(stream);
                string configured=reader.ReadToEnd().Trim();
                if(configured.Length>0)return Normalize(configured);
            }
            // Only builds without an embedded destination accept a local file.
            var file=new FileInfo(Path.Combine(AppContext.BaseDirectory,"PayPal.txt"));
            return file.Exists && file.Length<=1024?Normalize(File.ReadAllText(file.FullName)):null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}
    }
}

public partial class Shell
{
    Border DonationCard(string? destination,Action<string> open)
    {
        var link=DonationLink.Normalize(destination);
        var button=Btn("Donar con PayPal",()=>{
            if(link==null)return;
            try{open(link);}
            catch(Exception ex) when(ex is Win32Exception or InvalidOperationException or IOException){
                Warn("No se pudo abrir el navegador. Puedes copiar el enlace de PayPal.");
            }
        },false,"\uE8A7");
        AutomationProperties.SetName(button,"Donar con PayPal");
        button.IsEnabled=link!=null;
        button.ToolTip=link;
        var info=Stack(Text("Apoya el desarrollo",14,White,true,4),
            Text(link==null?"Las donaciones aún no están habilitadas en esta versión.":
                "Revisa el destinatario y el importe en PayPal antes de confirmar tu aporte.",13,Muted));
        info.Margin=new(0,0,16,0);
        var content=Stack(Row(info,button));
        if(link!=null){
            var address=new TextBox{Text=link,IsReadOnly=true,Margin=new(0,10,0,0)};
            AutomationProperties.SetName(address,"Destino de la donación");
            content.Children.Add(address);
        }
        return Card(content);
    }

    void Donations()
    {
        Add(Subtitle("Donaciones voluntarias"),DonationCard(DonationLink.Read(),
            link=>{using var browser=Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}));
    }
}
