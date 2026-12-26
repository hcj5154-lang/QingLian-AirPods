using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Foundation;

namespace EarLink
{
    // One search per instance. Call Start from the WPF dispatcher after a user gesture.
    internal sealed class Pairing : IDisposable
    {
        public event Action<string, string> Found;
        public event Action<string> Ended;

        const string Major = "System.Devices.Aep.Bluetooth.Cod.Major";
        const string Retry = "请让耳机重新进入配对模式，再搜索一次。";
        const string Settings = "请在 Windows 蓝牙设置中添加耳机。";
        readonly Dictionary<string, DeviceInformation> seen =
            new Dictionary<string, DeviceInformation>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        SynchronizationContext dispatcher;
        DeviceWatcher watcher;
        Timer timeout;
        bool started;
        volatile bool finished;

        public void Start()
        {
            if (started || finished) return;
            started = true;
            dispatcher = SynchronizationContext.Current ?? new SynchronizationContext();
            try
            {
                PrepareWatcher();
                watcher.Start();
                timeout = new Timer(delegate { Post(delegate { Complete(""); }); }, null, 30000, Timeout.Infinite);
            }
            catch (UnauthorizedAccessException) { Complete("Windows 未允许搜索。" + Settings); }
            catch { Complete("无法搜索，请检查蓝牙是否已开启。"); }
        }

        void PrepareWatcher()
        {
            // Classic Bluetooth inquiry. The BLE advertisements are not the stereo audio target.
            watcher = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(false),
                new[] { Major }, DeviceInformationKind.AssociationEndpoint);
            watcher.Added += Added;
            watcher.Updated += Updated;
            watcher.Removed += Removed;
            watcher.Stopped += Stopped;
        }

        void Post(Action callback)
        {
            if (finished) return;
            try { dispatcher.Post(delegate { if (!finished) callback(); }, null); }
            catch (InvalidOperationException) { } // Dispatcher shutdown.
        }

        void Added(DeviceWatcher sender, DeviceInformation item)
        {
            Post(delegate
            {
                seen[item.Id] = item;
                Report(item);
            });
        }

        void Updated(DeviceWatcher sender, DeviceInformationUpdate change)
        {
            Post(delegate
            {
                DeviceInformation item;
                if (!seen.TryGetValue(change.Id, out item)) return;
                try { item.Update(change); }
                catch (Exception) { return; } // A device can vanish between events.
                Report(item);
            });
        }

        void Removed(DeviceWatcher sender, DeviceInformationUpdate change)
        {
            Post(delegate { seen.Remove(change.Id); });
        }

        void Stopped(DeviceWatcher sender, object args)
        {
            Post(delegate { Complete("搜索已中断，请检查蓝牙后重试。"); });
        }

        void Report(DeviceInformation item)
        {
            string name;
            try
            {
                if (shown.Contains(item.Id) || item.Pairing.IsPaired) return;
                name = item.Name;
                if (String.IsNullOrWhiteSpace(name)) return; // Wait for a name update.
                // Exclude known non-audio classes. Keep unclassified and renamed headsets.
                object raw;
                if (item.Properties.TryGetValue(Major, out raw) && raw is ushort)
                {
                    int major = (ushort)raw;
                    if (major != 0 && major != 4 && major != 31 &&
                        name.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) < 0 &&
                        name.IndexOf("Beats", StringComparison.OrdinalIgnoreCase) < 0) return;
                }
            }
            catch (Exception) { return; }
            shown.Add(item.Id);
            var handler = Found;
            if (handler != null) handler(item.Id, name.Trim().Replace('\r', ' ').Replace('\n', ' '));
        }

        void Complete(string message)
        {
            if (finished) return;
            finished = true;
            if (timeout != null) timeout.Dispose();
            if (watcher != null)
            {
                try
                {
                    DeviceWatcherStatus state = watcher.Status;
                    if (state == DeviceWatcherStatus.Started || state == DeviceWatcherStatus.EnumerationCompleted)
                        watcher.Stop();
                }
                catch { }
                try
                {
                    watcher.Added -= Added;
                    watcher.Updated -= Updated;
                    watcher.Removed -= Removed;
                    watcher.Stopped -= Stopped;
                }
                catch { }
                watcher = null;
            }
            seen.Clear();
            shown.Clear();
            var handler = Ended;
            if (started && handler != null) dispatcher.Post(delegate { handler(message); }, null);
        }

        public void Dispose() { Complete(""); }

        // The in-box .NET Framework compiler targets separate Windows.*.winmd files.
        // Use the WinRT completion callback directly, without requiring a Windows SDK.
        static async Task<T> WaitFor<T>(IAsyncOperation<T> op, int seconds)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed = (sender, status) =>
            {
                if (status == AsyncStatus.Canceled) { result.TrySetCanceled(); return; }
                try { result.TrySetResult(sender.GetResults()); }
                catch (Exception ex) { result.TrySetException(ex); }
            };
            using (var timer = new CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
            using (timer.Token.Register(delegate { result.TrySetCanceled(); }))
            {
                try { return await result.Task; }
                catch (OperationCanceledException)
                {
                    if (!timer.IsCancellationRequested) throw;
                    try { op.Cancel(); } catch { }
                    throw new TimeoutException();
                }
            }
        }

        public static async Task<string> RadioAsync()
        {
            try
            {
                var radios = await WaitFor(Radio.GetRadiosAsync(), 4);
                string state = "absent";
                foreach (Radio radio in radios)
                {
                    if (radio.Kind != RadioKind.Bluetooth) continue;
                    if (radio.State == RadioState.On) return "on";
                    state = radio.State == RadioState.Unknown ? "unknown" : "off";
                }
                return state;
            }
            catch { return "unknown"; }
        }

        // Supply the exact AEP id selected by the user. Never pair by a name match.
        public static async Task<string> PairAsync(string id)
        {
            if (String.IsNullOrWhiteSpace(id)) return Retry;
            try
            {
                var item = await WaitFor(DeviceInformation.CreateFromIdAsync(id, new string[0],
                    DeviceInformationKind.AssociationEndpoint), 12);
                if (item == null) return Retry;
                var pairing = item.Pairing;
                if (pairing.IsPaired) return "";
                if (!pairing.CanPair) return Retry;
                var result = await WaitFor(pairing.PairAsync(), 80);
                switch (result.Status)
                {
                    case DevicePairingResultStatus.Paired:
                    case DevicePairingResultStatus.AlreadyPaired: return "";
                    case DevicePairingResultStatus.PairingCanceled: return "已取消配对。";
                    case DevicePairingResultStatus.AuthenticationTimeout: return "配对超时。" + Retry;
                    case DevicePairingResultStatus.TooManyConnections:
                    case DevicePairingResultStatus.ConnectionRejected:
                        return "请在其他设备上断开耳机，再试一次。";
                    case DevicePairingResultStatus.OperationAlreadyInProgress:
                        return "Windows 正在配对，请稍后刷新。";
                    case DevicePairingResultStatus.AccessDenied:
                    case DevicePairingResultStatus.RequiredHandlerNotRegistered: return Settings;
                    default: return "配对未完成。" + Retry;
                }
            }
            catch (TimeoutException) { return "配对超时。" + Retry; }
            catch (OperationCanceledException) { return "已取消配对。"; }
            catch (UnauthorizedAccessException) { return Settings; }
            catch { return "配对未完成。" + Settings; }
        }
    }
}
