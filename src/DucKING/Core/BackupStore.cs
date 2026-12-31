using System.IO;
using System.Text.Json;

namespace DucKING.Core;

/// <summary>
/// Değiştirilen her ayarın İLK (orijinal) değerini saklar. Aynı ayar tekrar uygulanırsa
/// yedek ezilmez; geri alındığında orijinal değer yerine konup kayıt silinir.
/// </summary>
public static class BackupStore
{
    public sealed class Entry
    {
        public bool Exists { get; set; }
        public string? Kind { get; set; }
        public string? Data { get; set; }
    }

    private static readonly object Sync = new();
    private static Dictionary<string, Entry>? _entries;

    private static Dictionary<string, Entry> Entries
    {
        get
        {
            if (_entries is not null) return _entries;
            if (!File.Exists(AppPaths.BackupFile)) return _entries = new();
            try
            {
                return _entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(AppPaths.BackupFile)) ?? new();
            }
            catch (JsonException ex)
            {
                // Özgün değerler yalnızca bu dosyada: üzerine yazılmaz, kenara alınır. Dosya okunamıyorsa (IOException) işlem durur.
                var damaged = $"{AppPaths.BackupFile}{DamagedSuffix}{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(AppPaths.BackupFile, damaged);
                Log.Error("Yedek dosyası bozuk", ex);
                Log.Notify(Loc.T($"Yedek dosyası bozuk; {Path.GetFileName(damaged)} adıyla saklandı.", $"The backup file is damaged; it was kept as {Path.GetFileName(damaged)}.",
                    $"Файл резервной копии повреждён; он сохранён как {Path.GetFileName(damaged)}."), isError: true);
                return _entries = new();
            }
        }
    }

    private const string DamagedSuffix = ".bozuk-";

    /// <summary>Kenara alınmış bozuk bir yedek var mı (varsa kaldırırken veri klasörü silinmez).</summary>
    public static bool HasDamagedFile => Directory.EnumerateFiles(AppPaths.DataDir, Path.GetFileName(AppPaths.BackupFile) + DamagedSuffix + "*").Any();

    /// <summary>Anahtar için yedek yoksa <paramref name="capture"/> ile alınan değeri saklar.</summary>
    /// <returns>Yeni bir yedek eklendiyse true.</returns>
    public static bool Remember(string key, Func<Entry> capture)
    {
        lock (Sync)
        {
            if (Entries.ContainsKey(key)) return false;
            Entries[key] = capture();
            Save();
            return true;
        }
    }

    /// <summary>
    /// Değeri yedekleyip <paramref name="write"/>'ı çalıştırır. Yazma başarısız olursa bu çağrının
    /// eklediği yedek silinir; böylece hiç değişmemiş bir ayar için sahipsiz yedek kalmaz.
    /// </summary>
    public static void RememberAndWrite(string key, Func<Entry> capture, Action write)
    {
        var added = Remember(key, capture);
        try
        {
            write();
        }
        catch
        {
            if (added) Forget(key);
            throw;
        }
    }

    public static bool TryGet(string key, out Entry entry)
    {
        lock (Sync)
        {
            return Entries.TryGetValue(key, out entry!);
        }
    }

    public static void Forget(string key)
    {
        lock (Sync)
        {
            if (Entries.Remove(key)) Save();
        }
    }

    public static IReadOnlyCollection<string> Keys
    {
        get { lock (Sync) return Entries.Keys.ToList(); }
    }

    private static void Save()
    {
        var tmp = AppPaths.BackupFile + ".tmp";
        using (var stream = File.Create(tmp))
        {
            JsonSerializer.Serialize(stream, Entries, new JsonSerializerOptions { WriteIndented = true });
            stream.Flush(flushToDisk: true); // Elektrik kesilirse yerine boş dosya geçmesin.
        }
        File.Move(tmp, AppPaths.BackupFile, overwrite: true);
    }
}
