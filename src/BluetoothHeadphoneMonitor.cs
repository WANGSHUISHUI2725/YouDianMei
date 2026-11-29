using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PeripheralBatteryTray
{
    public sealed class BluetoothHeadphoneMonitor
    {
        private sealed class MacAggregate
        {
            public string Mac;
            public string RootName;
            public string FallbackName;
            public bool IsConnected;
            public bool HasAudioService;
            public int MinBattery = -1;
            public string RawInstanceHint;
        }

        private readonly object _syncRoot = new object();
        private readonly Action<string> _logger;
        private readonly Action _onChanged;
        private readonly AutoResetEvent _wakeEvent = new AutoResetEvent(false);

        private Thread _thread;
        private volatile bool _running;
        private volatile bool _refreshRequested;
        private volatile bool _disposed;

        private readonly Dictionary<string, DeviceStatus> _byKey = new Dictionary<string, DeviceStatus>(StringComparer.OrdinalIgnoreCase);
        private List<DeviceStatus> _orderedSnapshots = new List<DeviceStatus>();

        public BluetoothHeadphoneMonitor(Action<string> logger, Action onChanged)
        {
            _logger = logger;
            _onChanged = onChanged;
        }

        public void Start()
        {
            if (_thread != null) return;
            _running = true;
            _thread = new Thread(RunLoop);
            _thread.IsBackground = true;
            _thread.Name = "Monitor_BluetoothHeadphones";
            _thread.Start();
        }

        public void Stop(int joinTimeoutMs)
        {
            _running = false;
            try
            {
                if (!_disposed) _wakeEvent.Set();
            }
            catch { }
            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(joinTimeoutMs);
            }
            _disposed = true;
            try
            {
                _wakeEvent.Close();
            }
            catch { }
        }

        public void TriggerRefresh()
        {
            if (_disposed) return;
            _refreshRequested = true;
            try
            {
                _wakeEvent.Set();
            }
            catch { }
        }

        public List<DeviceStatus> GetSnapshots()
        {
            lock (_syncRoot)
            {
                List<DeviceStatus> copy = new List<DeviceStatus>(_orderedSnapshots.Count);
                for (int i = 0; i < _orderedSnapshots.Count; i++)
                {
                    copy.Add(_orderedSnapshots[i].Clone());
                }
                return copy;
            }
        }

        private void Log(string msg)
        {
            if (_logger != null)
            {
                _logger("[bt-audio] " + msg);
            }
        }

        private void RunLoop()
        {
            while (_running)
            {
                bool forced = _refreshRequested;
                _refreshRequested = false;

                try
                {
                    PollOnce(forced);
                }
                catch (Exception ex)
                {
                    Log("蓝牙轮询异常: " + ex.Message);
                }

                _wakeEvent.WaitOne(5000);
            }
        }

        private void PollOnce(bool forceTimestamp)
        {
            Dictionary<string, MacAggregate> map = ScanBluetoothNodes();
            DateTime now = DateTime.Now;
            bool changed = false;

            List<DeviceStatus> nextList = new List<DeviceStatus>();
            HashSet<string> activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, MacAggregate> kv in map)
            {
                MacAggregate agg = kv.Value;
                string rawName = !string.IsNullOrEmpty(agg.RootName) ? agg.RootName : agg.FallbackName;
                if (string.IsNullOrEmpty(rawName))
                {
                    continue;
                }

                bool isKnown = IsKnownHeadphoneName(rawName);
                bool isAudio = agg.HasAudioService || isKnown;
                if (!isAudio)
                {
                    continue;
                }

                int batt = agg.IsConnected ? agg.MinBattery : -1;
                if (!agg.IsConnected && !isKnown)
                {
                    continue;
                }
                if (agg.IsConnected && batt < 0 && !isKnown)
                {
                    continue;
                }

                string key = "bt_" + agg.Mac;
                activeKeys.Add(key);

                string displayName;
                string shortTag;
                DeviceIconKind iconKind;
                string connLabel;
                ClassifyHeadphone(rawName, out displayName, out shortTag, out iconKind, out connLabel);

                string detail;
                if (agg.IsConnected)
                {
                    detail = (batt >= 0) ? "蓝牙已连接 (HFP)" : "蓝牙已连接 · 未上报电量";
                }
                else
                {
                    detail = "蓝牙未连接";
                }

                DeviceStatus prev;
                DeviceStatus next;
                lock (_syncRoot)
                {
                    _byKey.TryGetValue(key, out prev);
                }

                if (prev == null)
                {
                    next = new DeviceStatus();
                    next.Key = key;
                    next.DisplayName = displayName;
                    next.ShortTag = shortTag;
                    next.Category = DeviceCategory.Headphone;
                    next.IconKind = iconKind;
                    next.ConnectionLabel = connLabel;
                    next.DonglePresent = true;
                    next.Online = agg.IsConnected;
                    next.Battery = batt;
                    next.Charging = false;
                    next.LastUpdated = now;
                    next.LastRawHex = agg.Mac;
                    next.StatusDetail = detail;
                    next.DevicePath = agg.RawInstanceHint ?? string.Empty;
                    changed = true;
                    Log(string.Format("发现耳机: {0} ({1}) online={2} batt={3}", displayName, agg.Mac, agg.IsConnected, batt));
                }
                else
                {
                    next = prev.Clone();
                    bool dataChanged = (prev.Online != agg.IsConnected)
                        || (prev.Battery != batt)
                        || !string.Equals(prev.DisplayName, displayName, StringComparison.Ordinal)
                        || !string.Equals(prev.StatusDetail, detail, StringComparison.Ordinal);

                    next.DisplayName = displayName;
                    next.ShortTag = shortTag;
                    next.Category = DeviceCategory.Headphone;
                    next.IconKind = iconKind;
                    next.ConnectionLabel = connLabel;
                    next.DonglePresent = true;
                    next.Online = agg.IsConnected;
                    next.Battery = batt;
                    next.Charging = false;
                    next.LastRawHex = agg.Mac;
                    next.StatusDetail = detail;
                    if (dataChanged || forceTimestamp)
                    {
                        next.LastUpdated = now;
                        changed = true;
                    }
                }

                nextList.Add(next);
            }

            // Sort: online first, then Space Travel 2 Ultra, then W820NB, then key
            nextList.Sort(delegate(DeviceStatus a, DeviceStatus b)
            {
                int cOnline = b.Online.CompareTo(a.Online);
                if (cOnline != 0) return cOnline;
                int pa = GetSortPriority(a.DisplayName);
                int pb = GetSortPriority(b.DisplayName);
                if (pa != pb) return pa.CompareTo(pb);
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });

            lock (_syncRoot)
            {
                if (_byKey.Count != activeKeys.Count)
                {
                    changed = true;
                }
                else
                {
                    foreach (string k in _byKey.Keys)
                    {
                        if (!activeKeys.Contains(k))
                        {
                            changed = true;
                            break;
                        }
                    }
                }

                _byKey.Clear();
                for (int i = 0; i < nextList.Count; i++)
                {
                    _byKey[nextList[i].Key] = nextList[i];
                }
                _orderedSnapshots = nextList;
            }

            if (changed && _onChanged != null)
            {
                _onChanged();
            }
        }

        private static int GetSortPriority(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return 99;
            if (displayName.IndexOf("太空漫游", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
            if (displayName.IndexOf("W820NB", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            return 10;
        }

        private static bool IsKnownHeadphoneName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return false;
            string low = rawName.ToLowerInvariant();
            return low.Contains("space travel")
                || low.Contains("moondrop")
                || low.Contains("w820nb")
                || low.Contains("edifier")
                || low.Contains("漫步者")
                || low.Contains("水月雨");
        }

        private static void ClassifyHeadphone(
            string rawName,
            out string displayName,
            out string shortTag,
            out DeviceIconKind iconKind,
            out string connLabel)
        {
            string low = rawName.ToLowerInvariant();
            if (low.Contains("space travel"))
            {
                displayName = "水月雨 太空漫游 2 Ultra";
                shortTag = "太空漫游2U";
                iconKind = DeviceIconKind.Earbuds;
                connLabel = "蓝牙 · 入耳式";
                return;
            }
            if (low.Contains("w820nb"))
            {
                displayName = "漫步者 W820NB 双金标版";
                shortTag = "W820NB";
                iconKind = DeviceIconKind.Headphones;
                connLabel = "蓝牙 · 头戴式";
                return;
            }

            displayName = rawName.Trim();
            shortTag = displayName.Length > 10 ? displayName.Substring(0, 10) : displayName;
            bool isEarbud = low.Contains("buds") || low.Contains("earbud") || low.Contains("airpods")
                || low.Contains("freebuds") || low.Contains("入耳") || low.Contains("pods");
            iconKind = isEarbud ? DeviceIconKind.Earbuds : DeviceIconKind.Headphones;
            connLabel = isEarbud ? "蓝牙 · 入耳式" : "蓝牙 · 头戴式";
        }

        private static Dictionary<string, MacAggregate> ScanBluetoothNodes()
        {
            Dictionary<string, MacAggregate> map = new Dictionary<string, MacAggregate>(StringComparer.OrdinalIgnoreCase);
            string[] enumerators = new string[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" };

            for (int e = 0; e < enumerators.Length; e++)
            {
                IntPtr devInfo = NativeHid.SetupDiGetClassDevsW(
                    IntPtr.Zero,
                    enumerators[e],
                    IntPtr.Zero,
                    NativeHid.DIGCF_PRESENT | NativeHid.DIGCF_ALLCLASSES);

                if (devInfo == NativeHid.INVALID_HANDLE_VALUE || devInfo == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    uint index = 0;
                    while (true)
                    {
                        NativeHid.SP_DEVINFO_DATA devData = new NativeHid.SP_DEVINFO_DATA();
                        devData.cbSize = (uint)Marshal.SizeOf(typeof(NativeHid.SP_DEVINFO_DATA));
                        if (!NativeHid.SetupDiEnumDeviceInfo(devInfo, index, ref devData))
                        {
                            break;
                        }
                        index++;

                        StringBuilder idBuf = new StringBuilder(512);
                        uint reqSize = 0;
                        if (!NativeHid.SetupDiGetDeviceInstanceIdW(devInfo, ref devData, idBuf, (uint)idBuf.Capacity, out reqSize))
                        {
                            continue;
                        }

                        string instanceId = idBuf.ToString();
                        bool isRoot;
                        string mac = ExtractMacAddress(instanceId, out isRoot);
                        if (string.IsNullOrEmpty(mac))
                        {
                            continue;
                        }

                        MacAggregate agg;
                        if (!map.TryGetValue(mac, out agg))
                        {
                            agg = new MacAggregate();
                            agg.Mac = mac;
                            agg.RawInstanceHint = instanceId;
                            map[mac] = agg;
                        }

                        string friendly = NativeHid.TryGetDeviceStringProperty(devInfo, ref devData, NativeHid.DEVPKEY_Device_FriendlyName);
                        if (string.IsNullOrEmpty(friendly))
                        {
                            friendly = NativeHid.TryGetDeviceStringProperty(devInfo, ref devData, NativeHid.DEVPKEY_Device_DeviceDesc);
                        }

                        if (isRoot)
                        {
                            if (!string.IsNullOrEmpty(friendly))
                            {
                                agg.RootName = friendly;
                            }
                            bool? conn = NativeHid.TryGetDeviceBoolProperty(devInfo, ref devData, NativeHid.DEVPKEY_Device_IsConnected);
                            if (conn.HasValue && conn.Value)
                            {
                                agg.IsConnected = true;
                            }
                        }
                        else
                        {
                            string upper = instanceId.ToUpperInvariant();
                            if (upper.Contains("{0000111E-") || upper.Contains("{0000110B-") || upper.Contains("{00001108-") || upper.Contains("{0000110E-"))
                            {
                                agg.HasAudioService = true;
                            }
                            if (!string.IsNullOrEmpty(friendly) && string.IsNullOrEmpty(agg.FallbackName))
                            {
                                agg.FallbackName = CleanServiceName(friendly);
                            }
                        }

                        int? batt = NativeHid.TryGetDeviceByteProperty(devInfo, ref devData, NativeHid.DEVPKEY_Bluetooth_Battery);
                        if (batt.HasValue && batt.Value >= 0 && batt.Value <= 100)
                        {
                            if (agg.MinBattery < 0 || batt.Value < agg.MinBattery)
                            {
                                agg.MinBattery = batt.Value;
                            }
                        }
                    }
                }
                finally
                {
                    NativeHid.SetupDiDestroyDeviceInfoList(devInfo);
                }
            }

            return map;
        }

        private static string CleanServiceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string s = name.Trim();
            string[] suffixes = new string[]
            {
                " Hands-Free AG",
                " Hands-Free",
                " Avrcp 传输",
                " Avrcp Transport",
                " Stereo"
            };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (s.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(0, s.Length - suffixes[i].Length).Trim();
                }
            }
            return s;
        }

        private static string ExtractMacAddress(string instanceId, out bool isRoot)
        {
            isRoot = false;
            if (string.IsNullOrEmpty(instanceId)) return null;
            string upper = instanceId.ToUpperInvariant();
            string[] parts = upper.Split('\\');
            if (parts.Length < 3) return null;

            string bus = parts[0];
            string hw = parts[1];
            string inst = parts[2];

            if ((bus == "BTHENUM" || bus == "BTHLE") && hw.StartsWith("DEV_", StringComparison.Ordinal))
            {
                string cand = hw.Substring(4);
                if (IsHex12(cand) && cand != "000000000000")
                {
                    isRoot = true;
                    return cand;
                }
            }

            if (bus == "BTHLEDEVICE" && hw.StartsWith("{", StringComparison.Ordinal))
            {
                int idx = hw.LastIndexOf('_');
                if (idx >= 0 && idx + 13 <= hw.Length)
                {
                    string cand = hw.Substring(idx + 1);
                    if (IsHex12(cand) && cand != "000000000000")
                    {
                        return cand;
                    }
                }
            }

            if (bus == "BTHENUM" && hw.StartsWith("{", StringComparison.Ordinal))
            {
                int amp = inst.LastIndexOf('&');
                if (amp >= 0)
                {
                    string tail = inst.Substring(amp + 1);
                    int cIdx = tail.IndexOf("_C", StringComparison.Ordinal);
                    if (cIdx == 12)
                    {
                        string cand = tail.Substring(0, 12);
                        if (IsHex12(cand) && cand != "000000000000")
                        {
                            return cand;
                        }
                    }
                }
            }

            return null;
        }

        private static bool IsHex12(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 12) return false;
            for (int i = 0; i < 12; i++)
            {
                char ch = s[i];
                bool ok = (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F');
                if (!ok) return false;
            }
            return true;
        }
    }
}
