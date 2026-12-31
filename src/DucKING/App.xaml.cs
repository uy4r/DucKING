using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using DucKING.Core;

namespace DucKING;

public partial class App : Application
{
    /// <summary>Kurulum programı (Inno Setup AppMutex) da bu adla DucKING'in açık olup olmadığını anlar.</summary>
    private const string MutexName = "DucKING.SingleInstance";

    /// <summary>İkinci kez açılan DucKING bununla çalışan (belki saatin yanında gizli) pencereyi öne getirir.</summary>
    private const string ShowEventName = "DucKING.Show";

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private TrayMode? _tray;

    protected override async void OnStartup(StartupEventArgs e)
    {
        AppPaths.EnsureCreated();
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);

        if (e.Args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            var revert = e.Args.Contains("--revert", StringComparer.OrdinalIgnoreCase);
            Shutdown(await Uninstaller.RunAsync(revert));
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew && !(e.Args.Contains(RestartArg, StringComparer.OrdinalIgnoreCase) && WaitForPreviousInstance(_instanceMutex)))
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
            {
                AllowSetForegroundWindow(-1); // Öne geçme hakkı kullanıcının yeni açtığı bu süreçte; çalışana devredilir.
                show.Set();
            }
            Shutdown();
            return;
        }

        Log.Info($"DucKING {typeof(App).Assembly.GetName().Version?.ToString(3)} başlatıldı. Windows {Environment.OSVersion.Version}, dil {Loc.Code(Loc.Current)}");
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var window = new MainWindow();
        MainWindow = window;

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(() => window.ShowFromTray()), null, Timeout.Infinite, executeOnlyOnce: false);

        UpdateTray();
        AppSettings.Current.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(AppSettings.BlockWatch)) Dispatcher.BeginInvoke(OnBlockWatchChanged);
        };
        if (_tray is null || !e.Args.Contains(AutoStart.TrayArg, StringComparer.OrdinalIgnoreCase)) window.Show();

        Updater.CleanUp();

        // Yeni sürüm varsa yalnızca bildirir; UpdateChecker.Repository boşken ağa hiç çıkmaz.
        _ = UpdateChecker.CheckAtStartupAsync();
    }

    private void UpdateTray()
    {
        if (AppSettings.Current.BlockWatch)
        {
            _tray ??= new TrayMode((MainWindow)MainWindow);
            return;
        }
        _tray?.Dispose();
        _tray = null;
    }

    private async void OnBlockWatchChanged()
    {
        UpdateTray();
        try
        {
            await Task.Run(AutoStart.Update);
            if (AppSettings.Current.BlockWatch && !AutoStart.IsSupported)
                Log.Notify(Loc.T("Nöbetçi DucKING açıkken çalışır; bilgisayar açılınca kendiliğinden başlaması için DucKING'i kurulum dosyasıyla kurun.",
                    "The watcher works while DucKING is open; install DucKING with the setup file to have it start with your PC.",
                    "Наблюдение работает, пока открыт DucKING; чтобы оно запускалось вместе с компьютером, установите DucKING из установочного файла."));
        }
        catch (Exception ex)
        {
            Log.Error("Açılış görevi ayarlanamadı", ex);
            Log.Notify(Loc.T($"Bilgisayar açılışına eklenemedi: {ex.Message}", $"Couldn't add it to startup: {ex.Message}", $"Не удалось добавить в автозагрузку: {ex.Message}"), isError: true);
        }
    }

    /// <summary>Nöbetçi açıkken de gerçekten kapatır (pencerenin kapatma düğmesi yalnızca gizler).</summary>
    public void Quit()
    {
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    private const string RestartArg = "--restarted";

    /// <summary>Yeni bir DucKING başlatıp bu örneği kapatır (dil değişikliği).</summary>
    public void Restart()
    {
        if (Environment.ProcessPath is { } exe) HandOver(exe, RestartArg);
    }

    /// <summary>
    /// Verilen programı (yeni DucKING ya da kurulum dosyası) başlatıp bu örneği kapatır. Tek örnek kilidi önce bırakılır; yeni
    /// örnek yine de kilidi dolu bulursa (eski süreç henüz kapanmadıysa) birkaç saniye bekler.
    /// </summary>
    public void HandOver(string file, string arguments)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Kilit bu iş parçacığına ait değilse kapatmak yeterli.
        }
        _instanceMutex?.Dispose();
        _instanceMutex = null;

        // Yönetici yetkisiyle çalışan süreçten başlatılan süreç de yönetici olur; yeni UAC onayı istenmez.
        Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false });
        Quit();
    }

    private static bool WaitForPreviousInstance(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(10));
        }
        catch (AbandonedMutexException)
        {
            return true; // Önceki örnek kilidi bırakmadan kapandı; kilit artık bizde.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _showWait?.Unregister(null);
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Beklenmeyen hata", e.Exception);
        MessageBox.Show(Loc.T($"Beklenmeyen bir hata oluştu:\n\n{e.Exception.Message}\n\nAyrıntılar: {AppPaths.LogFile}",
                $"An unexpected error occurred:\n\n{e.Exception.Message}\n\nDetails: {AppPaths.LogFile}",
                $"Произошла непредвиденная ошибка:\n\n{e.Exception.Message}\n\nПодробности: {AppPaths.LogFile}"),
            "DucKING", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
