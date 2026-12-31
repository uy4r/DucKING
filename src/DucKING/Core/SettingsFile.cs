using System.IO;
using System.Text.Json;
using DucKING.Modules.Dns;
using DucKING.Modules.Dpi;
using DucKING.Modules.Games;
using DucKING.Modules.Tweaks;

namespace DucKING.Core;

/// <param name="Arguments">Preseti tanır (adı dile göre değişir). Dosyadan komut alınmaz: yalnızca programın bildiği bir presetle aynıysa kurulur.</param>
public sealed record DpiChoice(string Tool, string Arguments, bool Option);

/// <summary>
/// DucKING ile yapılmış her şeyin tek dosyadaki listesi: format sonrası ya da başka bir bilgisayarda yeniden uygulamak için.
/// Dosya başkasından gelebilir; bu yüzden içinde yalnızca kimlikler vardır, kayıt defteri değeri ya da komut yoktur.
/// Kendi eklenmiş DNS de elle yazılmış gibi denetlenir (<see cref="DnsProvider.CreateCustom"/>).
/// </summary>
public sealed class SettingsFile
{
    private const string AppName = "DucKING";
    private const int SupportedSchema = 1;
    private const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string App { get; set; } = "";
    public int Schema { get; set; }

    /// <summary>Açık olan performans, gizlilik ve oyuna özel Windows ayarları.</summary>
    public List<string> Tweaks { get; set; } = [];
    public string? Dns { get; set; }
    public bool EncryptedDns { get; set; }
    public List<CustomDns> CustomDns { get; set; } = [];
    public DpiChoice? Dpi { get; set; }

    /// <summary>Oyun kimliği → profil kimliği.</summary>
    public Dictionary<string, string> Games { get; set; } = [];
    public bool RestartDiscord { get; set; } = true;
    public bool BlockWatch { get; set; }
    public List<WidgetPlacement>? HomeLayout { get; set; }

