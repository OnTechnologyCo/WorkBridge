// 4K / 고해상도 DPI 및 Windows 접근성 글자 크기(TextScaleFactor) 대응 WinForms 스케일러.
//
// Native.MakeDpiAware()가 PROCESS_PER_MONITOR_DPI_AWARE를 켜므로, 96 DPI 기준 고정 좌표로
// 작성된 WinForms 창은 4K(150%~250% DPI) 또는 큰 글자 설정에서 폰트만 커지고 컨트롤 박스가
// 겹치거나 잘린다.
// 이 클래스는 96 DPI 설계 좌표·폰트를 기록한 뒤 현재 DPI · TextScaleFactor · 사용자 배율을
// 합산해 컨트롤 위치/크기/컬럼 너비와 픽셀 단위 폰트를 동일 비율로 스케일링한다.
// 또한 창 크기 조절(Sizable), 최대화, AutoScroll, WM_DPICHANGED/WM_SETTINGCHANGE 실시간
// 반영을 공통으로 제공한다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WorkBridge
{
    internal sealed class UiScaler : IDisposable
    {
        private sealed class NodeInfo
        {
            public Control Control;
            public Rectangle DesignBounds;
            public Font OriginalFont;
            public bool OriginalAutoSize;
            public int[] ColumnWidths;
            public bool StretchX;
            public bool AnchorRight;
            public bool StretchY;
            public bool AnchorBottom;
        }

        private sealed class MessageHook : NativeWindow
        {
            private readonly UiScaler owner;
            internal MessageHook(UiScaler scaler) { owner = scaler; }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x02E0) // WM_DPICHANGED
                {
                    int nextDpi = (int)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    Rect suggested = (Rect)Marshal.PtrToStructure(m.LParam, typeof(Rect));
                    base.WndProc(ref m);
                    owner.OnDpiChanged(nextDpi, Rectangle.FromLTRB(suggested.Left, suggested.Top, suggested.Right, suggested.Bottom));
                    return;
                }
                base.WndProc(ref m);
                if (m.Msg == 0x001A || m.Msg == 0x007E) // WM_SETTINGCHANGE / WM_DISPLAYCHANGE
                {
                    owner.RefreshSystemMetrics();
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        private readonly Form form;
        private readonly Size designClientSize;
        private readonly List<NodeInfo> nodes = new List<NodeInfo>();
        private readonly Dictionary<Control, NodeInfo> byControl = new Dictionary<Control, NodeInfo>();
        private readonly List<Font> ownedFonts = new List<Font>();
        private readonly MessageHook hook;

        private int currentDpi = 96;
        private float currentTextScale = 1.0f;
        private float userZoom = 1.0f;
        private int scaledBaseWidth;
        private int scaledBaseHeight;
        private bool applying;
        private bool disposed;

        // 전역 사용자 배율 (0 = 자동, 그 외 80~150%). 자식 대화상자도 메인 창 배율을 따른다.
        internal static int GlobalZoomPercent = 0;

        internal event Action MetricsChanged;

        internal int Dpi { get { return currentDpi; } }
        internal float TextScale { get { return currentTextScale; } }
        internal float UserZoom { get { return userZoom; } }
        internal float EffectiveScale { get { return Math.Max(0.75f, (currentDpi / 96.0f) * currentTextScale * userZoom); } }
        internal int BaseScaledWidth { get { return scaledBaseWidth; } }
        internal int BaseScaledHeight { get { return scaledBaseHeight; } }

        internal static UiScaler Attach(Form target)
        {
            if (target == null) return null;
            return new UiScaler(target);
        }

        private UiScaler(Form target)
        {
            form = target;
            designClientSize = form.ClientSize;

            form.AutoScaleMode = AutoScaleMode.None;
            form.FormBorderStyle = FormBorderStyle.Sizable;
            form.MaximizeBox = true;
            form.AutoScroll = true;

            CaptureTree(form);

            currentDpi = ReadWindowDpi(form);
            currentTextScale = ReadTextScale();
            userZoom = ZoomFromPercent(GlobalZoomPercent);

            hook = new MessageHook(this);
            if (form.IsHandleCreated) hook.AssignHandle(form.Handle);
            form.HandleCreated += delegate
            {
                if (!disposed && form.IsHandleCreated)
                {
                    hook.AssignHandle(form.Handle);
                    int handleDpi = ReadWindowDpi(form);
                    if (handleDpi > 0 && handleDpi != currentDpi)
                    {
                        currentDpi = handleDpi;
                        Apply(Screen.FromControl(form).WorkingArea, true);
                    }
                }
            };
            form.HandleDestroyed += delegate { try { hook.ReleaseHandle(); } catch { } };
            form.Shown += delegate
            {
                if (disposed) return;
                int handleDpi = ReadWindowDpi(form);
                float ts = ReadTextScale();
                if (handleDpi != currentDpi || Math.Abs(ts - currentTextScale) > 0.001f)
                {
                    currentDpi = handleDpi;
                    currentTextScale = ts;
                }
                Apply(Screen.FromControl(form).WorkingArea, true);
            };
            form.Resize += delegate
            {
                if (!disposed && !applying) ApplyStretchLayout();
            };
            form.Disposed += delegate { Dispose(); };

            Apply(Screen.FromControl(form).WorkingArea, true);
        }

        internal void MarkStretchX(params Control[] controls)
        {
            foreach (Control c in controls)
            {
                NodeInfo n;
                if (c != null && byControl.TryGetValue(c, out n)) n.StretchX = true;
            }
            ApplyStretchLayout();
        }

        internal void MarkAnchorRight(params Control[] controls)
        {
            foreach (Control c in controls)
            {
                NodeInfo n;
                if (c != null && byControl.TryGetValue(c, out n)) n.AnchorRight = true;
            }
            ApplyStretchLayout();
        }

        internal void MarkStretchY(params Control[] controls)
        {
            foreach (Control c in controls)
            {
                NodeInfo n;
                if (c != null && byControl.TryGetValue(c, out n)) n.StretchY = true;
            }
            ApplyStretchLayout();
        }

        internal void MarkAnchorBottom(params Control[] controls)
        {
            foreach (Control c in controls)
            {
                NodeInfo n;
                if (c != null && byControl.TryGetValue(c, out n)) n.AnchorBottom = true;
            }
            ApplyStretchLayout();
        }

        internal void SetUserZoomPercent(int percent)
        {
            GlobalZoomPercent = percent;
            userZoom = ZoomFromPercent(percent);
            Apply(Screen.FromControl(form).WorkingArea, true);
        }

        /// <summary>테스트 및 시뮬레이션용 메트릭 직접 지정 (OS 설정은 건드리지 않는다).</summary>
        internal void SetDisplayMetrics(int dpi, float textScale, float zoom, Rectangle workArea)
        {
            if (dpi < 96 || dpi > 480) throw new ArgumentOutOfRangeException("dpi");
            if (textScale < 1.0f || textScale > 2.5f) throw new ArgumentOutOfRangeException("textScale");
            if (zoom < 0.75f || zoom > 1.75f) throw new ArgumentOutOfRangeException("zoom");
            currentDpi = dpi;
            currentTextScale = textScale;
            userZoom = zoom;
            Apply(workArea, true);
        }

        internal string FormatDisplaySummary()
        {
            Screen scr = Screen.FromControl(form);
            int dpiPct = (int)Math.Round(currentDpi * 100.0 / 96.0);
            int textPct = (int)Math.Round(currentTextScale * 100.0);
            return string.Format("화면 {0}×{1} · DPI {2}% · 글자 {3}%",
                scr.Bounds.Width, scr.Bounds.Height, dpiPct, textPct);
        }

        private static float ZoomFromPercent(int percent)
        {
            if (percent <= 0) return 1.0f;
            return Math.Max(0.75f, Math.Min(1.75f, percent / 100.0f));
        }

        private void CaptureTree(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var info = new NodeInfo
                {
                    Control = c,
                    DesignBounds = c.Bounds,
                    OriginalFont = c.Font,
                    OriginalAutoSize = (c is Label) && ((Label)c).AutoSize
                };
                ListView lv = c as ListView;
                if (lv != null && lv.Columns.Count > 0)
                {
                    info.ColumnWidths = new int[lv.Columns.Count];
                    for (int i = 0; i < lv.Columns.Count; i++) info.ColumnWidths[i] = lv.Columns[i].Width;
                }
                ListBox lb = c as ListBox;
                if (lb != null) lb.IntegralHeight = false;

                nodes.Add(info);
                byControl[c] = info;
                if (c.Controls.Count > 0) CaptureTree(c);
            }
        }

        private void OnDpiChanged(int nextDpi, Rectangle suggestedBounds)
        {
            if (disposed || nextDpi <= 0) return;
            currentDpi = nextDpi;
            currentTextScale = ReadTextScale();
            Apply(Screen.FromRectangle(suggestedBounds).WorkingArea, true);
        }

        private void RefreshSystemMetrics()
        {
            if (disposed) return;
            int nextDpi = ReadWindowDpi(form);
            float nextText = ReadTextScale();
            if (nextDpi != currentDpi || Math.Abs(nextText - currentTextScale) > 0.001f)
            {
                currentDpi = nextDpi;
                currentTextScale = nextText;
                Apply(Screen.FromControl(form).WorkingArea, true);
            }
            else
            {
                RaiseMetricsChanged();
            }
        }

        private void Apply(Rectangle workArea, bool resizeWindow)
        {
            if (disposed) return;
            applying = true;
            try
            {
                form.SuspendLayout();
                float scale = EffectiveScale;

                // 이전 스크롤 오프셋을 초기화해야 좌표가 어긋나지 않는다.
                form.AutoScrollPosition = Point.Empty;

                var prevFonts = new List<Font>(ownedFonts);
                ownedFonts.Clear();

                for (int i = 0; i < nodes.Count; i++)
                {
                    NodeInfo n = nodes[i];
                    Control c = n.Control;
                    if (c.IsDisposed) continue;

                    // 1) 폰트 픽셀 크기를 DPI * TextScale * UserZoom 과 동일 비율로 설정한다.
                    if (n.OriginalFont != null)
                    {
                        float px = Math.Max(8f, n.OriginalFont.SizeInPoints * 96f / 72f * scale);
                        Font nextFont = new Font(n.OriginalFont.FontFamily, px, n.OriginalFont.Style, GraphicsUnit.Pixel);
                        if (c.Font != null && c.Font.Equals(nextFont))
                        {
                            nextFont.Dispose();
                            if (prevFonts.Contains(c.Font)) ownedFonts.Add(c.Font);
                        }
                        else
                        {
                            c.Font = nextFont;
                            ownedFonts.Add(nextFont);
                        }
                    }

                    // 2) 96 DPI 설계 좌표를 동일 배율로 변환한다.
                    int x = ScaleInt(n.DesignBounds.X, scale);
                    int y = ScaleInt(n.DesignBounds.Y, scale);
                    int w = ScaleInt(n.DesignBounds.Width, scale);
                    int h = ScaleInt(n.DesignBounds.Height, scale);

                    if (c is Button && c.Font != null)
                    {
                        int minBtnH = c.Font.Height + ScaleInt(8, scale);
                        if (h < minBtnH) h = minBtnH;
                    }

                    if (n.OriginalAutoSize && c is Label)
                    {
                        c.Location = new Point(x, y);
                    }
                    else
                    {
                        c.SetBounds(x, y, w, h);
                    }

                    ListView lv = c as ListView;
                    if (lv != null && n.ColumnWidths != null)
                    {
                        int count = Math.Min(lv.Columns.Count, n.ColumnWidths.Length);
                        for (int k = 0; k < count; k++)
                            lv.Columns[k].Width = Math.Max(24, ScaleInt(n.ColumnWidths[k], scale));
                    }
                }

                for (int i = 0; i < prevFonts.Count; i++)
                {
                    if (!ownedFonts.Contains(prevFonts[i]))
                    {
                        try { prevFonts[i].Dispose(); } catch { }
                    }
                }

                scaledBaseWidth = ScaleInt(designClientSize.Width, scale);
                scaledBaseHeight = ScaleInt(designClientSize.Height, scale);

                form.AutoScrollMinSize = new Size(scaledBaseWidth, scaledBaseHeight);

                if (resizeWindow)
                {
                    form.MinimumSize = Size.Empty;
                    int frameW = Math.Max(16, form.Width - form.ClientSize.Width);
                    int frameH = Math.Max(39, form.Height - form.ClientSize.Height);

                    int wantOuterW = scaledBaseWidth + frameW;
                    int wantOuterH = scaledBaseHeight + frameH;

                    int maxW = Math.Max(320, workArea.Width - 16);
                    int maxH = Math.Max(240, workArea.Height - 16);

                    // 세로 스크롤바가 필요하면 가로 여백을 스크롤바 너비만큼 보탠다.
                    if (wantOuterH > maxH) wantOuterW += SystemInformation.VerticalScrollBarWidth;

                    int finalW = Math.Min(wantOuterW, maxW);
                    int finalH = Math.Min(wantOuterH, maxH);

                    form.Size = new Size(finalW, finalH);
                    form.MinimumSize = new Size(
                        Math.Min(Math.Max(340, ScaleInt(360, scale)), maxW),
                        Math.Min(Math.Max(260, ScaleInt(280, scale)), maxH));

                    if (form.Visible)
                    {
                        int nx = Math.Max(workArea.Left, Math.Min(form.Left, workArea.Right - form.Width));
                        int ny = Math.Max(workArea.Top, Math.Min(form.Top, workArea.Bottom - form.Height));
                        form.Location = new Point(nx, ny);
                    }
                }

                form.ResumeLayout(true);
            }
            finally
            {
                applying = false;
            }

            ApplyStretchLayout();
            RaiseMetricsChanged();
        }

        private void ApplyStretchLayout()
        {
            if (disposed || applying || scaledBaseWidth <= 0 || scaledBaseHeight <= 0) return;
            applying = true;
            try
            {
                float scale = EffectiveScale;
                int extraW = Math.Max(0, form.ClientSize.Width - scaledBaseWidth);
                int extraH = Math.Max(0, form.ClientSize.Height - scaledBaseHeight);
                Point scroll = form.AutoScrollPosition;

                for (int i = 0; i < nodes.Count; i++)
                {
                    NodeInfo n = nodes[i];
                    Control c = n.Control;
                    if (c.IsDisposed) continue;
                    if (!n.StretchX && !n.AnchorRight && !n.StretchY && !n.AnchorBottom) continue;

                    int baseX = ScaleInt(n.DesignBounds.X, scale);
                    int baseY = ScaleInt(n.DesignBounds.Y, scale);
                    int baseW = ScaleInt(n.DesignBounds.Width, scale);
                    int baseH = ScaleInt(n.DesignBounds.Height, scale);

                    // 최상위 컨트롤은 AutoScrollPosition 오프셋을 반영해야 한다.
                    if (c.Parent == form)
                    {
                        baseX += scroll.X;
                        baseY += scroll.Y;
                    }

                    int x = n.AnchorRight ? baseX + extraW : baseX;
                    int y = n.AnchorBottom ? baseY + extraH : baseY;
                    int w = n.StretchX ? baseW + extraW : baseW;
                    int h = n.StretchY ? baseH + extraH : baseH;

                    if (c is Button && c.Font != null)
                    {
                        int minBtnH = c.Font.Height + ScaleInt(8, scale);
                        if (h < minBtnH) h = minBtnH;
                    }

                    if (n.OriginalAutoSize && c is Label)
                        c.Location = new Point(x, y);
                    else
                        c.SetBounds(x, y, Math.Max(16, w), Math.Max(16, h));
                }
            }
            finally
            {
                applying = false;
            }
        }

        private void RaiseMetricsChanged()
        {
            Action h = MetricsChanged;
            if (h != null) { try { h(); } catch { } }
        }

        private static int ScaleInt(int value, float scale)
        {
            return (int)Math.Round(value * scale);
        }

        internal static int ReadWindowDpi(Form form)
        {
            try
            {
                if (form != null && form.IsHandleCreated)
                {
                    int d = (int)GetDpiForWindow(form.Handle);
                    if (d >= 96 && d <= 480) return d;
                }
            }
            catch { }
            try
            {
                if (form != null)
                {
                    using (Graphics g = form.CreateGraphics())
                    {
                        int d = (int)Math.Round(g.DpiY);
                        if (d >= 96 && d <= 480) return d;
                    }
                }
            }
            catch { }
            return 96;
        }

        internal static float ReadTextScale()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility"))
                {
                    object value = key == null ? null : key.GetValue("TextScaleFactor");
                    if (value is int)
                        return Math.Max(1.0f, Math.Min(2.25f, (int)value / 100.0f));
                }
            }
            catch { }
            return 1.0f;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { hook.ReleaseHandle(); } catch { }
            for (int i = 0; i < ownedFonts.Count; i++)
            {
                try { ownedFonts[i].Dispose(); } catch { }
            }
            ownedFonts.Clear();
        }
    }
}
