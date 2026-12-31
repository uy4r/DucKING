using System.ComponentModel;
using System.Windows;
using DucKING.Core;
using DucKING.Modules.Dpi;
using Forms = System.Windows.Forms;

namespace DucKING;

/// <summary>Engel nöbetçisi açıkken saatin yanındaki simge: pencere kapatılınca program kapanmaz, gizlenir.</summary>
internal sealed class TrayMode : IDisposable
{
    private const string HintKey = "tray-hint";

    private readonly MainWindow _window;
    private readonly Forms.NotifyIcon _icon;
    private readonly CancellationTokenSource _stop = new();

    public TrayMode(MainWindow window)
    {
        _window = window;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Loc.T("DucKING'i aç", "Open DucKING", "Открыть DucKING"), null, (_, _) => _window.ShowFromTray());
        menu.Items.Add(Loc.T("Çıkış", "Exit", "Выход"), null, (_, _) => ((App)Application.Current).Quit());

        using var icon = Application.GetResourceStream(new Uri("Assets/ducking.ico", UriKind.Relative)).Stream;
        _icon = new Forms.NotifyIcon
        {
            Text = "DucKING",
            Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _window.ShowFromTray();
        };
        _icon.BalloonTipClicked += (_, _) => _window.ShowFromTray(AppPage.Dpi);
        _window.Closing += HideInstead;

        _ = BlockWatch.RunAsync(ShowBlocked, _stop.Token);
    }

    private void HideInstead(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;
        _window.Hide();
        if (!AppSettings.Current.HiddenNotices.Add(HintKey)) return;
        AppSettings.Current.Save();
        Show(Loc.T("DucKING burada çalışmaya devam ediyor", "DucKING keeps running here", "DucKING продолжает работать здесь"),
            Loc.T("Discord açılmaz olursa haber verir. Kapatmak için simgeye sağ tıklayıp Çıkış'ı seçin.",
                "It tells you if Discord stops opening. To close it, right-click the icon and choose Exit.",
                "Сообщит, если Discord перестанет открываться. Чтобы закрыть, щёлкните значок правой кнопкой и выберите «Выход»."), Forms.ToolTipIcon.Info);
    }

    private void ShowBlocked() =>
        Show(Loc.T("Discord açılmıyor", "Discord isn't opening", "Discord не открывается"),
            Loc.T("Engel değişmiş olabilir. DucKING'i açıp \"En iyi ayarı bul\"a basmak için tıklayın.",
                "The block may have changed. Click to open DucKING and use \"Find the best preset\".",
                "Возможно, блокировка изменилась. Нажмите, чтобы открыть DucKING и подобрать лучший пресет."), Forms.ToolTipIcon.Warning);

    private void Show(string title, string text, Forms.ToolTipIcon kind) => _icon.ShowBalloonTip(10_000, title, text, kind);

    public void Dispose()
    {
        _window.Closing -= HideInstead;
        _stop.Cancel();
        _icon.Visible = false; // Yoksa simge, fare üzerine gelene kadar ekranda kalır.
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
