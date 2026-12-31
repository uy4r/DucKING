using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DucKING.Core;

/// <summary>
/// SYSTEM olarak çalışan servislerin dosyaları, yönetici olmayan kullanıcıların değiştiremeyeceği
/// klasörlerde durmalı; aksi halde araya DLL koyularak yetki yükseltilebilir. ProxiFyre de bunu
/// klasörün kendisi ve tüm üst klasörleri için denetler.
/// </summary>
public static class FolderSecurity
{
    private const string SystemSid = "*S-1-5-18";
    private const string AdminsSid = "*S-1-5-32-544";
    private const string UsersSid = "*S-1-5-32-545";

    /// <summary>Sahibi Yöneticiler olan ve mirası kapatılmış (korumalı) bir klasör mü?</summary>
    public static bool IsProtected(string dir)
    {
        var security = new DirectoryInfo(dir).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) && security.AreAccessRulesProtected;
    }

    /// <summary>Klasör korumalı değilse korur; yapılamazsa hata fırlatır (servis dosyası korumasız klasöre konmasın).</summary>
    public static void EnsureProtected(string dir)
    {
        if (IsProtected(dir)) return;
        Protect(dir, allowUsersRead: true);
        Log.Info("Veri klasörünün izinleri sıkılaştırıldı.");
    }

    /// <summary>
    /// Ağacın sahibini Yöneticiler yapar ve klasöre yalnızca SYSTEM + Yöneticiler (isteğe bağlı olarak
    /// Kullanıcılar: okuma) izni bırakır. Önce tüm ağaç mirasa döndürülür: klasörü DucKING'den önce başka bir
    /// program hazırladıysa alt öğelere verdiği özel izinler kalmaz. (OI)(CI) bayraklarını /T ile doğrudan
    /// dosyalara uygulamak dosya ACL'lerini bozar; bu yüzden daraltma yalnızca klasörün kendisine yapılır.
    /// </summary>
    public static void Protect(string dir, bool allowUsersRead)
    {
        RemoveLinks(new DirectoryInfo(dir));
        ProcessRunner.Run("icacls.exe", $"\"{dir}\" /setowner {AdminsSid} /T /C /Q");
        ProcessRunner.Run("icacls.exe", $"\"{dir}\" /reset /T /C /Q");

        var grants = $"\"{SystemSid}:(OI)(CI)F\" \"{AdminsSid}:(OI)(CI)F\"";
        if (allowUsersRead) grants += $" \"{UsersSid}:(OI)(CI)RX\"";

        var result = ProcessRunner.Run("icacls.exe", $"\"{dir}\" /inheritance:r /grant:r {grants} /Q");
        if (!result.Success)
            throw new InvalidOperationException(Loc.T($"Klasör izinleri ayarlanamadı: {dir}", $"Couldn't set folder permissions: {dir}",
                $"Не удалось настроить права доступа к папке: {dir}"));
    }

    /// <summary>icacls /T bağlantıların (junction, symlink) hedefine de iner; dışarıyı gösteren bağlantılar silinir, hedefleri kalır.</summary>
    internal static void RemoveLinks(DirectoryInfo dir)
    {
        foreach (var item in dir.GetFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) item.Delete();
            else if (item is DirectoryInfo child) RemoveLinks(child);
        }
    }

    /// <summary>
    /// Pakette olmayan dosyaları kurulum klasöründen siler: SYSTEM olarak çalışan araç, yanındaki yabancı bir DLL'i de
    /// yükler. Metin dosyaları (kullanıcının listeleri, günlükler) kalır.
    /// </summary>
    public static void RemoveForeignFiles(string dir, string source)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            if (Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(Path.Combine(source, Path.GetRelativePath(dir, file)))) File.Delete(file);
        }
    }
}
