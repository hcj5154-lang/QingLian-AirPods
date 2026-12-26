using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace EarLink
{
    internal sealed class FoundDevice
    {
        public string Name;
        public string Address;
        internal uint DeviceClass;
    }

    // Synchronous Win32 calls. Run on a worker, leaving the owner's message pump free.
    internal static class Classic
    {
        private const string Library = "bthprops.cpl";
        private const int NoMoreItems = 259;
        private const uint GeneralBonding = 4; // Headphones have no display or keypad.

        [StructLayout(LayoutKind.Sequential)]
        private struct SearchParams
        {
            public uint Size;
            public int Authenticated, Remembered, Unknown, Connected, IssueInquiry;
            public byte TimeoutMultiplier;
            public IntPtr Radio;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SystemTime
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Millisecond;

            public bool IsRecent(DateTime startUtc, DateTime endUtc, bool alreadyCached)
            {
                // A missing timestamp is only useful on a newly returned address.
                if (Year == 0) return !alreadyCached;
                DateTime stamp;
                try { stamp = new DateTime(Year, Month, Day, Hour, Minute, Second, Millisecond); }
                catch (ArgumentOutOfRangeException) { return false; }

                // SYSTEMTIME has no time zone field. Accommodate local and UTC timestamps.
                return (stamp >= startUtc && stamp <= endUtc) ||
                    (stamp >= startUtc.ToLocalTime() && stamp <= endUtc.ToLocalTime());
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DeviceInfo
        {
            public uint Size;
            public ulong Address;
            public uint DeviceClass;
            public int Connected, Remembered, Authenticated;
            public SystemTime LastSeen, LastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string Name;
        }

        [DllImport(Library, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr BluetoothFindFirstDevice(ref SearchParams search, [In, Out] ref DeviceInfo info);

        [DllImport(Library, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool BluetoothFindNextDevice(IntPtr handle, [In, Out] ref DeviceInfo info);

        [DllImport(Library, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool BluetoothFindDeviceClose(IntPtr handle);

        [DllImport(Library, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint BluetoothAuthenticateDeviceEx(IntPtr owner, IntPtr radio,
            [In, Out] ref DeviceInfo info, IntPtr outOfBand, uint requirements);

        private static readonly uint InfoSize = (uint)Marshal.SizeOf(typeof(DeviceInfo));

        private static InvalidOperationException SearchError(int code)
        {
            return new InvalidOperationException(code == 5
                ? "Windows 拒绝了蓝牙搜索，请在系统设置中添加耳机。"
                : "无法搜索设备，请确认蓝牙已开启（错误 " + code + "）。");
        }

        private static List<DeviceInfo> ReadDevices(bool inquire)
        {
            var list = new List<DeviceInfo>();
            var request = new SearchParams
            {
                Size = (uint)Marshal.SizeOf(typeof(SearchParams)),
                Unknown = 1, Remembered = 1,
                IssueInquiry = inquire ? 1 : 0,
                TimeoutMultiplier = 8 // 8 x 1.28 seconds
            };
            var item = new DeviceInfo { Size = InfoSize };
            IntPtr handle = BluetoothFindFirstDevice(ref request, ref item);
            if (handle == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == NoMoreItems) return list;
                throw SearchError(error);
            }
            try
            {
                do
                {
                    if (item.Authenticated == 0 && item.Connected == 0)
                        list.Add(item);
                    item = new DeviceInfo { Size = InfoSize };
                } while (BluetoothFindNextDevice(handle, ref item));
                int error = Marshal.GetLastWin32Error();
                if (error != NoMoreItems && error != 0) throw SearchError(error);
                return list;
            }
            finally { BluetoothFindDeviceClose(handle); }
        }

        public static List<FoundDevice> Search()
        {
            try
            {
                // First read the local cache without starting discovery. Only the second
                // call issues an inquiry, across all radios.
                var cached = new HashSet<ulong>();
                foreach (DeviceInfo old in ReadDevices(false)) cached.Add(old.Address);
                DateTime start = DateTime.UtcNow.AddSeconds(-2);
                List<DeviceInfo> scan = ReadDevices(true);
                DateTime end = DateTime.UtcNow.AddSeconds(2);
                var seen = new HashSet<ulong>();
                var results = new List<FoundDevice>();
                foreach (DeviceInfo item in scan)
                {
                    if (item.Address == 0 || item.Address >= 0xFFFFFFFFFFFFUL ||
                        String.IsNullOrWhiteSpace(item.Name) ||
                        !item.LastSeen.IsRecent(start, end, cached.Contains(item.Address))) continue;

                    string name = item.Name.Replace('\r', ' ').Replace('\n', ' ').Trim();
                    string address = item.Address.ToString("X12", CultureInfo.InvariantCulture);
                    if (String.Equals(name.Replace(":", "").Replace("-", ""), address,
                        StringComparison.OrdinalIgnoreCase) || !seen.Add(item.Address)) continue;
                    results.Add(new FoundDevice { Name = name, Address = address, DeviceClass = item.DeviceClass });
                }
                return results;
            }
            catch (TypeLoadException ex)
            {
                throw new InvalidOperationException("此电脑缺少 Windows 蓝牙组件，请在系统设置中添加耳机。", ex);
            }
        }

        public static string Pair(IntPtr hwnd, FoundDevice device)
        {
            ulong address;
            if (device == null || String.IsNullOrWhiteSpace(device.Name) ||
                device.Address == null || device.Address.Length != 12 ||
                !UInt64.TryParse(device.Address, NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out address) ||
                address == 0 || address == 0xFFFFFFFFFFFFUL)
                return "设备信息无效，请重新搜索。";

            var info = new DeviceInfo
            {
                Size = InfoSize, Address = address, Name = device.Name, DeviceClass = device.DeviceClass
            };
            uint code;
            try
            {
                // Leave out-of-band data null and let Windows handle the authentication UI.
                code = BluetoothAuthenticateDeviceEx(hwnd, IntPtr.Zero, ref info, IntPtr.Zero, GeneralBonding);
            }
            catch (TypeLoadException) { return "系统配对向导不可用，请在蓝牙设置中添加耳机。"; }
            switch (code)
            {
                case 0:
                case NoMoreItems: // The device was already authenticated.
                    return String.Empty;
                case 1223: return "已取消配对。";
                case 5: return "Windows 拒绝了配对，请在蓝牙设置中添加耳机。";
                case 121:
                case 1167:
                case 1168:
                case 1460:
                    return "未收到耳机回应，请重新进入配对模式。";
                default: return "配对失败（错误 " + code + "），请在蓝牙设置中重试。";
            }
        }
    }
}
