// ============================================================================
// 模块名称: OpenMouseThemePicker.cs
// 所属区域: UI/Controls (OpenMouse Control 缩略图主题选择器 .om-theme-grid)
// 核心职责:
//   复刻 OpenMouse Control 界面设置页中的可视化微缩界面预览卡片，
//   提供 Mono / OLED / Light 三款精选主题的一键实时切换与 2px 选中外框高亮。
// 依赖关系: UiTheme, RoundedCard
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改主题列表或微缩预览绘制时，【必须】同步更新上方说明。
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
    public class OpenMouseThemePicker : Control
    {
        public event Action<UiThemeKind> ThemeSelected;

        private static readonly UiThemeKind[] Themes = new UiThemeKind[]
        {
            UiThemeKind.Mono,
            UiThemeKind.Oled,
            UiThemeKind.Light
        };

        private static readonly string[] ThemeNames = new string[] { "Mono", "OLED", "Light" };
        private static readonly string[] ThemeDescsZh = new string[] { "极简中性灰黑", "纯粹零光真黑", "温润暖白纸感" };
        private static readonly string[] ThemeDescsEn = new string[] { "Neutral Dark", "True Black", "Warm Paper" };

        private Rectangle[] tileRects = new Rectangle[3];
        private int hoveredIdx = -1;
        private float dpiScale = 1.0f;
        private Color accentColor = UiTheme.Primary;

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

        public OpenMouseThemePicker()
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
            for (int i = 0; i < tileRects.Length; i++)
            {
                if (tileRects[i].Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Location);
            if (idx != hoveredIdx)
            {
                hoveredIdx = idx;
                Cursor = (idx >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredIdx != -1) { hoveredIdx = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.Location);
            if (idx >= 0 && idx < Themes.Length)
            {
                if (ThemeSelected != null) ThemeSelected(Themes[idx]);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color parentBg = (Parent is RoundedCard) ? ((RoundedCard)Parent).CardColor : (Parent != null ? Parent.BackColor : UiTheme.Surface);
            g.Clear(parentBg);

            int gap = S(12);
            int count = Themes.Length;
            int tileW = Math.Max(80, (Width - gap * (count - 1)) / count);
            int tileH = Math.Max(70, Height - 2);
            int rTile = Math.Max(6, S(9));
            int rPrev = Math.Max(4, S(6));
            Color activeRing = UiTheme.GetReadableTextAccent(accentColor);

            for (int i = 0; i < count; i++)
            {
                int x = i * (tileW + gap);
                int w = (i == count - 1) ? Math.Max(80, Width - x - 1) : tileW;
                Rectangle rc = new Rectangle(x, 1, w, tileH - 1);
                tileRects[i] = rc;

                UiThemeKind kind = Themes[i];
                bool isSel = (UiTheme.CurrentTheme == kind);
                bool isHov = (hoveredIdx == i);

                // Tile shell
                using (GraphicsPath tp = RoundedCard.GetRoundedRectangle(rc, rTile))
                using (SolidBrush tb = new SolidBrush(UiTheme.GetBg(kind)))
                {
                    g.FillPath(tb, tp);
                    Color bCol = isSel ? activeRing : (isHov ? UiTheme.BorderStrong : UiTheme.Border);
                    float bw = isSel ? Math.Max(1.8f, 2.0f * dpiScale) : 1f;
                    using (Pen pen = new Pen(bCol, bw))
                    {
                        g.DrawPath(pen, tp);
                    }
                }

                // Miniature OpenMouse shell preview
                int pPad = S(6);
                int prevH = Math.Max(34, rc.Height - S(34));
                Rectangle rcPrev = new Rectangle(rc.X + pPad, rc.Y + pPad, rc.Width - pPad * 2, prevH);
                int sideW = Math.Max(18, (int)(rcPrev.Width * 0.24f));

                GraphicsState st = g.Save();
                using (GraphicsPath pp = RoundedCard.GetRoundedRectangle(rcPrev, rPrev))
                {
                    g.SetClip(pp);
                    using (SolidBrush sbGround = new SolidBrush(UiTheme.GetBg(kind)))
                    using (SolidBrush sbSide = new SolidBrush(UiTheme.GetSidebarBg(kind)))
                    using (Pen pSep = new Pen(UiTheme.GetBorder(kind), 1f))
                    {
                        g.FillRectangle(sbGround, rcPrev);
                        g.FillRectangle(sbSide, rcPrev.X, rcPrev.Y, sideW, rcPrev.Height);
                        g.DrawLine(pSep, rcPrev.X + sideW, rcPrev.Y, rcPrev.X + sideW, rcPrev.Bottom);
                    }

                    // Mini sidebar dots/lines
                    int sx = rcPrev.X + S(5);
                    using (SolidBrush bFaint = new SolidBrush(UiTheme.GetFaint(kind)))
                    using (SolidBrush bText = new SolidBrush(UiTheme.GetText(kind)))
                    {
                        g.FillRectangle(bText, sx, rcPrev.Y + S(6), Math.Max(6, sideW - S(10)), S(3));
                        g.FillRectangle(bFaint, sx, rcPrev.Y + S(14), Math.Max(6, sideW - S(12)), S(2.5f));
                        g.FillRectangle(bFaint, sx, rcPrev.Y + S(20), Math.Max(6, sideW - S(10)), S(2.5f));
                    }

                    // Mini main workspace lines + card sheet + accent bar
                    int mx = rcPrev.X + sideW + S(7);
                    int mw = Math.Max(20, rcPrev.Right - mx - S(7));
                    using (SolidBrush bTitle = new SolidBrush(UiTheme.GetText(kind)))
                    using (SolidBrush bSub = new SolidBrush(UiTheme.GetFaint(kind)))
                    using (SolidBrush bSheet = new SolidBrush(UiTheme.GetSurface2(kind)))
                    using (Pen pSheet = new Pen(UiTheme.GetBorder(kind), 1f))
                    using (SolidBrush bAcc = new SolidBrush(UiTheme.GetPrimary(kind)))
                    {
                        g.FillRectangle(bTitle, mx, rcPrev.Y + S(6), (int)(mw * 0.48f), S(4));
                        g.FillRectangle(bSub, mx, rcPrev.Y + S(14), (int)(mw * 0.70f), S(3));

                        Rectangle rcSheet = new Rectangle(mx, rcPrev.Y + S(22), mw, Math.Max(14, rcPrev.Height - S(28)));
                        using (GraphicsPath sp = RoundedCard.GetRoundedRectangle(rcSheet, Math.Max(2, S(4))))
                        {
                            g.FillPath(bSheet, sp);
                            g.DrawPath(pSheet, sp);
                        }
                        Rectangle rcAcc = new Rectangle(rcSheet.X + S(5), rcSheet.Y + (rcSheet.Height - S(6)) / 2, S(18), S(6));
                        using (GraphicsPath ap = RoundedCard.GetRoundedRectangle(rcAcc, Math.Max(1, S(2))))
                        {
                            g.FillPath(bAcc, ap);
                        }
                        g.FillRectangle(bSub, rcAcc.Right + S(6), rcSheet.Y + (rcSheet.Height - S(3)) / 2, Math.Max(8, (int)(rcSheet.Width * 0.42f)), S(3));
                    }
                    g.Restore(st);

                    using (Pen pPrev = new Pen(UiTheme.GetBorder(kind), 1f))
                    {
                        g.DrawPath(pPrev, pp);
                    }
                }

                // Bottom theme label + subtitle
                int ly = rcPrev.Bottom + S(4);
                using (Font fName = new Font(this.Font.FontFamily, Math.Max(7.0f, this.Font.Size * 0.90f), FontStyle.Bold))
                using (Font fDesc = new Font(this.Font.FontFamily, Math.Max(6.2f, this.Font.Size * 0.74f), FontStyle.Regular))
                {
                    Color nameCol = UiTheme.GetText(kind);
                    Color descCol = UiTheme.GetFaint(kind);
                    TextRenderer.DrawText(g, ThemeNames[i], fName,
                        new Rectangle(rc.X + S(8), ly, rc.Width - S(16), S(16)), nameCol,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    string descTxt = Localization.IsEnglish ? ThemeDescsEn[i] : ThemeDescsZh[i];
                    TextRenderer.DrawText(g, descTxt, fDesc,
                        new Rectangle(rc.X + S(8), ly, rc.Width - S(16), S(16)), descCol,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
        }
    }
}
