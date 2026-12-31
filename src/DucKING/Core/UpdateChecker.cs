using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DucKING.Core;

/// <param name="Version">Sürüm etiketinden okunan sürüm (ör. v0.5.0 → 0.5.0).</param>
/// <param name="PageUrl">GitHub'daki sürüm sayfası; yalnızca bu deponun github.com adresi kabul edilir.</param>
/// <param name="Setup">Programın kendi indirebileceği kurulum dosyası; sürümde yoksa ya da özeti yazmıyorsa null.</param>
public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, UpdateSetup? Setup);

/// <param name="Sha256">GitHub'ın dosya için yayımladığı özet (küçük harfli onaltılık).</param>
public sealed record UpdateSetup(string Url, long Size, string Sha256);

/// <summary>
/// Yeni sürüm denetimi: yalnızca bildirir; indirip kurmak kullanıcının düğmeye basmasıyla olur (<see cref="Updater"/>). GitHub'ın herkese açık
/// "son sürüm" adresine tek bir GET isteği atılır; istekte DucKING'in sürümü dışında hiçbir bilgi gönderilmez.
/// <see cref="Repository"/> boşken özellik tamamen kapalıdır ve ağa hiç çıkılmaz.
/// </summary>
public static partial class UpdateChecker
{
    /// <summary>
    /// Depo GitHub'a yüklendiğinde buraya "KULLANICI/DucKING" biçiminde depo adı yazılır.
    /// Boşken güncelleme denetimi kapalıdır (Hakkında'daki düğme de gizlenir).
    /// </summary>
    public const string Repository = "uy4r/DucKING";

    public static bool IsEnabled => !string.IsNullOrWhiteSpace(Repository);

    /// <summary>Çalışan DucKING'in sürümü (ör. 0.4.0.0; gösterirken ToString(3)).</summary>
    public static Version CurrentVersion { get; } = Normalize(typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Bu oturumda bulunan daha yeni sürüm; yoksa null.</summary>
    public static UpdateInfo? Available { get; private set; }

    private const int MaxResponseBytes = 1024 * 1024;

    /// <summary>Açılışta arka planda bir kez çağrılır. Hatalar yalnızca günlüğe yazılır, kullanıcıya gösterilmez.</summary>
    public static async Task CheckAtStartupAsync()
    {
        if (!IsEnabled) return;
        try
        {
            // Pencere açılırken yapılan diğer işlerle yarışmasın.
            await Task.Delay(TimeSpan.FromSeconds(3));
            await CheckAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Güncelleme denetlenemedi", ex);
        }
    }

    /// <summary>
    /// Son sürümü sorar; daha yeniyse <see cref="Available"/>'a yazar ve kullanıcıya bildirir.
    /// Döner: daha yeni sürüm ya da null (güncel, henüz sürüm yayınlanmamış ya da özellik kapalı). Ağ hatasında hata fırlatır.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        if (!IsEnabled) return null;
        var latest = await FetchLatestAsync(Repository);
        if (latest is null || latest.Version <= CurrentVersion)
        {
            Log.Info($"Güncelleme denetlendi: v{CurrentVersion.ToString(3)} güncel" + (latest is null ? " (yayınlanmış sürüm yok)." : $" (son sürüm {latest.Tag})."));
            return null;
        }

        Available = latest;
        Log.Notify(Loc.T($"Yeni sürüm çıktı: DucKING {latest.Tag}. Hakkında bölümünden güncelleyebilirsiniz.",
            $"A new version is out: DucKING {latest.Tag}. You can update from About.",
            $"Вышла новая версия: DucKING {latest.Tag}. Обновить можно в разделе «О программе»."));
        return latest;
    }

    /// <summary>GitHub'daki son (taslak ve ön sürüm olmayan) sürüm. Depoda hiç sürüm yoksa null.</summary>
    internal static async Task<UpdateInfo?> FetchLatestAsync(string repository)
    {
        if (!RepositoryPattern().IsMatch(repository)) throw new ArgumentException($"Geçersiz depo adı: {repository}");

        // İzleme başlığı (traceparent) eklenmesin, çerez tutulmasın: istekte yalnızca aşağıdaki iki başlık olur.
        var handler = new SocketsHttpHandler { ActivityHeadersPropagator = null, UseCookies = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = MaxResponseBytes };
        // GitHub API'si User-Agent'sız istekleri reddeder; yalnızca program adı ve sürümü gönderilir.
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DucKING", CurrentVersion.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await http.GetAsync($"https://api.github.com/repos/{repository}/releases/latest");
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(), repository);
    }

    /// <summary>GitHub yanıtından sürümü ve sayfa adresini okur.</summary>
    internal static UpdateInfo Parse(string json, string repository)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
        var version = ParseTag(tag) ?? throw new InvalidDataException($"Sürüm etiketi okunamadı: \"{tag}\"");

        // Sayfa adresi yalnızca bu deponun github.com sayfasıysa kullanılır; değilse sürümler sayfası açılır.
        var expected = $"https://github.com/{repository}/";
        var url = root.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        if (url is null || !url.StartsWith(expected, StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(url, UriKind.Absolute, out _))
            url = $"{expected}releases/latest";
        return new UpdateInfo(version, tag.Trim(), url, FindSetup(root, repository));
    }

    private static UpdateSetup? FindSetup(JsonElement release, string repository)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var asset in assets.EnumerateArray())
        {
            string Text(string name) => asset.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var url = Text("browser_download_url");
            var digest = DigestPattern().Match(Text("digest"));
            if (SetupPattern().IsMatch(Text("name")) && digest.Success
                && url.StartsWith($"https://github.com/{repository}/releases/download/", StringComparison.OrdinalIgnoreCase)
                && asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes is > 0 and < Updater.MaxBytes)
                return new UpdateSetup(url, bytes, digest.Groups[1].Value);
        }
        return null;
    }

    /// <summary>"v0.4.0", "0.4", "v1.2.3-beta" gibi etiketlerden sürümü okur; sayılardan sonraki ek (-beta, rc1) yok sayılır.</summary>
    internal static Version? ParseTag(string? tag)
    {
        var match = TagPattern().Match(tag?.Trim() ?? "");
        return match.Success && Version.TryParse(match.Groups[1].Value, out var version) ? Normalize(version) : null;
    }

    /// <summary>0.4, 0.4.0 ve 0.4.0.0 aynı sayılsın diye eksik parçalar sıfırla doldurulur.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RepositoryPattern();

    [GeneratedRegex(@"^DucKING-Setup-[\d.]+\.exe$")]
    private static partial Regex SetupPattern();

    [GeneratedRegex("^sha256:([0-9a-f]{64})$")]
    private static partial Regex DigestPattern();

    [GeneratedRegex(@"^[vV]?(\d{1,9}(?:\.\d{1,9}){1,3})(?![\d.]*\d)")]
    private static partial Regex TagPattern();
}
