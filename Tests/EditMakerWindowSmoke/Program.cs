using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ClipForge;

internal static class Program
{
    private static FieldInfo Field(object target,string name) =>
        target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)
        ??throw new MissingFieldException(name);

    [STAThread]
    private static void Main()
    {
        using var timeout=new System.Threading.Timer(_=>{
            Console.Error.WriteLine("Edit Maker dialog did not return.");
            Environment.Exit(1);
        },null,30000,Timeout.Infinite);
        Application.ResourceAssembly=typeof(MainWindow).Assembly;
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        // Create the owner HWND without running the application's Loaded/startup services.
        var main=new MainWindow();
        new WindowInteropHelper(main).EnsureHandle();
        var button=(Button)main.FindName("DemoEditMakerButton");
        var notice=(TextBlock)main.FindName("EditMakerNotice");
        void Click()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
        string file=Path.GetTempFileName();
        var replay=Field(main,"_replay").GetValue(main)!;
        var process=Field(replay,"_process");
        using var live=Process.GetCurrentProcess();
        try
        {
            Field(main,"_demoPath").SetValue(main,file);
            var result=Field(main,"_demoResult");
            result.SetValue(main,JsonSerializer.Deserialize("""
                {"Players":[{"Id":"1","Name":"Player"}],"Actions":[],"AllActions":[]}
                """,result.FieldType));
            using var capture=new CancellationTokenSource();
            Field(main,"_demoClipCancellation").SetValue(main,capture);
            Click();
            if(notice.Visibility!=Visibility.Visible||!notice.Text.Contains("Annuler"))
                throw new Exception("Active capture did not explain how to proceed.");
            Field(main,"_demoClipCancellation").SetValue(main,null);

            int opened=0;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(50) };
            timer.Tick+=(_,_)=>{
                var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.IsVisible&&w.IsLoaded&&w.Owner==main);
                if(dialog is null)return;
                if(dialog.Title.Contains("Edit Maker")&&dialog.WindowStartupLocation==WindowStartupLocation.CenterOwner)
                    ++opened;
                dialog.Close();
            };
            timer.Start();
            // A live process models IsRunning without recording the desktop or starting an encoder.
            foreach(var session in new Process?[]{null,live})
            {
                process.SetValue(replay,session);
                var previous=opened;
                Click();
                if(opened!=previous+1||notice.Visibility!=Visibility.Collapsed||process.GetValue(replay)!=session)
                    throw new Exception($"Open failed, replay={session!=null}: {notice.Text}");
                Console.WriteLine($"Edit Maker opened and closed, replay={session!=null}");
            }
            timer.Stop();
        }
        finally
        {
            process.SetValue(replay,null);
            File.Delete(file);
        }
    }
}
