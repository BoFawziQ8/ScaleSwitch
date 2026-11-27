using System.Runtime.InteropServices;

namespace ScaleSwitch;

internal static class DisplayApi
{
    internal static readonly int[] Percents = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
    private const int ErrorInsufficientBuffer = 122;
    private const int GetSourceDpiScale = unchecked((int)0xFFFFFFFD);
    private const int SetSourceDpiScale = unchecked((int)0xFFFFFFFC);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSource { public Luid Adapter; public uint Id; public uint ModeInfoIdx; public uint StatusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTarget
    {
        public Luid Adapter;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModeInfo { public ulong A, B, C, D, E, F, G, H; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader { public int Type; public uint Size; public Luid Adapter; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufacturer;
        public ushort EdidProduct;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Friendly;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(IntPtr info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigSetDeviceInfo(IntPtr info);

    internal sealed class Monitor
    {
        public string GdiName = "";
        public IntPtr Handle;
        public string Friendly = "";
        public int Width;
        public int Height;
        public int CurrentPercent;
        public bool CanScale;
        internal Luid Adapter;
        internal uint SourceId;
        public int RecIndex;
        public int MinRel;
        public int MaxRel;

        public int RecommendedPercent => Percents[RecIndex];

        public int ExpectedPercent(int rel) => Percents[RecIndex + rel];

        public IEnumerable<(int Rel, int Percent)> Options()
        {
            int first = Math.Max(MinRel, -RecIndex);
            int last = Math.Min(MaxRel, Percents.Length - 1 - RecIndex);
            for (int rel = first; rel <= last; rel++)
                yield return (rel, Percents[RecIndex + rel]);
        }
    }

    internal static List<Monitor> Snapshot()
    {
        var handles = new List<(IntPtr Handle, string Gdi, Rect Box)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(h, ref info)) handles.Add((h, info.Device, info.Monitor));
            return true;
        }, IntPtr.Zero);

        var sources = ActiveSources();

        var result = new List<Monitor>();
        foreach (var (handle, gdi, box) in handles)
        {
            var monitor = new Monitor
            {
                GdiName = gdi,
                Handle = handle,
                Width = box.Right - box.Left,
                Height = box.Bottom - box.Top,
            };
            monitor.CurrentPercent = PercentFor(handle);

            if (sources.TryGetValue(gdi, out var source))
            {
                monitor.Adapter = source.Adapter;
                monitor.SourceId = source.Id;
                monitor.Friendly = source.Friendly;
                if (GetScaleRel(source.Adapter, source.Id) is { } rel)
                {
                    int rec = NearestPercentIndex(monitor.CurrentPercent) - rel.Current;
                    rec = Math.Clamp(rec, 0, Percents.Length - 1);
                    monitor.RecIndex = rec;
                    monitor.MinRel = rel.Min;
                    monitor.MaxRel = rel.Max;
                    monitor.CanScale = true;
                }
            }
            result.Add(monitor);
        }

        result.Sort((a, b) => DisplayNumber(a.GdiName).CompareTo(DisplayNumber(b.GdiName)));
        return result;
    }

    internal static int SetScale(Monitor monitor, int rel)
    {
        IntPtr buffer = Marshal.AllocHGlobal(24);
        try
        {
            Zero(buffer, 24);
            Marshal.WriteInt32(buffer, 0, SetSourceDpiScale);
            Marshal.WriteInt32(buffer, 4, 24);
            Marshal.WriteInt32(buffer, 8, (int)monitor.Adapter.Low);
            Marshal.WriteInt32(buffer, 12, monitor.Adapter.High);
            Marshal.WriteInt32(buffer, 16, (int)monitor.SourceId);
            Marshal.WriteInt32(buffer, 20, rel);
            return DisplayConfigSetDeviceInfo(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static async Task<bool> WaitForPercentAsync(string gdiName, int expectedPercent, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            IntPtr handle = FindMonitor(gdiName);
            if (handle != IntPtr.Zero && Math.Abs(PercentFor(handle) - expectedPercent) <= 1) return true;
            await Task.Delay(150).ConfigureAwait(false);
        }
        return false;
    }

    private static int PercentFor(IntPtr handle)
    {
        if (GetDpiForMonitor(handle, 0, out uint dpiX, out _) != 0) return 0;
        return (int)Math.Round(dpiX * 100.0 / 96.0);
    }

    private static IntPtr FindMonitor(string gdiName)
    {
        IntPtr found = IntPtr.Zero;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(h, ref info) && string.Equals(info.Device, gdiName, StringComparison.OrdinalIgnoreCase))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static Dictionary<string, (Luid Adapter, uint Id, string Friendly)> ActiveSources()
    {
        var map = new Dictionary<string, (Luid, uint, string)>(StringComparer.OrdinalIgnoreCase);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
                return map;

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            int hr = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (hr == ErrorInsufficientBuffer) continue;
            if (hr != 0) return map;

            for (int i = 0; i < pathCount; i++)
            {
                var source = paths[i].Source;
                var name = new SourceDeviceName
                {
                    Header = new DeviceInfoHeader
                    {
                        Type = 1,
                        Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                        Adapter = source.Adapter,
                        Id = source.Id,
                    },
                };
                if (DisplayConfigGetDeviceInfo(ref name) != 0 || string.IsNullOrEmpty(name.GdiName)) continue;

                var target = paths[i].Target;
                var targetName = new TargetDeviceName
                {
                    Header = new DeviceInfoHeader
                    {
                        Type = 2,
                        Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
                        Adapter = target.Adapter,
                        Id = target.Id,
                    },
                };
                string friendly = DisplayConfigGetDeviceInfo(ref targetName) == 0 ? targetName.Friendly : "";
                map[name.GdiName] = (source.Adapter, source.Id, friendly);
            }
            return map;
        }
        return map;
    }

    private static (int Min, int Current, int Max)? GetScaleRel(Luid adapter, uint sourceId)
    {
        IntPtr buffer = Marshal.AllocHGlobal(32);
        try
        {
            Zero(buffer, 32);
            Marshal.WriteInt32(buffer, 0, GetSourceDpiScale);
            Marshal.WriteInt32(buffer, 4, 32);
            Marshal.WriteInt32(buffer, 8, (int)adapter.Low);
            Marshal.WriteInt32(buffer, 12, adapter.High);
            Marshal.WriteInt32(buffer, 16, (int)sourceId);
            if (DisplayConfigGetDeviceInfo(buffer) != 0) return null;
            return (Marshal.ReadInt32(buffer, 20), Marshal.ReadInt32(buffer, 24), Marshal.ReadInt32(buffer, 28));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void Zero(IntPtr buffer, int bytes)
    {
        for (int i = 0; i < bytes; i++) Marshal.WriteByte(buffer, i, 0);
    }

    private static int NearestPercentIndex(int percent)
    {
        int best = 0;
        for (int i = 1; i < Percents.Length; i++)
            if (Math.Abs(Percents[i] - percent) < Math.Abs(Percents[best] - percent)) best = i;
        return best;
    }

    private static int DisplayNumber(string gdiName)
    {
        int number = 0;
        foreach (char c in gdiName)
            if (char.IsDigit(c)) number = number * 10 + (c - '0');
        return number;
    }
}