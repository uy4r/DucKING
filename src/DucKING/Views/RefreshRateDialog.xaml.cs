using System.Windows;
using System.Windows.Threading;
using DucKING.Core;
using DucKING.Modules.Display;

namespace DucKING.Views;

/// <summary>Yeni yenileme hızında görüntü gelmezse kullanıcı bir şeye basamaz; onaylanmayan değişiklik kendiliğinden geri alınır.</summary>
public partial class RefreshRateDialog : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _seconds = 15;

    private RefreshRateDialog()
    {
        InitializeComponent();
        ShowSeconds();
        _timer.Tick += (_, _) =>
        {
            if (--_seconds == 0) DialogResult = false;
            else ShowSeconds();
        };
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Ekranı en yüksek hızına geçirir ve onay ister.</summary>
    public static void Apply(DisplayInfo display)
    {
        try
        {
            DisplayService.SetMax(display, keep: false);
            if (new RefreshRateDialog { Owner = Application.Current.MainWindow }.ShowDialog() == true)
            {
                DisplayService.SetMax(display, keep: true);
                Log.Notify(Loc.T($"Ekran artık {display.MaxHz} Hz'de çalışıyor.", $"Your display now runs at {display.MaxHz} Hz.",
                    $"Экран теперь работает на {display.MaxHz} Гц."));
                return;
            }
            DisplayService.Undo(display);
            Log.Notify(Loc.T($"Ekran {display.CurrentHz} Hz'e geri döndü.", $"The display is back at {display.CurrentHz} Hz.",
                $"Экран снова работает на {display.CurrentHz} Гц."));
        }
        catch (Exception ex)
        {
            Log.Error("Yenileme hızı değiştirilemedi", ex);
            Log.Notify(ex.Message, isError: true);
        }
    }

    private void ShowSeconds() =>
        CountdownText.Text = Loc.T($"Onaylamazsan {_seconds} saniye sonra eski hızına döner.", $"If you don't confirm, it goes back in {_seconds} seconds.",
            $"Без подтверждения прежняя частота вернётся через {_seconds} с.");

    private void Keep_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
