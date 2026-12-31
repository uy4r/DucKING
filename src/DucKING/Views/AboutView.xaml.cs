using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DucKING.Core;
using DucKING.Modules.Discord;
using DucKING.Modules.Dpi;

namespace DucKING.Views;

public partial class AboutView : UserControl, IRefreshable
{
    private sealed record Credit(string Name, string Usage, string License, string Url);

    public AboutView()
    {
        InitializeComponent();
        Credits.ItemsSource = new Credit[]
        {
            new("GoodbyeDPI", Loc.T("DPI engel aşma aracı", "DPI bypass tool", "Инструмент обхода DPI"), "Apache 2.0",
                "https://github.com/ValdikSS/GoodbyeDPI"),
            new("zapret", Loc.T("DPI engel aşma aracı (winws)", "DPI bypass tool (winws)", "Инструмент обхода DPI (winws)"), "MIT",
                "https://github.com/bol-van/zapret"),
            new("ByeDPI", Loc.T("SOCKS5 proxy ile DPI engel aşma", "DPI bypass via a SOCKS5 proxy", "Обход DPI через SOCKS5-прокси"), "MIT",
                "https://github.com/hufrea/byedpi"),
            new("WinDivert", Loc.T("Paket yakalama sürücüsü", "Packet capture driver", "Драйвер перехвата пакетов"), "LGPL v3",
                "https://github.com/basil00/WinDivert"),
            new("ProxiFyre", Loc.T("Discord trafiğini ByeDPI'a yönlendirir", "Routes Discord traffic to ByeDPI", "Направляет трафик Discord в ByeDPI"),
                "AGPL-3.0", "https://github.com/wiresock/proxifyre"),
            new("Windows Packet Filter", Loc.T("ProxiFyre'ın kullandığı ağ sürücüsü", "Network driver used by ProxiFyre",
                "Сетевой драйвер, который использует ProxiFyre"), "MIT", "https://github.com/wiresock/ndisapi"),
        };
        UpdatePanel.Visibility = UpdateChecker.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Açılıştaki denetim yeni sürüm bulduysa sayfaya girilince gösterilir.</summary>
    public Task RefreshAsync()
    {
        ShowAvailableUpdate();
        return Task.CompletedTask;
    }

    private void ShowAvailableUpdate()
    {
        if (UpdateChecker.Available is not { } update) return;
        UpdateStatus.Text = Loc.T($"Yeni sürüm: {update.Tag}", $"New version: {update.Tag}", $"Новая версия: {update.Tag}");
        ReleaseButton.Visibility = Visibility.Visible;
        InstallUpdateButton.Visibility = update.Setup is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateChecker.Available is not { Setup: { } setup } update) return;
        InstallUpdateButton.IsEnabled = CheckUpdateButton.IsEnabled = false;
        try
        {
            var progress = new Progress<int>(p => UpdateStatus.Text = Loc.T($"İndiriliyor: %{p}", $"Downloading: {p}%", $"Загрузка: {p}%"));
            var path = await Updater.DownloadAsync(setup, progress);
            if (PresetFinder.IsRunning)
                throw new InvalidOperationException(Loc.T("Önce DPI ayarı aramasının bitmesini bekleyin.", "Wait for the DPI preset search to finish first.", "Сначала дождитесь окончания подбора пресета DPI."));
            Log.Info($"{update.Tag} kuruluyor.");
            ((App)Application.Current).HandOver(path, Updater.SetupArguments);
        }
        catch (Exception ex)
        {
            Log.Error("Güncellenemedi", ex);
            Log.Notify(Loc.T($"Güncellenemedi: {ex.Message}", $"Couldn't update: {ex.Message}", $"Не удалось обновить: {ex.Message}"), isError: true);
            ShowAvailableUpdate();
            InstallUpdateButton.IsEnabled = CheckUpdateButton.IsEnabled = true;
        }
    }

