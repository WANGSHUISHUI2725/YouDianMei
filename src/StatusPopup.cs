using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PeripheralBatteryTray
{
    public sealed class StatusPopup : Form
    {
        // ---------- Daozai Classic Island Color Tokens ----------
        private static readonly Color BgBlack = Color.FromArgb(255, 0, 0, 0);
        private static readonly Color CardBg = Color.FromArgb(255, 22, 22, 24);
        private static readonly Color CardHoverBg = Color.FromArgb(255, 30, 30, 34);
        private static readonly Color TrackBg = Color.FromArgb(255, 36, 36, 39);
        private static readonly Color BtnBg = Color.FromArgb(255, 40, 40, 43);
        private static readonly Color BtnHoverBg = Color.FromArgb(255, 56, 56, 60);
        private static readonly Color BtnPressBg = Color.FromArgb(255, 70, 70, 76);
        private static readonly Color TabActiveBg = Color.FromArgb(255, 48, 48, 54);

        private static readonly Color TextWhite = Color.FromArgb(255, 255, 255, 255);
        private static readonly Color TextGray = Color.FromArgb(255, 178, 178, 186);
        private static readonly Color TextDim = Color.FromArgb(255, 142, 142, 153);
        private static readonly Color AccentCyan = Color.FromArgb(255, 102, 219, 255);

        private static readonly Color BandGreen = Color.FromArgb(255, 48, 209, 88);
        private static readonly Color BandYellow = Color.FromArgb(255, 255, 196, 61);
        private static readonly Color BandOrange = Color.FromArgb(255, 255, 138, 61);
        private static readonly Color BandRed = Color.FromArgb(255, 242, 48, 70);

        // ---------- Logical Geometry (DIP) ----------
        private const float IslandW = 384f;
        private const float IslandH = 316f;
        private const float IslandRadius = 26f;

        private const float ShadowPadL = 14f;
        private const float ShadowPadT = 10f;
        private const float ShadowPadR = 14f;
        private const float ShadowPadB = 18f;

        private const float TotalLogicalW = ShadowPadL + IslandW + ShadowPadR;
        private const float TotalLogicalH = ShadowPadT + IslandH + ShadowPadB;

        private const double EnterDuration = 0.65;
        private const double PopupOpenDuration = 0.26;
        private const double PopupCloseDuration = 0.15;
        private const double StaggerDelay = 0.06;
        private const double MorphDuration = 0.60;
        private const double FlowPeriod = 1.80;
        private const double RefreshSpinDuration = 0.45;

        private static readonly string[] TabLabels = new string[] { "全部", "键盘", "鼠标", "耳机" };

        // ---------- Hit Regions ----------
        private enum HitKind
        {
            None = 0,
            Close = 1,
            Back = 2,
            Tab = 3,
            Card = 4,
            CardTrayToggle = 5,
            DetailRing = 6,
            DetailTrayToggle = 7,
            BtnRefresh = 8,
            BtnMouseHub = 9,
            BtnKbDriver = 10,
            SlotOption = 11
        }

        private sealed class HitRegion
        {
            public string Id;
            public HitKind Kind;
            public RectangleF Rect;
            public int Index;
            public DeviceStatus Device;
        }

        private sealed class DeviceAnimState
        {
            public int LastBattery = -1;
            public int MorphFrom = -1;
            public Color MorphFromColor = TextDim;
            public double MorphStart = -10.0;
        }

        private readonly Action _onRefresh;
        private readonly Action _onOpenMouseHub;
        private readonly Action _onOpenKbDriver;
        private readonly Action<string, TraySlot> _onSetTraySlot;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Timer _animTimer;
        private readonly Dictionary<string, DeviceAnimState> _animStates = new Dictionary<string, DeviceAnimState>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _hoverMap = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<HitRegion> _hitRegions = new List<HitRegion>();

        private List<DeviceStatus> _devices = new List<DeviceStatus>();
        private string _trayOuterKey = string.Empty;
        private string _trayInnerKey = string.Empty;
        private string _trayCenterKey = string.Empty;

        private int _activeTab = 0; // 0=全部, 1=键盘, 2=鼠标, 3=耳机
        private string _detailKey = null;
        private string _slotPickerKey = null;
        private RectangleF _slotPickerAnchor = RectangleF.Empty;

        private string _hoverId = null;
        private string _pressId = null;

        private double _popupOpenTime = -10.0;
        private double _contentEnterTime = -10.0;
        private double _closeTime = -10.0;
        private double _lastDeactivateHideAt = -10.0;
        private bool _isClosing = false;
        private int _targetLeft = 0;
        private int _targetTop = 0;
        private double _lastTickTime = 0.0;
        private double _refreshSpinStart = -10.0;
        private float _dpiScale = 1.0f;
        private bool _previewMode = false;

        // ---------- Win32 Layered Window Interop ----------
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const uint ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
            public POINT(int x, int y) { this.x = x; this.y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public StatusPopup(
            Action onRefresh,
            Action onOpenMouseHub,
            Action onOpenKbDriver,
            Action<string, TraySlot> onSetTraySlot)
        {
            _onRefresh = onRefresh;
            _onOpenMouseHub = onOpenMouseHub;
            _onOpenKbDriver = onOpenKbDriver;
            _onSetTraySlot = onSetTraySlot;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Color.Black;

            _dpiScale = ReadDpiScale();
            Size = new Size(
                (int)Math.Ceiling(TotalLogicalW * _dpiScale),
                (int)Math.Ceiling(TotalLogicalH * _dpiScale));

            _animTimer = new Timer();
            _animTimer.Interval = 16;
            _animTimer.Tick += OnAnimTick;

            Deactivate += delegate
            {
                if (Visible && !_isClosing)
                {
                    _lastDeactivateHideAt = NowSec();
                    HideAnimated();
                }
            };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    if (!string.IsNullOrEmpty(_slotPickerKey))
                    {
                        _slotPickerKey = null;
                        _hoverId = null;
                        _pressId = null;
                        RenderToLayeredWindow();
                    }
                    else if (!string.IsNullOrEmpty(_detailKey))
                    {
                        _detailKey = null;
                        _hoverId = null;
                        _pressId = null;
                        RenderToLayeredWindow();
                    }
                    else
                    {
                        HideAnimated();
                    }
                }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_animTimer != null)
                {
                    _animTimer.Stop();
                    _animTimer.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        private static float ReadDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float s = g.DpiX / 96f;
                    if (s < 1.0f) s = 1.0f;
                    if (s > 3.0f) s = 3.0f;
                    return s;
                }
            }
            catch
            {
                return 1.0f;
            }
        }

        private double NowSec()
        {
            return _clock.Elapsed.TotalSeconds;
        }

        public void PositionNearTray()
        {
            _dpiScale = ReadDpiScale();
            int totalW = (int)Math.Ceiling(TotalLogicalW * _dpiScale);
            int totalH = (int)Math.Ceiling(TotalLogicalH * _dpiScale);
            if (Width != totalW || Height != totalH)
            {
                Size = new Size(totalW, totalH);
            }

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int padL = (int)Math.Round(ShadowPadL * _dpiScale);
            int padT = (int)Math.Round(ShadowPadT * _dpiScale);
            int bodyW = (int)Math.Round(IslandW * _dpiScale);
            int bodyH = (int)Math.Round(IslandH * _dpiScale);
            int margin = (int)Math.Round(12f * _dpiScale);

            int bodyX = wa.Right - bodyW - margin;
            int bodyY = wa.Bottom - bodyH - margin;
            if (bodyX < wa.Left + margin) bodyX = wa.Left + margin;
            if (bodyY < wa.Top + margin) bodyY = wa.Top + margin;

            _targetLeft = bodyX - padL;
            _targetTop = bodyY - padT;
            Location = new Point(_targetLeft, _targetTop);
        }

        public bool IsClosing
        {
            get { return _isClosing; }
        }

        public bool WasJustDeactivated()
        {
            return (NowSec() - _lastDeactivateHideAt) < 0.28;
        }

        public void ShowAnimated()
        {
            double now = NowSec();
            _isClosing = false;
            _popupOpenTime = now;
            _contentEnterTime = now;
            _lastTickTime = now;
            _detailKey = null;
            _slotPickerKey = null;
            _hoverId = null;
            _pressId = null;
            _hoverMap.Clear();

            if (!Visible)
            {
                Show();
            }
            else
            {
                if (IsHandleCreated)
                {
                    RenderToLayeredWindow();
                }
                EnsureAnimTimer();
            }
            Activate();
        }

        public void HideAnimated()
        {
            if (!Visible || _isClosing)
            {
                return;
            }
            _isClosing = true;
            _closeTime = NowSec();
            _lastTickTime = _closeTime;
            _slotPickerKey = null;
            _hoverId = null;
            _pressId = null;
            Cursor = Cursors.Default;
            if (IsHandleCreated)
            {
                RenderToLayeredWindow();
            }
            EnsureAnimTimer();
        }

        public void UpdateData(
            IList<DeviceStatus> devices,
            string trayOuterKey,
            string trayInnerKey,
            string trayCenterKey)
        {
            double now = NowSec();
            List<DeviceStatus> nextList = new List<DeviceStatus>();
            if (devices != null)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i] != null)
                    {
                        DeviceStatus clone = devices[i].Clone();
                        nextList.Add(clone);
                        TrackMorph(clone, now);
                    }
                }
            }

            _devices = nextList;
            _trayOuterKey = trayOuterKey ?? string.Empty;
            _trayInnerKey = trayInnerKey ?? string.Empty;
            _trayCenterKey = trayCenterKey ?? string.Empty;

            if (!string.IsNullOrEmpty(_detailKey) && FindDeviceByKey(_detailKey) == null)
            {
                _detailKey = null;
            }
            if (!string.IsNullOrEmpty(_slotPickerKey) && FindDeviceByKey(_slotPickerKey) == null)
            {
                _slotPickerKey = null;
            }

            if (Visible && IsHandleCreated)
            {
                RenderToLayeredWindow();
                EnsureAnimTimer();
            }
        }

        private void TrackMorph(DeviceStatus next, double now)
        {
            if (next == null || string.IsNullOrEmpty(next.Key)) return;
            DeviceAnimState anim;
            if (!_animStates.TryGetValue(next.Key, out anim))
            {
                anim = new DeviceAnimState();
                _animStates[next.Key] = anim;
            }

            int nextBatt = next.Battery;
            if (nextBatt >= 0 && nextBatt <= 100)
            {
                if (anim.LastBattery >= 0 && anim.LastBattery <= 100 && anim.LastBattery != nextBatt)
                {
                    anim.MorphFrom = anim.LastBattery;
                    anim.MorphFromColor = GetBatteryColorByLevel(anim.LastBattery);
                    anim.MorphStart = now;
                }
                anim.LastBattery = nextBatt;
            }
            else if (!next.DonglePresent || !next.Online)
            {
                anim.LastBattery = -1;
            }
        }

        private DeviceAnimState GetAnimState(DeviceStatus st)
        {
            if (st == null || string.IsNullOrEmpty(st.Key)) return null;
            DeviceAnimState anim;
            _animStates.TryGetValue(st.Key, out anim);
            return anim;
        }

        private DeviceStatus FindDeviceByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < _devices.Count; i++)
            {
                if (string.Equals(_devices[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return _devices[i];
                }
            }
            return null;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
            {
                double now = NowSec();
                _isClosing = false;
                _popupOpenTime = now;
                _contentEnterTime = now;
                _lastTickTime = now;
                _detailKey = null;
                _slotPickerKey = null;
                _hoverId = null;
                _pressId = null;
                _hoverMap.Clear();
                if (IsHandleCreated)
                {
                    RenderToLayeredWindow();
                }
                EnsureAnimTimer();
            }
            else
            {
                _isClosing = false;
                _animTimer.Stop();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Visible)
            {
                RenderToLayeredWindow();
            }
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!Visible || IsDisposed)
            {
                _animTimer.Stop();
                return;
            }

            double now = NowSec();
            float dt = (float)Math.Max(0.001, Math.Min(0.05, now - _lastTickTime));
            _lastTickTime = now;

            if (_isClosing)
            {
                if (now - _closeTime >= PopupCloseDuration)
                {
                    _isClosing = false;
                    _animTimer.Stop();
                    Hide();
                    return;
                }
                RenderToLayeredWindow();
                return;
            }

            bool hoverMoving = false;
            float speed = dt / 0.14f;
            List<string> keys = new List<string>(_hoverMap.Keys);
            if (!string.IsNullOrEmpty(_hoverId) && !_hoverMap.ContainsKey(_hoverId))
            {
                keys.Add(_hoverId);
                _hoverMap[_hoverId] = 0f;
            }
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                float cur = _hoverMap[k];
                float target = string.Equals(_hoverId, k, StringComparison.Ordinal) ? 1.0f : 0.0f;
                if (Math.Abs(cur - target) > 0.005f)
                {
                    if (cur < target) cur = Math.Min(1.0f, cur + speed);
                    else cur = Math.Max(0.0f, cur - speed);
                    _hoverMap[k] = cur;
                    hoverMoving = true;
                }
                else if (target == 0f)
                {
                    _hoverMap.Remove(k);
                }
                else
                {
                    _hoverMap[k] = 1.0f;
                }
            }

            RenderToLayeredWindow();

            if (!hoverMoving && !NeedsContinuousAnim(now))
            {
                _animTimer.Stop();
            }
        }

        private bool NeedsContinuousAnim(double now)
        {
            if (_isClosing) return true;
            if (now - _popupOpenTime < PopupOpenDuration + 0.05) return true;
            if (now - _contentEnterTime < EnterDuration + StaggerDelay * 4 + 0.08) return true;
            if (now - _refreshSpinStart < RefreshSpinDuration + 0.05) return true;
            foreach (KeyValuePair<string, DeviceAnimState> kv in _animStates)
            {
                if (now - kv.Value.MorphStart < MorphDuration + 0.05) return true;
            }
            for (int i = 0; i < _devices.Count; i++)
            {
                if (IsDeviceAnimating(_devices[i])) return true;
            }
            return false;
        }

        private static bool IsDeviceAnimating(DeviceStatus st)
        {
            if (st == null || !st.DonglePresent || !st.Online) return false;
            if (st.Charging && st.Battery < 100) return true;
            if (!st.Charging && st.Battery >= 0 && st.Battery < 20) return true;
            return false;
        }

        private void EnsureAnimTimer()
        {
            if (!Visible || IsDisposed) return;
            double now = NowSec();
            bool need = NeedsContinuousAnim(now);
            if (!need)
            {
                if (!string.IsNullOrEmpty(_hoverId)) need = true;
                else if (_hoverMap.Count > 0) need = true;
            }
            if (need && !_animTimer.Enabled)
            {
                _lastTickTime = now;
                _animTimer.Start();
            }
        }

        private float GetHoverT(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0f;
            float val;
            return _hoverMap.TryGetValue(id, out val) ? val : 0f;
        }

        // ---------- Mouse Interaction ----------
        private PointF ClientToIslandLogical(Point pt)
        {
            return new PointF(pt.X / _dpiScale - ShadowPadL, pt.Y / _dpiScale - ShadowPadT);
        }

        private HitRegion HitTest(PointF p)
        {
            if (p.X < 0 || p.Y < 0 || p.X > IslandW || p.Y > IslandH)
            {
                return null;
            }
            // Check in reverse order so inner buttons (e.g., tray pills inside cards) take priority
            for (int i = _hitRegions.Count - 1; i >= 0; i--)
            {
                HitRegion hr = _hitRegions[i];
                if (hr.Rect.Contains(p))
                {
                    return hr;
                }
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            HitRegion hr = HitTest(ClientToIslandLogical(e.Location));
            string nextId = hr != null ? hr.Id : null;
            if (!string.Equals(nextId, _hoverId, StringComparison.Ordinal))
            {
                _hoverId = nextId;
                Cursor = (nextId != null) ? Cursors.Hand : Cursors.Default;
                RenderToLayeredWindow();
                EnsureAnimTimer();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverId != null || _pressId != null)
            {
                _hoverId = null;
                _pressId = null;
                Cursor = Cursors.Default;
                RenderToLayeredWindow();
                EnsureAnimTimer();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            HitRegion hr = HitTest(ClientToIslandLogical(e.Location));
            _pressId = hr != null ? hr.Id : null;
            if (_pressId != null)
            {
                RenderToLayeredWindow();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            string pressed = _pressId;
            _pressId = null;
            HitRegion released = HitTest(ClientToIslandLogical(e.Location));
            RenderToLayeredWindow();

            if (pressed != null && released != null && string.Equals(pressed, released.Id, StringComparison.Ordinal))
            {
                HandleClick(released);
            }
            else if (!string.IsNullOrEmpty(_slotPickerKey))
            {
                _slotPickerKey = null;
                RenderToLayeredWindow();
            }
        }

        private void HandleClick(HitRegion hr)
        {
            if (!string.IsNullOrEmpty(_slotPickerKey)
                && hr.Kind != HitKind.SlotOption
                && hr.Kind != HitKind.CardTrayToggle)
            {
                _slotPickerKey = null;
                RenderToLayeredWindow();
                return;
            }

            switch (hr.Kind)
            {
                case HitKind.Close:
                    _slotPickerKey = null;
                    HideAnimated();
                    break;
                case HitKind.Back:
                case HitKind.DetailRing:
                    _detailKey = null;
                    _slotPickerKey = null;
                    _hoverId = null;
                    RenderToLayeredWindow();
                    EnsureAnimTimer();
                    break;
                case HitKind.Tab:
                    _slotPickerKey = null;
                    if (_activeTab != hr.Index)
                    {
                        _activeTab = hr.Index;
                        _detailKey = null;
                        _contentEnterTime = NowSec();
                        _hoverId = null;
                        RenderToLayeredWindow();
                        EnsureAnimTimer();
                    }
                    else if (!string.IsNullOrEmpty(_detailKey))
                    {
                        _detailKey = null;
                        RenderToLayeredWindow();
                        EnsureAnimTimer();
                    }
                    break;
                case HitKind.Card:
                    if (hr.Device != null)
                    {
                        _detailKey = hr.Device.Key;
                        _slotPickerKey = null;
                        _hoverId = null;
                        RenderToLayeredWindow();
                        EnsureAnimTimer();
                    }
                    break;
                case HitKind.CardTrayToggle:
                    if (hr.Device != null)
                    {
                        if (string.Equals(_slotPickerKey, hr.Device.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            _slotPickerKey = null;
                        }
                        else
                        {
                            _slotPickerKey = hr.Device.Key;
                            _slotPickerAnchor = hr.Rect;
                        }
                        _hoverId = null;
                        RenderToLayeredWindow();
                        EnsureAnimTimer();
                    }
                    break;
                case HitKind.SlotOption:
                    if (hr.Device != null && _onSetTraySlot != null)
                    {
                        _slotPickerKey = null;
                        _hoverId = null;
                        _onSetTraySlot(hr.Device.Key, (TraySlot)hr.Index);
                    }
                    break;
                case HitKind.BtnRefresh:
                    _refreshSpinStart = NowSec();
                    if (_onRefresh != null) _onRefresh();
                    RenderToLayeredWindow();
                    EnsureAnimTimer();
                    break;
                case HitKind.BtnMouseHub:
                    if (_onOpenMouseHub != null) _onOpenMouseHub();
                    break;
                case HitKind.BtnKbDriver:
                    if (_onOpenKbDriver != null) _onOpenKbDriver();
                    break;
            }
        }

        // ---------- Preview Helper ----------
        public Bitmap RenderPreviewBitmap(
            IList<DeviceStatus> devices,
            string trayOuterKey,
            string trayInnerKey,
            string trayCenterKey,
            int tabIndex,
            string detailKey,
            float dpiScale)
        {
            List<DeviceStatus> oldDevices = _devices;
            string oldOuter = _trayOuterKey;
            string oldInner = _trayInnerKey;
            string oldCenter = _trayCenterKey;
            int oldTab = _activeTab;
            string oldDetail = _detailKey;
            string oldPicker = _slotPickerKey;
            bool oldPreview = _previewMode;
            try
            {
                _devices = new List<DeviceStatus>();
                if (devices != null)
                {
                    for (int i = 0; i < devices.Count; i++)
                    {
                        if (devices[i] != null) _devices.Add(devices[i].Clone());
                    }
                }
                _trayOuterKey = trayOuterKey ?? string.Empty;
                _trayInnerKey = trayInnerKey ?? string.Empty;
                _trayCenterKey = trayCenterKey ?? string.Empty;
                _activeTab = tabIndex;
                _detailKey = detailKey;
                _slotPickerKey = null;
                _previewMode = true;
                return PaintBitmap(dpiScale);
            }
            finally
            {
                _devices = oldDevices;
                _trayOuterKey = oldOuter;
                _trayInnerKey = oldInner;
                _trayCenterKey = oldCenter;
                _activeTab = oldTab;
                _detailKey = oldDetail;
                _slotPickerKey = oldPicker;
                _previewMode = oldPreview;
            }
        }

        private void ComputePopupMotion(double now, out float scaleFactor, out float offsetYLogical, out byte alphaByte)
        {
            if (_previewMode)
            {
                scaleFactor = 1.0f;
                offsetYLogical = 0f;
                alphaByte = 255;
                return;
            }

            if (_isClosing)
            {
                float t = Clamp01((float)((now - _closeTime) / PopupCloseDuration));
                float e = t * t * t; // easeInCubic
                scaleFactor = 1.0f - 0.08f * e;
                offsetYLogical = 12f * e;
                alphaByte = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255f * (1.0f - e))));
                return;
            }

            float openT = Clamp01((float)((now - _popupOpenTime) / PopupOpenDuration));
            if (openT >= 0.999f)
            {
                scaleFactor = 1.0f;
                offsetYLogical = 0f;
                alphaByte = 255;
                return;
            }

            float easeOut = EaseOutCubic(openT);
            // Subtle spring overshoot (s = 0.72 -> peak ~1.007x) so it pops cleanly without clipping shadow pads
            float u = openT - 1.0f;
            float s = 0.72f;
            float easeBack = 1.0f + (s + 1.0f) * u * u * u + s * u * u;
            scaleFactor = 0.90f + 0.10f * easeBack;
            offsetYLogical = 16f * (1.0f - easeOut);
            alphaByte = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(255f * Math.Min(1.0f, easeOut * 1.15f))));
        }

        // ---------- Layered Window Blit ----------
        private void RenderToLayeredWindow()
        {
            if (!IsHandleCreated || IsDisposed) return;

            double now = NowSec();
            float popupScale;
            float offsetYLogical;
            byte alphaByte;
            ComputePopupMotion(now, out popupScale, out offsetYLogical, out alphaByte);

            using (Bitmap bmp = PaintBitmap(_dpiScale, popupScale))
            {
                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr oldBitmap = IntPtr.Zero;
                try
                {
                    hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                    oldBitmap = SelectObject(memDc, hBitmap);

                    int dstX = _targetLeft;
                    int dstY = _targetTop + (int)Math.Round(offsetYLogical * _dpiScale);
                    SIZE size = new SIZE(bmp.Width, bmp.Height);
                    POINT ptSrc = new POINT(0, 0);
                    POINT ptDst = new POINT(dstX, dstY);
                    BLENDFUNCTION blend = new BLENDFUNCTION();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = alphaByte;
                    blend.AlphaFormat = AC_SRC_ALPHA;

                    UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
                }
                finally
                {
                    if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                    if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                    if (memDc != IntPtr.Zero) DeleteDC(memDc);
                    if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        // ---------- Filtering & Tray Helpers ----------
        private List<DeviceStatus> GetFilteredDevices()
        {
            List<DeviceStatus> list = new List<DeviceStatus>();
            for (int i = 0; i < _devices.Count; i++)
            {
                DeviceStatus d = _devices[i];
                if (_activeTab == 0) list.Add(d);
                else if (_activeTab == 1 && d.Category == DeviceCategory.Keyboard) list.Add(d);
                else if (_activeTab == 2 && d.Category == DeviceCategory.Mouse) list.Add(d);
                else if (_activeTab == 3 && d.Category == DeviceCategory.Headphone) list.Add(d);
            }
            return list;
        }

        private TraySlot GetTraySlot(DeviceStatus dev)
        {
            if (dev == null || string.IsNullOrEmpty(dev.Key)) return TraySlot.None;
            if (string.Equals(dev.Key, _trayOuterKey, StringComparison.OrdinalIgnoreCase)) return TraySlot.Outer;
            if (string.Equals(dev.Key, _trayInnerKey, StringComparison.OrdinalIgnoreCase)) return TraySlot.Inner;
            if (string.Equals(dev.Key, _trayCenterKey, StringComparison.OrdinalIgnoreCase)) return TraySlot.Center;
            return TraySlot.None;
        }

        private static string GetTraySlotLabel(TraySlot slot)
        {
            if (slot == TraySlot.Outer) return "外环";
            if (slot == TraySlot.Inner) return "内环";
            if (slot == TraySlot.Center) return "中点";
            return string.Empty;
        }

        private static string GetCategoryLabel(DeviceCategory cat)
        {
            if (cat == DeviceCategory.Keyboard) return "键盘";
            if (cat == DeviceCategory.Mouse) return "鼠标";
            return "耳机";
        }

        private void AddHit(string id, HitKind kind, RectangleF rect, int index, DeviceStatus dev)
        {
            HitRegion hr = new HitRegion();
            hr.Id = id;
            hr.Kind = kind;
            hr.Rect = rect;
            hr.Index = index;
            hr.Device = dev;
            _hitRegions.Add(hr);
        }

        // ---------- Core GDI+ Renderer ----------
        private Bitmap PaintBitmap(float scale)
        {
            return PaintBitmap(scale, 1.0f);
        }

        private Bitmap PaintBitmap(float scale, float popupScale)
        {
            _hitRegions.Clear();
            int w = Math.Max(1, (int)Math.Ceiling(TotalLogicalW * scale));
            int h = Math.Max(1, (int)Math.Ceiling(TotalLogicalH * scale));
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                g.ScaleTransform(scale, scale);
                g.TranslateTransform(ShadowPadL, ShadowPadT);
                if (Math.Abs(popupScale - 1.0f) > 0.0005f)
                {
                    float pivotX = IslandW * 0.72f;
                    float pivotY = IslandH;
                    g.TranslateTransform(pivotX, pivotY);
                    g.ScaleTransform(popupScale, popupScale);
                    g.TranslateTransform(-pivotX, -pivotY);
                }

                double now = _previewMode ? 10.4 : NowSec();

                // 1) Drop shadow + Classic Island body
                DrawShadowLayers(g);
                using (GraphicsPath islandPath = CreateRoundRectPath(0f, 0f, IslandW, IslandH, IslandRadius))
                {
                    using (SolidBrush bg = new SolidBrush(BgBlack))
                    {
                        g.FillPath(bg, islandPath);
                    }
                    using (Pen rim = new Pen(Color.FromArgb(30, 255, 255, 255), 1.0f))
                    {
                        g.DrawPath(rim, islandPath);
                    }
                }

                // 2) Header
                bool manualDetail = !string.IsNullOrEmpty(_detailKey);
                DrawHeader(g, manualDetail);

                // 3) Category Segmented Selector (all / keyboard / mouse / headphone)
                DrawCategoryBar(g);

                // 4) Main Content Area (y = 84..254, h = 170)
                DeviceStatus detailDev = manualDetail ? FindDeviceByKey(_detailKey) : null;
                if (detailDev != null)
                {
                    DrawDetailView(g, detailDev, true, now);
                }
                else
                {
                    List<DeviceStatus> filtered = GetFilteredDevices();
                    if (filtered.Count == 0)
                    {
                        DrawEmptyState(g);
                    }
                    else if (filtered.Count == 1)
                    {
                        DrawDetailView(g, filtered[0], false, now);
                    }
                    else if (filtered.Count == 2)
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            float cx = 16f + i * 180f;
                            float enter = _previewMode ? 1.0f : Clamp01((float)((now - _contentEnterTime - i * StaggerDelay) / EnterDuration));
                            DrawTwoColumnCard(g, cx, 84f, 172f, 170f, filtered[i], enter, now);
                        }
                    }
                    else
                    {
                        int count = Math.Min(4, filtered.Count);
                        for (int i = 0; i < count; i++)
                        {
                            int col = i % 2;
                            int row = i / 2;
                            float cx = 16f + col * 180f;
                            float cy = 84f + row * 89f;
                            float enter = _previewMode ? 1.0f : Clamp01((float)((now - _contentEnterTime - i * StaggerDelay) / EnterDuration));
                            DrawCompactGridCard(g, cx, cy, 172f, 81f, filtered[i], enter, now);
                        }
                    }
                }

                // 5) Footer capsule buttons
                DrawFooter(g, now);

                // 6) Inline floating tray-slot picker overlay (on top of cards)
                if (!string.IsNullOrEmpty(_slotPickerKey))
                {
                    DeviceStatus pickerDev = FindDeviceByKey(_slotPickerKey);
                    if (pickerDev != null)
                    {
                        DrawSlotPickerOverlay(g, pickerDev);
                    }
                }
            }

            return bmp;
        }

        private static void DrawShadowLayers(Graphics g)
        {
            float[] grows = new float[] { 10f, 6.5f, 3.5f, 1.5f };
            int[] alphas = new int[] { 16, 24, 34, 46 };
            for (int i = 0; i < grows.Length; i++)
            {
                float grow = grows[i];
                float sx = -grow * 0.65f;
                float sy = -grow * 0.25f + grow * 0.35f;
                float sw = IslandW + grow * 1.3f;
                float sh = IslandH + grow * 1.25f;
                using (GraphicsPath sp = CreateRoundRectPath(sx, sy, sw, sh, IslandRadius + grow * 0.8f))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(alphas[i], 0, 0, 0)))
                {
                    g.FillPath(sb, sp);
                }
            }
        }

        private void DrawHeader(Graphics g, bool showBack)
        {
            using (Font titleFont = new Font("Microsoft YaHei UI", 11.2f, FontStyle.Bold))
            using (StringFormat fmt = CreateTypographicFormat())
            {
                if (!showBack)
                {
                    string partA = "有电";
                    string partB = "没";
                    SizeF szA = g.MeasureString(partA, titleFont, 300, fmt);
                    SizeF szB = g.MeasureString(partB, titleFont, 300, fmt);
                    float yText = 22f - szA.Height / 2f;

                    using (SolidBrush bWhite = new SolidBrush(TextWhite))
                    using (SolidBrush bCyan = new SolidBrush(AccentCyan))
                    {
                        g.DrawString(partA, titleFont, bWhite, new PointF(20f, yText), fmt);
                        g.DrawString(partB, titleFont, bCyan, new PointF(20f + szA.Width + 1.5f, yText), fmt);
                    }

                    // Compact 2.4G · BT pill badge
                    float pillX = 20f + szA.Width + 1.5f + szB.Width + 9f;
                    float pillW = 58f;
                    float pillH = 17f;
                    float pillY = 22f - pillH / 2f;
                    using (GraphicsPath pillPath = CreateRoundRectPath(pillX, pillY, pillW, pillH, pillH / 2f))
                    using (SolidBrush pillFill = new SolidBrush(Color.FromArgb(32, 102, 219, 255)))
                    using (Pen pillBorder = new Pen(Color.FromArgb(55, 102, 219, 255), 0.9f))
                    using (Font badgeFont = new Font("Segoe UI", 7.8f, FontStyle.Bold))
                    using (SolidBrush badgeText = new SolidBrush(AccentCyan))
                    {
                        g.FillPath(pillFill, pillPath);
                        g.DrawPath(pillBorder, pillPath);
                        DrawCenteredText(g, "2.4G · BT", badgeFont, badgeText, pillX + pillW / 2f, 22f);
                    }
                }
                else
                {
                    AddHit("back", HitKind.Back, new RectangleF(12f, 8f, 112f, 28f), 0, null);
                    float backH = GetHoverT("back");
                    if (backH > 0.01f)
                    {
                        using (GraphicsPath hp = CreateRoundRectPath(13f, 8f, 106f, 28f, 14f))
                        using (SolidBrush hb = new SolidBrush(Color.FromArgb((int)(28 * backH), 255, 255, 255)))
                        {
                            g.FillPath(hb, hp);
                        }
                    }
                    string partA = "‹ 有电";
                    string partB = "没";
                    SizeF szA = g.MeasureString(partA, titleFont, 300, fmt);
                    float yText = 22f - szA.Height / 2f;
                    using (SolidBrush bWhite = new SolidBrush(TextWhite))
                    using (SolidBrush bCyan = new SolidBrush(AccentCyan))
                    {
                        g.DrawString(partA, titleFont, bWhite, new PointF(18f, yText), fmt);
                        g.DrawString(partB, titleFont, bCyan, new PointF(18f + szA.Width + 1.5f, yText), fmt);
                    }
                }
            }

            // Close button (top-right)
            float cx = 358f;
            float cy = 22f;
            float cr = 11f;
            AddHit("close", HitKind.Close, new RectangleF(cx - 14f, cy - 14f, 28f, 28f), 0, null);
            float closeH = GetHoverT("close");
            bool closePress = string.Equals(_pressId, "close", StringComparison.Ordinal);
            if (closeH > 0.01f || closePress)
            {
                Color bg = closePress ? BtnPressBg : Color.FromArgb((int)(230 * closeH), BtnHoverBg.R, BtnHoverBg.G, BtnHoverBg.B);
                using (SolidBrush cb = new SolidBrush(bg))
                {
                    g.FillEllipse(cb, cx - cr, cy - cr, cr * 2f, cr * 2f);
                }
            }
            Color xCol = Mix(TextDim, TextWhite, closePress ? 1.0f : closeH);
            using (Pen xp = new Pen(xCol, 1.5f))
            {
                xp.StartCap = LineCap.Round;
                xp.EndCap = LineCap.Round;
                float d = 3.8f;
                g.DrawLine(xp, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(xp, cx + d, cy - d, cx - d, cy + d);
            }
        }

        private void DrawCategoryBar(Graphics g)
        {
            float barX = 16f;
            float barY = 44f;
            float barW = 352f;
            float barH = 30f;

            using (GraphicsPath trackPath = CreateRoundRectPath(barX, barY, barW, barH, barH / 2f))
            using (SolidBrush trackFill = new SolidBrush(CardBg))
            using (Pen trackBorder = new Pen(Color.FromArgb(18, 255, 255, 255), 1.0f))
            {
                g.FillPath(trackFill, trackPath);
                g.DrawPath(trackBorder, trackPath);
            }

            float innerPad = 3f;
            float tabW = (barW - innerPad * 2f) / TabLabels.Length;
            float tabH = barH - innerPad * 2f;
            float tabY = barY + innerPad;

            for (int i = 0; i < TabLabels.Length; i++)
            {
                float tx = barX + innerPad + i * tabW;
                string id = "tab_" + i.ToString();
                AddHit(id, HitKind.Tab, new RectangleF(tx, barY, tabW, barH), i, null);

                bool active = (_activeTab == i);
                float hover = GetHoverT(id);
                bool pressed = string.Equals(_pressId, id, StringComparison.Ordinal);

                if (active || hover > 0.01f)
                {
                    Color pillFill = active
                        ? (pressed ? BtnPressBg : TabActiveBg)
                        : Color.FromArgb((int)(28 * hover), 255, 255, 255);
                    using (GraphicsPath tp = CreateRoundRectPath(tx, tabY, tabW, tabH, tabH / 2f))
                    using (SolidBrush tb = new SolidBrush(pillFill))
                    {
                        g.FillPath(tb, tp);
                        if (active)
                        {
                            using (Pen tBorder = new Pen(Color.FromArgb(72, AccentCyan.R, AccentCyan.G, AccentCyan.B), 1.0f))
                            {
                                g.DrawPath(tBorder, tp);
                            }
                        }
                    }
                }

                Color labelColor = active ? TextWhite : Mix(TextDim, TextWhite, hover * 0.7f);
                using (Font f = new Font("Microsoft YaHei UI", 8.4f, active ? FontStyle.Bold : FontStyle.Regular))
                using (SolidBrush lb = new SolidBrush(labelColor))
                {
                    DrawCenteredText(g, TabLabels[i], f, lb, tx + tabW / 2f, barY + barH / 2f);
                }
            }
        }

        private void DrawEmptyState(Graphics g)
        {
            float x = 16f;
            float y = 84f;
            float w = 352f;
            float h = 170f;
            using (GraphicsPath cardPath = CreateRoundRectPath(x, y, w, h, 18f))
            using (SolidBrush cb = new SolidBrush(CardBg))
            using (Pen cp = new Pen(Color.FromArgb(16, 255, 255, 255), 1.0f))
            {
                g.FillPath(cb, cardPath);
                g.DrawPath(cp, cardPath);
            }

            DeviceIconKind iconKind = DeviceIconKind.Headphones;
            if (_activeTab == 1) iconKind = DeviceIconKind.Keyboard;
            else if (_activeTab == 2) iconKind = DeviceIconKind.Mouse;
            else if (_activeTab == 3) iconKind = DeviceIconKind.Earbuds;

            DrawDeviceIcon(g, iconKind, x + w / 2f, y + 62f, 32f, Color.FromArgb(140, TextDim.R, TextDim.G, TextDim.B));

            using (Font titleF = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold))
            using (Font subF = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular))
            using (SolidBrush tb = new SolidBrush(TextGray))
            using (SolidBrush sb = new SolidBrush(TextDim))
            {
                DrawCenteredText(g, "暂未检测到此类设备", titleF, tb, x + w / 2f, y + 106f);
                DrawCenteredText(g, "连接设备或点击下方立即刷新重试", subF, sb, x + w / 2f, y + 128f);
            }
        }

        private void DrawCompactGridCard(
            Graphics g, float x, float y, float w, float h,
            DeviceStatus st, float enter, double now)
        {
            string cardId = "card_" + st.Key;
            string toggleId = "toggle_" + st.Key;
            AddHit(cardId, HitKind.Card, new RectangleF(x, y, w, h), 0, st);

            float hover = GetHoverT(cardId);
            bool pressed = string.Equals(_pressId, cardId, StringComparison.Ordinal);
            float scale = pressed ? 0.985f : 1.0f;

            GraphicsState saved = g.Save();
            if (scale < 0.999f)
            {
                float ccx = x + w / 2f;
                float ccy = y + h / 2f;
                g.TranslateTransform(ccx, ccy);
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(-ccx, -ccy);
            }

            Color fill = pressed ? Mix(CardHoverBg, BtnBg, 0.35f) : Mix(CardBg, CardHoverBg, hover);
            Color border = Color.FromArgb((int)(16 + 22 * hover), 255, 255, 255);
            using (GraphicsPath cardPath = CreateRoundRectPath(x, y, w, h, 16f))
            using (SolidBrush cb = new SolidBrush(fill))
            using (Pen cp = new Pen(border, 1.0f))
            {
                g.FillPath(cb, cardPath);
                g.DrawPath(cp, cardPath);
            }

            // Left Battery Ring
            DeviceAnimState anim = GetAnimState(st);
            DrawBatteryRing(g, x + 31f, y + 40.5f, 21.5f, 3.8f, 17f, st, anim, enter, hover, now);

            float textT = Clamp01((enter - 0.2f) / 0.55f);
            float textAlpha = _previewMode ? 1.0f : EaseOutCubic(textT);

            float rx = x + 60f;
            float rightEdge = x + w - 10f;

            // Top-right clickable tray slot pill (外环 / 内环 / 中点 / + 托盘)
            TraySlot slot = GetTraySlot(st);
            bool isTray = slot != TraySlot.None;
            string pillText = isTray ? GetTraySlotLabel(slot) : "+ 托盘";
            float pillW = isTray ? 36f : 40f;
            float pillH = 16f;
            float pillX = rightEdge - pillW;
            float pillY = y + 12f;
            AddHit(toggleId, HitKind.CardTrayToggle, new RectangleF(pillX - 3f, pillY - 3f, pillW + 6f, pillH + 6f), 0, st);

            float toggleHover = GetHoverT(toggleId);
            Color pillFill = isTray
                ? Color.FromArgb((int)(36 + 26 * toggleHover), AccentCyan.R, AccentCyan.G, AccentCyan.B)
                : Color.FromArgb((int)(16 + 24 * toggleHover), 255, 255, 255);
            Color pillBorder = isTray
                ? Color.FromArgb((int)(105 + 55 * toggleHover), AccentCyan.R, AccentCyan.G, AccentCyan.B)
                : Color.FromArgb((int)(28 + 30 * toggleHover), 255, 255, 255);
            Color pillTextCol = isTray ? AccentCyan : Mix(TextDim, TextWhite, toggleHover);

            using (GraphicsPath pp = CreateRoundRectPath(pillX, pillY, pillW, pillH, pillH / 2f))
            using (SolidBrush pb = new SolidBrush(pillFill))
            using (Pen ppen = new Pen(pillBorder, 0.9f))
            using (Font pf = new Font("Microsoft YaHei UI", 6.8f, isTray ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush ptb = new SolidBrush(WithAlpha(pillTextCol, textAlpha)))
            {
                g.FillPath(pb, pp);
                g.DrawPath(ppen, pp);
                DrawCenteredText(g, pillText, pf, ptb, pillX + pillW / 2f, pillY + pillH / 2f);
            }

            // Percentage reading (top-left of right column)
            DrawReading(g, rx, y + 20f, 12.2f, st, anim, enter, textAlpha, now, false);

            // Device Name (middle)
            using (Font nameF = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold))
            using (SolidBrush nb = new SolidBrush(WithAlpha(TextWhite, textAlpha)))
            using (StringFormat fmt = CreateTypographicFormat())
            {
                string fitted = FitText(g, st.DisplayName, nameF, rightEdge - rx);
                SizeF nsz = g.MeasureString(fitted, nameF, 200, fmt);
                g.DrawString(fitted, nameF, nb, new PointF(rx, y + 43f - nsz.Height / 2f), fmt);
            }

            // Status Dot + Compact Status/Time (bottom)
            Color dotColor = GetStatusDotColor(st);
            string compact = FormatCompactStatus(st);
            using (Font subF = new Font("Microsoft YaHei UI", 7.1f, FontStyle.Regular))
            using (StringFormat fmt = CreateTypographicFormat())
            {
                string fittedSub = FitText(g, compact, subF, rightEdge - rx - 10f);
                SizeF ssz = g.MeasureString(fittedSub, subF, 200, fmt);
                float lineCy = y + 62f;
                float dotD = 4.6f;
                using (SolidBrush db = new SolidBrush(WithAlpha(dotColor, textAlpha)))
                using (SolidBrush sb = new SolidBrush(WithAlpha(TextDim, textAlpha)))
                {
                    g.FillEllipse(db, rx, lineCy - dotD / 2f, dotD, dotD);
                    g.DrawString(fittedSub, subF, sb, new PointF(rx + dotD + 4.5f, lineCy - ssz.Height / 2f), fmt);
                }
            }

            g.Restore(saved);
        }

        private void DrawTwoColumnCard(
            Graphics g, float x, float y, float w, float h,
            DeviceStatus st, float enter, double now)
        {
            string cardId = "card_" + st.Key;
            string toggleId = "toggle_" + st.Key;
            AddHit(cardId, HitKind.Card, new RectangleF(x, y, w, h), 0, st);

            float hover = GetHoverT(cardId);
            bool pressed = string.Equals(_pressId, cardId, StringComparison.Ordinal);
            float scale = pressed ? 0.985f : 1.0f;

            GraphicsState saved = g.Save();
            if (scale < 0.999f)
            {
                float ccx = x + w / 2f;
                float ccy = y + h / 2f;
                g.TranslateTransform(ccx, ccy);
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(-ccx, -ccy);
            }

            Color fill = pressed ? Mix(CardHoverBg, BtnBg, 0.35f) : Mix(CardBg, CardHoverBg, hover);
            Color border = Color.FromArgb((int)(16 + 22 * hover), 255, 255, 255);
            using (GraphicsPath cardPath = CreateRoundRectPath(x, y, w, h, 18f))
            using (SolidBrush cb = new SolidBrush(fill))
            using (Pen cp = new Pen(border, 1.0f))
            {
                g.FillPath(cb, cardPath);
                g.DrawPath(cp, cardPath);
            }

            float centerX = x + w / 2f;

            // Connection / Ring Badge
            TraySlot slot = GetTraySlot(st);
            string badge = !string.IsNullOrEmpty(st.ConnectionLabel) ? st.ConnectionLabel : GetCategoryLabel(st.Category);
            if (slot != TraySlot.None) badge = GetTraySlotLabel(slot) + " · " + badge;

            using (Font badgeFont = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Regular))
            using (SolidBrush badgeBrush = new SolidBrush(TextDim))
            {
                DrawCenteredText(g, badge, badgeFont, badgeBrush, centerX, y + 15f);
            }

            // Battery Ring
            DeviceAnimState anim = GetAnimState(st);
            DrawBatteryRing(g, centerX, y + 58f, 27.5f, 4.3f, 21f, st, anim, enter, hover, now);

            float textT = Clamp01((enter - 0.25f) / 0.55f);
            float easeText = EaseOutCubic(textT);
            float rise = (1.0f - easeText) * 4.5f;
            float textAlpha = _previewMode ? 1.0f : easeText;

            // Percentage
            DrawReading(g, centerX, y + 101f + rise, 14.0f, st, anim, enter, textAlpha, now, true);

            // Device Name
            using (Font nameFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            using (SolidBrush nameBrush = new SolidBrush(WithAlpha(TextWhite, textAlpha)))
            {
                string fitted = FitText(g, st.DisplayName, nameFont, w - 18f);
                DrawCenteredText(g, fitted, nameFont, nameBrush, centerX, y + 122f + rise);
            }

            // Bottom Tray Slot Selector Pill
            bool isTray = slot != TraySlot.None;
            string pillText = isTray ? ("● 托盘" + GetTraySlotLabel(slot)) : "+ 托盘位置";
            float pillW = 92f;
            float pillH = 20f;
            float pillX = centerX - pillW / 2f;
            float pillY = y + 139f;
            AddHit(toggleId, HitKind.CardTrayToggle, new RectangleF(pillX - 4f, pillY - 3f, pillW + 8f, pillH + 6f), 0, st);

            float tHover = GetHoverT(toggleId);
            Color pillFill = isTray
                ? Color.FromArgb((int)(34 + 26 * tHover), AccentCyan.R, AccentCyan.G, AccentCyan.B)
                : Mix(BtnBg, BtnHoverBg, tHover);
            Color pillBorder = isTray
                ? Color.FromArgb((int)(105 + 55 * tHover), AccentCyan.R, AccentCyan.G, AccentCyan.B)
                : Color.FromArgb((int)(24 + 28 * tHover), 255, 255, 255);
            Color pillTextCol = isTray ? AccentCyan : Mix(TextGray, TextWhite, tHover);

            using (GraphicsPath pp = CreateRoundRectPath(pillX, pillY, pillW, pillH, pillH / 2f))
            using (SolidBrush pb = new SolidBrush(pillFill))
            using (Pen ppen = new Pen(pillBorder, 0.95f))
            using (Font pf = new Font("Microsoft YaHei UI", 7.3f, isTray ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush ptb = new SolidBrush(WithAlpha(pillTextCol, textAlpha)))
            {
                g.FillPath(pb, pp);
                g.DrawPath(ppen, pp);
                DrawCenteredText(g, pillText, pf, ptb, centerX, pillY + pillH / 2f);
            }

            g.Restore(saved);
        }

        private void DrawDetailView(Graphics g, DeviceStatus st, bool allowBack, double now)
        {
            float x = 16f;
            float y = 84f;
            float w = 352f;
            float h = 170f;

            using (GraphicsPath cardPath = CreateRoundRectPath(x, y, w, h, 18f))
            using (SolidBrush cb = new SolidBrush(CardBg))
            using (Pen cp = new Pen(Color.FromArgb(18, 255, 255, 255), 1.0f))
            {
                g.FillPath(cb, cardPath);
                g.DrawPath(cp, cardPath);
            }

            float ringCx = 86f;
            float ringCy = y + h / 2f;
            if (allowBack)
            {
                AddHit("detail_ring", HitKind.DetailRing, new RectangleF(x + 12f, y + 16f, 126f, h - 32f), 0, st);
            }

            float enter = _previewMode ? 1.0f : Clamp01((float)((now - _contentEnterTime) / EnterDuration));
            float ringHover = allowBack ? GetHoverT("detail_ring") : 0f;
            DeviceAnimState anim = GetAnimState(st);
            DrawBatteryRing(g, ringCx, ringCy, 44f, 6.0f, 34f, st, anim, enter, ringHover * 0.6f, now);

            float infoX = 152f;
            float maxW = 198f;
            string sub = GetCategoryLabel(st.Category) + " · " + (!string.IsNullOrEmpty(st.ConnectionLabel) ? st.ConnectionLabel : "无线");

            using (Font nameFont = new Font("Microsoft YaHei UI", 11.2f, FontStyle.Bold))
            using (Font subFont = new Font("Microsoft YaHei UI", 7.9f, FontStyle.Regular))
            using (Font detailFont = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular))
            using (Font ageFont = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Regular))
            using (StringFormat fmt = CreateTypographicFormat())
            {
                using (SolidBrush wb = new SolidBrush(TextWhite))
                {
                    g.DrawString(FitText(g, st.DisplayName, nameFont, maxW), nameFont, wb, new PointF(infoX, y + 14f), fmt);
                }
                using (SolidBrush db = new SolidBrush(TextDim))
                {
                    g.DrawString(FitText(g, sub, subFont, maxW), subFont, db, new PointF(infoX, y + 36f), fmt);
                }

                DrawReading(g, infoX, y + 68f, 23.0f, st, anim, enter, 1.0f, now, false);

                string statusDetail = !string.IsNullOrEmpty(st.StatusDetail) ? st.StatusDetail : "初始化中";
                if (st.Category == DeviceCategory.Keyboard && st.DonglePresent && !st.Online && st.Battery < 0)
                {
                    statusDetail = "已休眠 · 请按任意键唤醒键盘";
                }
                using (SolidBrush gb = new SolidBrush(TextGray))
                {
                    g.DrawString(FitText(g, statusDetail, detailFont, maxW), detailFont, gb, new PointF(infoX, y + 96f), fmt);
                }

                string timeText = FormatDetailTime(st);
                using (SolidBrush db = new SolidBrush(TextDim))
                {
                    g.DrawString(FitText(g, timeText, ageFont, maxW), ageFont, db, new PointF(infoX, y + 115f), fmt);
                }
            }

            // 4-way Tray Slot Selector (外环 / 内环 / 中点 / 不显)
            TraySlot curSlot = GetTraySlot(st);
            DrawSlotSelectorBar(g, st, curSlot, infoX, y + 132f, 198f, 24f, "detail_slot_");
        }

        private void DrawSlotPickerOverlay(Graphics g, DeviceStatus st)
        {
            float barW = 166f;
            float barH = 30f;
            float bx = _slotPickerAnchor.Right - barW;
            if (bx < 18f) bx = 18f;
            if (bx + barW > IslandW - 18f) bx = IslandW - 18f - barW;

            float by = _slotPickerAnchor.Bottom + 4f;
            if (by + barH > 258f)
            {
                by = _slotPickerAnchor.Top - barH - 4f;
            }
            if (by < 44f) by = 44f;

            // Elevated shadow for floating popover
            using (GraphicsPath sp = CreateRoundRectPath(bx - 2f, by + 2f, barW + 4f, barH + 5f, 15f))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(145, 0, 0, 0)))
            {
                g.FillPath(sb, sp);
            }

            DrawSlotSelectorBar(g, st, GetTraySlot(st), bx, by, barW, barH, "pop_slot_");
        }

        private void DrawSlotSelectorBar(
            Graphics g, DeviceStatus st, TraySlot curSlot,
            float x, float y, float w, float h, string idPrefix)
        {
            using (GraphicsPath trackPath = CreateRoundRectPath(x, y, w, h, h / 2f))
            using (SolidBrush trackFill = new SolidBrush(Color.FromArgb(248, 28, 28, 33)))
            using (Pen trackBorder = new Pen(Color.FromArgb(60, AccentCyan.R, AccentCyan.G, AccentCyan.B), 1.0f))
            {
                g.FillPath(trackFill, trackPath);
                g.DrawPath(trackBorder, trackPath);
            }

            TraySlot[] slots = new TraySlot[] { TraySlot.Outer, TraySlot.Inner, TraySlot.Center, TraySlot.None };
            string[] labels = new string[] { "外环", "内环", "中点", "不显" };
            float pad = 2.5f;
            float itemW = (w - pad * 2f) / slots.Length;
            float itemH = h - pad * 2f;

            for (int i = 0; i < slots.Length; i++)
            {
                float ix = x + pad + i * itemW;
                float iy = y + pad;
                string id = idPrefix + st.Key + "_" + ((int)slots[i]).ToString();
                AddHit(id, HitKind.SlotOption, new RectangleF(ix, y, itemW, h), (int)slots[i], st);

                bool active = (curSlot == slots[i]);
                float hover = GetHoverT(id);
                bool pressed = string.Equals(_pressId, id, StringComparison.Ordinal);

                if (active || hover > 0.01f)
                {
                    Color fill = active
                        ? (slots[i] == TraySlot.None
                            ? Color.FromArgb(95, 110, 110, 120)
                            : Color.FromArgb(pressed ? 95 : 58, AccentCyan.R, AccentCyan.G, AccentCyan.B))
                        : Color.FromArgb((int)(34 * hover), 255, 255, 255);
                    using (GraphicsPath ip = CreateRoundRectPath(ix, iy, itemW, itemH, itemH / 2f))
                    using (SolidBrush ib = new SolidBrush(fill))
                    {
                        g.FillPath(ib, ip);
                        if (active && slots[i] != TraySlot.None)
                        {
                            using (Pen border = new Pen(Color.FromArgb(145, AccentCyan.R, AccentCyan.G, AccentCyan.B), 0.9f))
                            {
                                g.DrawPath(border, ip);
                            }
                        }
                    }
                }

                Color textCol = active
                    ? (slots[i] == TraySlot.None ? TextWhite : AccentCyan)
                    : Mix(TextDim, TextWhite, hover * 0.85f);
                using (Font f = new Font("Microsoft YaHei UI", 7.2f, active ? FontStyle.Bold : FontStyle.Regular))
                using (SolidBrush tb = new SolidBrush(textCol))
                {
                    DrawCenteredText(g, labels[i], f, tb, ix + itemW / 2f, y + h / 2f);
                }
            }
        }

        private void DrawBatteryRing(
            Graphics g, float cx, float cy, float radius, float strokeWidth, float iconSize,
            DeviceStatus st, DeviceAnimState anim, float enter, float hover, double now)
        {
            float rr = radius - strokeWidth * 0.5f;
            bool online = st != null && st.DonglePresent && st.Online;
            bool charging = online && st.Charging;
            int batt = (st != null) ? st.Battery : -1;
            bool critical = online && !charging && batt >= 0 && batt < 10;
            bool isLow = online && !charging && batt >= 0 && batt < 20;

            Color track = hover > 0.01f ? Mix(TrackBg, TextWhite, 0.18f * hover) : TrackBg;
            if (critical)
            {
                track = Mix(track, BandRed, 0.22f);
            }

            Color col = TrayIcons.GetBatteryColor(st);

            RectangleF rect = new RectangleF(cx - rr, cy - rr, rr * 2f, rr * 2f);
            if (st != null && st.DonglePresent && online && batt < 0 && st.Category != DeviceCategory.Headphone)
            {
                using (Pen dashPen = new Pen(track, strokeWidth * 0.8f))
                {
                    dashPen.StartCap = LineCap.Round;
                    dashPen.EndCap = LineCap.Round;
                    for (int i = 0; i < 24; i++)
                    {
                        float startA = -90f + i * (360f / 24f);
                        g.DrawArc(dashPen, rect, startA, (360f / 24f) * 0.42f);
                    }
                }
            }
            else
            {
                using (Pen trackPen = new Pen(track, strokeWidth))
                {
                    g.DrawEllipse(trackPen, rect);
                }
            }

            float target = (batt >= 0 && batt <= 100) ? (batt / 100f) : 0f;
            float frac = target;
            if (!_previewMode && anim != null && anim.MorphFrom >= 0 && now - anim.MorphStart < MorphDuration)
            {
                float k = Clamp01((float)((now - anim.MorphStart) / MorphDuration));
                float e = EaseOutCubic(k);
                float fromFrac = anim.MorphFrom / 100f;
                frac = fromFrac + (target - fromFrac) * e;
                if (online)
                {
                    col = Mix(anim.MorphFromColor, col, e);
                }
            }

            float enterEase = _previewMode ? 1.0f : EaseOutCubic(enter);
            frac *= enterEase;

            if (!_previewMode && isLow)
            {
                double period = critical ? 1.3 : 2.6;
                float k = 0.5f - 0.5f * (float)Math.Cos((now / period) * Math.PI * 2.0);
                col = Mix(col, track, 0.58f * k);
            }

            if (frac > 0.002f)
            {
                using (Pen arcPen = new Pen(col, strokeWidth))
                {
                    arcPen.StartCap = LineCap.Round;
                    arcPen.EndCap = LineCap.Round;
                    if (frac >= 0.999f)
                    {
                        g.DrawEllipse(arcPen, rect);
                    }
                    else
                    {
                        float sweep = Math.Max(4f, 360f * frac);
                        g.DrawArc(arcPen, rect, -90f, sweep);
                    }
                }
            }

            if (!_previewMode && charging && frac < 0.999f && enter >= 0.99f && frac > 0.02f)
            {
                float span = 360f * frac;
                float seg = Math.Min(36f, span * 0.5f);
                float u = (float)((now % FlowPeriod) / FlowPeriod);
                float e = EaseInOut(u);
                float fade = SmoothStep(0f, 0.15f, u) * (1.0f - SmoothStep(0.85f, 1.0f, u)) * 0.95f;
                float sDeg = -90f + e * (span - seg);
                Color flowCol = WithAlpha(Mix(col, TextWhite, 0.65f), fade);
                using (Pen flowPen = new Pen(flowCol, strokeWidth))
                {
                    flowPen.StartCap = LineCap.Round;
                    flowPen.EndCap = LineCap.Round;
                    g.DrawArc(flowPen, rect, sDeg, seg);
                }
                if (u > 0.8f)
                {
                    float k = (u - 0.8f) / 0.2f;
                    float sc = (k < 0.5f) ? (0.3f + 1.2f * k / 0.5f) : (1.5f - 0.5f * (k - 0.5f) / 0.5f);
                    float op = (k < 0.5f) ? (k / 0.5f) : (1.0f - (k - 0.5f) / 0.5f);
                    double a1 = (-90.0 + span) * Math.PI / 180.0;
                    float tx = cx + rr * (float)Math.Cos(a1);
                    float ty = cy + rr * (float)Math.Sin(a1);
                    float dotR = strokeWidth * 0.55f * sc;
                    using (SolidBrush sb = new SolidBrush(WithAlpha(Mix(col, TextWhite, 0.6f), op)))
                    {
                        g.FillEllipse(sb, tx - dotR, ty - dotR, dotR * 2f, dotR * 2f);
                    }
                }
            }

            Color iconTint = online ? TextWhite : TextDim;
            DrawDeviceIcon(g, st != null ? st.IconKind : DeviceIconKind.Headphones, cx, cy, iconSize, iconTint);
        }

        private void DrawReading(
            Graphics g, float x, float cy, float fontPt,
            DeviceStatus st, DeviceAnimState anim, float enter, float alpha, double now, bool centered)
        {
            Color col = WithAlpha(TrayIcons.GetBatteryColor(st), alpha);
            bool online = st != null && st.DonglePresent && st.Online;
            bool charging = online && st.Charging;

            if (st != null && st.Battery >= 0 && st.Battery <= 100)
            {
                float shown = st.Battery;
                if (!_previewMode && anim != null && anim.MorphFrom >= 0 && now - anim.MorphStart < MorphDuration)
                {
                    float k = Clamp01((float)((now - anim.MorphStart) / MorphDuration));
                    shown = anim.MorphFrom + (st.Battery - anim.MorphFrom) * EaseOutCubic(k);
                }
                float progress = _previewMode ? 1.0f : EaseOutCubic(enter);
                int pct = (int)Math.Round(shown * progress);
                string text = pct.ToString() + "%";

                using (Font f = new Font("Segoe UI", fontPt, FontStyle.Bold))
                using (StringFormat fmt = CreateTypographicFormat())
                using (SolidBrush brush = new SolidBrush(col))
                {
                    SizeF sz = g.MeasureString(text, f, 200, fmt);
                    float boltScale = 0f;
                    if (charging)
                    {
                        if (_previewMode || st.Battery == 100)
                        {
                            boltScale = 1.0f;
                        }
                        else
                        {
                            float u = (float)((now % FlowPeriod) / FlowPeriod);
                            if (u < 0.82f) boltScale = 1.0f;
                            else if (u < 0.91f) boltScale = 1.0f + 0.22f * (u - 0.82f) / 0.09f;
                            else boltScale = 1.22f - 0.22f * (u - 0.91f) / 0.09f;
                        }
                    }

                    float boltH = sz.Height * 0.72f * boltScale;
                    float boltW = charging ? (boltH * 0.72f + 3f) : 0f;
                    float totalW = boltW + sz.Width;
                    float left = centered ? (x - totalW / 2f) : x;

                    if (charging && boltScale > 0.05f)
                    {
                        DrawBolt(g, left + (boltH * 0.36f), cy, boltH, col);
                    }

                    g.DrawString(text, f, brush, new PointF(left + boltW, cy - sz.Height / 2f), fmt);
                }
            }
            else
            {
                string label;
                if (st == null) label = "未初始化";
                else if (!st.DonglePresent) label = "未连接";
                else if (!st.Online) label = st.Category == DeviceCategory.Headphone ? "未连接" : "休眠";
                else label = st.Category == DeviceCategory.Headphone ? "已连接" : "读取中";

                float subPt = Math.Max(8.8f, fontPt * 0.68f);
                using (Font f = new Font("Microsoft YaHei UI", subPt, FontStyle.Bold))
                using (StringFormat fmt = CreateTypographicFormat())
                using (SolidBrush brush = new SolidBrush(col))
                {
                    SizeF sz = g.MeasureString(label, f, 200, fmt);
                    float left = centered ? (x - sz.Width / 2f) : x;
                    g.DrawString(label, f, brush, new PointF(left, cy - sz.Height / 2f), fmt);
                }
            }
        }

        private void DrawFooter(Graphics g, double now)
        {
            DrawCapsuleButton(g, 16f, 266f, 112f, 32f, "立即刷新", "btn_refresh", HitKind.BtnRefresh, true, now);
            DrawCapsuleButton(g, 136f, 266f, 112f, 32f, "INPHIC 驱动", "btn_mouse", HitKind.BtnMouseHub, false, now);
            DrawCapsuleButton(g, 256f, 266f, 112f, 32f, "GS98 驱动", "btn_kb", HitKind.BtnKbDriver, false, now);
        }

        private void DrawCapsuleButton(
            Graphics g, float x, float y, float w, float h,
            string text, string id, HitKind kind, bool hasRefreshIcon, double now)
        {
            AddHit(id, kind, new RectangleF(x, y, w, h), 0, null);
            float hover = GetHoverT(id);
            bool pressed = string.Equals(_pressId, id, StringComparison.Ordinal);
            float scale = pressed ? 0.965f : 1.0f;

            GraphicsState saved = g.Save();
            if (scale < 0.999f)
            {
                float ccx = x + w / 2f;
                float ccy = y + h / 2f;
                g.TranslateTransform(ccx, ccy);
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(-ccx, -ccy);
            }

            Color bg = pressed ? BtnPressBg : Mix(BtnBg, BtnHoverBg, hover);
            Color fg = Mix(TextGray, TextWhite, pressed ? 1.0f : (0.55f + 0.45f * hover));
            Color border = Color.FromArgb((int)(20 + 26 * hover), 255, 255, 255);

            using (GraphicsPath bp = CreateRoundRectPath(x, y, w, h, h / 2f))
            using (SolidBrush bb = new SolidBrush(bg))
            using (Pen bpen = new Pen(border, 1.0f))
            {
                g.FillPath(bb, bp);
                g.DrawPath(bpen, bp);
            }

            using (Font f = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular))
            using (StringFormat fmt = CreateTypographicFormat())
            using (SolidBrush tb = new SolidBrush(fg))
            {
                SizeF sz = g.MeasureString(text, f, 200, fmt);
                float cy = y + h / 2f;
                if (hasRefreshIcon)
                {
                    float iconSz = 11f;
                    float gap = 5f;
                    float totalW = iconSz + gap + sz.Width;
                    float startX = x + (w - totalW) / 2f;

                    float spinDeg = 0f;
                    if (!_previewMode && now - _refreshSpinStart < RefreshSpinDuration)
                    {
                        float k = Clamp01((float)((now - _refreshSpinStart) / RefreshSpinDuration));
                        spinDeg = 360f * EaseOutCubic(k);
                    }
                    DrawRefreshIcon(g, startX + iconSz / 2f, cy, iconSz / 2f, fg, spinDeg);
                    g.DrawString(text, f, tb, new PointF(startX + iconSz + gap, cy - sz.Height / 2f), fmt);
                }
                else
                {
                    g.DrawString(text, f, tb, new PointF(x + (w - sz.Width) / 2f, cy - sz.Height / 2f), fmt);
                }
            }

            g.Restore(saved);
        }

        // ---------- Vector Icons (Daozai-matched) ----------
        private static void DrawDeviceIcon(Graphics g, DeviceIconKind kind, float cx, float cy, float size, Color color)
        {
            switch (kind)
            {
                case DeviceIconKind.Keyboard:
                    DrawKeyboardIcon(g, cx, cy, size, color);
                    break;
                case DeviceIconKind.Mouse:
                    DrawMouseIcon(g, cx, cy, size, color);
                    break;
                case DeviceIconKind.Earbuds:
                    DrawEarbudsIcon(g, cx, cy, size, color);
                    break;
                default:
                    DrawHeadphonesIcon(g, cx, cy, size, color);
                    break;
            }
        }

        private static void DrawKeyboardIcon(Graphics g, float cx, float cy, float size, Color color)
        {
            float s = size / 24f;
            float ox = cx - size / 2f;
            float oy = cy - size / 2f;

            using (GraphicsPath path = new GraphicsPath(FillMode.Alternate))
            {
                AddRoundedRect(path, ox + 2f * s, oy + 5f * s, 20f * s, 14f * s, 3.6f * s);
                float kr = 1.0f * s;
                float[] xs = new float[] { 6f, 9f, 12f, 15f, 18f };
                float[] ys = new float[] { 9f, 12f };
                for (int r = 0; r < ys.Length; r++)
                {
                    for (int c = 0; c < xs.Length; c++)
                    {
                        path.AddEllipse(ox + xs[c] * s - kr, oy + ys[r] * s - kr, kr * 2f, kr * 2f);
                    }
                }
                AddRoundedRect(path, ox + 6.25f * s, oy + 15.1f * s, 11.5f * s, 1.7f * s, 0.85f * s);

                using (SolidBrush brush = new SolidBrush(color))
                {
                    g.FillPath(brush, path);
                }
            }
        }

        private static void DrawMouseIcon(Graphics g, float cx, float cy, float size, Color color)
        {
            float s = size / 24f;
            float ox = cx - size / 2f;
            float oy = cy - size / 2f;

            using (GraphicsPath path = new GraphicsPath(FillMode.Alternate))
            {
                AddRoundedRect(path, ox + 5f * s, oy + 2f * s, 14f * s, 20f * s, 7.0f * s);
                AddRoundedRect(path, ox + 11.2f * s, oy + 1.8f * s, 1.6f * s, 3.9f * s, 0.8f * s);
                AddRoundedRect(path, ox + 10.25f * s, oy + 5.2f * s, 3.5f * s, 5.5f * s, 1.75f * s);

                using (SolidBrush brush = new SolidBrush(color))
                {
                    g.FillPath(brush, path);
                }
            }
        }

        private static void DrawHeadphonesIcon(Graphics g, float cx, float cy, float size, Color color)
        {
            float s = size / 24f;
            float ox = cx - size / 2f;
            float oy = cy - size / 2f;

            // Headband arc (matching headphones-round-bold.svg)
            using (Pen band = new Pen(color, 2.2f * s))
            {
                band.StartCap = LineCap.Round;
                band.EndCap = LineCap.Round;
                g.DrawArc(band, ox + 3.0f * s, oy + 2.8f * s, 18.0f * s, 18.0f * s, 180f, 180f);
            }

            // Left & right rounded earcups
            using (GraphicsPath cups = new GraphicsPath())
            {
                AddRoundedRect(cups, ox + 2.4f * s, oy + 11.5f * s, 5.8f * s, 9.6f * s, 2.9f * s);
                AddRoundedRect(cups, ox + 15.8f * s, oy + 11.5f * s, 5.8f * s, 9.6f * s, 2.9f * s);
                using (SolidBrush brush = new SolidBrush(color))
                {
                    g.FillPath(brush, cups);
                }
            }
        }

        private static void DrawEarbudsIcon(Graphics g, float cx, float cy, float size, Color color)
        {
            float s = size / 24f;
            float ox = cx - size / 2f;
            float oy = cy - size / 2f;

            using (SolidBrush brush = new SolidBrush(color))
            {
                // Left earbud: stem + rounded head + inner ear tip
                using (GraphicsPath leftStem = CreateRoundRectPath(ox + 3.4f * s, oy + 8.6f * s, 3.3f * s, 9.6f * s, 1.65f * s))
                {
                    g.FillPath(brush, leftStem);
                }
                g.FillEllipse(brush, ox + 2.3f * s, oy + 5.6f * s, 6.8f * s, 6.8f * s);
                g.FillEllipse(brush, ox + 6.4f * s, oy + 6.8f * s, 3.8f * s, 3.2f * s);

                // Right earbud (mirrored)
                using (GraphicsPath rightStem = CreateRoundRectPath(ox + 17.3f * s, oy + 8.6f * s, 3.3f * s, 9.6f * s, 1.65f * s))
                {
                    g.FillPath(brush, rightStem);
                }
                g.FillEllipse(brush, ox + 14.9f * s, oy + 5.6f * s, 6.8f * s, 6.8f * s);
                g.FillEllipse(brush, ox + 13.8f * s, oy + 6.8f * s, 3.8f * s, 3.2f * s);
            }
        }

        private static void DrawBolt(Graphics g, float cx, float cy, float h, Color color)
        {
            if (h <= 0.5f) return;
            float s = h / 16.0f;
            PointF[] topTri = new PointF[]
            {
                new PointF(cx + (7.6f - 6f) * s, cy + (0.6f - 8f) * s),
                new PointF(cx + (1.2f - 6f) * s, cy + (9.0f - 8f) * s),
                new PointF(cx + (7.0f - 6f) * s, cy + (9.0f - 8f) * s)
            };
            PointF[] botTri = new PointF[]
            {
                new PointF(cx + (4.2f - 6f) * s, cy + (15.4f - 8f) * s),
                new PointF(cx + (10.8f - 6f) * s, cy + (6.8f - 8f) * s),
                new PointF(cx + (5.0f - 6f) * s, cy + (6.8f - 8f) * s)
            };
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPolygon(brush, topTri);
                g.FillPolygon(brush, botTri);
            }
        }

        private static void DrawRefreshIcon(Graphics g, float cx, float cy, float r, Color color, float spinDeg)
        {
            GraphicsState saved = g.Save();
            g.TranslateTransform(cx, cy);
            if (Math.Abs(spinDeg) > 0.01f)
            {
                g.RotateTransform(spinDeg);
            }
            using (Pen p = new Pen(color, 1.45f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                RectangleF rc = new RectangleF(-r, -r, r * 2f, r * 2f);
                g.DrawArc(p, rc, -45f, 280f);

                double rad = -45.0 * Math.PI / 180.0;
                float ax = r * (float)Math.Cos(rad);
                float ay = r * (float)Math.Sin(rad);
                g.DrawLine(p, ax, ay, ax - 3.2f, ay - 0.1f);
                g.DrawLine(p, ax, ay, ax - 0.1f, ay - 3.2f);
            }
            g.Restore(saved);
        }

        // ---------- Color & Formatting Helpers ----------
        private static Color GetBatteryColorByLevel(int level)
        {
            if (level < 0) return TextDim;
            if (level >= 50) return BandGreen;
            if (level >= 20) return BandYellow;
            if (level >= 10) return BandOrange;
            return BandRed;
        }

        private static Color GetStatusDotColor(DeviceStatus st)
        {
            if (st == null || !st.DonglePresent || !st.Online) return TextDim;
            if (st.Battery >= 0) return TrayIcons.GetBatteryColor(st);
            return AccentCyan;
        }

        private static string FormatCompactStatus(DeviceStatus st)
        {
            if (st == null) return "初始化中";
            if (!st.DonglePresent) return "未插接收器";
            if (!st.Online)
            {
                if (st.Category == DeviceCategory.Headphone) return "未连接";
                if (st.Battery < 0) return "休眠 · 按键唤醒";
                return st.LastUpdated != DateTime.MinValue
                    ? ("休眠 · " + st.LastUpdated.ToString("HH:mm:ss"))
                    : "休眠";
            }
            string prefix = st.Charging ? "充电中" : "在线";
            if (st.LastUpdated != DateTime.MinValue)
            {
                return prefix + " · " + st.LastUpdated.ToString("HH:mm:ss");
            }
            return prefix;
        }

        private static string FormatDetailTime(DeviceStatus st)
        {
            if (st == null || st.LastUpdated == DateTime.MinValue)
            {
                return "等待首次状态同步";
            }
            TimeSpan span = DateTime.Now - st.LastUpdated;
            int secs = (int)Math.Max(0, span.TotalSeconds);
            string ago;
            if (secs < 5) ago = "刚刚";
            else if (secs < 60) ago = secs.ToString() + " 秒前";
            else if (secs < 3600) ago = (secs / 60).ToString() + " 分钟前";
            else ago = (secs / 3600).ToString() + " 小时前";

            return string.Format("更新于 {0} · {1}", st.LastUpdated.ToString("HH:mm:ss"), ago);
        }

        private static StringFormat CreateTypographicFormat()
        {
            StringFormat fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
            fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return fmt;
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Brush brush, float cx, float cy)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (StringFormat fmt = CreateTypographicFormat())
            {
                SizeF sz = g.MeasureString(text, font, 400, fmt);
                g.DrawString(text, font, brush, new PointF(cx - sz.Width / 2f, cy - sz.Height / 2f), fmt);
            }
        }

        private static string FitText(Graphics g, string text, Font font, float maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            using (StringFormat fmt = CreateTypographicFormat())
            {
                if (g.MeasureString(text, font, 600, fmt).Width <= maxWidth)
                {
                    return text;
                }
                int lo = 0;
                int hi = Math.Max(0, text.Length - 1);
                while (lo < hi)
                {
                    int mid = lo + (hi - lo + 1) / 2;
                    string cand = text.Substring(0, mid) + "…";
                    if (g.MeasureString(cand, font, 600, fmt).Width <= maxWidth)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }
                return text.Substring(0, lo) + "…";
            }
        }

        // ---------- Geometry & Math Helpers ----------
        private static GraphicsPath CreateRoundRectPath(float x, float y, float w, float h, float r)
        {
            GraphicsPath path = new GraphicsPath();
            AddRoundedRect(path, x, y, w, h, r);
            return path;
        }

        private static void AddRoundedRect(GraphicsPath path, float x, float y, float w, float h, float r)
        {
            float d = Math.Min(r * 2f, Math.Min(w, h));
            if (d <= 0.1f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return;
            }
            path.StartFigure();
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
        }

        private static Color Mix(Color a, Color b, float t)
        {
            t = Clamp01(t);
            int ca = (int)Math.Round(a.A + (b.A - a.A) * t);
            int cr = (int)Math.Round(a.R + (b.R - a.R) * t);
            int cg = (int)Math.Round(a.G + (b.G - a.G) * t);
            int cb = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(ClampByte(ca), ClampByte(cr), ClampByte(cg), ClampByte(cb));
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            return Color.FromArgb(ClampByte((int)Math.Round(c.A * Clamp01(alpha))), c.R, c.G, c.B);
        }

        private static int ClampByte(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float EaseOutCubic(float t)
        {
            t = Clamp01(t);
            float inv = 1.0f - t;
            return 1.0f - inv * inv * inv;
        }

        private static float EaseInOut(float t)
        {
            t = Clamp01(t);
            return t * t * (3.0f - 2.0f * t);
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Clamp01((x - e0) / (e1 - e0));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
