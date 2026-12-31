using System.Security.Cryptography;
using DucKING.Core;
using DucKING.Modules.Display;
using DucKING.Modules.Dns;
using DucKING.Modules.Dpi;
using DucKING.Modules.Ping;
using DucKING.Modules.Tweaks;
using Microsoft.Win32;

namespace DucKING.Tests;

public sealed class FeatureTests : TempDataDir
{
    private const string Key = @"Software\DucKING.Tests";

    public override void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        base.Dispose();
    }

    /// <summary>Betiği çalıştırmadan yalnızca söz dizimini denetler.</summary>
    private static void AssertParses(string script)
    {
        var path = Path.Combine(AppPaths.DataDir, "betik.ps1");
        File.WriteAllText(path, script);
        var result = ProcessRunner.PowerShell(
            $"$e=$null; [void][Management.Automation.Language.Parser]::ParseFile({ProcessRunner.PsQuote(path)}, [ref]$null, [ref]$e); if ($e) {{ $e | % Message; exit 1 }}");
        Assert.True(result.Success, result.Output);
    }

    [Fact]
    public void Loading_settings_does_not_drop_later_ones()
    {
        var path = Path.Combine(Dir, "settings.json");
        File.WriteAllText(path, """{ "RestartDiscord": false, "BlockWatch": true, "HomeLayout": [ { "Id": "dns", "Size": 2 } ], "HiddenNotices": [ "a" ] }""");

        var settings = AppSettings.Load();
        Assert.False(settings.RestartDiscord);
        Assert.Single(AppSettings.Load().HomeLayout!);
        Assert.Contains("HomeLayout\": [", File.ReadAllText(path));
    }

    [Fact]
    public async Task Tweak_changed_by_windows_is_reported_until_applied_again()
    {
        var tweak = new RegistryTweak(RegValue.Hkcu(Key, "Deger", 1)) { Id = "test", Title = "test", Description = "test" };
        await tweak.ApplyAsync();
        Assert.Empty(TweakCatalog.Lost([tweak]));

        Reg.Write(RegistryHive.CurrentUser, Key, "Deger", 0, RegistryValueKind.DWord);
        tweak.Refresh();
        Assert.Equal([tweak], TweakCatalog.Lost([tweak]));

        await tweak.ApplyAsync();
        Assert.Empty(TweakCatalog.Lost([tweak]));
    }

    [Fact]
    public void Displays_never_report_a_maximum_below_the_current_rate() =>
        Assert.All(DisplayService.GetDisplays(), d => Assert.True(d.Width > 0 && d.CurrentHz > 0 && d.MaxHz >= d.CurrentHz, d.ToString()));

    [Theory]
    [InlineData("", "1.2.3.4", "")]
    [InlineData("x", "", "")]
    [InlineData("x", "1.1", "")]
    [InlineData("x", "0.0.0.0", "")]
    [InlineData("x", "224.0.0.1", "")]
    [InlineData("x", "1.2.3.4'; calc; '", "")]
    [InlineData("x", "2606:4700::1", "")]
    [InlineData("x", "1.2.3.4 1.2.3.5 1.2.3.6", "")]
    [InlineData("x", "1.2.3.4 fe80::1%5", "")]
    [InlineData("x", "1.2.3.4", "http://dns.example/dns-query")]
    [InlineData("x", "1.2.3.4", "dns.example")]
    public void Bad_custom_dns_is_rejected(string name, string addresses, string doh) =>
        Assert.Throws<FormatException>(() => DnsProvider.CreateCustom(new CustomDns(name, addresses, doh)));

    [Theory]
    [InlineData("192.168.1.5", "")]
    [InlineData("45.90.28.0, 45.90.30.0, 2a07:a8c0::", "https://dns.nextdns.io/a'b\u2019;calc")]
    public void Custom_dns_builds_a_safe_script(string addresses, string doh)
    {
        var provider = DnsProvider.CreateCustom(new CustomDns(" Benim ", addresses, doh));
        Assert.Equal("Benim", provider.Name);
        Assert.DoesNotContain('\u2019', provider.DohTemplate); // PowerShell eğik tırnağı da tırnak sayar.

        var script = DnsService.BuildApplyScript(provider, [new NetAdapter("Ethernet", "{a}", 7, []), new NetAdapter("Wi-Fi", "{b}", 8, [], IsConnected: false)], doh: doh.Length > 0);
        Assert.Equal(provider.Ipv6.Length == 0, script.Contains("-ResetServerAddresses"));
        AssertParses(script);
    }

    [Fact]
    public void Custom_dns_is_listed_once_and_survives_a_restart()
    {
        var count = DnsProvider.All.Count;
        DnsProvider.AddCustom(new CustomDns("Evdeki", "192.168.1.5", ""));
        try
        {
            Assert.Throws<FormatException>(() => DnsProvider.AddCustom(new CustomDns("evdeki", "192.168.1.6", "")));
            Assert.Throws<FormatException>(() => DnsProvider.AddCustom(new CustomDns("Bulut", "1.1.1.1", "")));
            Assert.Equal(count + 1, DnsProvider.All.Count);
            Assert.Equal("192.168.1.5", Assert.Single(AppSettings.Load().CustomDns).Addresses);
        }
        finally
        {
            DnsProvider.RemoveCustom(DnsProvider.All.Single(p => p.Name == "Evdeki"));
        }
        Assert.Equal(count, DnsProvider.All.Count);
        Assert.Empty(AppSettings.Load().CustomDns);
    }

    [Fact]
    public void Search_covers_every_tool_with_the_users_choice_first()
    {
        var list = PresetFinder.Candidates(DpiService.Zapret, firstOption: false, DpiRegion.Turkey);
        Assert.Equal(DpiService.Tools.Sum(t => t.Presets.Count), list.Count);
        Assert.Equal(DpiService.Zapret, list[0].Tool);
        Assert.All(list, c => Assert.Equal(c.Tool != DpiService.Zapret, c.Option));

        var foreign = list.Where(c => c.Preset.Region == DpiRegion.Russia).ToList();
        Assert.NotEmpty(foreign);
        Assert.Equal(foreign, list.TakeLast(foreign.Count));
    }

    [Fact]
    public void Watcher_reports_a_block_once_until_discord_opens_again()
    {
        BlockWatch.Next(true);
        Assert.Equal([false, false, true, false, false, false, true],
            new bool?[] { false, null, false, false, true, false, false }.Select(BlockWatch.Next));
        BlockWatch.Next(true);
    }

    [Fact]
    public void Startup_task_script_parses() => AssertParses(AutoStart.BuildScript(@"C:\Program Files\O'Brien\DucKING.exe", "DucKING", "Highest"));

    private static string Release(string url, string digest) => $$"""
        { "tag_name": "v9.1.0", "html_url": "https://github.com/uy4r/DucKING/releases/tag/v9.1.0",
          "assets": [ { "name": "not-the-setup.zip" }, { "name": "DucKING-Setup-9.1.0.exe", "size": 5, "digest": "{{digest}}", "browser_download_url": "{{url}}" } ] }
        """;

    [Fact]
    public void Update_is_offered_only_with_a_digest_from_the_projects_own_release()
    {
        const string url = "https://github.com/uy4r/DucKING/releases/download/v9.1.0/DucKING-Setup-9.1.0.exe";
        var digest = "sha256:" + new string('a', 64);
        Assert.Equal(new UpdateSetup(url, 5, new string('a', 64)), UpdateChecker.Parse(Release(url, digest), "uy4r/DucKING").Setup);
        Assert.Null(UpdateChecker.Parse(Release(url, ""), "uy4r/DucKING").Setup);
        Assert.Null(UpdateChecker.Parse(Release("https://github.com/baska/DucKING/releases/download/v9.1.0/DucKING-Setup-9.1.0.exe", digest), "uy4r/DucKING").Setup);
        Assert.Null(UpdateChecker.Parse("""{ "tag_name": "v9.1.0" }""", "uy4r/DucKING").Setup);
    }

    [Fact]
    public async Task Update_that_differs_from_its_digest_is_deleted()
    {
        byte[] data = [1, 2, 3, 4, 5];
        var path = Path.Combine(Dir, "kur.exe");
        var good = new UpdateSetup("", data.Length, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant());

        await Updater.SaveVerifiedAsync(new MemoryStream(data), good, path, new Progress<int>());
        Assert.Equal(data, File.ReadAllBytes(path));

        foreach (var bad in new byte[][] { [1, 2, 3, 4, 6], [1, 2, 3, 4], [1, 2, 3, 4, 5, 6] })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Updater.SaveVerifiedAsync(new MemoryStream(bad), good, path, new Progress<int>()));
            Assert.False(File.Exists(path));
        }
    }

    [Fact]
    public void Settings_file_round_trips()
    {
        var path = Path.Combine(Dir, "ayar.json");
        var file = SettingsFile.Capture();
        file.Write(path);
        var read = SettingsFile.Read(path);
        Assert.Equal(file.Tweaks, read.Tweaks);
        Assert.Equal((file.Dns, file.EncryptedDns, file.Dpi), (read.Dns, read.EncryptedDns, read.Dpi));
        Assert.Equal(file.Games, read.Games);
    }

    [Theory]
    [InlineData("çöp")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "App": "DucKING", "Schema": 2 }""")]
    public void Foreign_file_is_not_a_settings_file(string text)
    {
        var path = Path.Combine(Dir, "ayar.json");
        File.WriteAllText(path, text);
        Assert.Throws<InvalidDataException>(() => SettingsFile.Read(path));
    }

    [Fact]
    public async Task Settings_file_cannot_bring_its_own_command_or_dns()
    {
        var path = Path.Combine(Dir, "ayar.json");
        File.WriteAllText(path, """
            { "App": "DucKING", "Schema": 1, "Tweaks": null, "Games": null, "Dns": "Yok böyle DNS",
              "CustomDns": [ null, { "Name": "Kötü", "Addresses": "1.2.3.4'; calc" }, { "Addresses": null } ],
              "Dpi": { "Tool": "zapret", "Arguments": "--wf-tcp=443 & calc", "Option": true } }
            """);
        var count = DnsProvider.All.Count;
        var file = SettingsFile.Read(path);
        Assert.Contains("1.2.3.4'; calc", file.Describe());

        var failed = await file.ApplyAsync();
        Assert.Equal(4, failed.Count); // iki DNS, seçili DNS, DPI
        Assert.Equal(count, DnsProvider.All.Count);
    }

    [Fact]
    public void Ping_statistics_and_relay_list()
    {
        Assert.Equal(new PingStats(Average: 44, Jitter: 3, LossPercent: 25), PingStats.From([42, null, 46, 44]));
        Assert.Null(PingStats.From([null, null]).Average);

        var servers = GameServers.ParseValve("""
            { "pops": { "fra": { "desc": "Frankfurt (Germany)", "relays": [ { "ipv4": "155.133.226.68" } ] },
                        "yok": { "desc": "Boş", "relays": [] }, "ad": { "desc": "Ad", "relays": [ { "ipv4": "evil.example" } ] }, "x": 3 } }
            """);
        Assert.Equal("155.133.226.68", Assert.Single(servers).Host);
        Assert.Empty(GameServers.ParseValve("[]"));
    }
}
