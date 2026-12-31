using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace DucKING.Core;

/// <summary>Kullanıcı isteyince yeni sürümün kurulum dosyasını indirir, özetini denetler ve kurulumu başlatır.</summary>
public static class Updater
{
    public const long MaxBytes = 500 * 1024 * 1024;

    /// <summary>Yalnızca yöneticilerin yazabildiği veri klasöründe: denetlenen dosya kurulumdan önce değiştirilemesin.</summary>
    private static string Dir => Path.Combine(AppPaths.DataDir, "updates");

    /// <summary>Döner: indirilip doğrulanmış kurulum dosyasının yolu.</summary>
    public static async Task<string> DownloadAsync(UpdateSetup setup, IProgress<int> percent)
    {
        if (AppPaths.IsElevated) FolderSecurity.EnsureProtected(AppPaths.DataDir);
        CleanUp();
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, "DucKING-Setup.exe");

        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var response = await http.GetAsync(setup.Url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync();
        await SaveVerifiedAsync(source, setup, path, percent);
        return path;
    }

    /// <summary>Akışı dosyaya yazar; boyutu ya da özeti tutmazsa dosyayı silip <see cref="InvalidDataException"/> fırlatır.</summary>
    internal static async Task SaveVerifiedAsync(Stream source, UpdateSetup setup, string path, IProgress<int> percent)
    {
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = File.Create(path))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    // Bağlantı takılırsa sonsuza dek beklenmez.
                    using var stalled = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var read = await source.ReadAsync(buffer, stalled.Token);
                    if (read == 0) break;
                    total += read;
                    if (total > setup.Size) break;
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read));
                    percent.Report((int)(100 * total / setup.Size));
                }
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(setup.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.T("İndirilen dosya GitHub'dakiyle aynı değil; kurulmadı.", "The downloaded file doesn't match the one on GitHub; it wasn't installed.",
                    "Загруженный файл не совпадает с файлом на GitHub; установка отменена."));
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>/UPDATE=1: kurulum bitince DucKING'i yeniden açar (installer/DucKING.iss).</summary>
    public static string SetupArguments => $"/SILENT /SUPPRESSMSGBOXES /NORESTART /LANG={Loc.Code(Loc.Current)} /UPDATE=1";

    /// <summary>Önceki güncellemenin dosyasını siler. Kurulum henüz kapanmadıysa dosya kilitlidir; sonraki açılışta silinir.</summary>
    public static void CleanUp()
    {
        try
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Eski güncelleme dosyası silinemedi: {ex.Message}");
        }
    }
}
