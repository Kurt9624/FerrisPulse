// ============================================================================
// 模块名称: SmoothScrollHost.cs
// 所属区域: UI/Controls (极简无闪烁自绘滚轮容器)
// 核心职责:
//   为高内容密度的卡片（如多能力鼠标性能调节页、全展开游戏联动页）提供
//   双缓冲无闪烁滚轮滚动与 4px 极简圆角滚动条滑块，彻底规避 Win32 原生白色滚动条。
//   零后台计时器，静态 0.00% CPU 占用。
// 依赖关系: UiTheme, RoundedCard (纯 .NET 4.0)
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改滚动或绘制逻辑时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值、?.、nameof、out var、=> 属性）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public class SmoothScrollHost : Panel
    {
        private Control hostedControl;
        private int scrollY = 0;
        private int contentHeight = 0;
        private float dpiScale = 1.0f;
        private bool draggingThumb = false;
        private bool hoveringThumb = false;
        private int dragStartMouseY = 0;
        private int dragStartScrollY = 0;

        public float DpiScale
        {
            get { return dpiScale; }
            set { dpiScale = value > 0.4f ? value : 1.0f; Invalidate(); }
        }

        public int ScrollY
        {
            get { return scrollY; }
            set { SetScrollY(value); }
        }

        public int MaxScroll
        {
            get { return Math.Max(0, contentHeight - this.Height); }
        }

        public bool NeedsScroll
        {
            get { return contentHeight > this.Height + 1; }
        }

        public int ScrollbarReserveWidth
        {
            get { return NeedsScroll ? Math.Max(8, (int)Math.Round(10 * dpiScale)) : 0; }
        }

        public SmoothScrollHost()
        {
            this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                          ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.DoubleBuffered = true;
            this.AutoScroll = false;
            this.BackColor = UiTheme.Bg;
        }

        public void SetHostedContent(Control ctrl, int desiredHeight)
        {
            bool changedControl = (hostedControl != ctrl);
            hostedControl = ctrl;
            contentHeight = Math.Max(0, desiredHeight);
            if (ctrl != null && ctrl.Parent != this)
            {
                ctrl.Parent = this;
            }
            if (changedControl)
            {
                scrollY = 0;
            }
            ClampAndPosition();
        }

        public void UpdateContentHeight(int desiredHeight)
        {
            contentHeight = Math.Max(0, desiredHeight);
            ClampAndPosition();
        }

        public void ResetScroll()
        {
            SetScrollY(0);
        }

        public void ScrollByWheelDelta(int delta)
        {
            if (!NeedsScroll || delta == 0) return;
            int step = Math.Max(24, (int)Math.Round(42 * dpiScale));
            int notches = delta / 120;
            if (notches == 0) notches = (delta > 0) ? 1 : -1;
            SetScrollY(scrollY - notches * step);
        }

        private void SetScrollY(int target)
        {
            int max = MaxScroll;
            if (target < 0) target = 0;
            if (target > max) target = max;
            if (scrollY != target)
            {
                scrollY = target;
                if (hostedControl != null)
                {
                    hostedControl.Top = -scrollY;
                }
                InvalidateThumbArea();
            }
        }

        private void ClampAndPosition()
        {
            int max = MaxScroll;
            if (scrollY > max) scrollY = max;
            if (scrollY < 0) scrollY = 0;
            if (hostedControl != null)
            {
                hostedControl.Left = 0;
                hostedControl.Top = -scrollY;
            }
            Invalidate();
        }

        private Rectangle GetThumbRect()
        {
            if (!NeedsScroll || this.Height <= 8 || contentHeight <= 0) return Rectangle.Empty;
            int barW = Math.Max(4, (int)Math.Round(4 * dpiScale));
            int padV = Math.Max(3, (int)Math.Round(4 * dpiScale));
            int trackH = Math.Max(12, this.Height - padV * 2);
            int thumbH = Math.Max((int)Math.Round(28 * dpiScale), (int)Math.Round((float)this.Height * trackH / contentHeight));
            if (thumbH > trackH) thumbH = trackH;
            int max = MaxScroll;
            int travel = Math.Max(0, trackH - thumbH);
            int thumbY = padV + (max > 0 ? (int)Math.Round((float)scrollY * travel / max) : 0);
            int thumbX = this.Width - barW - Math.Max(1, (int)Math.Round(1 * dpiScale));
            return new Rectangle(thumbX, thumbY, barW, thumbH);
        }

        private void InvalidateThumbArea()
        {
            int reserve = Math.Max(12, (int)Math.Round(14 * dpiScale));
            Invalidate(new Rectangle(Math.Max(0, this.Width - reserve), 0, reserve, this.Height));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollByWheelDelta(e.Delta);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !NeedsScroll) return;
            Rectangle tr = GetThumbRect();
            Rectangle hit = Rectangle.Inflate(tr, 4, 2);
            if (hit.Contains(e.Location))
            {
                draggingThumb = true;
                dragStartMouseY = e.Y;
                dragStartScrollY = scrollY;
                this.Capture = true;
                InvalidateThumbArea();
            }
            else if (e.X >= this.Width - Math.Max(12, (int)Math.Round(14 * dpiScale)))
            {
                int padV = Math.Max(3, (int)Math.Round(4 * dpiScale));
                int trackH = Math.Max(12, this.Height - padV * 2);
                float ratio = (float)(e.Y - padV) / trackH;
                SetScrollY((int)Math.Round(ratio * MaxScroll));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (draggingThumb)
            {
                Rectangle tr = GetThumbRect();
                int padV = Math.Max(3, (int)Math.Round(4 * dpiScale));
                int trackH = Math.Max(12, this.Height - padV * 2);
                int travel = Math.Max(1, trackH - tr.Height);
                int dy = e.Y - dragStartMouseY;
                int nextScroll = dragStartScrollY + (int)Math.Round((float)dy * MaxScroll / travel);
                SetScrollY(nextScroll);
                return;
            }
            if (!NeedsScroll) return;
            Rectangle hit = Rectangle.Inflate(GetThumbRect(), 4, 2);
            bool over = hit.Contains(e.Location);
            if (over != hoveringThumb)
            {
                hoveringThumb = over;
                this.Cursor = over ? Cursors.Hand : Cursors.Default;
                InvalidateThumbArea();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (draggingThumb)
            {
                draggingThumb = false;
                this.Capture = false;
                InvalidateThumbArea();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveringThumb && !draggingThumb)
            {
                hoveringThumb = false;
                this.Cursor = Cursors.Default;
                InvalidateThumbArea();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampAndPosition();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(UiTheme.Bg);
            if (!NeedsScroll) return;
            Rectangle tr = GetThumbRect();
            if (tr.IsEmpty) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color thumbCol = draggingThumb ? UiTheme.Text : (hoveringThumb ? UiTheme.Muted : UiTheme.BorderStrong);
            int radius = Math.Max(2, tr.Width / 2);
            using (GraphicsPath gp = RoundedCard.GetRoundedRectangle(tr, radius))
            using (SolidBrush br = new SolidBrush(thumbCol))
            {
                g.FillPath(br, gp);
            }
        }
    }
}
