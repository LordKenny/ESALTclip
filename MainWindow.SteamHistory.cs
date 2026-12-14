using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ClipForge.Highlights;

namespace ClipForge;

public partial class MainWindow
{
    private bool _steamHistoryOpen;
    private sealed class SteamHistoryRow
    {
        public string Url {get;init;}="";
        public string Mode {get;init;}="";
        public string Match {get;init;}="";
        public string Details {get;init;}="";
        public string Kills {get;set;}="—";
        public string Highlights {get;set;}="—";
        public string State {get;set;}="À analyser";
        public string? Path {get;set;}
        public DemoResult? Result {get;set;}
    }
    private sealed record SteamPageRow(string Url,string Match,string Details);
    private sealed record SteamPage(string Account,SteamPageRow[] Rows);
    // Read only links and match metadata from the authenticated official history page.
    // No password, cookies, tokens or form inputs are read or exported.
    private const string ReadHistoryScript="""
        (() => {
          const account = String(window.g_steamID || location.pathname.match(/^\/profiles\/(\d{17})\//)?.[1] || '');
          const seen = new Set(), rows = [];
          for (const a of document.querySelectorAll('a[href]')) {
            if (rows.length >= 100) break;
            let u; try { u = new URL(a.href); } catch { continue; }
            if (!/^replay[0-9]+\.valve\.net$/i.test(u.hostname) || !/^\/730\/[a-zA-Z0-9_-]+\.dem\.bz2$/.test(u.pathname) || seen.has(u.href)) continue;
            seen.add(u.href);
            let block = a.closest('tr') || a.parentElement;
            for (let p = block, i = 0; p && i < 7; p = p.parentElement, i++) {
              if (p.querySelectorAll('a[href*=".dem.bz2"]').length > 1) break;
              if (p.querySelector('.csgo_scoreboard_inner_left') || p.matches('.csgo_scoreboard_inner_left')) { block = p; break; }
              if ((p.innerText || '').length > 30 && (p.innerText || '').length < 1800) block = p;
            }
            const left = block?.querySelector('.csgo_scoreboard_inner_left') || block;
            const lines = (left?.innerText || '').split(/\n+/).map(s => s.trim()).filter(Boolean).slice(0,12);
            const text = lines.join(' · ').slice(0,420);
            const map = text.match(/\b(?:de|cs)_[a-z0-9_]+\b/i)?.[0] || text.match(/\b(?:Mirage|Dust II|Dust2|Inferno|Nuke|Ancient|Anubis|Vertigo|Overpass|Train|Cache|Office|Italy)\b/i)?.[0] || '';
            rows.push({Url:u.href,Match:map || u.pathname.split('/').pop().replace(/\.dem\.bz2$/,''),Details:text});
          }
          return {Account:account,Rows:rows};
        })()
        """;