    // ---- Ayar dosyası ----

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"DucKING-{DateTime.Now:yyyy-MM-dd}.json", Filter = SettingsFilter };
        if (dialog.ShowDialog() != true) return;
        await RunFileActionAsync(async () =>
        {
            await Task.Run(() => SettingsFile.Capture().Write(dialog.FileName));
            Log.Notify(Loc.T($"Ayarlar kaydedildi: {Path.GetFileName(dialog.FileName)}", $"Settings saved: {Path.GetFileName(dialog.FileName)}",
                $"Настройки сохранены: {Path.GetFileName(dialog.FileName)}"));
        });
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = SettingsFilter };
        if (dialog.ShowDialog() != true) return;
        await RunFileActionAsync(async () =>
        {
            var file = SettingsFile.Read(dialog.FileName);
            if (PresetFinder.IsRunning)
                throw new InvalidOperationException(Loc.T("Önce DPI ayarı aramasının bitmesini bekleyin.", "Wait for the DPI preset search to finish first.", "Сначала дождитесь окончания подбора пресета DPI."));

            var question = Loc.T("Bu dosyadaki ayarlar uygulanacak:", "These settings will be applied:", "Будут применены настройки из файла:") + $"\n\n{file.Describe()}\n\n"
                + Loc.T("Dosyada olmayan ayarlara dokunulmaz. Devam edilsin mi?", "Settings that aren't in the file stay as they are. Continue?", "Настройки, которых нет в файле, не изменятся. Продолжить?");
            if (MessageBox.Show(question, "DucKING", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            ImportStatus.Text = Loc.T("Uygulanıyor…", "Applying…", "Применение…");
            var failed = await DiscordGuard.RunAsync(file.ApplyAsync);
            ((MainWindow)Application.Current.MainWindow).ForgetHomePage();
            if (failed.Count == 0)
                Log.Notify(Loc.T("Dosyadaki ayarların hepsi uygulandı.", "All settings in the file were applied.", "Все настройки из файла применены."));
            else
                MessageBox.Show(Loc.T("Şunlar uygulanamadı, kalanlar uygulandı:", "These couldn't be applied; the rest were:", "Не удалось применить (остальное применено):")
                                + $"\n\n{string.Join("\n", failed.Select(f => $"•  {f}"))}", "DucKING", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private static string SettingsFilter => Loc.T("DucKING ayar dosyası", "DucKING settings file", "Файл настроек DucKING") + " (*.json)|*.json";

    private async Task RunFileActionAsync(Func<Task> action)
    {
        ExportButton.IsEnabled = ImportButton.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error("Ayar dosyası işlemi başarısız", ex);
            Log.Notify(ex.Message, isError: true);
        }
        finally
        {
            ImportStatus.Text = "";
            ExportButton.IsEnabled = ImportButton.IsEnabled = true;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateStatus.Text = Loc.T("Denetleniyor…", "Checking…", "Проверка…");
        try
        {
            await UpdateChecker.CheckAsync();
            var current = UpdateChecker.CurrentVersion.ToString(3);
            if (UpdateChecker.Available is null)
                UpdateStatus.Text = Loc.T($"DucKING güncel (v{current}).", $"DucKING is up to date (v{current}).",
                    $"Установлена последняя версия DucKING (v{current}).");
        }
        catch (Exception ex)
        {
            // Hata ayrıntısı yalnızca günlüğe yazılır.
            Log.Error("Güncelleme denetlenemedi", ex);
            UpdateStatus.Text = Loc.T("Şu an denetlenemedi, daha sonra tekrar deneyin.", "Couldn't check right now, try again later.",
                "Сейчас проверить не удалось, попробуйте позже.");
        }
        ShowAvailableUpdate();
        CheckUpdateButton.IsEnabled = true;
    }

    private void Release_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateChecker.Available is { } update) Open(update.PageUrl);
    }

    private async void Report_Click(object sender, RoutedEventArgs e)
    {
        ReportButton.IsEnabled = false;
        string path;
        try
        {
            path = await Task.Run(() => DiagnosticsReport.Create());
        }
        catch (Exception ex)
        {
            Log.Notify(Loc.T($"Tanılama raporu oluşturulamadı: {ex.Message}", $"Couldn't create the diagnostics report: {ex.Message}",
                $"Не удалось создать отчёт диагностики: {ex.Message}"), isError: true);
            return;
        }
        finally
        {
            ReportButton.IsEnabled = true;
        }

        Log.Notify(Loc.T($"Tanılama raporu Masaüstüne kaydedildi: {Path.GetFileName(path)}",
            $"Diagnostics report saved to your Desktop: {Path.GetFileName(path)}",
            $"Отчёт диагностики сохранён на рабочий стол: {Path.GetFileName(path)}"));
        try
        {
            // Dosya Gezgini'nde seçili olarak gösterilir.
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Error("Rapor Dosya Gezgini'nde gösterilemedi", ex);
        }
    }

    private void Link_Click(object sender, RoutedEventArgs e) => Open((string)((FrameworkElement)sender).Tag);

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(AppPaths.LogFile)) Open(AppPaths.LogFile);
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) => Open(AppPaths.DataDir);

    private void OpenLicenses_Click(object sender, RoutedEventArgs e) =>
        Open(Path.Combine(AppContext.BaseDirectory, "THIRD_PARTY_NOTICES.md"));

    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Notify(Loc.T($"Açılamadı: {ex.Message}", $"Couldn't open: {ex.Message}", $"Не удалось открыть: {ex.Message}"), isError: true);
        }
    }
}
