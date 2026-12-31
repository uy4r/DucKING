using System.Windows;
using DucKING.Core;
using DucKING.Modules.Display;
using DucKING.Modules.Tweaks;

namespace DucKING.Views;

/// <summary>Ana sayfanın üstündeki, tek düğmeyle düzeltilebilen uyarılar.</summary>
public partial class HomeView
{
    /// <param name="Keys">"Gizle"ye basılınca <see cref="AppSettings.HiddenNotices"/>'a yazılır.</param>
    private sealed record Notice(IReadOnlyList<string> Keys, string Text, string ButtonText, Func<Task> Fix);

    private async Task RefreshNoticesAsync()
    {
        try
        {
            Notices.ItemsSource = await FindNoticesAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Uyarılar hazırlanamadı", ex); // Uyarılar olmadan da ana sayfa açılmalı.
        }
    }

    private static async Task<List<Notice>> FindNoticesAsync()
    {
        var hidden = AppSettings.Current.HiddenNotices;
        // Gizlenen ayar yeniden uygulandıysa bir sonraki bozulması yine bildirilir.
        if (hidden.RemoveWhere(k => TweakCatalog.All.Any(t => t.IsApplied && LostKey(t) == k)) > 0) AppSettings.Current.Save();

        var notices = new List<Notice>();
        var (displays, lost) = await Task.Run(() => (DisplayService.GetDisplays(), TweakCatalog.Lost(TweakCatalog.All)));

        foreach (var display in displays.Where(d => d.CanGoFaster))
        {
            var key = $"hz|{display.Device}|{display.MaxHz}";
            if (hidden.Contains(key)) continue;
            notices.Add(new Notice([key],
                Loc.T($"{display.Name}: ekranın {display.MaxHz} Hz destekliyor ama şu an {display.CurrentHz} Hz'de çalışıyor.",
                    $"{display.Name}: your display supports {display.MaxHz} Hz but is running at {display.CurrentHz} Hz.",
                    $"{display.Name}: экран поддерживает {display.MaxHz} Гц, но сейчас работает на {display.CurrentHz} Гц."),
                Loc.T($"{display.MaxHz} Hz yap", $"Switch to {display.MaxHz} Hz", $"Включить {display.MaxHz} Гц"),
                () =>
                {
                    RefreshRateDialog.Apply(display);
                    return Task.CompletedTask;
                }));
        }

        lost = lost.Where(t => !hidden.Contains(LostKey(t))).ToList();
        if (lost.Count > 0)
        {
            var names = string.Join(", ", lost.Take(3).Select(t => t.Title));
            var more = lost.Count - 3;
            if (more > 0) names += Loc.T($" ve {more} ayar daha", $" and {more} more", $" и ещё {more}");
            notices.Add(new Notice(lost.Select(LostKey).ToList(),
                Loc.T($"DucKING'in yaptığı {lost.Count} ayar artık geçerli değil (genelde Windows güncellemesinden sonra olur): {names}.",
                    $"{lost.Count} {Loc.Plural(lost.Count, "tweak", "tweaks")} made by DucKING no longer {Loc.Plural(lost.Count, "applies", "apply")} (usually after a Windows update): {names}.",
                    $"Настройки, сделанные DucKING, больше не действуют (обычно после обновления Windows): {names}."),
                Loc.T("Yeniden uygula", "Apply again", "Применить снова"),
                async () =>
                {
                    foreach (var tweak in lost) await tweak.ApplyAsync();
                    var count = lost.Count(t => t.IsApplied);
                    Log.Notify(Loc.T($"{count} ayar yeniden uygulandı.", $"{count} {Loc.Plural(count, "tweak", "tweaks")} applied again.",
                        $"Снова применено настроек: {count}."), isError: count < lost.Count);
                }));
        }
        return notices;
    }

    private static string LostKey(Tweak tweak) => $"tweak|{tweak.Id}";

    private async void Notice_Click(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        button.IsEnabled = false;
        await ((Notice)button.DataContext).Fix();
        await RefreshAsync();
    }

    private async void HideNotice_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.HiddenNotices.UnionWith(((Notice)((FrameworkElement)sender).DataContext).Keys);
        AppSettings.Current.Save();
        await RefreshNoticesAsync();
    }
}
