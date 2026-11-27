using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PeripheralBatteryTray
{
    public static class TrayIcons
    {
        public static Color GetBatteryColor(DeviceStatus st)
        {
            if (st == null || !st.DonglePresent || st.Battery < 0)
            {
                return Color.FromArgb(142, 142, 153); // #8E8E99 Daozai DIM
            }
            if (!st.Online)
            {
                return Color.FromArgb(170, 142, 142, 153); // dimmed gray when sleeping/disconnected
            }
            if (st.Battery >= 50)
            {
                return Color.FromArgb(48, 209, 88); // #30D158 Daozai GREEN (50-100%)
            }
            if (st.Battery >= 20)
            {
                return Color.FromArgb(255, 196, 61); // #FFC43D Daozai YELLOW (20-49%)
            }
            if (st.Battery >= 10)
            {
                return Color.FromArgb(255, 138, 61); // #FF8A3D Daozai ORANGE (10-19%)
            }
            return Color.FromArgb(242, 48, 70); // #F23046 Daozai RED (<10%)
        }

        public static Color GetRingColor(bool isOuterKeyboard, DeviceStatus st)
        {
            return GetBatteryColor(st);
        }

        private static int GetTrayIconSize()
        {
            int sz = NativeHid.GetSystemMetrics(NativeHid.SM_CXSMICON);
            if (sz < 16) sz = 16;
            if (sz > 64) sz = 64;
            return sz;
        }

        private static void DrawRingArc(Graphics g, float cx, float cy, float radius, float strokeWidth, int battery, Color color)
        {
            if (battery <= 0)
            {
                return;
            }
            int clamped = Math.Max(0, Math.Min(100, battery));
            RectangleF rect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
            using (Pen pen = new Pen(color, strokeWidth))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (clamped >= 100)
                {
                    g.DrawEllipse(pen, rect);
                }
                else
                {
                    float sweep = Math.Max(14f, 360f * (clamped / 100f));
                    g.DrawArc(pen, rect, -90f, sweep);
                }
            }
        }

        public static Icon CreateConcentricRingIcon(DeviceStatus kb, DeviceStatus mouse)
        {
            return CreateConcentricRingIcon(kb, mouse, null);
        }

        public static Icon CreateConcentricRingIcon(DeviceStatus kb, DeviceStatus mouse, DeviceStatus headphone)
        {
            int size = GetTrayIconSize();
            using (Bitmap finalBmp = RenderIconBitmap(kb, mouse, headphone, size))
            {
                IntPtr hIcon = finalBmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeHid.DestroyIcon(hIcon);
                }
            }
        }

        public static Bitmap RenderIconBitmap(DeviceStatus kb, DeviceStatus mouse, DeviceStatus headphone, int size)
        {
            int hi = size * 4;
            Color kbColor = GetBatteryColor(kb);
            Color mouseColor = GetBatteryColor(mouse);
            int kbBatt = (kb != null && kb.DonglePresent) ? kb.Battery : -1;
            int mouseBatt = (mouse != null && mouse.DonglePresent) ? mouse.Battery : -1;

            Bitmap hiBmp = new Bitmap(hi, hi);
            Bitmap finalBmp = new Bitmap(size, size);
            try
            {
                using (Graphics g = Graphics.FromImage(hiBmp))
                {
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);

                    float pad = hi * 0.02f;
                    using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(205, 12, 12, 14)))
                    {
                        g.FillEllipse(bgBrush, pad, pad, hi - pad * 2f, hi - pad * 2f);
                    }

                    float cx = hi / 2f;
                    float cy = hi / 2f;
                    float rOuter = hi * 0.42f;
                    float wOuter = hi * 0.11f;
                    float rInner = hi * 0.26f;
                    float wInner = hi * 0.11f;

                    Color activeTrack = Color.FromArgb(72, 226, 232, 240);
                    Color mutedTrack = Color.FromArgb(32, 226, 232, 240);

                    using (Pen outerTrack = new Pen(kb != null ? activeTrack : mutedTrack, wOuter))
                    using (Pen innerTrack = new Pen(mouse != null ? activeTrack : mutedTrack, wInner))
                    {
                        g.DrawEllipse(outerTrack, cx - rOuter, cy - rOuter, rOuter * 2f, rOuter * 2f);
                        g.DrawEllipse(innerTrack, cx - rInner, cy - rInner, rInner * 2f, rInner * 2f);
                    }

                    if (kb != null)
                    {
                        DrawRingArc(g, cx, cy, rOuter, wOuter, kbBatt, kbColor);
                    }
                    if (mouse != null)
                    {
                        DrawRingArc(g, cx, cy, rInner, wInner, mouseBatt, mouseColor);
                    }

                    // Solid center dot for headphone battery (unified color palette)
                    if (headphone != null)
                    {
                        float dotR = hi * 0.135f;
                        Color hpColor = (headphone.Online && headphone.Battery >= 0)
                            ? GetBatteryColor(headphone)
                            : Color.FromArgb(150, 142, 142, 153);
                        using (SolidBrush hpBrush = new SolidBrush(hpColor))
                        {
                            g.FillEllipse(hpBrush, cx - dotR, cy - dotR, dotR * 2f, dotR * 2f);
                        }
                    }
                }

                using (Graphics gf = Graphics.FromImage(finalBmp))
                {
                    gf.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    gf.SmoothingMode = SmoothingMode.HighQuality;
                    gf.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    gf.Clear(Color.Transparent);
                    gf.DrawImage(hiBmp, new Rectangle(0, 0, size, size), new Rectangle(0, 0, hi, hi), GraphicsUnit.Pixel);
                }

                return finalBmp;
            }
            finally
            {
                hiBmp.Dispose();
            }
        }
    }
}
