// ============================================================================
// 模块名称: HyperTabBar.cs
// 所属区域: UI/Controls (复合导航控件层)
// 核心职责:
//   复刻 hyperdrako.jaceee.dev 顶部下划线标签页导航条 (.tabs)，
//   支持 1px 底部 Zinc 分割线、选中态 2px 底部高亮指示条、悬停文本变亮、
//   以及单个标签页的微型状态点（如「游戏联动」已激活指示点）。
// 依赖关系: Theme.UiTheme, Helpers.DpiScaleHelper
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改本文件逻辑、属性或绘图逻辑时，【必须】同步更新上方说明。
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
    public class HyperTabBar : Control
    {
        private string[] tabs = new string[] { "性能与档位", "游戏联动", "偏好设置" };
        private int selectedIndex = 0;
        private int hoverIndex = -1;
        private Rectangle[] tabRects = new Rectangle[0];
        private bool showGameDot = false;
        private Color accentColor = Color.Empty;

        public float DpiScale { get; set; }

        public event Action<int> TabChanged;

        public string[] Tabs
        {
            get { return tabs; }
            set
            {
                tabs = (value != null && value.Length > 0) ? value : new string[] { "性能与档位" };
                if (selectedIndex >= tabs.Length) selectedIndex = 0;
                RecalcTabRects();
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (tabs == null || tabs.Length == 0) return;
                int clamped = Math.Max(0, Math.Min(tabs.Length - 1, value));
                if (selectedIndex != clamped)
                {
                    selectedIndex = clamped;
                    Invalidate();
                    if (TabChanged != null) TabChanged(selectedIndex);
                }
            }
        }

        public bool ShowGameActiveDot
        {
            get { return showGameDot; }
            set { if (showGameDot != value) { showGameDot = value; Invalidate(); } }
        }

        public Color AccentColor
        {
            get { return accentColor; }
            set { if (accentColor != value) { accentColor = value; Invalidate(); } }
        }

        public HyperTabBar()
        {
            DpiScale = 1.0f;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetSelectedIndexSilent(int idx)
        {
            if (tabs == null || tabs.Length == 0) return;
            int clamped = Math.Max(0, Math.Min(tabs.Length - 1, idx));
            if (selectedIndex != clamped)
            {
                selectedIndex = clamped;
                Invalidate();
            }
        }

        private void RecalcTabRects()
        {
            if (tabs == null || tabs.Length == 0)
            {
                tabRects = new Rectangle[0];
                return;
            }
            tabRects = new Rectangle[tabs.Length];
            int x = (int)(16 * DpiScale);
            int padX = (int)(10 * DpiScale);
            int gap = (int)(4 * DpiScale);
            Font f = Font ?? Control.DefaultFont;

            for (int i = 0; i < tabs.Length; i++)
            {
                Size sz = TextRenderer.MeasureText(tabs[i] ?? "", f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                int dotExtra = (i == 1 && showGameDot) ? (int)(10 * DpiScale) : 0;
                int w = sz.Width + padX * 2 + dotExtra;
                tabRects[i] = new Rectangle(x, 0, w, Math.Max(10, Height));
                x += w + gap;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RecalcTabRects();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            RecalcTabRects();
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
            if (idx != hoverIndex)
            {
                hoverIndex = idx;
                Cursor = (idx >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1)
            {
                hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                int idx = HitTest(e.Location);
                if (idx >= 0 && idx != selectedIndex)
                {
                    SelectedIndex = idx;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RecalcTabRects();
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            g.Clear(UiTheme.Surface);

            // Full-width bottom 1px border (HyperDrako .topbar border-bottom)
            using (Pen borderPen = new Pen(UiTheme.Border, 1f))
            {
                g.DrawLine(borderPen, 0, Height - 1, Width, Height - 1);
            }

            if (tabs == null || tabs.Length == 0) return;

            int padX = (int)(10 * DpiScale);
            int lineH = Math.Max(2, (int)Math.Round(2 * DpiScale));
            Color underlineColor = UiTheme.Text;

            for (int i = 0; i < tabs.Length; i++)
            {
                Rectangle r = tabRects[i];
                bool isSel = (i == selectedIndex);
                bool isHov = (i == hoverIndex);

                Color fg = isSel ? UiTheme.Text : (isHov ? UiTheme.Text : UiTheme.Muted);
                Font useFont = isSel ? new Font(Font, FontStyle.Bold) : Font;
                try
                {
                    Rectangle textRect = new Rectangle(r.X + padX, 0, r.Width - padX * 2, Height - lineH);
                    TextRenderer.DrawText(g, tabs[i], useFont, textRect, fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

                    if (i == 1 && showGameDot)
                    {
                        int dotSize = Math.Max(5, (int)Math.Round(5.5f * DpiScale));
                        int dotX = r.Right - padX - dotSize + (int)(2 * DpiScale);
                        int dotY = (Height - lineH - dotSize) / 2;
                        Color dotCol = (!accentColor.IsEmpty) ? UiTheme.GetReadableTextAccent(accentColor) : UiTheme.Ok;
                        using (SolidBrush db = new SolidBrush(dotCol))
                        {
                            g.FillEllipse(db, dotX, dotY, dotSize, dotSize);
                        }
                    }

                    if (isSel)
                    {
                        int uX = r.X + Math.Max(4, (int)(6 * DpiScale));
                        int uW = Math.Max(12, r.Width - Math.Max(8, (int)(12 * DpiScale)));
                        using (SolidBrush ub = new SolidBrush(underlineColor))
                        {
                            g.FillRectangle(ub, uX, Height - lineH, uW, lineH);
                        }
                    }
                }
                finally
                {
                    if (useFont != null && useFont != Font) useFont.Dispose();
                }
            }
        }
    }
}
