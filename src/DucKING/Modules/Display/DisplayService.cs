using System.Runtime.InteropServices;
using DucKING.Core;

namespace DucKING.Modules.Display;

/// <param name="MaxHz">Şu anki çözünürlükte monitörün desteklediği en yüksek yenileme hızı.</param>
public sealed record DisplayInfo(string Device, string Name, int Width, int Height, int CurrentHz, int MaxHz)
{
    // 59/60 ve 143/144 aynı hızın iki yazılışıdır; küçük farklar sayılmaz.
    public bool CanGoFaster => MaxHz - CurrentHz > 5;
    public string ModeText => $"{Width} × {Height} · {CurrentHz} Hz";
}

/// <summary>Ekranların yenileme hızı: çoğu 144 Hz monitör ilk takıldığında Windows'ta 60 Hz'de kalır.</summary>
public static class DisplayService
{
    private const int CurrentMode = -1;
    private const uint AttachedToDesktop = 0x1;
    private const uint Interlaced = 0x2;
    private const uint FieldFrequency = 0x400000;
    private const uint UpdateRegistry = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TrueTypeOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, Width, Height, Flags, Frequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string device, IntPtr mode, IntPtr hwnd, uint flags, IntPtr param);

    public static IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var list = new List<DisplayInfo>();
        var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref adapter, 0); i++)
        {
            if ((adapter.State & AttachedToDesktop) == 0 || Read(adapter.Name, CurrentMode) is not { } current) continue;

            var max = current.Frequency;
            for (var m = 0; Read(adapter.Name, m) is { } mode; m++)
            {
                if (mode.Width == current.Width && mode.Height == current.Height && mode.BitsPerPel == current.BitsPerPel
                    && (mode.Flags & Interlaced) == 0)
                    max = Math.Max(max, mode.Frequency);
            }

            var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            var name = EnumDisplayDevicesW(adapter.Name, 0, ref monitor, 0) ? monitor.Description : adapter.Description;
            list.Add(new DisplayInfo(adapter.Name, name, (int)current.Width, (int)current.Height, (int)current.Frequency, (int)max));
        }
        return list;
    }

    /// <summary>En yüksek hıza geçer. <paramref name="keep"/> false ise geçicidir: <see cref="Undo"/> kayıtlı ayara döner.</summary>
    public static void SetMax(DisplayInfo display, bool keep)
    {
        var mode = Read(display.Device, CurrentMode) ?? throw new InvalidOperationException(display.Device);
        mode.Frequency = (uint)display.MaxHz;
        mode.Fields = FieldFrequency;
        var result = ChangeDisplaySettingsExW(display.Device, ref mode, IntPtr.Zero, keep ? UpdateRegistry : 0, IntPtr.Zero);
        if (result != 0)
            throw new InvalidOperationException(Loc.T($"Ekran {display.MaxHz} Hz'i kabul etmedi (kod {result}).",
                $"The display didn't accept {display.MaxHz} Hz (code {result}).", $"Экран не принял {display.MaxHz} Гц (код {result})."));
        Log.Info($"{display.Device}: {display.CurrentHz} -> {display.MaxHz} Hz ({(keep ? "kalıcı" : "deneme")}).");
    }

    public static void Undo(DisplayInfo display) =>
        ChangeDisplaySettingsExW(display.Device, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    private static DevMode? Read(string device, int mode)
    {
        var info = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        return EnumDisplaySettingsW(device, mode, ref info) ? info : null;
    }
}
