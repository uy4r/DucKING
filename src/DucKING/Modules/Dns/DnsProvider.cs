using System.Net;
using System.Net.Sockets;
using DucKING.Core;

namespace DucKING.Modules.Dns;

public sealed class DnsProvider : ObservableObject
{
    private double? _latencyMs;
    private bool _isTesting;
    private bool _isActive;
    private bool _isFastest;
    private bool _testFailed;

    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string[] Ipv4 { get; init; }
    public required string[] Ipv6 { get; init; }

    /// <summary>Şifreli DNS adresi; kullanıcının eklediği DNS'te boş olabilir.</summary>
    public required string DohTemplate { get; init; }
    public bool IsCustom { get; init; }

    public string AddressText => string.Join("  ·  ", Ipv4);

    public double? LatencyMs
    {
        get => _latencyMs;
        set
        {
            if (Set(ref _latencyMs, value)) OnPropertyChanged(nameof(LatencyText));
        }
    }

    public bool TestFailed
    {
        get => _testFailed;
        set
        {
            if (Set(ref _testFailed, value)) OnPropertyChanged(nameof(LatencyText));
        }
    }

    public string LatencyText => IsTesting ? UiText.Get("home.measuring")
        : TestFailed ? Loc.T("yanıt yok", "no response", "нет ответа")
        : LatencyMs is { } ms ? $"{ms:0} {Loc.Ms}" : "—";

    public bool IsTesting
    {
        get => _isTesting;
        set
        {
            if (Set(ref _isTesting, value)) OnPropertyChanged(nameof(LatencyText));
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (Set(ref _isActive, value)) OnPropertyChanged(nameof(CanRemove));
        }
    }

    /// <summary>Kullanımdaki DNS silinirse sayfa onu artık tanıyamaz; önce başka bir DNS'e geçilmeli.</summary>
    public bool CanRemove => IsCustom && !IsActive;

    public bool IsFastest
    {
        get => _isFastest;
        set => Set(ref _isFastest, value);
    }

    private static readonly DnsProvider[] BuiltIn =
    [
        new()
        {
            Name = "Cloudflare",
            Description = Loc.T("Dünyanın en büyük DNS ağlarından biri. Kayıt tutmama politikası.",
                "One of the world's largest DNS networks. No-logging policy.",
                "Одна из крупнейших DNS-сетей в мире. Не ведёт журналы запросов."),
            Ipv4 = ["1.1.1.1", "1.0.0.1"],
            Ipv6 = ["2606:4700:4700::1111", "2606:4700:4700::1001"],
            DohTemplate = "https://cloudflare-dns.com/dns-query",
        },
        new()
        {
            Name = "Google",
            Description = Loc.T("Çok kararlı, her yerde hızlı. Oyun sunucularına yakın CDN yönlendirmesi.",
                "Very stable and fast everywhere. CDN routing close to game servers.",
                "Очень стабильный и быстрый везде. CDN-маршрутизация ближе к игровым серверам."),
            Ipv4 = ["8.8.8.8", "8.8.4.4"],
            Ipv6 = ["2001:4860:4860::8888", "2001:4860:4860::8844"],
            DohTemplate = "https://dns.google/dns-query",
        },
        new()
        {
            Name = "Quad9",
            Description = Loc.T("Zararlı siteleri engeller, gizlilik odaklı.", "Blocks malicious sites; privacy-focused.",
                "Блокирует вредоносные сайты, ориентирован на конфиденциальность."),
            Ipv4 = ["9.9.9.9", "149.112.112.112"],
            Ipv6 = ["2620:fe::fe", "2620:fe::9"],
            DohTemplate = "https://dns.quad9.net/dns-query",
        },
        new()
        {
            Name = "AdGuard",
            Description = Loc.T("Reklam ve izleyicileri DNS seviyesinde engeller.", "Blocks ads and trackers at the DNS level.",
                "Блокирует рекламу и трекеры на уровне DNS."),
            Ipv4 = ["94.140.14.14", "94.140.15.15"],
            Ipv6 = ["2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"],
            DohTemplate = "https://dns.adguard-dns.com/dns-query",
        },
        new()
        {
            Name = "OpenDNS",
            Description = Loc.T("Cisco altyapısı, uzun süredir kullanılan kararlı DNS.", "Cisco infrastructure; a stable, long-established DNS.",
                "Инфраструктура Cisco, стабильный DNS с долгой историей."),
            Ipv4 = ["208.67.222.222", "208.67.220.220"],
            Ipv6 = ["2620:119:35::35", "2620:119:53::53"],
            DohTemplate = "https://doh.opendns.com/dns-query",
        },
        new()
        {
            Name = "Control D",
            Description = Loc.T("Filtresiz, hızlı ve ücretsiz anycast DNS.", "Unfiltered, fast and free anycast DNS.",
                "Быстрый бесплатный anycast DNS без фильтрации."),
            Ipv4 = ["76.76.2.0", "76.76.10.0"],
            Ipv6 = ["2606:1a40::", "2606:1a40:1::"],
            DohTemplate = "https://freedns.controld.com/p0",
        },
    ];

