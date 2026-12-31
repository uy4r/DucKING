using DucKING.Core;
using DucKING.Modules.Games;
using DucKING.Modules.Tweaks;
using Microsoft.Win32;

namespace DucKING.Tests;

public sealed class RevertTests : TempDataDir
{
    private const string Key = @"Software\DucKING.Tests";
    private const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string FakeExe = @"C:\DucKING.Tests\oyun|deneme.exe";

    private static RegistryTweak Tweak(params RegValue[] values) => new(values) { Id = "test", Title = "test", Description = "test" };
    private static object? Read(string name) => Reg.Read(RegistryHive.CurrentUser, Key, name);
    private static void Write(string name, object value, RegistryValueKind kind = RegistryValueKind.DWord) =>
        Reg.Write(RegistryHive.CurrentUser, Key, name, value, kind);

    public override void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        Reg.Delete(RegistryHive.CurrentUser, GpuKey, FakeExe);
        base.Dispose();
    }

    [Fact]
    public async Task Apply_then_revert_restores_every_original()
    {
        Write("Dword", unchecked((int)0xFFFFFFFF));
        Write("Metin", "asıl", RegistryValueKind.String);
        var tweak = Tweak(RegValue.Hkcu(Key, "Dword", 1), RegValue.Hkcu(Key, "Metin", "yeni", kind: RegistryValueKind.String), RegValue.Hkcu(Key, "Yok", 1));

        await tweak.ApplyAsync();
        Assert.True(tweak.IsApplied);
        ReloadBackup();

        Assert.Equal(1, await TweakCatalog.RevertAllAsync([tweak]));
        Assert.Equal(-1, Read("Dword"));
        Assert.Equal("asıl", Read("Metin"));
        Assert.Null(Read("Yok"));
        Assert.Empty(BackupStore.Keys);
    }

    [Fact]
    public async Task Revert_all_leaves_settings_the_user_made()
    {
        Write("Ivme", "0", RegistryValueKind.String);
        var tweak = Tweak(RegValue.Hkcu(Key, "Ivme", "0", "1", RegistryValueKind.String));
        tweak.Refresh();
        Assert.True(tweak.IsApplied);

        Assert.Equal(0, await TweakCatalog.RevertAllAsync([tweak]));
        Assert.Equal("0", Read("Ivme"));

        // Anahtar tek başına kapatılırsa kullanıcı bunu istemiştir: Windows varsayılanı yazılır.
        await tweak.RevertAsync();
        Assert.Equal("1", Read("Ivme"));
    }

    [Fact]
    public async Task Revert_all_includes_settings_windows_partly_changed()
    {
        Write("A", 7);
        Write("B", 7);
        var tweak = Tweak(RegValue.Hkcu(Key, "A", 0), RegValue.Hkcu(Key, "B", 0));
        await tweak.ApplyAsync();
        Write("B", 5);
        tweak.Refresh();
        Assert.False(tweak.IsApplied);

        Assert.Equal(1, await TweakCatalog.RevertAllAsync([tweak]));
        Assert.Equal(7, Read("A"));
        Assert.Equal(7, Read("B"));
    }

    [Fact]
    public async Task Revert_leaves_values_without_a_backup()
    {
        Write("A", 7);
        await Tweak(RegValue.Hkcu(Key, "A", 0)).ApplyAsync();
        Write("Sonradan", 1); // Ayara yeni sürümde eklenen, DucKING'in henüz yazmadığı değer.

        await TweakCatalog.RevertAllAsync([Tweak(RegValue.Hkcu(Key, "A", 0), RegValue.Hkcu(Key, "Sonradan", 1, 0))]);
        Assert.Equal(7, Read("A"));
        Assert.Equal(1, Read("Sonradan"));
    }

    [Fact]
    public async Task Uninstall_restores_game_settings_without_the_game_list()
    {
        var config = Path.Combine(Dir, "GameUserSettings.ini");
        File.WriteAllText(config, "[Grafik]\r\nGolge=3\r\n");
        File.SetAttributes(config, FileAttributes.ReadOnly);
        Reg.Write(RegistryHive.CurrentUser, GpuKey, FakeExe, "GpuPreference=1;", RegistryValueKind.String);

        var profile = new GameProfile { Id = "p", Values = { ["Golge"] = "0" } };
        var definition = new GameDefinition { Id = "test", Name = "Test", Config = new() { Format = "key-value" }, Profiles = [profile] };
        var entry = new GameEntry(new DetectedGame(definition, null, null, FakeExe, [config]));
        Assert.Equal(1, entry.Apply(profile));
        await entry.GpuTweak!.ApplyAsync();
        Assert.Contains("Golge=0", File.ReadAllText(config));

        ReloadBackup();
        GameEntry.RevertAll();

        Assert.Equal("[Grafik]\r\nGolge=3\r\n", File.ReadAllText(config));
        Assert.True(File.GetAttributes(config).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal("GpuPreference=1;", Reg.Read(RegistryHive.CurrentUser, GpuKey, FakeExe));
        Assert.Empty(BackupStore.Keys);
        File.SetAttributes(config, FileAttributes.Normal);
    }

    [Fact]
    public void Damaged_backup_file_is_kept()
    {
        const string damaged = "{\"reg|x\":{\"Exists\":true,\"Data\":\"ASIL\"},";
        File.WriteAllText(AppPaths.BackupFile, damaged);

        BackupStore.Remember("yeni", () => new BackupStore.Entry { Exists = false });

        Assert.True(BackupStore.HasDamagedFile);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(Dir, "backup.json.bozuk-*"))));
        ReloadBackup();
        Assert.Equal(["yeni"], BackupStore.Keys);
    }

    [Fact]
    public void Unreadable_backup_file_stops_the_change()
    {
        const string content = "{\"reg|x\":{\"Exists\":true,\"Data\":\"ASIL\"}}";
        File.WriteAllText(AppPaths.BackupFile, content);

        var written = false;
        using (new FileStream(AppPaths.BackupFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => BackupStore.RememberAndWrite("yeni", () => new BackupStore.Entry(), () => written = true));

        Assert.False(written);
        Assert.Equal(content, File.ReadAllText(AppPaths.BackupFile));
    }
}
