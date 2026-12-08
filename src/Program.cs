using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("有电没")]
[assembly: AssemblyDescription("无线外设电量托盘监控")]
[assembly: AssemblyProduct("有电没")]
[assembly: AssemblyCompany("YouDianMei")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PeripheralBatteryTray
{
    internal static class Program
    {
        private const string AppName = "有电没";
        private const string LegacyAppName = "PeripheralBatteryTray";
        private const string MutexName = "Local\\PeripheralBatteryTray_IN10_GS98";
        private const string RunRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string MouseCloudExe = @"D:\INPHIC 英云\INPHIC 英云.exe";
        private const string MouseHubExe = @"D:\INPHIC HUB\INPHIC.exe";
        private const string KbDriverExe = @"D:\EWEADN GS98\OemDrv.exe";

        private static readonly object LogLock = new object();
        private static string _appDir;
        private static string _logPath;
        private static string _configPath;

        private static bool _lowBatteryAlert = true;
        private static int _lowThreshold = 20;
        private static bool _showDisconnected = false;

        // Each tray slot (outer ring / inner ring / center dot) can hold any device ("" = hidden, "auto" = auto-pick)
        private static string _trayOuterKey = "keyboard";
        private static string _trayInnerKey = "mouse";
        private static string _trayCenterKey = "auto";

        private static InphicIn10Monitor _mouseMon;
        private static EweadnGs98Monitor _kbMon;
        private static BluetoothHeadphoneMonitor _btMon;

        private static NotifyIcon _trayIcon;
        private static Icon _currentIcon;
        private static StatusPopup _popup;
        private static Control _uiInvoker;
        private static System.Windows.Forms.Timer _uiTimer;

        private static readonly HashSet<string> _alertedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static volatile bool _uiUpdatePending;

        [STAThread]
        private static int Main(string[] args)
        {
            NativeHid.SetProcessDPIAware();

            _appDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (string.IsNullOrEmpty(_appDir))
            {
                _appDir = AppDomain.CurrentDomain.BaseDirectory;
            }
            _logPath = Path.Combine(_appDir, "battery_tray.log");
            _configPath = Path.Combine(_appDir, "config.ini");

            if (args != null && args.Length > 0 && string.Equals(args[0], "--probe", StringComparison.OrdinalIgnoreCase))
            {
                return RunProbeMode();
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                LoadConfig();
                Log("程序启动: " + Application.ExecutablePath);

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Log("UI 线程异常: " + (e.Exception != null ? e.Exception.ToString() : "unknown"));
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Log("未捕获异常 (terminating=" + e.IsTerminating + "): " + (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "unknown"));
                };

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                _uiInvoker = new Control();
                _uiInvoker.CreateControl();

                _mouseMon = new InphicIn10Monitor(Log, RequestUiRefresh);
                _kbMon = new EweadnGs98Monitor(Log, RequestUiRefresh);
                _btMon = new BluetoothHeadphoneMonitor(Log, RequestUiRefresh);

                _popup = new StatusPopup(RefreshAll, OpenMouseHub, OpenKbDriver, SetTraySlot);

                _trayIcon = CreateTrayIcon();

                _uiTimer = new System.Windows.Forms.Timer();
                _uiTimer.Interval = 1000;
                _uiTimer.Tick += delegate
                {
                    if (_uiUpdatePending)
                    {
                        _uiUpdatePending = false;
                        UpdateAllUi();
                    }
                };
                _uiTimer.Start();

                SystemEvents.PowerModeChanged += OnPowerModeChanged;

                _mouseMon.Start();
                _kbMon.Start();
                _btMon.Start();
                UpdateAllUi();

                System.Windows.Forms.Timer startupPopupTimer = new System.Windows.Forms.Timer();
                startupPopupTimer.Interval = 2000;
                startupPopupTimer.Tick += delegate
                {
                    startupPopupTimer.Stop();
                    startupPopupTimer.Dispose();
                    ShowPopup();
                };
                startupPopupTimer.Start();

                Application.Run();

                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                Shutdown();
                return 0;
            }
        }

        private static int RunProbeMode()
        {
            NativeHid.AttachConsole(-1);
            string probeLog = Path.Combine(_appDir, "probe.log");
            try
            {
                if (File.Exists(probeLog)) File.Delete(probeLog);
            }
            catch { }

            Action<string> probeWriter = delegate(string msg)
            {
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg;
                try
                {
                    Console.WriteLine(line);
                }
                catch { }
                lock (LogLock)
                {
                    try
                    {
                        File.AppendAllText(probeLog, line + Environment.NewLine);
                    }
                    catch { }
                }
            };

            probeWriter("=== Probe Mode Start ===");
            InphicIn10Monitor mMon = new InphicIn10Monitor(probeWriter, null);
            EweadnGs98Monitor kMon = new EweadnGs98Monitor(probeWriter, null);
            BluetoothHeadphoneMonitor btMon = new BluetoothHeadphoneMonitor(probeWriter, null);
            mMon.Start();
            kMon.Start();
            btMon.Start();

            Thread.Sleep(500);
            kMon.TriggerRefresh();
            btMon.TriggerRefresh();

            for (int i = 0; i < 16; i++)
            {
                Thread.Sleep(500);
                DeviceStatus ms = mMon.GetSnapshot();
                DeviceStatus ks = kMon.GetSnapshot();
                List<DeviceStatus> bts = btMon.GetSnapshots();
                if (ms.Battery >= 0 && ks.DonglePresent && (!ks.Online || ks.Battery >= 0) && bts.Count > 0)
                {
                    break;
                }
            }

            DeviceStatus mFinal = mMon.GetSnapshot();
            DeviceStatus kFinal = kMon.GetSnapshot();
            List<DeviceStatus> btFinal = btMon.GetSnapshots();

            probeWriter(string.Format("RESULT_MOUSE: dongle={0} online={1} battery={2} charging={3} detail=\"{4}\" raw=[{5}]",
                mFinal.DonglePresent, mFinal.Online, mFinal.Battery, mFinal.Charging, mFinal.StatusDetail, mFinal.LastRawHex));
            probeWriter(string.Format("RESULT_KB: dongle={0} online={1} battery={2} charging={3} detail=\"{4}\" raw=[{5}]",
                kFinal.DonglePresent, kFinal.Online, kFinal.Battery, kFinal.Charging, kFinal.StatusDetail, kFinal.LastRawHex));
            for (int i = 0; i < btFinal.Count; i++)
            {
                DeviceStatus hp = btFinal[i];
                probeWriter(string.Format("RESULT_BT_HP: key={0} name=\"{1}\" online={2} battery={3} icon={4} detail=\"{5}\" mac={6}",
                    hp.Key, hp.DisplayName, hp.Online, hp.Battery, hp.IconKind, hp.StatusDetail, hp.LastRawHex));
            }

            mMon.Stop(1500);
            kMon.Stop(1500);
            btMon.Stop(1500);
            probeWriter("=== Probe Mode End ===");
            return 0;
        }

        private static List<DeviceStatus> GatherAllDevices()
        {
            List<DeviceStatus> list = new List<DeviceStatus>();
            if (_kbMon != null) list.Add(_kbMon.GetSnapshot());
            if (_mouseMon != null) list.Add(_mouseMon.GetSnapshot());
            if (_btMon != null)
            {
                List<DeviceStatus> hps = _btMon.GetSnapshots();
                for (int i = 0; i < hps.Count; i++)
                {
                    list.Add(hps[i]);
                }
            }
            return list;
        }

        private static List<DeviceStatus> GatherVisibleDevices()
        {
            List<DeviceStatus> all = GatherAllDevices();
            if (_showDisconnected)
            {
                return all;
            }
            List<DeviceStatus> visible = new List<DeviceStatus>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i].IsConnected)
                {
                    visible.Add(all[i]);
                }
            }
            return visible;
        }

        private static DeviceStatus FindDeviceByKey(IList<DeviceStatus> devices, string key)
        {
            if (devices == null || string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < devices.Count; i++)
            {
                DeviceStatus d = devices[i];
                if (d != null && string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return d;
                }
            }
            return null;
        }

        private static DeviceStatus AutoPickDevice(
            IList<DeviceStatus> devices,
            DeviceCategory preferredCat,
            HashSet<string> usedKeys)
        {
            if (devices == null) return null;
            DeviceStatus firstOnline = null;
            DeviceStatus firstAny = null;
            for (int i = 0; i < devices.Count; i++)
            {
                DeviceStatus d = devices[i];
                if (d == null || d.Category != preferredCat || usedKeys.Contains(d.Key)) continue;
                if (firstAny == null) firstAny = d;
                if (d.Online)
                {
                    if (d.Battery >= 0) return d;
                    if (firstOnline == null) firstOnline = d;
                }
            }
            return firstOnline ?? firstAny;
        }

        private static void ResolveTraySlots(
            IList<DeviceStatus> visibleDevices,
            out DeviceStatus outer,
            out DeviceStatus inner,
            out DeviceStatus center)
        {
            outer = null;
            inner = null;
            center = null;
            HashSet<string> usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Pass 1: resolve explicit key assignments across any device category
            if (!string.IsNullOrEmpty(_trayOuterKey) && !string.Equals(_trayOuterKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                outer = FindDeviceByKey(visibleDevices, _trayOuterKey);
                if (outer != null) usedKeys.Add(outer.Key);
            }
            if (!string.IsNullOrEmpty(_trayInnerKey) && !string.Equals(_trayInnerKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                DeviceStatus cand = FindDeviceByKey(visibleDevices, _trayInnerKey);
                if (cand != null && !usedKeys.Contains(cand.Key))
                {
                    inner = cand;
                    usedKeys.Add(inner.Key);
                }
            }
            if (!string.IsNullOrEmpty(_trayCenterKey) && !string.Equals(_trayCenterKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                DeviceStatus cand = FindDeviceByKey(visibleDevices, _trayCenterKey);
                if (cand != null && !usedKeys.Contains(cand.Key))
                {
                    center = cand;
                    usedKeys.Add(center.Key);
                }
            }

            // Pass 2: resolve "auto" slots using remaining unassigned devices
            if (outer == null && string.Equals(_trayOuterKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                outer = AutoPickDevice(visibleDevices, DeviceCategory.Keyboard, usedKeys);
                if (outer != null) usedKeys.Add(outer.Key);
            }
            if (inner == null && string.Equals(_trayInnerKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                inner = AutoPickDevice(visibleDevices, DeviceCategory.Mouse, usedKeys);
                if (inner != null) usedKeys.Add(inner.Key);
            }
            if (center == null && string.Equals(_trayCenterKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                center = AutoPickDevice(visibleDevices, DeviceCategory.Headphone, usedKeys);
                if (center != null) usedKeys.Add(center.Key);
            }
        }

        private static string GetSlotKey(TraySlot slot)
        {
            if (slot == TraySlot.Outer) return _trayOuterKey;
            if (slot == TraySlot.Inner) return _trayInnerKey;
            if (slot == TraySlot.Center) return _trayCenterKey;
            return string.Empty;
        }

        private static void AssignSlotKey(TraySlot slot, string key)
        {
            string val = key ?? string.Empty;
            if (slot == TraySlot.Outer) _trayOuterKey = val;
            else if (slot == TraySlot.Inner) _trayInnerKey = val;
            else if (slot == TraySlot.Center) _trayCenterKey = val;
        }

        private static void SetTraySlot(string deviceKey, TraySlot targetSlot)
        {
            if (string.IsNullOrEmpty(deviceKey)) return;
            List<DeviceStatus> visible = GatherVisibleDevices();
            DeviceStatus outer, inner, center;
            ResolveTraySlots(visible, out outer, out inner, out center);

            TraySlot oldSlot = TraySlot.None;
            if (outer != null && string.Equals(outer.Key, deviceKey, StringComparison.OrdinalIgnoreCase)) oldSlot = TraySlot.Outer;
            else if (inner != null && string.Equals(inner.Key, deviceKey, StringComparison.OrdinalIgnoreCase)) oldSlot = TraySlot.Inner;
            else if (center != null && string.Equals(center.Key, deviceKey, StringComparison.OrdinalIgnoreCase)) oldSlot = TraySlot.Center;

            if (targetSlot == oldSlot)
            {
                return;
            }

            if (targetSlot == TraySlot.None)
            {
                if (oldSlot != TraySlot.None)
                {
                    AssignSlotKey(oldSlot, string.Empty);
                }
            }
            else
            {
                DeviceStatus displaced = (targetSlot == TraySlot.Outer) ? outer
                    : (targetSlot == TraySlot.Inner) ? inner
                    : center;
                string displacedKey = (displaced != null && !string.Equals(displaced.Key, deviceKey, StringComparison.OrdinalIgnoreCase))
                    ? displaced.Key
                    : string.Empty;

                // If moving between two occupied slots, swap them cleanly instead of dropping the other device.
                if (oldSlot != TraySlot.None)
                {
                    AssignSlotKey(oldSlot, displacedKey);
                }
                AssignSlotKey(targetSlot, deviceKey);
            }

            SaveConfig();
            UpdateAllUi();
        }

        private static NotifyIcon CreateTrayIcon()
        {
            NotifyIcon ni = new NotifyIcon();
            _currentIcon = TrayIcons.CreateConcentricRingIcon(null, null, null);
            ni.Icon = _currentIcon;
            ni.Text = ClampTooltip("有电没: 初始化中...");
            ni.ContextMenu = BuildContextMenu();
            ni.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    TogglePopup();
                }
            };
            ni.DoubleClick += delegate
            {
                ShowPopup();
            };
            ni.Visible = true;
            return ni;
        }

        private static ContextMenu BuildContextMenu()
        {
            ContextMenu menu = new ContextMenu();
            menu.Popup += delegate { SyncMenuChecks(); };

            MenuItem miShow = new MenuItem("显示电量面板");
            miShow.DefaultItem = true;
            miShow.Click += delegate { ShowPopup(); };
            menu.MenuItems.Add(miShow);

            MenuItem miRefresh = new MenuItem("立即刷新");
            miRefresh.Click += delegate { RefreshAll(); };
            menu.MenuItems.Add(miRefresh);

            menu.MenuItems.Add("-");

            MenuItem miLow = new MenuItem("低电量提醒 (<=20%)");
            miLow.Click += delegate { ToggleLowAlert(); };
            menu.MenuItems.Add(miLow);

            MenuItem miShowDisc = new MenuItem("显示未连接设备");
            miShowDisc.Click += delegate { ToggleShowDisconnected(); };
            menu.MenuItems.Add(miShowDisc);

            MenuItem miAuto = new MenuItem("开机自动启动");
            miAuto.Click += delegate { ToggleAutoStart(); };
            menu.MenuItems.Add(miAuto);

            menu.MenuItems.Add("-");

            MenuItem miMouseHub = new MenuItem("打开 INPHIC 驱动");
            miMouseHub.Click += delegate { OpenMouseHub(); };
            menu.MenuItems.Add(miMouseHub);

            MenuItem miKbDrv = new MenuItem("打开 EWEADN GS98 驱动");
            miKbDrv.Click += delegate { OpenKbDriver(); };
            menu.MenuItems.Add(miKbDrv);

            MenuItem miLog = new MenuItem("打开调试日志");
            miLog.Click += delegate { OpenLogFile(); };
            menu.MenuItems.Add(miLog);

            menu.MenuItems.Add("-");

            MenuItem miExit = new MenuItem("退出");
            miExit.Click += delegate { Application.Exit(); };
            menu.MenuItems.Add(miExit);

            return menu;
        }

        private static void SyncMenuChecks()
        {
            bool auto = IsAutoStartEnabled();
            ContextMenu menu = (_trayIcon != null) ? _trayIcon.ContextMenu : null;
            if (menu == null) return;
            foreach (MenuItem mi in menu.MenuItems)
            {
                if (mi.Text.StartsWith("低电量")) mi.Checked = _lowBatteryAlert;
                else if (mi.Text.StartsWith("显示未连接")) mi.Checked = _showDisconnected;
                else if (mi.Text.StartsWith("开机自动启动")) mi.Checked = auto;
            }
        }

        private static void RequestUiRefresh()
        {
            _uiUpdatePending = true;
            if (_uiInvoker != null && _uiInvoker.IsHandleCreated && !_uiInvoker.IsDisposed)
            {
                try
                {
                    _uiInvoker.BeginInvoke((MethodInvoker)delegate
                    {
                        _uiUpdatePending = false;
                        UpdateAllUi();
                    });
                }
                catch { }
            }
        }

        private static void UpdateAllUi()
        {
            if (_mouseMon == null || _kbMon == null || _trayIcon == null)
            {
                return;
            }

            List<DeviceStatus> visible = GatherVisibleDevices();
            DeviceStatus trayOuter, trayInner, trayCenter;
            ResolveTraySlots(visible, out trayOuter, out trayInner, out trayCenter);

            Icon nextIcon = TrayIcons.CreateConcentricRingIcon(trayOuter, trayInner, trayCenter);
            Icon prevIcon = _currentIcon;
            _currentIcon = nextIcon;
            _trayIcon.Icon = nextIcon;
            _trayIcon.Text = ClampTooltip(FormatCombinedTooltip(trayOuter, trayInner, trayCenter));
            _trayIcon.Visible = true;
            if (prevIcon != null) prevIcon.Dispose();

            if (_popup != null && !_popup.IsDisposed)
            {
                _popup.UpdateData(
                    visible,
                    trayOuter != null ? trayOuter.Key : string.Empty,
                    trayInner != null ? trayInner.Key : string.Empty,
                    trayCenter != null ? trayCenter.Key : string.Empty);
            }

            CheckLowBatteryAlerts(visible);
        }

        private static void CheckLowBatteryAlerts(IList<DeviceStatus> devices)
        {
            if (!_lowBatteryAlert || devices == null)
            {
                return;
            }

            for (int i = 0; i < devices.Count; i++)
            {
                CheckDeviceAlert(devices[i], _trayIcon);
            }
        }

        private static void CheckDeviceAlert(DeviceStatus st, NotifyIcon icon)
        {
            if (st == null || string.IsNullOrEmpty(st.Key) || !st.Online || st.Battery < 0)
            {
                return;
            }
            if (st.Charging || st.Battery > _lowThreshold + 5)
            {
                _alertedKeys.Remove(st.Key);
                return;
            }
            if (!st.Charging && st.Battery > 0 && st.Battery <= _lowThreshold && !_alertedKeys.Contains(st.Key))
            {
                _alertedKeys.Add(st.Key);
                if (icon != null && icon.Visible)
                {
                    try
                    {
                        icon.ShowBalloonTip(
                            5000,
                            st.DisplayName + " 电量不足",
                            string.Format("当前剩余电量 {0}%，请及时充电。", st.Battery),
                            ToolTipIcon.Warning);
                    }
                    catch { }
                }
            }
        }

        private static string FormatDevicePart(DeviceStatus st)
        {
            if (st == null) return "未在托盘显示";
            if (!st.DonglePresent) return "未插接收器";
            if (st.Battery >= 0)
            {
                if (st.Online)
                {
                    return st.Battery.ToString() + "%" + (st.Charging ? "(充)" : "");
                }
                return st.Category == DeviceCategory.Headphone
                    ? "未连接"
                    : ("休眠(" + st.Battery.ToString() + "%)");
            }
            if (!st.Online) return st.Category == DeviceCategory.Headphone ? "未连接" : "休眠";
            return st.Category == DeviceCategory.Headphone ? "已连接" : "读取中";
        }

        private static string FormatCombinedTooltip(DeviceStatus outer, DeviceStatus inner, DeviceStatus center)
        {
            List<string> lines = new List<string>();
            if (outer != null) lines.Add("外环 " + outer.ShortTag + ": " + FormatDevicePart(outer));
            if (inner != null) lines.Add("内环 " + inner.ShortTag + ": " + FormatDevicePart(inner));
            if (center != null) lines.Add("中点 " + center.ShortTag + ": " + FormatDevicePart(center));
            if (lines.Count == 0) return "有电没: 暂无已连接设备";
            return string.Join("\n", lines.ToArray());
        }

        private static string ClampTooltip(string text)
        {
            if (string.IsNullOrEmpty(text)) return "有电没";
            if (text.Length > 63) return text.Substring(0, 62) + "…";
            return text;
        }

        private static void TogglePopup()
        {
            if (_popup == null || _popup.IsDisposed) return;
            if (_popup.Visible && !_popup.IsClosing)
            {
                _popup.HideAnimated();
            }
            else if (_popup.WasJustDeactivated())
            {
                // Tray click deactivated the already-open popup just milliseconds ago; keep it closed.
                return;
            }
            else
            {
                ShowPopup();
            }
        }

        private static void ShowPopup()
        {
            if (_popup == null || _popup.IsDisposed) return;
            List<DeviceStatus> visible = GatherVisibleDevices();
            DeviceStatus trayOuter, trayInner, trayCenter;
            ResolveTraySlots(visible, out trayOuter, out trayInner, out trayCenter);

            _popup.UpdateData(
                visible,
                trayOuter != null ? trayOuter.Key : string.Empty,
                trayInner != null ? trayInner.Key : string.Empty,
                trayCenter != null ? trayCenter.Key : string.Empty);
            _popup.PositionNearTray();
            _popup.ShowAnimated();
        }

        private static void RefreshAll()
        {
            Log("用户触发手动刷新");
            if (_mouseMon != null) _mouseMon.TriggerRefresh();
            if (_kbMon != null) _kbMon.TriggerRefresh();
            if (_btMon != null) _btMon.TriggerRefresh();
            RequestUiRefresh();
        }

        private static void ToggleLowAlert()
        {
            _lowBatteryAlert = !_lowBatteryAlert;
            SaveConfig();
        }

        private static void ToggleShowDisconnected()
        {
            _showDisconnected = !_showDisconnected;
            SaveConfig();
            UpdateAllUi();
        }

        private static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
            {
                Log("系统进入待机/休眠");
            }
            else if (e.Mode == PowerModes.Resume)
            {
                Log("系统唤醒，触发设备刷新");
                RefreshAll();
            }
        }

        private static void OpenMouseHub()
        {
            if (File.Exists(MouseCloudExe))
            {
                LaunchExternal(MouseCloudExe, "未找到 INPHIC 英云: " + MouseCloudExe);
                return;
            }
            LaunchExternal(MouseHubExe, "未找到 INPHIC 驱动: " + MouseCloudExe + " / " + MouseHubExe);
        }

        private static void OpenKbDriver()
        {
            LaunchExternal(KbDriverExe, "未找到 EWEADN GS98 驱动: " + KbDriverExe);
        }

        private static void OpenLogFile()
        {
            try
            {
                if (!File.Exists(_logPath)) File.WriteAllText(_logPath, string.Empty);
                Process.Start("notepad.exe", "\"" + _logPath + "\"");
            }
            catch (Exception ex)
            {
                Log("打开日志失败: " + ex.Message);
            }
        }

        private static void LaunchExternal(string exePath, string missingMsg)
        {
            try
            {
                if (!File.Exists(exePath))
                {
                    MessageBox.Show(missingMsg, "有电没", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.WorkingDirectory = Path.GetDirectoryName(exePath);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log("启动程序失败: " + ex.Message);
            }
        }

        private static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName) ?? key.GetValue(LegacyAppName);
                    return val != null && val.ToString().Length > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void ToggleAutoStart()
        {
            try
            {
                bool enable = !IsAutoStartEnabled();
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunRegPath))
                {
                    if (key != null)
                    {
                        key.DeleteValue(LegacyAppName, false);
                        if (enable)
                        {
                            key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                        }
                        else
                        {
                            key.DeleteValue(AppName, false);
                        }
                    }
                }
                Log("开机自启设置为: " + enable);
            }
            catch (Exception ex)
            {
                Log("设置开机自启失败: " + ex.Message);
            }
        }

        private static void LoadConfig()
        {
            try
            {
                if (!File.Exists(_configPath)) return;
                string[] lines = File.ReadAllLines(_configPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("LowBatteryAlert=", StringComparison.OrdinalIgnoreCase))
                    {
                        _lowBatteryAlert = line.EndsWith("1");
                    }
                    else if (line.StartsWith("LowBatteryThreshold=", StringComparison.OrdinalIgnoreCase))
                    {
                        int v;
                        if (int.TryParse(line.Substring(20), out v) && v >= 5 && v <= 50)
                        {
                            _lowThreshold = v;
                        }
                    }
                    else if (line.StartsWith("ShowDisconnected=", StringComparison.OrdinalIgnoreCase))
                    {
                        _showDisconnected = line.EndsWith("1");
                    }
                    else if (line.StartsWith("TrayOuterKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayOuterKey = line.Substring(13).Trim();
                    }
                    else if (line.StartsWith("TrayInnerKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayInnerKey = line.Substring(13).Trim();
                    }
                    else if (line.StartsWith("TrayCenterKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayCenterKey = line.Substring(14).Trim();
                    }
                    else if (line.StartsWith("TrayKeyboardKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayOuterKey = line.Substring(16).Trim();
                    }
                    else if (line.StartsWith("TrayMouseKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayInnerKey = line.Substring(13).Trim();
                    }
                    else if (line.StartsWith("TrayHeadphoneKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayCenterKey = line.Substring(17).Trim();
                    }
                }
            }
            catch { }
        }

        private static void SaveConfig()
        {
            try
            {
                string content = string.Format(
                    "[Settings]{0}LowBatteryAlert={1}{0}LowBatteryThreshold={2}{0}ShowDisconnected={3}{0}TrayOuterKey={4}{0}TrayInnerKey={5}{0}TrayCenterKey={6}{0}",
                    Environment.NewLine,
                    _lowBatteryAlert ? 1 : 0,
                    _lowThreshold,
                    _showDisconnected ? 1 : 0,
                    _trayOuterKey ?? string.Empty,
                    _trayInnerKey ?? string.Empty,
                    _trayCenterKey ?? string.Empty);
                File.WriteAllText(_configPath, content);
            }
            catch { }
        }

        private static void Log(string msg)
        {
            lock (LogLock)
            {
                try
                {
                    if (File.Exists(_logPath))
                    {
                        FileInfo fi = new FileInfo(_logPath);
                        if (fi.Length > 512 * 1024)
                        {
                            File.WriteAllText(_logPath, string.Empty);
                        }
                    }
                    File.AppendAllText(_logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + Environment.NewLine);
                }
                catch { }
            }
        }

        private static void Shutdown()
        {
            Log("程序退出");
            if (_uiTimer != null)
            {
                _uiTimer.Stop();
                _uiTimer.Dispose();
            }
            if (_mouseMon != null) _mouseMon.Stop(1500);
            if (_kbMon != null) _kbMon.Stop(1500);
            if (_btMon != null) _btMon.Stop(1500);

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_currentIcon != null) _currentIcon.Dispose();
            if (_popup != null && !_popup.IsDisposed) _popup.Dispose();
            if (_uiInvoker != null && !_uiInvoker.IsDisposed) _uiInvoker.Dispose();
        }
    }
}
