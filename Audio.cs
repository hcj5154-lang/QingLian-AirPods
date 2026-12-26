using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace EarLink
{
    internal sealed class Headset
    {
        public string Key = "";
        public string Name = "";
        public string Address = "";
        public bool Active;
        public bool IsDefault;
    }

    // All COM references stay on the calling thread. Only plain snapshots leave this class.
    internal static partial class BtAudio
    {
        private const int Render = 0, Capture = 1, Multimedia = 1;
        private const int Active = 1, Unplugged = 8;
        private const int ClsctxAll = 23;
        private static readonly PropertyKey ContainerKey =
            new PropertyKey("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        private static readonly PropertyKey NameKey =
            new PropertyKey("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        private static readonly Guid BluetoothAudio =
            new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

        public static List<Headset> List()
        {
            IMMDeviceEnumerator audio = (IMMDeviceEnumerator)new DeviceEnumerator();
            try { return Scan(audio, null, null); }
            finally { Release(audio); }
        }

        // A successful KsProperty only acknowledges a request. The caller checks
        // Active separately. Always resolve the current filters again on this thread.
        public static string Connect(string key)
        {
            if (String.IsNullOrEmpty(key)) return "请先选择要连接的耳机。";
            IMMDeviceEnumerator audio = null;
            try
            {
                audio = (IMMDeviceEnumerator)new DeviceEnumerator();
                List<string> filters = new List<string>();
                List<Headset> matches = Scan(audio, key, filters);
                if (matches.Count != 1) return "找不到这副耳机，请检查蓝牙和配对记录。";
                if (matches[0].Active) return "";
                if (filters.Count == 0) return "此音频驱动不支持快捷连接，请从蓝牙设置连接。";
                bool sent = false;
                foreach (string id in filters)
                {
                    object control = null;
                    try
                    {
                        control = OpenControl(audio, id);
                        if (control == null) continue;
                        var request = new KsProperty { Set = BluetoothAudio, Id = 0, Flags = 1 };
                        int returned;
                        if (((IKsControl)control).KsProperty(ref request, Marshal.SizeOf(typeof(KsProperty)),
                            IntPtr.Zero, 0, out returned) >= 0) sent = true;
                    }
                    catch (COMException) { /* A second profile can still work. */ }
                    finally { Release(control); }
                }
                return sent ? "" : "Windows 未接受连接请求，请从蓝牙设置重试。";
            }
            catch (COMException) { return "无法访问 Windows 音频服务，请稍后重试。"; }
            finally { Release(audio); }
        }

        private static object OpenControl(IMMDeviceEnumerator audio, string id)
        {
            IMMDevice filter = null;
            try
            {
                if (audio.GetDevice(id, out filter) < 0 || filter == null) return null;
                Guid iid = typeof(IKsControl).GUID;
                object control;
                return filter.Activate(ref iid, ClsctxAll, IntPtr.Zero, out control) >= 0
                    ? control : null;
            }
            finally { Release(filter); }
        }

        private static List<Headset> Scan(IMMDeviceEnumerator audio, string selected, List<string> filters)
        {
            // Match the PnP device container, not a friendly name or a driver path.
            // Also covers vendor audio offload paths (e.g. Intel Smart Sound).
            Dictionary<Guid, Headset> devices = PairedOutputs();
            var result = new List<Headset>();
            if (devices.Count == 0) return result;
            ReadEndpoints(audio, Render, devices, selected, filters, result, DefaultId(audio));
            if (filters != null && result.Count == 1 && !result[0].Active)
            {
                // Windows 11 can expose the hands-free filter only on the matching
                // capture endpoint. Inspect its topology without opening a stream.
                try { ReadEndpoints(audio, Capture, devices, selected, filters, result, null); }
                catch (COMException) { /* The render filter is sufficient for music. */ }
            }
            return result;
        }

        private static void ReadEndpoints(IMMDeviceEnumerator audio, int flow,
            Dictionary<Guid, Headset> devices, string selected, List<string> filters,
            List<Headset> result, string defaultId)
        {
            IMMDeviceCollection endpoints = null;
            try
            {
                audio.EnumAudioEndpoints(flow, Active | Unplugged, out endpoints);
                int count;
                endpoints.GetCount(out count);
                for (int i = 0; i < count; ++i)
                {
                    IMMDevice endpoint = null;
                    try
                    {
                        endpoints.Item(i, out endpoint);
                        Headset headset;
                        if (!devices.TryGetValue(ContainerOf(endpoint), out headset)) continue;
                        if (selected != null && !String.Equals(selected, headset.Key,
                            StringComparison.OrdinalIgnoreCase)) continue;
                        if (flow == Capture)
                        {
                            if (result.Contains(headset)) CollectFilters(endpoint, filters);
                            continue;
                        }
                        int state;
                        string id;
                        endpoint.GetState(out state);
                        endpoint.GetId(out id);
                        if (state != Active && state != Unplugged) continue;
                        if (!result.Contains(headset)) result.Add(headset);
                        headset.Active |= state == Active;
                        headset.IsDefault |= state == Active && defaultId != null &&
                            String.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        if (filters != null) CollectFilters(endpoint, filters);
                    }
                    catch (COMException) { /* Device removed during enumeration. */ }
                    finally { Release(endpoint); }
                }
            }
            finally { Release(endpoints); }
        }

        private static string DefaultId(IMMDeviceEnumerator audio)
        {
            IMMDevice endpoint = null;
            try
            {
                if (audio.GetDefaultAudioEndpoint(Render, Multimedia, out endpoint) < 0 ||
                    endpoint == null) return null;
                string id;
                endpoint.GetId(out id);
                return id;
            }
            catch (COMException) { return null; }
            finally { Release(endpoint); }
        }

        private static Guid ContainerOf(IMMDevice endpoint)
        {
            IPropertyStore props = null;
            PropVariant value = new PropVariant();
            try
            {
                endpoint.OpenPropertyStore(0, out props);
                PropertyKey property = ContainerKey;
                props.GetValue(ref property, out value);
                if (value.Type == 72 && value.Pointer != IntPtr.Zero) // VT_CLSID
                    return (Guid)Marshal.PtrToStructure(value.Pointer, typeof(Guid));
                return Guid.Empty;
            }
            finally
            {
                PropVariantClear(ref value);
                Release(props);
            }
        }

        private static void CollectFilters(IMMDevice endpoint, List<string> ids)
        {
            object topology = null;
            try
            {
                Guid iid = typeof(IDeviceTopology).GUID;
                if (endpoint.Activate(ref iid, ClsctxAll, IntPtr.Zero, out topology) < 0) return;
                var graph = (IDeviceTopology)topology;
                int count;
                graph.GetConnectorCount(out count);
                for (int i = 0; i < count; ++i)
                {
                    IConnector port = null;
                    try
                    {
                        graph.GetConnector(i, out port);
                        string other;
                        if (port.GetDeviceIdConnectedTo(out other) < 0 || String.IsNullOrEmpty(other)
                            || ids.Contains(other)) continue;
                        // Prefer A2DP on systems with separate stereo and hands-free filters.
                        if (other.IndexOf("0000110b-", StringComparison.OrdinalIgnoreCase) >= 0)
                            ids.Insert(0, other);
                        else ids.Add(other);
                    }
                    finally { Release(port); }
                }
            }
            finally { Release(topology); }
        }

        private static Dictionary<Guid, Headset> PairedOutputs()
        {
            // Only present classic Bluetooth roots with a remote Audio Sink (110B),
            // Hands-Free (111E) or Headset (1108/1131) service. A phone can expose
            // a render endpoint too, but generally has Audio Source / AG services.
            var roots = new Dictionary<Guid, Headset>();
            var outputs = new HashSet<Guid>();
            foreach (string instance in PresentBluetoothNodes())
            {
                Match root = Regex.Match(instance, @"^BTHENUM\\DEV_([A-F0-9]{12})\\",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!root.Success && !Regex.IsMatch(instance,
                    @"^BTHENUM\\\{0000(110B|111E|1108|1131)-0000-1000-8000-00805F9B34FB\}",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                int node;
                if (CM_Locate_DevNodeW(out node, instance, 0) != 0) continue;
                byte[] bytes = NodeValue(node, ContainerKey, 13, 16); // DEVPROP_TYPE_GUID
                if (bytes == null) continue;
                Guid container = new Guid(bytes);
                if (container == Guid.Empty) continue;
                if (!root.Success)
                {
                    outputs.Add(container);
                    continue;
                }
                bytes = NodeValue(node, NameKey, 18, 2048); // DEVPROP_TYPE_STRING
                string name = bytes == null ? "" : Encoding.Unicode.GetString(bytes).TrimEnd('\0').Trim();
                string address = root.Groups[1].Value.ToUpperInvariant();
                roots[container] = new Headset {
                    Key = container.ToString("D"),
                    Address = address,
                    Name = name.Length != 0 ? name : "蓝牙耳机 · " + address.Substring(8)
                };
            }
            foreach (Guid key in new List<Guid>(roots.Keys))
                if (!outputs.Contains(key)) roots.Remove(key);
            return roots;
        }

        private static string[] PresentBluetoothNodes()
        {
            const int flags = 0x101; // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
            for (int retry = 0; retry != 3; ++retry)
            {
                int count;
                if (CM_Get_Device_ID_List_SizeW(out count, "BTHENUM", flags) != 0 ||
                    count < 2) break;
                char[] buffer = new char[count];
                int status = CM_Get_Device_ID_ListW("BTHENUM", buffer, count, flags);
                if (status == 0)
                    return new String(buffer).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                if (status != 0x1A) break; // CR_BUFFER_SMALL if the device list grew.
            }
            return new string[0];
        }

        private static byte[] NodeValue(int node, PropertyKey key, int type, int capacity)
        {
            int actual, size = capacity;
            byte[] data = new byte[capacity];
            if (CM_Get_DevNode_PropertyW(node, ref key, out actual, data, ref size, 0) != 0 ||
                actual != type || size <= 0 || (type == 13 && size != 16)) return null;
            Array.Resize(ref data, size);
            return data;
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Get_Device_ID_List_SizeW(out int count, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int count, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Locate_DevNodeW(out int node, string id, int flags);
        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern int CM_Get_DevNode_PropertyW(int node, ref PropertyKey key,
            out int type, [Out] byte[] data, ref int size, int flags);
        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            internal Guid Format;
            internal int Id;
            internal PropertyKey(string format, int id) { Format = new Guid(format); Id = id; }
        }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr Pointer;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct KsProperty
        {
            internal Guid Set;
            internal int Id;
            internal int Flags;
        }

        // Only vtable entries through the last method used here are required.
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection endpoints);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            void GetCount(out int count);
            void Item(int index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters,
                [MarshalAs(UnmanagedType.IUnknown)] out object instance);
            void OpenPropertyStore(int access, out IPropertyStore store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out int state);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out int count);
            void GetAt(int index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropVariant value);
        }
        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            void GetConnectorCount(out int count);
            void GetConnector(int index, out IConnector connector);
        }
        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            void GetConnectorType(out int type);
            void GetDataFlow(out int flow);
            void ConnectTo(IntPtr other);
            void Disconnect();
            void IsConnected(out int state);
            void GetConnectedTo(out IConnector other);
            void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int KsProperty(ref KsProperty request, int length, IntPtr data,
                int dataLength, out int returned);
        }
    }
}
