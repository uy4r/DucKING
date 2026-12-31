using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using DucKING.Core;

namespace DucKING.Modules.Ping;

/// <summary>Bir oyunun bir bölgedeki sunucusu ve ölçüm sonucu.</summary>
public sealed class GameServer(string region, string host) : ObservableObject
{
    private string _pingText = "…";
    private string _detail = "";
    private string _brush = "TextDim";

    public string Region { get; } = region;
    public string Host { get; } = host;
    public string PingText { get => _pingText; private set => Set(ref _pingText, value); }

    /// <summary>Dalgalanma ve kayıp.</summary>
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string Brush { get => _brush; private set => Set(ref _brush, value); }

    internal void Clear() => (PingText, Detail, Brush) = ("…", "", "TextDim");

    /// <param name="samples">Yanıtsız kalan denemeler null.</param>
    internal void Show(IReadOnlyList<double?> samples)
    {
        var stats = PingStats.From(samples);
        if (stats.Average is not { } average)
        {
            (PingText, Detail, Brush) = (Loc.T("yanıt yok", "no response", "нет ответа"), "", "Danger");
            return;
        }
        PingText = $"{average:0} {Loc.Ms}";
        Detail = Loc.T($"dalgalanma {stats.Jitter:0} ms · kayıp %{stats.LossPercent:0}", $"jitter {stats.Jitter:0} ms · loss {stats.LossPercent:0}%",
            $"джиттер {stats.Jitter:0} мс · потери {stats.LossPercent:0}%");
        Brush = average < 60 ? "Success" : average < 110 ? "Warning" : "Danger";
    }
}

/// <param name="Jitter">Art arda gelen iki yanıt arasındaki farkların ortalaması.</param>
public sealed record PingStats(double? Average, double Jitter, double LossPercent)
{
    public static PingStats From(IReadOnlyList<double?> samples)
    {
        var ok = samples.OfType<double>().ToList();
        if (ok.Count == 0) return new PingStats(null, 0, 100);
        var jitter = ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Average();
        return new PingStats(ok.Average(), jitter, 100.0 * (samples.Count - ok.Count) / samples.Count);
    }
}

public sealed record GameServerGroup(string Game, string Note, IReadOnlyList<GameServer> Servers);

/// <summary>
/// Pinge yanıt veren ve yapımcısının yayımladığı adresler. Riot (Valorant, LoL) sunucuları pinge kapalı olduğundan listede yoktur.
/// </summary>
public static class GameServers
{
    /// <summary>Valve'ın oyun trafiğini taşıyan aktarma noktaları (Steam Datagram Relay); adresler zamanla değişir, her ölçümde alınır.</summary>
    private const string ValveRelays = "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730";
    private const int ValveRegions = 6;
    private const int Attempts = 20;
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    public static async Task<IReadOnlyList<GameServerGroup>> GetAsync()
    {
        var groups = new List<GameServerGroup>
        {
            // epicgames.com/help "Fortnite latency and ping troubleshooting"
            new("Fortnite", Loc.T("Epic'in ölçüm adresleri", "Epic's test addresses", "Адреса Epic для проверки"),
            [
                new(Loc.T("Almanya", "Germany", "Германия"), "ping-de.ds.on.epicgames.com"),
                new(Loc.T("Fransa", "France", "Франция"), "ping-fr.ds.on.epicgames.com"),
                new(Loc.T("Birleşik Krallık", "United Kingdom", "Великобритания"), "ping-gb.ds.on.epicgames.com"),
            ]),
            // support.blizzard.com/article/000007870
            new("Overwatch 2", Loc.T("Blizzard'ın ölçüm adresi", "Blizzard's test address", "Адрес Blizzard для проверки"),
                [new(Loc.T("Avrupa", "Europe", "Европа"), "185.60.112.157")]),
        };

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
            var nearest = await NearestAsync(ParseValve(await http.GetStringAsync(ValveRelays)));
            if (nearest.Count > 0)
                groups.Insert(0, new("Counter-Strike 2", Loc.T("Size en yakın Valve bölgeleri", "Valve regions closest to you", "Ближайшие к вам регионы Valve"), nearest));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            Log.Error("Valve sunucu listesi alınamadı", ex);
        }
        return groups;
    }

    /// <summary>Her bölgenin adı ve ilk aktarma noktasının adresi.</summary>
    internal static IReadOnlyList<GameServer> ParseValve(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var servers = new List<GameServer>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("pops", out var pops) || pops.ValueKind != JsonValueKind.Object)
            return servers;
        foreach (var pop in pops.EnumerateObject())
        {
            if (pop.Value.ValueKind != JsonValueKind.Object
                || !pop.Value.TryGetProperty("desc", out var name) || name.ValueKind != JsonValueKind.String
                || !pop.Value.TryGetProperty("relays", out var relays) || relays.ValueKind != JsonValueKind.Array || relays.GetArrayLength() == 0
                || !relays[0].TryGetProperty("ipv4", out var ip) || !IPAddress.TryParse(ip.GetString(), out var address))
                continue;
            servers.Add(new GameServer(name.GetString()!, address.ToString()));
        }
        return servers;
    }

    /// <summary>Tüm bölgelere iki ping atıp en yakınlarını seçer.</summary>
    private static async Task<IReadOnlyList<GameServer>> NearestAsync(IReadOnlyList<GameServer> servers)
    {
        var best = await Task.WhenAll(servers.Select(async s => (Server: s, Ms: (await SampleAsync(s.Host, 2)).Min())));
        return best.Where(b => b.Ms is not null).OrderBy(b => b.Ms).Take(ValveRegions).Select(b => b.Server).ToList();
    }

    public static async Task MeasureAsync(GameServer server)
    {
        server.Clear();
        server.Show(await SampleAsync(server.Host, Attempts));
    }

    private static async Task<IReadOnlyList<double?>> SampleAsync(string host, int attempts)
    {
        using var ping = new System.Net.NetworkInformation.Ping();
        var samples = new List<double?>();
        for (var i = 0; i < attempts; i++)
        {
            if (i > 0) await Task.Delay(Interval);
            try
            {
                var reply = await ping.SendPingAsync(host, 1000);
                samples.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
            }
            catch (PingException)
            {
                samples.Add(null);
            }
        }
        return samples;
    }
}
