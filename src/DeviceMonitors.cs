using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PeripheralBatteryTray
{
    public enum DeviceCategory
    {
        Keyboard = 0,
        Mouse = 1,
        Headphone = 2
    }

    public enum TraySlot
    {
        None = 0,
        Outer = 1,
        Inner = 2,
        Center = 3
    }

    public enum DeviceIconKind
    {
        Keyboard = 0,
        Mouse = 1,
        Headphones = 2,
        Earbuds = 3
    }

    public sealed class DeviceStatus
    {
        public string Key;
        public string DisplayName;
        public string ShortTag;
        public DeviceCategory Category;
        public DeviceIconKind IconKind;
        public string ConnectionLabel;
        public bool DonglePresent;
        public bool Online;
        public int Battery;
        public bool Charging;
        public DateTime LastUpdated;
        public string LastRawHex;
        public string StatusDetail;
        public string DevicePath;

        public bool IsConnected
        {
            get { return Category == DeviceCategory.Headphone ? Online : DonglePresent; }
        }

        public DeviceStatus Clone()
        {
            DeviceStatus copy = new DeviceStatus();
            copy.Key = this.Key;
            copy.DisplayName = this.DisplayName;
            copy.ShortTag = this.ShortTag;
            copy.Category = this.Category;
            copy.IconKind = this.IconKind;
            copy.ConnectionLabel = this.ConnectionLabel;
            copy.DonglePresent = this.DonglePresent;
            copy.Online = this.Online;
            copy.Battery = this.Battery;
            copy.Charging = this.Charging;
            copy.LastUpdated = this.LastUpdated;
            copy.LastRawHex = this.LastRawHex;
            copy.StatusDetail = this.StatusDetail;
            copy.DevicePath = this.DevicePath;
            return copy;
        }
    }

    public abstract class BaseHidMonitor
    {
        protected readonly object SyncRoot = new object();
        protected readonly DeviceStatus State;
        protected readonly Action<string> Logger;
        protected readonly Action OnChanged;

        private Thread _thread;
        protected volatile bool Running;
        protected volatile bool RefreshRequested;

        protected BaseHidMonitor(string key, string displayName, string shortTag, Action<string> logger, Action onChanged)
        {
            State = new DeviceStatus();
            State.Key = key;
            State.DisplayName = displayName;
            State.ShortTag = shortTag;
            State.Battery = -1;
            State.LastUpdated = DateTime.MinValue;
            State.LastRawHex = string.Empty;
            State.StatusDetail = "初始化中";
            State.DevicePath = string.Empty;
            Logger = logger;
            OnChanged = onChanged;
        }

        public void Start()
        {
            if (_thread != null)
            {
                return;
            }
            Running = true;
            _thread = new Thread(RunLoop);
            _thread.IsBackground = true;
            _thread.Name = "Monitor_" + State.Key;
            _thread.Start();
        }

        public void Stop(int joinTimeoutMs)
        {
            Running = false;
            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(joinTimeoutMs);
            }
        }

        public void TriggerRefresh()
        {
            RefreshRequested = true;
        }

        public DeviceStatus GetSnapshot()
        {
            lock (SyncRoot)
            {
                return State.Clone();
            }
        }

        protected void Log(string msg)
        {
            if (Logger != null)
            {
                Logger(string.Format("[{0}] {1}", State.Key, msg));
            }
        }

        protected void NotifyChanged()
        {
            if (OnChanged != null)
            {
                OnChanged();
            }
        }

        protected static string ToHex(byte[] buf, int len)
        {
            if (buf == null || len <= 0)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(len * 3);
            for (int i = 0; i < len; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.AppendFormat("{0:X2}", buf[i]);
            }
            return sb.ToString();
        }

        protected abstract void RunLoop();
    }

    public sealed class InphicIn10Monitor : BaseHidMonitor
    {
        private const ushort InxSeVid = 0x32C2;
        private const ushort InxSePid = 0x0027;
        private const ushort InxSeUsagePage = 0xFF0F;

        private static readonly ushort[][] Candidates = new ushort[][]
        {
            new ushort[] { 0x1D57, 0xFA65 },
            new ushort[] { 0x1D57, 0xFA60 }
        };

        private static bool IsValidTypeCode(byte b)
        {
            return b == 0x95 || b == 0x90 || b == 0x93 || b == 0x99 || b == 0x98 || b == 0x73;
        }

        public InphicIn10Monitor(Action<string> logger, Action onChanged)
            : base("mouse", "英菲克 INX SE 鼠标", "INX SE", logger, onChanged)
        {
            State.Category = DeviceCategory.Mouse;
            State.IconKind = DeviceIconKind.Mouse;
            State.ConnectionLabel = "2.4G";
        }

        protected override void RunLoop()
        {
            while (Running)
            {
                try
                {
                    HidDeviceInfo target = null;
                    bool isInxSe = false;

                    List<HidDeviceInfo> inxFound = NativeHid.EnumerateInterfaces(InxSeVid, InxSePid, InxSeUsagePage);
                    if (inxFound.Count > 0)
                    {
                        target = inxFound[0];
                        isInxSe = true;
                    }
                    else
                    {
                        for (int i = 0; i < Candidates.Length; i++)
                        {
                            List<HidDeviceInfo> found = NativeHid.EnumerateInterfaces(Candidates[i][0], Candidates[i][1], 0x000A);
                            if (found.Count > 0)
                            {
                                target = found[0];
                                break;
                            }
                        }
                    }

                    if (target == null)
                    {
                        bool changed = false;
                        lock (SyncRoot)
                        {
                            if (State.DonglePresent || State.Online || State.StatusDetail != "未检测到接收器")
                            {
                                State.DonglePresent = false;
                                State.Online = false;
                                State.StatusDetail = "未检测到接收器";
                                State.DevicePath = string.Empty;
                                changed = true;
                            }
                        }
                        if (changed) NotifyChanged();
                        SleepInterruptible(3000);
                        continue;
                    }

                    lock (SyncRoot)
                    {
                        State.DisplayName = isInxSe ? "英菲克 INX SE 鼠标" : "英菲克 IN10 鼠标";
                        State.ShortTag = isInxSe ? "INX SE" : "IN10";
                        State.ConnectionLabel = isInxSe ? "2.4G" : "2.4G 8K";
                        State.DonglePresent = true;
                        State.DevicePath = target.Path;
                        if (!State.Online)
                        {
                            State.StatusDetail = isInxSe ? "检测连接中" : "等待鼠标上报";
                        }
                    }
                    Log(string.Format("发现接口 {0:X4}:{1:X4} UP=0x{2:X4} InLen={3} OutLen={4} Path={5}",
                        target.Vid, target.Pid, target.UsagePage, target.InputLength, target.OutputLength, target.Path));
                    NotifyChanged();

                    if (isInxSe)
                    {
                        ReadInxSeLoop(target);
                    }
                    else
                    {
                        ReadDeviceLoop(target);
                    }

                    if (Running)
                    {
                        SleepInterruptible(2000);
                    }
                }
                catch (Exception ex)
                {
                    Log("鼠标监控循环异常: " + ex.Message);
                    if (Running)
                    {
                        SleepInterruptible(3000);
                    }
                }
            }
        }

        private void ReadInxSeLoop(HidDeviceInfo dev)
        {
            IntPtr h = NativeHid.CreateFileW(
                dev.Path,
                NativeHid.GENERIC_READ | NativeHid.GENERIC_WRITE,
                NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeHid.OPEN_EXISTING,
                NativeHid.FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);

            if (h == NativeHid.INVALID_HANDLE_VALUE || h == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                Log("打开 INX SE HID 失败 err=" + err);
                lock (SyncRoot)
                {
                    State.Online = false;
                    State.StatusDetail = "打开接口失败 (" + err + ")";
                }
                NotifyChanged();
                return;
            }

            IntPtr evRead = NativeHid.CreateEventW(IntPtr.Zero, true, false, null);
            IntPtr evWrite = NativeHid.CreateEventW(IntPtr.Zero, true, false, null);
            IntPtr ovReadPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeHid.OVERLAPPED)));
            IntPtr ovWritePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeHid.OVERLAPPED)));
            int inLen = dev.InputLength > 0 ? dev.InputLength : 32;
            int outLen = dev.OutputLength > 0 ? dev.OutputLength : 16;
            IntPtr rbufPtr = Marshal.AllocHGlobal(inLen);
            IntPtr wbufPtr = Marshal.AllocHGlobal(outLen);
            byte[] rbuf = new byte[inLen];
            byte[] queryCmd = new byte[outLen];
            queryCmd[0] = 0x0E;
            queryCmd[1] = 0x20;

            DateTime lastQueryAt = DateTime.MinValue;
            bool readArmed = false;

            try
            {
                while (Running)
                {
                    if (!readArmed)
                    {
                        NativeHid.OVERLAPPED ovR = new NativeHid.OVERLAPPED();
                        ovR.hEvent = evRead;
                        Marshal.StructureToPtr(ovR, ovReadPtr, false);
                        NativeHid.ResetEvent(evRead);

                        int dummyRead = 0;
                        bool okR = NativeHid.ReadFile(h, rbufPtr, inLen, out dummyRead, ovReadPtr);
                        int errR = Marshal.GetLastWin32Error();
                        if (okR)
                        {
                            if (dummyRead > 0)
                            {
                                int copyLen = Math.Min(dummyRead, inLen);
                                Marshal.Copy(rbufPtr, rbuf, 0, copyLen);
                                ProcessInxSePacket(rbuf, copyLen);
                            }
                            continue;
                        }
                        if (errR != NativeHid.ERROR_IO_PENDING)
                        {
                            Log("INX SE ReadFile 失败 err=" + errR);
                            break;
                        }
                        readArmed = true;
                    }

                    DateTime now = DateTime.Now;
                    if (RefreshRequested)
                    {
                        RefreshRequested = false;
                        lastQueryAt = DateTime.MinValue;
                    }

                    if (lastQueryAt == DateTime.MinValue || (now - lastQueryAt).TotalSeconds >= 15.0)
                    {
                        lastQueryAt = now;
                        if (!WriteInxSePacket(h, evWrite, ovWritePtr, wbufPtr, queryCmd))
                        {
                            break;
                        }
                    }

                    uint rc = NativeHid.WaitForSingleObject(evRead, 500);
                    if (rc == NativeHid.WAIT_OBJECT_0)
                    {
                        int read = 0;
                        readArmed = false;
                        if (!NativeHid.GetOverlappedResult(h, ovReadPtr, out read, false))
                        {
                            int oerr = Marshal.GetLastWin32Error();
                            Log("INX SE GetOverlappedResult 失败 err=" + oerr);
                            break;
                        }
                        if (read > 0)
                        {
                            int copyLen = Math.Min(read, inLen);
                            Marshal.Copy(rbufPtr, rbuf, 0, copyLen);
                            ProcessInxSePacket(rbuf, copyLen);
                        }
                    }
                    else if (rc != NativeHid.WAIT_TIMEOUT)
                    {
                        Log("INX SE WaitForSingleObject 异常 rc=" + rc);
                        break;
                    }
                }
            }
            finally
            {
                if (readArmed)
                {
                    NativeHid.CancelIoEx(h, ovReadPtr);
                    int cancelledBytes = 0;
                    NativeHid.GetOverlappedResult(h, ovReadPtr, out cancelledBytes, true);
                }
                Marshal.FreeHGlobal(rbufPtr);
                Marshal.FreeHGlobal(wbufPtr);
                Marshal.FreeHGlobal(ovReadPtr);
                Marshal.FreeHGlobal(ovWritePtr);
                NativeHid.CloseHandle(evRead);
                NativeHid.CloseHandle(evWrite);
                NativeHid.CloseHandle(h);
            }
        }

        private bool WriteInxSePacket(IntPtr h, IntPtr evWrite, IntPtr ovWritePtr, IntPtr wbufPtr, byte[] pkt)
        {
            NativeHid.OVERLAPPED ovW = new NativeHid.OVERLAPPED();
            ovW.hEvent = evWrite;
            Marshal.StructureToPtr(ovW, ovWritePtr, false);
            NativeHid.ResetEvent(evWrite);
            Marshal.Copy(pkt, 0, wbufPtr, pkt.Length);

            int written = 0;
            bool ok = NativeHid.WriteFile(h, wbufPtr, pkt.Length, out written, ovWritePtr);
            int err = Marshal.GetLastWin32Error();
            if (!ok)
            {
                if (err != NativeHid.ERROR_IO_PENDING)
                {
                    Log("INX SE WriteFile 失败 err=" + err);
                    return false;
                }
                uint rc = NativeHid.WaitForSingleObject(evWrite, 1000);
                if (rc != NativeHid.WAIT_OBJECT_0)
                {
                    NativeHid.CancelIoEx(h, ovWritePtr);
                    int cancelledWritten = 0;
                    NativeHid.GetOverlappedResult(h, ovWritePtr, out cancelledWritten, true);
                    Log("INX SE WriteFile 超时");
                    return true;
                }
                if (!NativeHid.GetOverlappedResult(h, ovWritePtr, out written, false))
                {
                    Log("INX SE WriteFile GetOverlappedResult 失败 err=" + Marshal.GetLastWin32Error());
                    return false;
                }
            }
            return true;
        }

        private void ProcessInxSePacket(byte[] buf, int read)
        {
            // OM6239 DongleDriver CMD_GetDeviceInfo (0x0E 0x20):
            // resp[8] bit7=Charge, bits0-6=Battery(0-100); resp[9] bit7=Mouse Online
            if (read >= 10 && buf[0] == 0x0E && buf[1] == 0x20)
            {
                bool online = (buf[9] & 0x80) != 0;
                bool isCharging = (buf[8] & 0x80) != 0;
                int level = buf[8] & 0x7F;
                bool effectiveOnline = online || isCharging;
                bool hasValidLevel = (level > 0 && level <= 100) || (effectiveOnline && level == 0);
                string hex = ToHex(buf, Math.Min(read, 16));
                DateTime now = DateTime.Now;

                bool significantChange = false;
                int loggedBatt;
                lock (SyncRoot)
                {
                    int nextBattery = hasValidLevel ? level : State.Battery;
                    string nextDetail = effectiveOnline
                        ? (isCharging ? "充电中 (2.4G)" : "在线 (2.4G)")
                        : "已休眠 / 断开";
                    if (!State.DonglePresent || State.Online != effectiveOnline || State.Battery != nextBattery
                        || State.Charging != isCharging || State.StatusDetail != nextDetail)
                    {
                        significantChange = true;
                    }
                    State.DonglePresent = true;
                    State.Online = effectiveOnline;
                    State.Battery = nextBattery;
                    State.Charging = isCharging;
                    State.LastUpdated = now;
                    State.LastRawHex = hex;
                    State.StatusDetail = nextDetail;
                    loggedBatt = State.Battery;
                }

                if (significantChange)
                {
                    Log(string.Format("INX SE 上报: online={0} battery={1}% charging={2} raw=[{3}]",
                        effectiveOnline, loggedBatt, isCharging, hex));
                }
                NotifyChanged();
            }
        }

        private void ReadDeviceLoop(HidDeviceInfo dev)
        {
            IntPtr h = NativeHid.CreateFileW(
                dev.Path,
                NativeHid.GENERIC_READ | NativeHid.GENERIC_WRITE,
                NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeHid.OPEN_EXISTING,
                NativeHid.FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);

            if (h == NativeHid.INVALID_HANDLE_VALUE || h == IntPtr.Zero)
            {
                h = NativeHid.CreateFileW(
                    dev.Path,
                    NativeHid.GENERIC_READ,
                    NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    NativeHid.OPEN_EXISTING,
                    NativeHid.FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);
            }

            if (h == NativeHid.INVALID_HANDLE_VALUE || h == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                Log("打开鼠标 HID 失败 err=" + err);
                lock (SyncRoot)
                {
                    State.Online = false;
                    State.StatusDetail = "打开接口失败 (" + err + ")";
                }
                NotifyChanged();
                return;
            }

            IntPtr ev = NativeHid.CreateEventW(IntPtr.Zero, true, false, null);
            IntPtr ovPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeHid.OVERLAPPED)));
            int bufSize = Math.Max(dev.InputLength, 16);
            int readLen = dev.InputLength > 0 ? dev.InputLength : 5;
            IntPtr bufPtr = Marshal.AllocHGlobal(bufSize);
            byte[] buf = new byte[bufSize];
            DateTime lastPacketAt = DateTime.MinValue;
            bool readArmed = false;

            try
            {
                while (Running)
                {
                    if (!readArmed)
                    {
                        NativeHid.OVERLAPPED ov = new NativeHid.OVERLAPPED();
                        ov.hEvent = ev;
                        Marshal.StructureToPtr(ov, ovPtr, false);
                        NativeHid.ResetEvent(ev);

                        int dummyRead = 0;
                        bool ok = NativeHid.ReadFile(h, bufPtr, readLen, out dummyRead, ovPtr);
                        int err = Marshal.GetLastWin32Error();
                        if (ok)
                        {
                            if (dummyRead > 0)
                            {
                                int copyLen = Math.Min(dummyRead, bufSize);
                                Marshal.Copy(bufPtr, buf, 0, copyLen);
                                ProcessMousePacket(buf, copyLen, ref lastPacketAt);
                            }
                            continue;
                        }
                        if (err != NativeHid.ERROR_IO_PENDING)
                        {
                            Log("ReadFile 失败 err=" + err);
                            break;
                        }
                        readArmed = true;
                    }

                    uint rc = NativeHid.WaitForSingleObject(ev, 500);
                    if (rc == NativeHid.WAIT_TIMEOUT)
                    {
                        CheckOfflineTimeout(lastPacketAt);
                        if (RefreshRequested)
                        {
                            RefreshRequested = false;
                            NotifyChanged();
                        }
                        continue;
                    }
                    if (rc != NativeHid.WAIT_OBJECT_0)
                    {
                        Log("鼠标 WaitForSingleObject 异常 rc=" + rc);
                        break;
                    }

                    int read = 0;
                    readArmed = false;
                    if (!NativeHid.GetOverlappedResult(h, ovPtr, out read, false))
                    {
                        int oerr = Marshal.GetLastWin32Error();
                        Log("GetOverlappedResult 失败 err=" + oerr);
                        break;
                    }

                    if (read > 0)
                    {
                        int copyLen = Math.Min(read, bufSize);
                        Marshal.Copy(bufPtr, buf, 0, copyLen);
                        ProcessMousePacket(buf, copyLen, ref lastPacketAt);
                    }

                    if (RefreshRequested)
                    {
                        RefreshRequested = false;
                        NotifyChanged();
                    }
                }
            }
            finally
            {
                if (readArmed)
                {
                    NativeHid.CancelIoEx(h, ovPtr);
                    int cancelledBytes = 0;
                    NativeHid.GetOverlappedResult(h, ovPtr, out cancelledBytes, true);
                }
                Marshal.FreeHGlobal(bufPtr);
                Marshal.FreeHGlobal(ovPtr);
                NativeHid.CloseHandle(ev);
                NativeHid.CloseHandle(h);
            }
        }

        private void ProcessMousePacket(byte[] buf, int read, ref DateTime lastPacketAt)
        {
            if (read >= 5 && buf[0] == 0x03 && IsValidTypeCode(buf[1]) && (buf[2] == 0x40 || buf[2] == 0x41))
            {
                int charge = buf[3];
                int level = buf[4];
                if (level >= 0 && level <= 100)
                {
                    bool isCharging = (charge == 2 || charge == 3);
                    string hex = ToHex(buf, read);
                    DateTime now = DateTime.Now;
                    lastPacketAt = now;

                    bool significantChange = false;
                    lock (SyncRoot)
                    {
                        if (!State.Online || State.Battery != level || State.Charging != isCharging)
                        {
                            significantChange = true;
                        }
                        State.DonglePresent = true;
                        State.Online = true;
                        State.Battery = level;
                        State.Charging = isCharging;
                        State.LastUpdated = now;
                        State.LastRawHex = hex;
                        State.StatusDetail = isCharging ? "充电中 (2.4G)" : "在线 (2.4G)";
                    }

                    if (significantChange)
                    {
                        Log(string.Format("上报电量 {0}% charging={1} raw=[{2}]", level, isCharging, hex));
                    }
                    NotifyChanged();
                }
            }
        }

        private void CheckOfflineTimeout(DateTime lastPacketAt)
        {
            if (lastPacketAt == DateTime.MinValue)
            {
                return;
            }
            if ((DateTime.Now - lastPacketAt).TotalSeconds >= 10.0)
            {
                bool changed = false;
                lock (SyncRoot)
                {
                    if (State.Online)
                    {
                        State.Online = false;
                        State.Charging = false;
                        State.StatusDetail = "已休眠 / 断开";
                        changed = true;
                    }
                }
                if (changed)
                {
                    Log("鼠标超过 10 秒未上报，判定为休眠/断开");
                    NotifyChanged();
                }
            }
        }

        private void SleepInterruptible(int ms)
        {
            int waited = 0;
            while (Running && waited < ms)
            {
                if (RefreshRequested)
                {
                    RefreshRequested = false;
                    return;
                }
                Thread.Sleep(250);
                waited += 250;
            }
        }
    }

    public sealed class EweadnGs98Monitor : BaseHidMonitor
    {
        private const ushort TargetVid = 0x3554;
        private const ushort TargetPid = 0xFA09;
        private const ushort TargetUsagePage = 0xFF02;

        public EweadnGs98Monitor(Action<string> logger, Action onChanged)
            : base("keyboard", "前行者 GS98 键盘", "GS98", logger, onChanged)
        {
            State.Category = DeviceCategory.Keyboard;
            State.IconKind = DeviceIconKind.Keyboard;
            State.ConnectionLabel = "2.4G";
        }

        private static byte[] BuildPacket(byte cmd)
        {
            byte[] pkt = new byte[20];
            pkt[0] = 0x13;
            pkt[1] = cmd;
            pkt[2] = 0x01;
            pkt[3] = 0x00;
            pkt[4] = 0x00;
            int sum = 0;
            for (int i = 0; i < 19; i++)
            {
                sum += pkt[i];
            }
            pkt[19] = (byte)(sum & 0xFF);
            return pkt;
        }

        private static bool ValidateChecksum(byte[] buf, int len)
        {
            if (buf == null || len < 20 || buf[0] != 0x13)
            {
                return false;
            }
            int sum = 0;
            for (int i = 0; i < 19; i++)
            {
                sum += buf[i];
            }
            return (byte)(sum & 0xFF) == buf[19];
        }

        protected override void RunLoop()
        {
            while (Running)
            {
                try
                {
                    List<HidDeviceInfo> found = NativeHid.EnumerateInterfaces(TargetVid, TargetPid, TargetUsagePage);
                    if (found.Count == 0)
                    {
                        bool changed = false;
                        lock (SyncRoot)
                        {
                            if (State.DonglePresent || State.Online || State.StatusDetail != "未检测到接收器")
                            {
                                State.DonglePresent = false;
                                State.Online = false;
                                State.StatusDetail = "未检测到接收器";
                                State.DevicePath = string.Empty;
                                changed = true;
                            }
                        }
                        if (changed) NotifyChanged();
                        SleepInterruptible(3000);
                        continue;
                    }

                    HidDeviceInfo target = found[0];
                    lock (SyncRoot)
                    {
                        State.DonglePresent = true;
                        State.DevicePath = target.Path;
                        if (!State.Online)
                        {
                            State.StatusDetail = "检测连接中";
                        }
                    }
                    Log(string.Format("发现接口 {0:X4}:{1:X4} UP=0x{2:X4} In={3} Out={4} Path={5}",
                        target.Vid, target.Pid, target.UsagePage, target.InputLength, target.OutputLength, target.Path));
                    NotifyChanged();

                    ReadAndPollLoop(target);

                    if (Running)
                    {
                        SleepInterruptible(2000);
                    }
                }
                catch (Exception ex)
                {
                    Log("键盘监控循环异常: " + ex.Message);
                    if (Running)
                    {
                        SleepInterruptible(3000);
                    }
                }
            }
        }

        private void ReadAndPollLoop(HidDeviceInfo dev)
        {
            IntPtr h = NativeHid.CreateFileW(
                dev.Path,
                NativeHid.GENERIC_READ | NativeHid.GENERIC_WRITE,
                NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeHid.OPEN_EXISTING,
                NativeHid.FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);

            if (h == NativeHid.INVALID_HANDLE_VALUE || h == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                Log("打开键盘 HID 失败 err=" + err);
                lock (SyncRoot)
                {
                    State.Online = false;
                    State.StatusDetail = "打开接口失败 (" + err + ")";
                }
                NotifyChanged();
                return;
            }

            IntPtr evRead = NativeHid.CreateEventW(IntPtr.Zero, true, false, null);
            IntPtr evWrite = NativeHid.CreateEventW(IntPtr.Zero, true, false, null);
            IntPtr ovReadPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeHid.OVERLAPPED)));
            IntPtr ovWritePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeHid.OVERLAPPED)));
            int rbufSize = Math.Max(dev.InputLength, 20);
            IntPtr rbufPtr = Marshal.AllocHGlobal(rbufSize);
            IntPtr wbufPtr = Marshal.AllocHGlobal(20);
            byte[] rbuf = new byte[rbufSize];

            DateTime lastOnlineCheck = DateTime.MinValue;
            DateTime lastBatteryQuery = DateTime.MinValue;
            DateTime pendingWakeBatteryAt = DateTime.MinValue;
            DateTime lastKeyDownAt = DateTime.MinValue;
            bool needBatteryQuery = false;
            bool readArmed = false;

            try
            {
                while (Running)
                {
                    DateTime now = DateTime.Now;
                    if (NativeHid.IsAnyKeyboardKeyPressed())
                    {
                        lastKeyDownAt = now;
                    }

                    if (!readArmed)
                    {
                        NativeHid.OVERLAPPED ovR = new NativeHid.OVERLAPPED();
                        ovR.hEvent = evRead;
                        Marshal.StructureToPtr(ovR, ovReadPtr, false);
                        NativeHid.ResetEvent(evRead);

                        int dummyRead = 0;
                        bool okR = NativeHid.ReadFile(h, rbufPtr, 20, out dummyRead, ovReadPtr);
                        int errR = Marshal.GetLastWin32Error();
                        if (okR)
                        {
                            if (dummyRead > 0)
                            {
                                Marshal.Copy(rbufPtr, rbuf, 0, Math.Min(dummyRead, rbufSize));
                            }
                            HandleIncomingPacket(rbuf, dummyRead, ref needBatteryQuery, ref pendingWakeBatteryAt);
                            continue;
                        }
                        if (errR != NativeHid.ERROR_IO_PENDING)
                        {
                            Log("键盘 ReadFile 失败 err=" + errR);
                            break;
                        }
                        readArmed = true;
                    }

                    if (RefreshRequested)
                    {
                        RefreshRequested = false;
                        lastOnlineCheck = DateTime.MinValue;
                        needBatteryQuery = true;
                    }

                    if ((now - lastOnlineCheck).TotalSeconds >= 5.0)
                    {
                        lastOnlineCheck = now;
                        if (!WritePacket(h, evWrite, ovWritePtr, wbufPtr, BuildPacket(0x07)))
                        {
                            break;
                        }
                    }

                    bool isOnline;
                    int currentBattery;
                    lock (SyncRoot)
                    {
                        isOnline = State.Online;
                        currentBattery = State.Battery;
                    }

                    if (pendingWakeBatteryAt != DateTime.MinValue && now >= pendingWakeBatteryAt)
                    {
                        pendingWakeBatteryAt = DateTime.MinValue;
                        needBatteryQuery = true;
                    }

                    if (isOnline)
                    {
                        if (currentBattery < 0 || (now - lastBatteryQuery).TotalSeconds >= 30.0)
                        {
                            needBatteryQuery = true;
                        }

                        if (needBatteryQuery && (now - lastBatteryQuery).TotalSeconds >= 2.0)
                        {
                            bool kbIdle = !NativeHid.IsAnyKeyboardKeyPressed() &&
                                (lastKeyDownAt == DateTime.MinValue || (now - lastKeyDownAt).TotalMilliseconds >= 400.0);
                            if (kbIdle)
                            {
                                needBatteryQuery = false;
                                lastBatteryQuery = now;
                                if (currentBattery < 0)
                                {
                                    Log("Sending 0x4A battery query");
                                }
                                if (!WritePacket(h, evWrite, ovWritePtr, wbufPtr, BuildPacket(0x4A)))
                                {
                                    break;
                                }
                            }
                        }
                    }

                    uint rc = NativeHid.WaitForSingleObject(evRead, 500);
                    if (rc == NativeHid.WAIT_OBJECT_0)
                    {
                        int got = 0;
                        readArmed = false;
                        if (!NativeHid.GetOverlappedResult(h, ovReadPtr, out got, false))
                        {
                            int oerr = Marshal.GetLastWin32Error();
                            Log("键盘 GetOverlappedResult 失败 err=" + oerr);
                            break;
                        }
                        if (got > 0)
                        {
                            Marshal.Copy(rbufPtr, rbuf, 0, Math.Min(got, rbufSize));
                        }
                        HandleIncomingPacket(rbuf, got, ref needBatteryQuery, ref pendingWakeBatteryAt);
                    }
                    else if (rc != NativeHid.WAIT_TIMEOUT)
                    {
                        Log("键盘 WaitForSingleObject 异常 rc=" + rc);
                        break;
                    }
                }
            }
            finally
            {
                if (readArmed)
                {
                    NativeHid.CancelIoEx(h, ovReadPtr);
                    int cancelledBytes = 0;
                    NativeHid.GetOverlappedResult(h, ovReadPtr, out cancelledBytes, true);
                }
                Marshal.FreeHGlobal(rbufPtr);
                Marshal.FreeHGlobal(wbufPtr);
                Marshal.FreeHGlobal(ovReadPtr);
                Marshal.FreeHGlobal(ovWritePtr);
                NativeHid.CloseHandle(evRead);
                NativeHid.CloseHandle(evWrite);
                NativeHid.CloseHandle(h);
            }
        }

        private bool WritePacket(IntPtr h, IntPtr evWrite, IntPtr ovWritePtr, IntPtr wbufPtr, byte[] pkt)
        {
            NativeHid.OVERLAPPED ovW = new NativeHid.OVERLAPPED();
            ovW.hEvent = evWrite;
            Marshal.StructureToPtr(ovW, ovWritePtr, false);
            NativeHid.ResetEvent(evWrite);
            Marshal.Copy(pkt, 0, wbufPtr, pkt.Length);

            int written = 0;
            bool ok = NativeHid.WriteFile(h, wbufPtr, pkt.Length, out written, ovWritePtr);
            int err = Marshal.GetLastWin32Error();
            if (!ok)
            {
                if (err != NativeHid.ERROR_IO_PENDING)
                {
                    Log(string.Format("WriteFile cmd=0x{0:X2} 失败 err={1}", pkt[1], err));
                    return false;
                }
                uint rc = NativeHid.WaitForSingleObject(evWrite, 1000);
                if (rc != NativeHid.WAIT_OBJECT_0)
                {
                    NativeHid.CancelIoEx(h, ovWritePtr);
                    int cancelledWritten = 0;
                    NativeHid.GetOverlappedResult(h, ovWritePtr, out cancelledWritten, true);
                    Log(string.Format("WriteFile cmd=0x{0:X2} 超时", pkt[1]));
                    return true;
                }
                if (!NativeHid.GetOverlappedResult(h, ovWritePtr, out written, false))
                {
                    Log(string.Format("WriteFile GetOverlappedResult 失败 err={0}", Marshal.GetLastWin32Error()));
                    return false;
                }
            }
            return true;
        }

        private void HandleIncomingPacket(byte[] buf, int len, ref bool needBatteryQuery, ref DateTime pendingWakeBatteryAt)
        {
            if (!ValidateChecksum(buf, len))
            {
                if (len > 0)
                {
                    Log("收到非标准数据包 raw=[" + ToHex(buf, len) + "]");
                }
                return;
            }

            string hex = ToHex(buf, len);
            byte cmd = buf[1];
            byte pktCount = buf[2];

            if (cmd == 0x0A && buf[5] == 0x02)
            {
                bool online = buf[6] != 0;
                bool becameOnline = false;
                lock (SyncRoot)
                {
                    if (online && !State.Online)
                    {
                        becameOnline = true;
                    }
                    State.DonglePresent = true;
                    State.Online = online;
                    if (!online)
                    {
                        State.Charging = false;
                        State.StatusDetail = "已休眠 / 断开";
                    }
                    else if (State.Battery < 0)
                    {
                        State.StatusDetail = "已唤醒，读取电量中";
                    }
                    else
                    {
                        State.StatusDetail = State.Charging ? "充电中 (2.4G)" : "在线 (2.4G)";
                    }
                    State.LastRawHex = hex;
                }
                Log(string.Format("收到通知 0x0A online={0} raw=[{1}]", online, hex));
                if (becameOnline)
                {
                    pendingWakeBatteryAt = DateTime.Now.AddMilliseconds(1500);
                }
                NotifyChanged();
                return;
            }

            if ((cmd & 0x7F) == 0x07 && (pktCount & 0x80) == 0)
            {
                bool online = buf[5] != 0;
                bool changed = false;
                bool becameOnline = false;
                lock (SyncRoot)
                {
                    if (online && !State.Online)
                    {
                        becameOnline = true;
                    }
                    if (State.Online != online || !State.DonglePresent || State.StatusDetail == "检测连接中")
                    {
                        changed = true;
                    }
                    State.DonglePresent = true;
                    State.Online = online;
                    if (!online)
                    {
                        State.Charging = false;
                        State.StatusDetail = "已休眠 / 断开";
                    }
                    else if (State.Battery < 0)
                    {
                        State.StatusDetail = "在线，等待闲时读取电量";
                    }
                    else
                    {
                        State.StatusDetail = State.Charging ? "充电中 (2.4G)" : "在线 (2.4G)";
                    }
                }
                if (becameOnline)
                {
                    needBatteryQuery = true;
                }
                if (changed)
                {
                    Log(string.Format("查询在线 0x07 online={0} raw=[{1}]", online, hex));
                    NotifyChanged();
                }
                return;
            }

            if ((cmd & 0x7F) == 0x4A && (pktCount & 0x80) == 0)
            {
                int payloadLen = buf[4] & 0x0F;
                Log(string.Format("收到 0x4A 响应 payloadLen={0} raw=[{1}]", payloadLen, hex));

                int level = buf[5];
                bool isCharging = (payloadLen >= 2 && (buf[6] == 0x10 || buf[6] == 0x02));

                if (payloadLen >= 1 && level >= 1 && level <= 100)
                {
                    DateTime now = DateTime.Now;
                    lock (SyncRoot)
                    {
                        State.DonglePresent = true;
                        State.Online = true;
                        State.Battery = level;
                        State.Charging = isCharging;
                        State.LastUpdated = now;
                        State.LastRawHex = hex;
                        State.StatusDetail = isCharging ? "充电中 (2.4G)" : "在线 (2.4G)";
                    }
                    NotifyChanged();
                }
                else
                {
                    Log(string.Format("警告：0x4A 电量字节异常 level={0} b6=0x{1:X2}，未覆盖已有电量", level, buf[6]));
                }
            }
        }

        private void SleepInterruptible(int ms)
        {
            int waited = 0;
            while (Running && waited < ms)
            {
                if (RefreshRequested)
                {
                    RefreshRequested = false;
                    return;
                }
                Thread.Sleep(250);
                waited += 250;
            }
        }
    }
}
