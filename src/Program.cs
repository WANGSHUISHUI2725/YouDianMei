using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PeripheralBatteryTray
{
    internal static class Program
    {
        private const string AppName = "PeripheralBatteryTray";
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

        // Each category displays at most 1 device in the tray icon ("" = hidden, "auto" = auto-pick)
        private static string _trayKbKey = "keyboard";
        private static string _trayMouseKey = "mouse";
        private static string _trayHeadphoneKey = "auto";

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

                _popup = new StatusPopup(RefreshAll, OpenMouseHub, OpenKbDriver, ToggleTrayDevice);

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

        private static DeviceStatus ResolveTraySelection(IList<DeviceStatus> allDevices, DeviceCategory cat, string selectedKey)
        {
            if (allDevices == null || string.IsNullOrEmpty(selectedKey))
            {
                return null;
            }

            if (!string.Equals(selectedKey, "auto", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < allDevices.Count; i++)
                {
                    DeviceStatus d = allDevices[i];
                    if (d != null && d.Category == cat && string.Equals(d.Key, selectedKey, StringComparison.OrdinalIgnoreCase))
                    {
                        return d;
                    }
                }
            }

            // Auto-select best candidate in category (max 1 per category): online with battery > online > first
            DeviceStatus firstOnline = null;
            DeviceStatus firstAny = null;
            for (int i = 0; i < allDevices.Count; i++)
            {
                DeviceStatus d = allDevices[i];
                if (d == null || d.Category != cat) continue;
                if (firstAny == null) firstAny = d;
                if (d.Online)
                {
                    if (d.Battery >= 0) return d;
                    if (firstOnline == null) firstOnline = d;
                }
            }
            return firstOnline ?? firstAny;
        }

        private static void ToggleTrayDevice(DeviceCategory cat, string deviceKey)
        {
            if (string.IsNullOrEmpty(deviceKey)) return;
            List<DeviceStatus> all = GatherAllDevices();

            if (cat == DeviceCategory.Keyboard)
            {
                DeviceStatus cur = ResolveTraySelection(all, DeviceCategory.Keyboard, _trayKbKey);
                _trayKbKey = (cur != null && string.Equals(cur.Key, deviceKey, StringComparison.OrdinalIgnoreCase))
                    ? string.Empty
                    : deviceKey;
            }
            else if (cat == DeviceCategory.Mouse)
            {
                DeviceStatus cur = ResolveTraySelection(all, DeviceCategory.Mouse, _trayMouseKey);
                _trayMouseKey = (cur != null && string.Equals(cur.Key, deviceKey, StringComparison.OrdinalIgnoreCase))
                    ? string.Empty
                    : deviceKey;
            }
            else if (cat == DeviceCategory.Headphone)
            {
                DeviceStatus cur = ResolveTraySelection(all, DeviceCategory.Headphone, _trayHeadphoneKey);
                _trayHeadphoneKey = (cur != null && string.Equals(cur.Key, deviceKey, StringComparison.OrdinalIgnoreCase))
                    ? string.Empty
                    : deviceKey;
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

            List<DeviceStatus> all = GatherAllDevices();
            DeviceStatus trayKb = ResolveTraySelection(all, DeviceCategory.Keyboard, _trayKbKey);
            DeviceStatus trayMouse = ResolveTraySelection(all, DeviceCategory.Mouse, _trayMouseKey);
            DeviceStatus trayHp = ResolveTraySelection(all, DeviceCategory.Headphone, _trayHeadphoneKey);

            Icon nextIcon = TrayIcons.CreateConcentricRingIcon(trayKb, trayMouse, trayHp);
            Icon prevIcon = _currentIcon;
            _currentIcon = nextIcon;
            _trayIcon.Icon = nextIcon;
            _trayIcon.Text = ClampTooltip(FormatCombinedTooltip(trayKb, trayMouse, trayHp));
            _trayIcon.Visible = true;
            if (prevIcon != null) prevIcon.Dispose();

            if (_popup != null && !_popup.IsDisposed)
            {
                _popup.UpdateData(
                    all,
                    trayKb != null ? trayKb.Key : string.Empty,
                    trayMouse != null ? trayMouse.Key : string.Empty,
                    trayHp != null ? trayHp.Key : string.Empty);
            }

            CheckLowBatteryAlerts(all);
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

        private static string FormatCombinedTooltip(DeviceStatus kb, DeviceStatus mouse, DeviceStatus hp)
        {
            List<string> lines = new List<string>();
            if (kb != null) lines.Add("外环 键盘" + kb.ShortTag + ": " + FormatDevicePart(kb));
            if (mouse != null) lines.Add("内环 鼠标" + mouse.ShortTag + ": " + FormatDevicePart(mouse));
            if (hp != null) lines.Add("中点 " + hp.ShortTag + ": " + FormatDevicePart(hp));
            if (lines.Count == 0) return "有电没: 未选择托盘设备";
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
            if (_popup.Visible)
            {
                _popup.Hide();
            }
            else
            {
                ShowPopup();
            }
        }

        private static void ShowPopup()
        {
            if (_popup == null || _popup.IsDisposed) return;
            List<DeviceStatus> all = GatherAllDevices();
            DeviceStatus trayKb = ResolveTraySelection(all, DeviceCategory.Keyboard, _trayKbKey);
            DeviceStatus trayMouse = ResolveTraySelection(all, DeviceCategory.Mouse, _trayMouseKey);
            DeviceStatus trayHp = ResolveTraySelection(all, DeviceCategory.Headphone, _trayHeadphoneKey);

            _popup.UpdateData(
                all,
                trayKb != null ? trayKb.Key : string.Empty,
                trayMouse != null ? trayMouse.Key : string.Empty,
                trayHp != null ? trayHp.Key : string.Empty);
            _popup.PositionNearTray();
            _popup.Show();
            _popup.Activate();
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
                    object val = key.GetValue(AppName);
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
                    else if (line.StartsWith("TrayKeyboardKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayKbKey = line.Substring(16).Trim();
                    }
                    else if (line.StartsWith("TrayMouseKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayMouseKey = line.Substring(13).Trim();
                    }
                    else if (line.StartsWith("TrayHeadphoneKey=", StringComparison.OrdinalIgnoreCase))
                    {
                        _trayHeadphoneKey = line.Substring(17).Trim();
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
                    "[Settings]{0}LowBatteryAlert={1}{0}LowBatteryThreshold={2}{0}TrayKeyboardKey={3}{0}TrayMouseKey={4}{0}TrayHeadphoneKey={5}{0}",
                    Environment.NewLine,
                    _lowBatteryAlert ? 1 : 0,
                    _lowThreshold,
                    _trayKbKey ?? string.Empty,
                    _trayMouseKey ?? string.Empty,
                    _trayHeadphoneKey ?? string.Empty);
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
