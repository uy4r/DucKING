using System.Windows;
using System.Windows.Controls;
using DucKING.Modules.Ping;

namespace DucKING.Views;

public partial class PingView : UserControl, IRefreshable
{
    public PingView() => InitializeComponent();

    /// <summary>Sayfa ilk açıldığında bir kez ölçer; sonrası düğmeyle.</summary>
    public Task RefreshAsync() => Groups.ItemsSource is null && MeasureButton.IsEnabled ? MeasureAsync() : Task.CompletedTask;

    private async void Measure_Click(object sender, RoutedEventArgs e) => await MeasureAsync();

    private async Task MeasureAsync()
    {
        MeasureButton.IsEnabled = false;
        try
        {
            var groups = await GameServers.GetAsync();
            Groups.ItemsSource = groups;
            LoadingText.Visibility = Visibility.Collapsed;
            await Task.WhenAll(groups.SelectMany(g => g.Servers).Select(GameServers.MeasureAsync));
        }
        finally
        {
            MeasureButton.IsEnabled = true;
        }
    }
}
