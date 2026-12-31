using System.IO;
using System.Text.Json;

namespace DucKING.Core;

public enum WidgetSize
{
    Small,  // 1×1
    Wide,   // 2×1
    Large,  // 2×2
}

public sealed class WidgetPlacement
{
    public string Id { get; set; } = "";
    public WidgetSize Size { get; set; }
}

/// <summary>Kullanıcının eklediği DNS, yazdığı gibi; denetimi DnsProvider.CreateCustom yapar.</summary>
/// <param name="Addresses">Virgül ya da boşlukla ayrılmış IPv4 (en az bir) ve IPv6 adresleri.</param>
/// <param name="DohTemplate">Şifreli DNS adresi (https); boş olabilir.</param>
public sealed record CustomDns(string Name, string Addresses, string DohTemplate);

/// <summary>Kullanıcı tercihleri; %ProgramData%\DucKING\settings.json içinde saklanır.</summary>
public sealed class AppSettings : ObservableObject
{
    private static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    // Dosya okunurken çalışan özellik atamaları yarım okunmuş ayarları dosyanın üzerine yazmasın.
    private static bool _loading;

    private bool _restartDiscord = true;
    private bool _blockWatch;

    public static AppSettings Current { get; } = Load();

    /// <summary>DNS/DPI işlemlerinde açık Discord'u kapatıp işlem bitince yeniden başlat.</summary>
    public bool RestartDiscord
    {
        get => _restartDiscord;
        set
        {
            if (Set(ref _restartDiscord, value)) Save();
        }
    }

    /// <summary>Engel nöbetçisi: DucKING saatin yanında kalır, Discord açılmaz olursa haber verir (TrayMode, BlockWatch).</summary>
    public bool BlockWatch
    {
        get => _blockWatch;
        set
        {
            if (Set(ref _blockWatch, value)) Save();
        }
    }

    public List<CustomDns> CustomDns { get; set; } = [];

    /// <summary>Kullanıcının ana sayfada gizlediği uyarıların anahtarları.</summary>
    public HashSet<string> HiddenNotices { get; set; } = [];

    /// <summary>Ana sayfa widget düzeni (sıra + boyut). Null ise varsayılan düzen kullanılır.</summary>
    public List<WidgetPlacement>? HomeLayout { get; set; }

    public void SaveLayout(List<WidgetPlacement>? layout)
    {
        HomeLayout = layout;
        Save();
    }

    internal static AppSettings Load()
    {
        _loading = true;
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Error("Ayarlar okunamadı, varsayılanlar kullanılıyor", ex);
        }
        finally
        {
            _loading = false;
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (_loading) return;
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Error("Ayarlar kaydedilemedi", ex);
        }
    }
}