    /// <summary>Hazır sağlayıcılar ve kullanıcının ekledikleri.</summary>
    public static IReadOnlyList<DnsProvider> All { get; private set; } = [.. BuiltIn, .. LoadCustom()];

    private static IEnumerable<DnsProvider> LoadCustom()
    {
        foreach (var entry in AppSettings.Current.CustomDns)
        {
            DnsProvider provider;
            try
            {
                provider = CreateCustom(entry);
            }
            catch (FormatException ex)
            {
                Log.Error($"Eklenen DNS okunamadı: {entry.Name}", ex);
                continue;
            }
            yield return provider;
        }
    }

    /// <summary>
    /// Kullanıcının yazdığı DNS'i denetler; geçersizse nedenini söyleyen <see cref="FormatException"/> fırlatır.
    /// Adresler yönetici yetkisiyle çalışan PowerShell'e ve kayıt defteri yollarına girdiğinden yalnızca ayrıştırılmış hâlleri kullanılır.
    /// </summary>
    public static DnsProvider CreateCustom(CustomDns entry)
    {
        var name = entry.Name?.Trim() ?? "";
        if (name.Length is 0 or > 30)
            throw new FormatException(Loc.T("DNS için en çok 30 harflik bir ad yazın.", "Enter a name of up to 30 characters.", "Введите название (до 30 символов)."));

        var addresses = new List<IPAddress>();
        foreach (var text in (entry.Addresses ?? "").Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            // IPAddress "1.1" gibi eksik yazımları da kabul eder (1.0.0.1); yazılan ile okunan aynı olmalı.
            if (!IPAddress.TryParse(text, out var ip) || !IsUsable(ip) || (ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() != text))
                throw new FormatException(Loc.T($"Geçersiz DNS adresi: {text}", $"Invalid DNS address: {text}", $"Неверный адрес DNS: {text}"));
            addresses.Add(ip);
        }

        string[] Family(AddressFamily family) => addresses.Where(a => a.AddressFamily == family).Select(a => a.ToString()).Distinct().ToArray();
        var ipv4 = Family(AddressFamily.InterNetwork);
        var ipv6 = Family(AddressFamily.InterNetworkV6);
        if (ipv4.Length is 0 or > 2 || ipv6.Length > 2)
            throw new FormatException(Loc.T("Bir ya da iki IPv4 adresi yazın (isterseniz en çok iki IPv6).", "Enter one or two IPv4 addresses (and up to two IPv6 ones if you like).",
                "Введите один или два адреса IPv4 (и, если нужно, до двух IPv6)."));

        var doh = entry.DohTemplate?.Trim() ?? "";
        if (doh.Length > 0)
        {
            if (doh.Length > 300 || !Uri.TryCreate(doh, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
                throw new FormatException(Loc.T("Şifreli DNS adresi https:// ile başlamalı.", "The encrypted DNS address must start with https://.",
                    "Адрес зашифрованного DNS должен начинаться с https://."));
            doh = uri.AbsoluteUri;
        }

        return new DnsProvider
        {
            Name = name,
            Description = doh.Length > 0 ? Loc.T("Sizin eklediğiniz DNS.", "Added by you.", "Добавлен вами.")
                : Loc.T("Sizin eklediğiniz DNS. Şifreli adresi yok.", "Added by you. No encrypted address.", "Добавлен вами. Без зашифрованного адреса."),
            Ipv4 = ipv4,
            Ipv6 = ipv6,
            DohTemplate = doh,
            IsCustom = true,
        };
    }

    private static bool IsUsable(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetwork
        ? ip.GetAddressBytes()[0] is > 0 and < 224
        : !ip.Equals(IPAddress.IPv6Any) && !ip.IsIPv6Multicast && !ip.IsIPv4MappedToIPv6 && ip.ScopeId == 0;

    /// <summary>Denetleyip listeye ve ayarlara ekler. Aynı ad ya da adres varsa <see cref="FormatException"/>.</summary>
    public static void AddCustom(CustomDns entry)
    {
        var provider = CreateCustom(entry);
        if (All.FirstOrDefault(p => p.Name.Equals(provider.Name, StringComparison.OrdinalIgnoreCase) || p.Ipv4.Intersect(provider.Ipv4).Any()) is { } same)
            throw new FormatException(Loc.T($"Bu ad ya da adres zaten listede: {same.Name}", $"This name or address is already on the list: {same.Name}",
                $"Это название или адрес уже есть в списке: {same.Name}"));

        AppSettings.Current.CustomDns.Add(entry);
        AppSettings.Current.Save();
        All = [.. All, provider];
    }

    public static void RemoveCustom(DnsProvider provider)
    {
        AppSettings.Current.CustomDns.RemoveAll(c => c.Name?.Trim() == provider.Name);
        AppSettings.Current.Save();
        All = All.Where(p => p != provider).ToList();
    }
}
