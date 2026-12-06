using System.Threading;
using System.Diagnostics;
using System.IO;
using ClipForge.Helpers;
using System.Windows;

namespace ClipForge;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    internal string? PendingUpdateLaunch { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(true, @"Local\ESALTClip.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("ESALT Clip est déjà ouvert.", "ESALT Clip", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        base.OnStartup(e);
        // Older packaged shortcuts continue to work after a side-by-side update.
        // Explicit rollback bypasses forwarding. No check or restart happens during play.
        bool rollback = e.Args.Contains("--esalt-rollback", StringComparer.Ordinal);
        if (!rollback && PortableUpdateInstaller.TryGetNewerActive(out var newer))
        {
            PendingUpdateLaunch = newer;
            Shutdown();
            return;
        }
        var window = new MainWindow();
        MainWindow = window;
        // Cleanup only after the new window has rendered and is marked active.
        window.ContentRendered += OnFirstRender;
        window.Show();
        void OnFirstRender(object? sender, EventArgs args)
        {
            window.ContentRendered -= OnFirstRender;
            PortableUpdateInstaller.TryActivateCurrent(rollback);
            if (!rollback) _ = Task.Run(PortableUpdateInstaller.TryPruneOldVersions);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex) _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
        if (PendingUpdateLaunch is not null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(PendingUpdateLaunch)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(PendingUpdateLaunch)!
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                PortableUpdateInstaller.TryClearActive();
            }
        }
    }
}
