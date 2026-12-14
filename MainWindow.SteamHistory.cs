using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ClipForge.Highlights;

namespace ClipForge;

public partial class MainWindow
{
    private bool _steamHistoryOpen;
    private async void DemoSteamHistory_Click(object sender,RoutedEventArgs e)
    {
        if(_steamHistoryOpen||_demoCancellation is not null||_demoRenderCancellation is not null)return;
        _steamHistoryOpen=true;
        var browser=new WebView2();
        var panel=new DockPanel();
        var bar=new WrapPanel{Margin=new Thickness(10)};
        var status=new TextBlock{Text="Connexion sur le site officiel Steam. Choisis un match et son lien de téléchargement.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
        DockPanel.SetDock(bar,Dock.Top);DockPanel.SetDock(status,Dock.Bottom);panel.Children.Add(bar);panel.Children.Add(status);panel.Children.Add(browser);
        var window=new Window{Owner=this,Title="ESALT Clip — Steam",Width=1100,Height=760,Content=panel,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        string? selected=null;
        bool closed=false;
        window.Closed+=(a,b)=>{closed=true;browser.Dispose();};
        try
        {
            window.Show();
            var env=await CoreWebView2Environment.CreateAsync(userDataFolder:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","SteamBrowser"));
            if(closed)return;
            await browser.EnsureCoreWebView2Async(env);
            if(closed)return;
            var core=browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            bool Allowed(Uri u)=>u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&(u.IdnHost=="steamcommunity.com"||u.IdnHost=="login.steampowered.com"||u.IdnHost=="store.steampowered.com"||u.IdnHost=="help.steampowered.com");
            bool Handle(string value)
            {
                if(!Uri.TryCreate(value,UriKind.Absolute,out var u))return false;
                if(u.Scheme=="http"&&u.IsDefaultPort){var secure=new UriBuilder(u){Scheme="https",Port=-1}.Uri;if(ValveReplayDownload.Valid(secure))u=secure;}
                if(!ValveReplayDownload.Valid(u))return false;
                selected=u.AbsoluteUri;
                window.Close();
                return true;
            }
            core.NavigationStarting+=(a,b)=>{if(Uri.TryCreate(b.Uri,UriKind.Absolute,out var u)&&Allowed(u))return;b.Cancel=true;Handle(b.Uri);};
            core.NewWindowRequested+=(a,b)=>{b.Handled=true;if(Uri.TryCreate(b.Uri,UriKind.Absolute,out var u)&&Allowed(u))core.Navigate(b.Uri);else Handle(b.Uri);};
            core.DownloadStarting+=(a,b)=>{b.Cancel=true;Handle(b.DownloadOperation.Uri);};
            void Add(string name,string tab)
            {
                var button=new Button{Content=name,Margin=new Thickness(0,0,8,4),Padding=new Thickness(10,6,10,6)};
                button.Click+=(a,b)=>core.Navigate("https://steamcommunity.com/my/gcpd/730/?tab="+tab);
                bar.Children.Add(button);
            }
            Add("Premier","matchhistorypremier");Add("Compétitif","matchhistorycompetitivepermap");Add("Historique","matchhistorycompetitive");Add("Wingman","matchhistorywingman");
            var refresh=new Button{Content="Actualiser",Padding=new Thickness(10,6,10,6)};refresh.Click+=(a,b)=>core.Reload();bar.Children.Add(refresh);
            var logout=new Button{Content="Effacer la session locale",Padding=new Thickness(10,6,10,6)};
            logout.Click+=async(a,b)=>{try{await core.Profile.ClearBrowsingDataAsync();if(!closed)core.Navigate("https://steamcommunity.com/login/home/");}catch(Exception ex){if(!closed)status.Text=ex.Message;}};
            bar.Children.Add(logout);
            core.Navigate("https://steamcommunity.com/my/gcpd/730/?tab=matchhistorypremier");
            while(!closed)await Task.Delay(200);
            if(selected is not null&&_demoCancellation is null&&_demoRenderCancellation is null)await ImportDemoAsync(null,null,selected);
        }
        catch(Exception ex){if(!closed)window.Close();DemoStatusText.Text="Navigateur Steam indisponible : "+ex.Message;}
        finally{_steamHistoryOpen=false;}
    }
}
