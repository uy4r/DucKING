using System.Net.Http;
using DucKING.Core;

namespace DucKING.Modules.Dpi;

/// <summary>
/// Engel nöbetçisi: 5 dakikada bir Discord'un açılıp açılmadığına bakar. İnternet sağlayıcısı engeli değiştirip kurulu
/// ayarı boşa çıkarırsa haber verir; kendiliğinden bir şey değiştirmez.
/// </summary>
public static class BlockWatch
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);
    private static int _failures;

    public static async Task RunAsync(Action blocked, CancellationToken stop)
    {
        _failures = 0;
        try
        {
            while (true)
            {
                await Task.Delay(_failures == 1 ? RetryDelay : Interval, stop);
                if (PresetFinder.IsRunning) continue;
                if (Next(await CheckAsync())) blocked();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Kapatıldı.
        }
    }

    /// <summary>
    /// Tek başarısızlık (ör. servis o an yeniden kuruluyor) sayılmaz: arka arkaya ikincisinde bir kez haber verilir,
    /// Discord yeniden açılana kadar tekrarlanmaz.
    /// </summary>
    /// <param name="open">null: internet yok, karar verilemez.</param>
    /// <returns>Haber verilmeli mi.</returns>
    internal static bool Next(bool? open)
    {
        if (open is null) return false;
        if (open.Value)
        {
            _failures = 0;
            return false;
        }
        return ++_failures == 2;
    }

    private static async Task<bool?> CheckAsync()
    {
        var status = await Task.Run(DpiService.GetStatus);
        // ProxiFyre yalnızca Discord'un trafiğini yönlendirir; DucKING aynı yolu ByeDPI'ın proxy'sinden dener.
        var open = status.HelperRunning != false
                   && await PresetFinder.OpensDiscordAsync(status.Tool == DpiService.ByeDpi ? DpiService.ByeDpiPort : null);
        if (open) return true;

        var online = await IsOnlineAsync();
        Log.Info($"Engel nöbetçisi: Discord açılmadı ({(online ? "internet var" : "internet yok")}, araç: {status.Tool?.Name ?? "yok"}).");
        return online ? false : null;
    }

    /// <summary>Windows'un da bağlantı denetiminde kullandığı adres.</summary>
    private static async Task<bool> IsOnlineAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            return (await http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt")).StartsWith("Microsoft", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }
}
