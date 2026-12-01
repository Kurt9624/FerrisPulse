// ============================================================================
// 模块名称: OpenMouseTabWell.cs
// 所属区域: UI/Controls (OpenMouse Control 凹槽分段标签栏 .om-tabs)
// 核心职责:
//   复刻 OpenMouse Control 设备工作区顶部的凹槽式分段标签容器（概览 / 性能调节），
//   采用内嵌凹槽背景 (--well) 与微浮键帽选中态 (--key + 强调色矢量图标)。
// 依赖关系: UiTheme, RoundedCard
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改标签项或绘图逻辑时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值，必须使用 string.Format 或 + 拼接）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public class OpenMouseTabWell : Control
    {
        public event Action<int> TabChanged;

        private string[] GetLabels()
        {
            return new string[] { Localization.Get("tab.overview"), Localization.Get("tab.performance") };
        }
        private int selectedIndex = 0;
        private int hoveredIndex = -1;
        private float dpiScale = 1.0f;
        private Color accentColor = UiTheme.Primary;
        private Rectangle[] tabRects = new Rectangle[2];

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (value < 0) value = 0;
                if (value >= 2) value = 1;
                if (selectedIndex != value)
                {
                    selectedIndex = value;
                    Invalidate();
                    if (TabChanged != null) TabChanged(selectedIndex);
                }
            }
        }

        public void SetSelectedIndexSilent(int idx)
        {
            if (idx < 0) idx = 0;
            if (idx >= 2) idx = 1;
            if (selectedIndex != idx)
            {
                selectedIndex = idx;
                Invalidate();
            }
        }

        public float DpiScale
        {
            get { return dpiScale; }
            set { dpiScale = value > 0.4f ? value : 1.0f; Invalidate(); }
        }

        public Color AccentColor
        {
            get { return accentColor; }
            set { if (accentColor != value) { accentColor = value; Invalidate(); } }
        }

        public OpenMouseTabWell()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        private int S(float px)
        {
            return Math.Max(1, (int)Math.Round(px * dpiScale));
        }

        private int HitTest(Point pt)
        {
            for (int i = 0; i < tabRects.Length; i++)
            {
                if (tabRects[i].Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Location);
            if (idx != hoveredIndex)
            {
                hoveredIndex = idx;
                Cursor = (idx >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredIndex != -1) { hoveredIndex = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.Location);
            if (idx >= 0) SelectedIndex = idx;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color parentBg = (Parent != null) ? Parent.BackColor : UiTheme.Bg;
            g.Clear(parentBg);

            int wellR = Math.Max(5, S(9));
            Rectangle wellRect = new Rectangle(0, 0, Math.Max(10, Width - 1), Math.Max(10, Height - 1));
            using (GraphicsPath wp = RoundedCard.GetRoundedRectangle(wellRect, wellR))
            using (SolidBrush wb = new SolidBrush(UiTheme.Well))
            using (Pen wpen = new Pen(UiTheme.Border, 1f))
            {
                g.FillPath(wb, wp);
                g.DrawPath(wpen, wp);
            }

            string[] labels = GetLabels();
            int pad = Math.Max(3, S(4));
            int gap = Math.Max(2, S(4));
            int innerH = Math.Max(16, Height - pad * 2);
            int tabW = Math.Max(40, (Width - pad * 2 - gap * (labels.Length - 1)) / labels.Length);
            int tabR = Math.Max(4, S(6));
            Color readableAccent = UiTheme.GetReadableTextAccent(accentColor);

            for (int i = 0; i < labels.Length; i++)
            {
                int x = pad + i * (tabW + gap);
                int w = (i == labels.Length - 1) ? Math.Max(40, Width - pad - x) : tabW;
                Rectangle rc = new Rectangle(x, pad, w, innerH);
                tabRects[i] = rc;

                bool isSel = (i == selectedIndex);
                bool isHov = (i == hoveredIndex);

                if (isSel)
                {
                    using (GraphicsPath tp = RoundedCard.GetRoundedRectangle(rc, tabR))
                    using (SolidBrush tb = new SolidBrush(UiTheme.Key))
                    using (Pen tpen = new Pen(UiTheme.BorderStrong, 1f))
                    {
                        g.FillPath(tb, tp);
                        g.DrawPath(tpen, tp);
                    }
                    if (!UiTheme.IsOledMode && UiTheme.TopSheen != Color.Transparent)
                    {
                        using (Pen sheen = new Pen(UiTheme.TopSheen, 1f))
                        {
                            g.DrawLine(sheen, rc.X + tabR, rc.Y + 1, rc.Right - tabR, rc.Y + 1);
                        }
                    }
                }
                else if (isHov)
                {
                    Color hovBg = UiTheme.IsLightMode ? Color.FromArgb(238, 238, 234) : UiTheme.Blend(UiTheme.Well, UiTheme.Text, 0.06f);
                    using (GraphicsPath tp = RoundedCard.GetRoundedRectangle(rc, tabR))
                    using (SolidBrush tb = new SolidBrush(hovBg))
                    {
                        g.FillPath(tb, tp);
                    }
                }

                Color iconCol = isSel ? readableAccent : (isHov ? UiTheme.Muted : UiTheme.Faint);
                Color textCol = isSel ? UiTheme.Text : (isHov ? UiTheme.Text : UiTheme.Muted);

                using (Font f = new Font(this.Font.FontFamily, Math.Max(7.0f, this.Font.Size * 0.94f), FontStyle.Bold))
                {
                    Size tsz = TextRenderer.MeasureText(g, labels[i], f, new Size(int.MaxValue, int.MaxValue),
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    int icoSz = S(14);
                    int icoGap = S(7);
                    int totalW = icoSz + icoGap + tsz.Width;
                    int startX = rc.X + (rc.Width - totalW) / 2;
                    int icoY = rc.Y + (rc.Height - icoSz) / 2;

                    DrawTabIcon(g, i, new Rectangle(startX, icoY, icoSz, icoSz), iconCol);
                    TextRenderer.DrawText(g, labels[i], f,
                        new Rectangle(startX + icoSz + icoGap, rc.Y, tsz.Width + 4, rc.Height), textCol,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
        }

        private void DrawTabIcon(Graphics g, int idx, Rectangle rc, Color color)
        {
            float sw = Math.Max(1.3f, 1.55f * dpiScale);
            using (Pen pen = new Pen(color, sw))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (idx == 0) // Gauge (Overview)
                {
                    g.DrawArc(pen, rc.X + 1, rc.Y + 2, rc.Width - 2, rc.Height - 2, 160, 220);
                    float cx = rc.X + rc.Width / 2f;
                    float cy = rc.Y + rc.Height * 0.62f;
                    g.DrawLine(pen, cx, cy, cx + rc.Width * 0.24f, cy - rc.Height * 0.26f);
                }
                else // BarChart3 (Performance)
                {
                    float w = rc.Width;
                    float h = rc.Height;
                    g.DrawLine(pen, rc.X + w * 0.20f, rc.Bottom - 2, rc.X + w * 0.20f, rc.Y + h * 0.45f);
                    g.DrawLine(pen, rc.X + w * 0.50f, rc.Bottom - 2, rc.X + w * 0.50f, rc.Y + h * 0.18f);
                    g.DrawLine(pen, rc.X + w * 0.80f, rc.Bottom - 2, rc.X + w * 0.80f, rc.Y + h * 0.34f);
                }
            }
        }
    }
}
