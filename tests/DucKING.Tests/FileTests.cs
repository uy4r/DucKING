using System.Security.AccessControl;
using System.Security.Principal;
using DucKING.Core;
using DucKING.Modules.Dpi;
using DucKING.Modules.Games;

namespace DucKING.Tests;

public sealed class FileTests : TempDataDir
{
    private string Folder(params string[] parts) => Directory.CreateDirectory(Path.Combine([Dir, .. parts])).FullName;

    [Fact]
    public void Protect_removes_permissions_given_to_subfolders()
    {
        var root = Folder("veri");
        var tool = Folder("veri", "tools", "goodbyedpi");
        ProcessRunner.Run("icacls.exe", $"\"{tool}\" /grant *S-1-1-0:(OI)(CI)F /Q"); // Herkes: tam denetim
        try
        {
            // Yönetici olmadan sahiplik değiştirilemez; izinler yine de daralır.
            FolderSecurity.Protect(root, allowUsersRead: true);

            var rules = new DirectoryInfo(tool).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));
            Assert.All(rules.Cast<FileSystemAccessRule>(), r => Assert.True(r.IsInherited));
            Assert.DoesNotContain(rules.Cast<FileSystemAccessRule>(), r => r.IdentityReference.Value == "S-1-1-0");
        }
        finally
        {
            ProcessRunner.Run("icacls.exe", $"\"{root}\" /reset /T /C /Q");
        }
    }

    [Fact]
    public void Links_are_removed_but_their_targets_stay()
    {
        var outside = Folder("disari");
        File.WriteAllText(Path.Combine(outside, "dosya.txt"), "x");
        var link = Path.Combine(Folder("veri", "tools"), "link");
        Assert.True(ProcessRunner.Run("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"").Success);

        FolderSecurity.RemoveLinks(new DirectoryInfo(Path.Combine(Dir, "veri")));

        Assert.False(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(outside, "dosya.txt")));
    }

    [Fact]
    public void Foreign_programs_are_removed_and_user_lists_stay()
    {
        var source = Folder("paket");
        var installed = Folder("kurulu");
        File.WriteAllText(Path.Combine(source, "winws.exe"), "");
        foreach (var name in new[] { "winws.exe", "version.dll", "exclude.txt" }) File.WriteAllText(Path.Combine(installed, name), "");

        FolderSecurity.RemoveForeignFiles(installed, source);

        Assert.Equal(["exclude.txt", "winws.exe"], Directory.GetFiles(installed).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Log_file_does_not_grow_forever()
    {
        File.WriteAllBytes(AppPaths.LogFile, new byte[6 * 1024 * 1024]);
        Log.Info("deneme");

        Assert.True(new FileInfo(AppPaths.LogFile).Length < 1024);
        Assert.True(File.Exists(AppPaths.LogFile + ".old"));
    }

    /// <summary>Bloodlines 2'nin dosyasında sg.* ayarları iki bölümde geçer; oyun motoru sonuncuyu kullanır.</summary>
    [Fact]
    public void Repeated_setting_shows_the_last_value_and_changes_everywhere()
    {
        var file = Path.Combine(Dir, "GameUserSettings.ini");
        File.WriteAllLines(file, ["[/Script/Engine.GameUserSettings]", "sg.ShadowQuality=0", "[ScalabilityGroups]", "sg.ShadowQuality=3", "sg.ResolutionQuality=71"]);

        Assert.Equal("3", GameConfigWriter.Read("unreal-ini", file)["sg.ShadowQuality"]);
        GameConfigWriter.Apply("unreal-ini", file, new Dictionary<string, string> { ["sg.ShadowQuality"] = "1" });
        Assert.Equal(["[/Script/Engine.GameUserSettings]", "sg.ShadowQuality=1", "[ScalabilityGroups]", "sg.ShadowQuality=1", "sg.ResolutionQuality=71"], File.ReadAllLines(file));
    }

    /// <summary>Etiketi unutulan ayar, tabloda "sg.HairQuality" gibi ham adıyla görünür.</summary>
    [Fact]
    public void Every_profile_setting_has_a_readable_name()
    {
        foreach (var game in GameProfiles.Current.Games)
            foreach (var key in game.Profiles.SelectMany(p => p.Values.Keys))
                Assert.NotEqual(key, GameProfiles.DescribeSetting(game, key).Name);
    }

    /// <summary>Bu dosyalar main'e gönderilince kullanıcılara ulaşır; geçersizse program listeyi sessizce boş gösterir.</summary>
    [Fact]
    public void Bundled_profile_files_are_valid()
    {
        Assert.Null(GameProfiles.Validate(GameProfiles.Current));
        Assert.NotEmpty(GameProfiles.Current.Games);
        Assert.Null(DpiPresets.Validate(DpiPresets.Current));
        Assert.All(DpiService.Tools, t => Assert.NotEmpty(t.Presets));
    }
}
