using System.IO;

namespace DucKING.Core;

/// <summary>
/// Engel nöbetçisi açıkken DucKING'i oturum açılınca saatin yanında başlatır. Yönetici yetkisi isteyen programlar "Başlangıç
/// uygulamaları"ndan açılamadığı için zamanlanmış görev kullanılır.
/// </summary>
public static class AutoStart
{
    public const string TrayArg = "--tray";
    private const string TaskName = "DucKING";
    private static readonly object Sync = new();

    /// <summary>
    /// Görev programı sormadan yönetici olarak açar; kullanıcının (ve herhangi bir programın) değiştirebildiği bir klasördeki
    /// taşınabilir kopya için kurulursa yetki yükseltmeye yarar. Bu yüzden yalnızca Program Files'taki kopya desteklenir.
    /// </summary>
    public static bool IsSupported => Environment.ProcessPath is { } exe
        && exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Görevi <see cref="AppSettings.BlockWatch"/> ayarına uydurur.</summary>
    public static void Update()
    {
        lock (Sync)
        {
            if (!AppSettings.Current.BlockWatch) Remove();
            else if (IsSupported) Run(BuildScript(Environment.ProcessPath!, TaskName, "Highest"));
        }
    }

    public static void Remove() => Run(
        $"Get-ScheduledTask -TaskName {ProcessRunner.PsQuote(TaskName)} -TaskPath '\\' -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false");

    // shortcut: görev, yönetici onayı veren hesabın oturumunda başlar; standart hesaplı bilgisayarlarda istenirse etkileşimli kullanıcı bulunmalı.
    internal static string BuildScript(string exe, string taskName, string runLevel) => $"""
        $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
        $action = New-ScheduledTaskAction -Execute {ProcessRunner.PsQuote($"\"{exe}\"")} -Argument '{TrayArg}'
        $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
        $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel {runLevel}
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
        Register-ScheduledTask -TaskName {ProcessRunner.PsQuote(taskName)} -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
        """;

    private static void Run(string script)
    {
        var result = ProcessRunner.PowerShell(script);
        if (!result.Success) throw new InvalidOperationException(result.Output.Split('\n')[0].Trim());
    }
}