    private void DemoSteamHistory_Click(object sender,RoutedEventArgs e)
    {
        if(_steamHistoryOpen||_demoCancellation is not null||_demoRenderCancellation is not null)return;
        _steamHistoryOpen=true;
        var rows=new ObservableCollection<SteamHistoryRow>();
        var browser=new WebView2{Visibility=Visibility.Collapsed};
        var table=new DataGrid{ItemsSource=rows,AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single,HeadersVisibility=DataGridHeadersVisibility.Column,Margin=new Thickness(10),MinHeight=180};
        void Column(string title,string property,double width)
        {
            table.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(property),Width=new DataGridLength(width)});
        }
        Column("Match / carte","Match",170);Column("Mode","Mode",95);Column("Kills","Kills",65);
        Column("Highlights","Highlights",85);Column("État","State",135);
        table.Columns.Add(new DataGridTextColumn{Header="Informations Steam",Binding=new Binding("Details"),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        var status=new TextBlock{Text="Connecte-toi à Steam pour synchroniser tes matchs.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
        var accountText=new TextBlock{Text="Compte Steam non identifié",Margin=new Thickness(10,4,10,4)};
        var player=new ComboBox{DisplayMemberPath="Name",MinWidth=185,Margin=new Thickness(6,0,6,0),IsEnabled=false};
        var bar=new WrapPanel{Margin=new Thickness(10)};
        var actions=new WrapPanel{Margin=new Thickness(10,0,10,5)};
        var panel=new DockPanel();
        DockPanel.SetDock(bar,Dock.Top);DockPanel.SetDock(accountText,Dock.Top);DockPanel.SetDock(actions,Dock.Top);DockPanel.SetDock(status,Dock.Bottom);
        panel.Children.Add(bar);panel.Children.Add(accountText);panel.Children.Add(actions);panel.Children.Add(status);
        var content=new Grid();content.Children.Add(table);content.Children.Add(browser);panel.Children.Add(content);
        var window=new Window{Owner=this,Title="ESALT Clip — Mes matchs / Highlights",Width=1180,Height=760,Content=panel,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        using var lifetime=new CancellationTokenSource();
        CancellationTokenSource? job=null;
        CoreWebView2? core=null;
        bool closed=false,syncing=false;
        string account="",target="",mode="Premier",tab="matchhistorypremier";
        SteamHistoryRow? open=null;
        string? openPlayer=null;
        var buttons=new List<Button>();
        Button Add(WrapPanel parent,string title,Action click)
        {
            var b=new Button{Content=title,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,6,5)};
            b.Click+=(a,e)=>click();parent.Children.Add(b);buttons.Add(b);return b;
        }
        bool Allowed(Uri u)=>u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&(u.IdnHost=="steamcommunity.com"||u.IdnHost=="login.steampowered.com"||u.IdnHost=="store.steampowered.com"||u.IdnHost=="help.steampowered.com");
        bool IsHistory()=>core is not null&&Uri.TryCreate(core.Source,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.IdnHost=="steamcommunity.com"&&Regex.IsMatch(u.AbsolutePath,@"^/(?:my|id/[^/]+|profiles/[0-9]+)/gcpd/730/?$");
        void ShowBrowser(bool show){browser.Visibility=show?Visibility.Visible:Visibility.Collapsed;table.Visibility=show?Visibility.Collapsed:Visibility.Visible;}
        void RefreshStats()
        {
            foreach(var r in rows)
            {
                var p=r.Result?.Players.FirstOrDefault(x=>x.Id==target);
                r.Kills=p is null?"—":p.Kills.ToString();
                r.Highlights=p is null?"—":r.Result!.Actions.Count(x=>x.PlayerId==target).ToString();
            }
            table.Items.Refresh();
        }
        void SelectPlayers()
        {
            var selected=table.SelectedItem as SteamHistoryRow;
            player.ItemsSource=selected?.Result?.Players.OrderByDescending(p=>p.Kills).ToArray();
            player.SelectedItem=selected?.Result?.Players.FirstOrDefault(p=>p.Id==target);
            player.IsEnabled=job is null&&selected?.Result is not null;
        }
        void Navigate()
        {
            if(core is null||job is not null)return;
            ShowBrowser(true);
            status.Text="Synchronisation de l’historique "+mode+"…";
            core.Navigate("https://steamcommunity.com/my/gcpd/730/?tab="+tab);
        }
        async Task SyncAsync()
        {
            if(closed||syncing||job is not null||!IsHistory())return;
            syncing=true;
            try
            {
                var raw=await core!.ExecuteScriptAsync(ReadHistoryScript);
                if(closed||raw.Length>512*1024)return;
                var page=JsonSerializer.Deserialize<SteamPage>(raw,DemoJson);
                if(page is null)return;
                string verified=Regex.IsMatch(page.Account??"",@"^\d{17}$")?page.Account:"";
                if(verified.Length>0&&account!=verified){rows.Clear();account=verified;target=verified;}
                accountText.Text=account.Length>0?"Steam : "+account+(target!=account?" · autre joueur sélectionné":""):"Compte non identifié · choisis un joueur après analyse";
                int added=0;
                foreach(var item in page.Rows.Take(100))
                {
                    if(!Uri.TryCreate(item.Url,UriKind.Absolute,out var u))continue;
                    if(u.Scheme=="http"&&u.IsDefaultPort)u=new UriBuilder(u){Scheme="https",Port=-1}.Uri;
                    if(!ValveReplayDownload.Valid(u)||rows.Any(r=>r.Url==u.AbsoluteUri)||rows.Count>=300)continue;
                    rows.Add(new SteamHistoryRow{Url=u.AbsoluteUri,Mode=mode,Match=item.Match,Details=item.Details});added++;
                }
                ShowBrowser(false);
                if(table.SelectedIndex<0&&rows.Count>0)table.SelectedIndex=0;
                status.Text=$"{rows.Count} démos avec un lien Steam · {added} nouvelles. Analyse un match ou les 3 premiers pour calculer les kills et highlights.";
                if(rows.Count==0)status.Text="Aucun lien de démo détecté. Réessaie Actualiser ou change de mode ; les liens expirés peuvent disparaître.";
            }
            catch(Exception ex){if(!closed)status.Text="Historique : "+ex.Message;}
            finally{syncing=false;}
        }
        Button cancel=new(){Content="Annuler",IsEnabled=false,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,6,5)};
        async Task AnalyzeAsync(SteamHistoryRow[] batch,bool openAfter)
        {
            if(closed||job is not null||syncing||batch.Length==0)return;
            using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            job=cts;
            foreach(var b in buttons)b.IsEnabled=false;
            cancel.IsEnabled=true;table.IsEnabled=false;player.IsEnabled=false;
            try
            {
                for(int i=0;i<batch.Length;i++)
                {
                    var r=batch[i];cts.Token.ThrowIfCancellationRequested();
                    if(r.Result is not null&&File.Exists(r.Path))continue;
                    try
                    {
                        r.State="Téléchargement";table.Items.Refresh();
                        r.Path=await ValveReplayDownload.FetchAsync(r.Url,msg=>{if(!closed)status.Text=$"{i+1}/{batch.Length} · {msg}";},cts.Token);
                        r.State="Analyse";status.Text=$"{i+1}/{batch.Length} · Analyse de {r.Match}…";table.Items.Refresh();
                        r.Result=await AnalyzeDemoFileAsync(r.Path,cts.Token);
                        r.State="Prêt";RefreshStats();
                    }
                    catch(OperationCanceledException){r.State="Annulé";throw;}
                    catch(Exception ex){r.State="Indisponible";if(!closed){status.Text=ex.Message;table.Items.Refresh();}}
                }
                if(!closed)
                {
                    SelectPlayers();RefreshStats();
                    status.Text=$"{batch.Count(x=>x.Result is not null)} / {batch.Length} matchs analysés. Sélectionne un joueur et ouvre les highlights.";
                    if(openAfter&&batch[0].Result is not null&&File.Exists(batch[0].Path))
                    {
                        open=batch[0];openPlayer=target;window.Close();
                    }
                }
            }
            catch(OperationCanceledException){if(!closed)status.Text="Analyse annulée.";}
            finally
            {
                job=null;
                if(!closed){foreach(var b in buttons)b.IsEnabled=true;cancel.IsEnabled=false;table.IsEnabled=true;SelectPlayers();RefreshStats();}
            }
        }
        // Capture the cancellation button before any click handler can execute.
        cancel.Click+=(a,b)=>job?.Cancel();
        Add(bar,"Connexion Steam",()=>{if(core is null)return;ShowBrowser(true);core.Navigate("https://steamcommunity.com/login/home/");});
        foreach(var choice in new[]{("Premier","matchhistorypremier"),("Compétitif","matchhistorycompetitivepermap"),("Historique","matchhistorycompetitive"),("Wingman","matchhistorywingman")})
        {
            Add(bar,choice.Item1,()=>{mode=choice.Item1;tab=choice.Item2;Navigate();});
        }
        Add(bar,"Actualiser",Navigate);
        Add(bar,"Afficher / masquer Steam",()=>ShowBrowser(browser.Visibility!=Visibility.Visible));
        Add(bar,"Déconnexion locale",async()=>{if(core is null)return;try{await core.Profile.ClearBrowsingDataAsync();if(closed)return;rows.Clear();account=target="";accountText.Text="Compte Steam non identifié";Navigate();}catch(Exception ex){if(!closed)status.Text=ex.Message;}});
        Add(actions,"Analyser le match",async()=>{if(table.SelectedItem is SteamHistoryRow r)await AnalyzeAsync([r],false);});
        Add(actions,"Analyser les 3 premiers",async()=>await AnalyzeAsync(rows.Where(r=>r.Result is null).Take(3).ToArray(),false));
        Add(actions,"Ouvrir les highlights",async()=>{if(table.SelectedItem is SteamHistoryRow r)await AnalyzeAsync([r],true);});
        actions.Children.Add(cancel);actions.Children.Add(new TextBlock{Text="Joueur :",VerticalAlignment=VerticalAlignment.Center});actions.Children.Add(player);
        table.SelectionChanged+=(a,b)=>SelectPlayers();
        player.SelectionChanged+=(a,b)=>
        {
            if(player.SelectedItem is not DemoPlayer p)return;
            if(target==p.Id)return;
            target=p.Id;accountText.Text="Joueur : "+p.Name+" ("+p.Id+")";RefreshStats();
        };
        window.Closed+=(a,b)=>{closed=true;lifetime.Cancel();browser.Dispose();};
        window.Loaded+=async(a,b)=>
        {
            try
            {
                var env=await CoreWebView2Environment.CreateAsync(userDataFolder:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","SteamBrowser"));
                if(closed)return;
                await browser.EnsureCoreWebView2Async(env);if(closed)return;
                core=browser.CoreWebView2;core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
                core.NavigationStarting+=(x,y)=>{if(!Uri.TryCreate(y.Uri,UriKind.Absolute,out var u)||!Allowed(u))y.Cancel=true;};
                core.NewWindowRequested+=(x,y)=>{y.Handled=true;if(Uri.TryCreate(y.Uri,UriKind.Absolute,out var u)&&Allowed(u))core.Navigate(y.Uri);};
                core.DownloadStarting+=(x,y)=>y.Cancel=true;
                core.NavigationCompleted+=async(x,y)=>{if(closed)return;if(y.IsSuccess&&IsHistory())await SyncAsync();else if(!y.IsSuccess)status.Text="Steam : chargement impossible.";};
                Navigate();
            }
            catch(Exception ex){if(!closed)status.Text="Connexion Steam indisponible : "+ex.Message;}
        };
        try
        {
            window.ShowDialog();
            if(open?.Result is not null&&open.Path is not null&&_demoCancellation is null&&_demoRenderCancellation is null)
                ApplyDemoResult(open.Path,open.Result,openPlayer);
        }
        finally{_steamHistoryOpen=false;}
    }
}