    /// <summary>Bu bilgisayarın şu anki durumu.</summary>
    public static SettingsFile Capture()
    {
        var games = DetectGames();
        var tweaks = AllTweaks(games);
        foreach (var tweak in tweaks) tweak.Refresh();

        var adapters = DnsService.GetActiveAdapters();
        var dpi = DpiService.GetStatus();
        return new SettingsFile
        {
            App = AppName,
            Schema = SupportedSchema,
            Tweaks = tweaks.Where(t => t.IsApplied).Select(t => t.Id).ToList(),
            Dns = DnsService.DetectActiveProvider(adapters)?.Name,
            EncryptedDns = DnsService.IsEncrypted(adapters),
            CustomDns = AppSettings.Current.CustomDns,
            Dpi = dpi.Tool is { } tool && DpiService.FindPreset(tool, dpi.Arguments) is { } preset
                ? new DpiChoice(tool.Id, preset.Arguments, DpiService.GetOption(dpi))
                : null,
            Games = games.Where(g => g.Profiles.Any(p => p.IsActive))
                .ToDictionary(g => g.Game.Definition.Id, g => g.Profiles.First(p => p.IsActive).Profile.Id),
            RestartDiscord = AppSettings.Current.RestartDiscord,
            BlockWatch = AppSettings.Current.BlockWatch,
            HomeLayout = AppSettings.Current.HomeLayout,
        };
    }

    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));

    /// <summary>DucKING ayar dosyası değilse <see cref="InvalidDataException"/>.</summary>
    public static SettingsFile Read(string path)
    {
        SettingsFile? file = null;
        try
        {
            if (new FileInfo(path).Length <= MaxBytes) file = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(path), Json);
        }
        catch (JsonException ex)
        {
            Log.Error("Ayar dosyası çözülemedi", ex);
        }
        if (file is null || file.App != AppName)
            throw new InvalidDataException(Loc.T("Bu dosya bir DucKING ayar dosyası değil.", "This isn't a DucKING settings file.", "Это не файл настроек DucKING."));
        if (file.Schema != SupportedSchema)
            throw new InvalidDataException(Loc.T("Bu dosya daha yeni bir DucKING ile kaydedilmiş; önce programı güncelleyin.",
                "This file was saved by a newer DucKING; update the program first.", "Этот файл сохранён более новой версией DucKING; сначала обновите программу."));

        // Elle düzenlenmiş dosyada boş (null) bırakılmış listeler.
        file.Tweaks ??= [];
        file.CustomDns ??= [];
        file.CustomDns.RemoveAll(c => c is null);
        file.Games ??= [];
        file.HomeLayout?.RemoveAll(w => w is null);
        return file;
    }

    /// <summary>Uygulamadan önce kullanıcıya gösterilen özet; eklenecek DNS'in adresleri de yazılır.</summary>
    public string Describe()
    {
        var lines = new List<string>();
        if (Tweaks.Count > 0) lines.Add(Loc.T($"{Tweaks.Count} Windows ayarı", $"{Tweaks.Count} Windows {Loc.Plural(Tweaks.Count, "tweak", "tweaks")}", $"Настройки Windows: {Tweaks.Count}"));
        if (Dns is not null) lines.Add($"DNS: {Dns}" + (EncryptedDns ? Loc.T(" (şifreli)", " (encrypted)", " (с шифрованием)") : ""));
        lines.AddRange(CustomDns.Select(c => Loc.T("Eklenecek DNS", "DNS to add", "Добавляемый DNS") + $": {c.Name} ({c.Addresses})"));
        if (Dpi is not null) lines.Add($"DPI: {FindTool()?.Name ?? Dpi.Tool} · {FindPreset()?.Name ?? "?"}");
        if (Games.Count > 0) lines.Add(Loc.T($"{Games.Count} oyun profili", $"{Games.Count} game {Loc.Plural(Games.Count, "profile", "profiles")}", $"Игровые профили: {Games.Count}"));
        lines.Add(Loc.T("Ana sayfa düzeni ve DucKING tercihleri", "Home page layout and DucKING preferences", "Вид главной страницы и настройки DucKING"));
        return string.Join("\n", lines.Select(l => $"•  {l}"));
    }

    private DpiTool? FindTool() => DpiService.Tools.FirstOrDefault(t => t.Id == Dpi?.Tool);
    private DpiPreset? FindPreset() => FindTool()?.Presets.FirstOrDefault(p => p.Arguments == Dpi?.Arguments);

    /// <summary>Dosyadakileri uygular; dosyada olmayan ayarlara dokunmaz. Bir bölüm başarısız olsa da diğerleri yapılır.</summary>
    /// <returns>Yapılamayanlar.</returns>
    public async Task<IReadOnlyList<string>> ApplyAsync()
    {
        var failed = new List<string>();

        async Task Step(string name, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                // RebootRequiredException da buraya düşer; iletisi ne yapılacağını söyler.
                Log.Error($"Ayar dosyası: {name}", ex);
                failed.Add($"{name}: {ex.Message}");
            }
        }

        foreach (var custom in CustomDns.Where(c => DnsProvider.All.All(p => p.Name != c.Name?.Trim())))
            await Step(custom.Name ?? "DNS", () =>
            {
                DnsProvider.AddCustom(custom);
                return Task.CompletedTask;
            });

        var games = await Task.Run(DetectGames);
        foreach (var tweak in AllTweaks(games).Where(t => Tweaks.Contains(t.Id)))
        {
            await Task.Run(tweak.Refresh);
            if (tweak.IsApplied) continue;
            await tweak.ApplyAsync();
            if (!tweak.IsApplied) failed.Add(tweak.Title);
        }

        if (Dns is not null)
            await Step("DNS", () => Task.Run(() =>
            {
                var provider = DnsProvider.All.FirstOrDefault(p => p.Name == Dns) ?? throw new InvalidDataException(Loc.T($"{Dns} listede yok.", $"{Dns} isn't on the list.", $"{Dns} нет в списке."));
                var adapters = DnsService.GetActiveAdapters();
                if (DnsService.DetectActiveProvider(adapters) != provider || DnsService.IsEncrypted(adapters) != DnsService.WillEncrypt(provider, EncryptedDns))
                    DnsService.Apply(provider, EncryptedDns);
            }));

        if (Dpi is not null)
            await Step("DPI", () => Task.Run(() =>
            {
                if (FindTool() is not { } tool || FindPreset() is not { } preset)
                    throw new InvalidDataException(Loc.T("Dosyadaki DPI ayarı bu sürümde yok.", "The DPI preset in the file doesn't exist in this version.", "Пресета DPI из файла нет в этой версии."));
                var status = DpiService.GetStatus();
                if (status.Tool != tool || !status.Running || status.HelperRunning == false || DpiService.FindPreset(tool, status.Arguments) != preset
                    || DpiService.GetOption(status) != Dpi.Option)
                    DpiService.Install(tool, preset, Dpi.Option);
            }));

        foreach (var game in games)
        {
            if (!Games.TryGetValue(game.Game.Definition.Id, out var id) || game.Profiles.FirstOrDefault(p => p.Profile.Id == id) is not { IsActive: false } option) continue;
            await Step(game.Name, () => Task.Run(() => game.Apply(option.Profile)));
        }

        AppSettings.Current.RestartDiscord = RestartDiscord;
        AppSettings.Current.BlockWatch = BlockWatch;
        if (HomeLayout is not null) AppSettings.Current.SaveLayout(HomeLayout);
        return failed;
    }

    private static List<GameEntry> DetectGames()
    {
        var games = GameLibrary.Detect(GameProfiles.Current.Games).Select(g => new GameEntry(g)).ToList();
        foreach (var game in games) game.Refresh();
        return games;
    }

    private static List<Tweak> AllTweaks(IEnumerable<GameEntry> games) =>
        [.. TweakCatalog.All, .. games.SelectMany(g => new Tweak?[] { g.GpuTweak, g.FsoTweak }).OfType<Tweak>()];
}
