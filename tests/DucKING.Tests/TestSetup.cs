using System.Reflection;
using System.Runtime.CompilerServices;
using DucKING.Core;

// Testler ortak yedek dosyasını ve kayıt defteri anahtarını kullanır; sırayla çalışmalı.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DucKING.Tests;

/// <summary>Her teste boş bir veri klasörü verir; bilgisayarda kurulu DucKING'in klasörüne hiç dokunulmaz.</summary>
public abstract class TempDataDir : IDisposable
{
    protected string Dir { get; } = Path.Combine(Path.GetTempPath(), "DucKING.Tests", Guid.NewGuid().ToString("N"));

    protected TempDataDir()
    {
        AppPaths.DataDir = Dir;
        Directory.CreateDirectory(Path.Combine(Dir, "logs"));
        ReloadBackup();
    }

    // Test dışında kalan kod (ör. statik kurucular) da gerçek klasöre yazamasın.
    [ModuleInitializer]
    internal static void Init() => AppPaths.DataDir = Path.Combine(Path.GetTempPath(), "DucKING.Tests", "yok");

    /// <summary>Program yeniden açılmış gibi yedek dosyası baştan okunur.</summary>
    protected static void ReloadBackup() =>
        typeof(BackupStore).GetField("_entries", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);

    public virtual void Dispose()
    {
        ReloadBackup();
        Directory.Delete(Dir, recursive: true);
        GC.SuppressFinalize(this);
    }
}
