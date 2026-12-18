using DisplayProfiles;
using DisplayProfiles.Updates;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

internal static partial class UiTests
{
    sealed class UpdateServer:HttpMessageHandler
    {
        internal int Count;
        internal string Tag="v88.1";
        internal bool FullOnly, Offline;
        internal TaskCompletionSource Gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Count++;
            Check(request.RequestUri!.AbsolutePath=="/repos/Owner/Game/releases/latest","startup only fetches metadata");
            await Gate.Task.WaitAsync(token);
            if(Offline)throw new HttpRequestException();
            var payload=new{tag_name=Tag,draft=false,prerelease=false,assets=new[]{new{
                name=FullOnly?"full.zip":Package.Asset,size=12000,
                browser_download_url=$"https://github.com/Owner/Game/releases/download/{Tag}/{Package.Asset}"}}};
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(payload))};
        }
    }

    static async Task UpdateChecks(string data)
    {
        Console.WriteLine(data);
        foreach(bool hidden in new[]{false,true}){
            var bus=new Fake();
            var server=new UpdateServer();
            using var http=new HttpClient(server);
            var display=new Display("TEST-UPDATE","LEN66AA","Y25-25","DisplayPort","1920 × 1080","DISPLAY1","ABC",true,"TEST");
            win=new Shell(new MonitorService(_=>bus,bus),()=>[display],Path.Combine(data,hidden?"tray":"window"),hidden,true)
                {WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,ShowInTaskbar=false,ShowActivated=false};
            typeof(Shell).GetField("releases",flags)!.SetValue(win,new GitHubReleases("Owner/Game",http));
            if(hidden)new WindowInteropHelper(win).EnsureHandle();else win.Show();
            await Idle();
            var update=Get<List<Button>>("nav")[5];
            Color Brush(string name)=>((SolidColorBrush)win.Resources[name]).Color;
            Color Background()=>((SolidColorBrush)update.Background).Color;
            bool Finished()=>Get<object?>("updateRequest")==null;
            Check(server.Count==1 && !Finished() && Background()==Brush("Sidebar"),"one check, no early highlight");
            Call("StartUpdate",false);
            Call("CheckUpdatesOnce");
            server.Gate.SetResult();
            await WaitFor(Finished,"update metadata");
            Check(!hidden || !win.IsVisible,"no popup at tray startup");
            if(hidden)win.Show();
            await Idle();
            Check(server.Count==1 && Background()==Brush("Accent"),"highlight on new version");
            Call("SetAppearance",3,Ui.Accents.Length+1,"#00D9FF",null);
            Check(Background()==Color.FromRgb(0,217,255),"custom accent used");
            win.UpdateLayout();
            Check(Controls<TextBlock>(update).All(t=>((SolidColorBrush)t.Foreground).Color==Brush("OnAccent")),"readable label");
            Call("Navigate",5);
            await Render(Path.Combine(data,hidden?"tray.png":"update.png"));
            Check(Background()==Brush("Accent") && Controls<Button>(win).Any(b=>b.Content as string=="Actualizar y reiniciar"),
                "update remains visible on selected page");
            Call("Navigate",0);win.Hide();win.Show();await Idle();
            Check(server.Count==1,"navigation and reopening do not poll");
            server.Offline=true;Call("StartUpdate",false);await WaitFor(Finished,"offline");
            Check(Background()==Brush("Accent"),"retain a confirmed release when offline");
            server.Offline=false;server.FullOnly=true;
            Call("StartUpdate",false);await WaitFor(Finished,"full portable");
            Call("Navigate",5);win.UpdateLayout();
            Check(Background()==Brush("Accent") && !Controls<Button>(win).Any(b=>b.Content as string=="Actualizar y reiniciar"),
                "full-only update without install button");
            server.Tag="v"+GitHubReleases.Label(GitHubReleases.Current);
            Call("StartUpdate",false);await WaitFor(Finished,"already installed");
            Call("Navigate",0);
            Check(Background()==Brush("Sidebar") && server.Count==4,"clear on confirmed current version");
            Check(bus.Written==0 && bus.GpuWrites==0,"no automatic writes");
            win.Close();
        }
        Console.WriteLine("OK · Startup, tray, no duplicate queries, custom accent, full-only release, offline retry, current version.");
    }
}
