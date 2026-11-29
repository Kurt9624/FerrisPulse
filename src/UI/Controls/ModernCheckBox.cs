// ============================================================================
// 模块名称: ModernCheckBox.cs
// 所属区域: UI/Controls (基础原子控件层)
// 核心职责:
//   现代化深色暗黑风复选框，具备鼠标平滑高亮悬停、圆角方框及矢量平滑对勾绘制，
//   勾选框与文本间距跟随控件字体高度等比无极缩放，彻底杜绝高行高下勾选框过度膨胀遮挡文字。
//   可选支持「左框总开关 + 右文字悬浮链接点击」双区交互模式 (TextActsAsActionLink / TextLinkClicked)。
// 依赖关系: RoundedCard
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
    public class ModernCheckBox : Control
    {
        private bool isChecked = false;
        private bool isHovered = false;
        private bool isTextHovered = false;
        private int lastMouseDownX = -1;
        private Color accentColor = Color.FromArgb(0, 200, 83);
        private float pillProgress = 0.0f;
        private float pillStartProgress = 0.0f;
        private DateTime pillAnimStart = DateTime.MinValue;
        private System.Windows.Forms.Timer pillAnimTimer = null;

        public event EventHandler CheckedChanged;
        public event EventHandler TextLinkClicked;

        public bool TextActsAsActionLink { get; set; }
        public Color TextLinkColor { get; set; }
        public Color TextLinkHoverColor { get; set; }
        public bool UsePillSwitch { get; set; }
        public bool PillOnRight { get; set; }

        public Color AccentColor
        {
            get { return accentColor; }
            set { if (accentColor != value) { accentColor = value; Invalidate(); } }
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked != value)
                {
                    isChecked = value;
                    StartPillAnimation(value ? 1.0f : 0.0f);
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        private void StartPillAnimation(float target)
        {
            if (!UsePillSwitch || !IsHandleCreated || !Visible || DesignMode)
            {
                if (pillAnimTimer != null) pillAnimTimer.Stop();
                pillProgress = target;
                return;
            }

            pillStartProgress = pillProgress;
            pillAnimStart = DateTime.UtcNow;
            if (pillAnimTimer == null)
            {
                pillAnimTimer = new System.Windows.Forms.Timer();
                pillAnimTimer.Interval = 15;
                pillAnimTimer.Tick += (s, e) =>
                {
                    float goal = isChecked ? 1.0f : 0.0f;
                    double elapsed = (DateTime.UtcNow - pillAnimStart).TotalMilliseconds;
                    float t = (float)(elapsed / 120.0);
                    if (t >= 1.0f || !Visible || IsDisposed)
                    {
                        pillProgress = goal;
                        pillAnimTimer.Stop();
                    }
                    else
                    {
                        float inv = 1.0f - t;
                        float ease = 1.0f - (inv * inv * inv);
                        pillProgress = pillStartProgress + (goal - pillStartProgress) * ease;
                    }
                    Invalidate();
                };
            }
            pillAnimTimer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && pillAnimTimer != null)
            {
                pillAnimTimer.Stop();
                pillAnimTimer.Dispose();
                pillAnimTimer = null;
            }
            base.Dispose(disposing);
        }

        public ModernCheckBox()
        {
            Cursor = Cursors.Hand;
            UsePillSwitch = true;
            TextLinkColor = Color.Empty;
            TextLinkHoverColor = Color.Empty;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private int GetTextStartX()
        {
            float ratio = Math.Max(0.45f, Font != null ? Font.Height / 15.5f : (Height > 0 ? Height / 24.0f : 1.0f));
            if (UsePillSwitch)
            {
                int trackH = Math.Max(10, (int)Math.Round(15 * ratio));
                if (Height > 4 && trackH > Height - 2) trackH = Height - 2;
                int trackW = Math.Max(18, (int)Math.Round(trackH * 1.72f));
                return 1 + trackW + Math.Max(4, (int)Math.Round(6 * ratio));
            }
            int boxSize = Math.Max(8, (int)Math.Round(14 * ratio));
            if (Height > 4 && boxSize > Height - 2) boxSize = Height - 2;
            return 1 + boxSize + Math.Max(3, (int)Math.Round(5 * ratio));
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            if (!Enabled) return;
            base.OnMouseEnter(e);
            isHovered = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Enabled) return;
            bool nowTextHover = TextActsAsActionLink && e.X >= GetTextStartX() - 2;
            if (nowTextHover != isTextHovered)
            {
                isTextHovered = nowTextHover;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (!Enabled) return;
            base.OnMouseLeave(e);
            isHovered = false;
            isTextHovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) lastMouseDownX = e.X;
            base.OnMouseDown(e);
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            if (TextActsAsActionLink && lastMouseDownX >= GetTextStartX() - 2)
            {
                lastMouseDownX = -1;
                if (TextLinkClicked != null) TextLinkClicked(this, EventArgs.Empty);
                return;
            }
            lastMouseDownX = -1;
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            base.OnPaint(pevent);
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color parentBg = (Parent is RoundedCard) ? ((RoundedCard)Parent).CardColor : (Parent != null ? Parent.BackColor : UiTheme.Surface);
            g.Clear(parentBg);

            float ratio = Math.Max(0.45f, Font != null ? Font.Height / 15.5f : (Height > 0 ? Height / 24.0f : 1.0f));
            bool isLight = UiTheme.IsLightMode;
            Color textCol;
            if (!Enabled)
            {
                textCol = UiTheme.Faint;
            }
            else if (TextActsAsActionLink)
            {
                Color linkNorm = (TextLinkColor != Color.Empty) ? TextLinkColor : UiTheme.Text;
                Color linkHov = (TextLinkHoverColor != Color.Empty) ? TextLinkHoverColor : UiTheme.GetReadableTextAccent(accentColor);
                textCol = isTextHovered ? linkHov : linkNorm;
            }
            else
            {
                textCol = isHovered ? UiTheme.Text : UiTheme.Text;
                if (!isHovered && ForeColor != Control.DefaultForeColor && ForeColor != Color.Empty && ForeColor != Color.Black)
                {
                    textCol = UiTheme.Text;
                }
            }

            int textX = 0;
            Rectangle textRect = Rectangle.Empty;
            TextFormatFlags textAlignFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

            if (UsePillSwitch)
            {
                // HyperDrako Panel .switch pill toggle (36x20 ratio)
                int trackH = Math.Max(10, (int)Math.Round(15 * ratio));
                if (Height > 4 && trackH > Height - 2) trackH = Height - 2;
                int trackW = Math.Max(18, (int)Math.Round(trackH * 1.72f));
                int trackY = (Height - trackH) / 2;
                int trackX = PillOnRight ? Math.Max(1, Width - trackW - 1) : 1;
                Rectangle trackRect = new Rectangle(trackX, trackY, trackW, trackH);

                float prog = pillProgress;
                if (prog < 0f) prog = 0f;
                if (prog > 1f) prog = 1f;

                bool switchHover = isHovered && (!TextActsAsActionLink || !isTextHovered);
                Color offBg = !Enabled ? UiTheme.Surface3 : (switchHover ? UiTheme.Surface3 : UiTheme.Well);
                Color onBg = !Enabled
                    ? UiTheme.Blend(UiTheme.Surface3, accentColor, 0.30f)
                    : (switchHover ? (isLight ? ControlPaint.Dark(accentColor, 0.06f) : ControlPaint.Light(accentColor, 0.10f)) : accentColor);
                Color trackFill = (prog <= 0.01f) ? offBg : ((prog >= 0.99f) ? onBg : UiTheme.Blend(offBg, onBg, prog));

                int rad = Math.Max(4, trackH / 2);
                using (GraphicsPath path = RoundedCard.GetRoundedRectangle(trackRect, rad))
                {
                    using (SolidBrush tb = new SolidBrush(trackFill))
                    {
                        g.FillPath(tb, path);
                    }
                    if (prog < 0.85f)
                    {
                        using (Pen bp = new Pen(UiTheme.Border, 1f))
                        {
                            g.DrawPath(bp, path);
                        }
                    }
                }

                int inset = Math.Max(2, (int)Math.Round(2 * ratio));
                int knobD = Math.Max(6, trackH - inset * 2);
                float leftKnobX = trackRect.Left + inset;
                float rightKnobX = trackRect.Right - inset - knobD;
                int knobX = (int)Math.Round(leftKnobX + (rightKnobX - leftKnobX) * prog);
                int knobY = trackRect.Top + inset;
                Color knobOff = !Enabled ? UiTheme.Surface : (isLight ? Color.White : Color.FromArgb(228, 228, 231));
                Color knobOn = !Enabled ? UiTheme.Surface : (UiTheme.IsBrightColor(accentColor) ? Color.FromArgb(24, 24, 27) : Color.FromArgb(250, 250, 250));
                Color knobColor = (prog <= 0.01f) ? knobOff : ((prog >= 0.99f) ? knobOn : UiTheme.Blend(knobOff, knobOn, prog));

                using (SolidBrush kb = new SolidBrush(knobColor))
                {
                    g.FillEllipse(kb, knobX, knobY, knobD, knobD);
                }

                int textGap = Math.Max(4, (int)Math.Round(6 * ratio));
                if (PillOnRight)
                {
                    textRect = new Rectangle(0, 0, Math.Max(0, trackRect.Left - textGap), Height);
                    textAlignFlags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                    if (Enabled && !isHovered && !isChecked)
                    {
                        textCol = UiTheme.Muted;
                    }
                }
                else
                {
                    textX = trackRect.Right + textGap;
                    textRect = new Rectangle(textX, 0, Math.Max(4, Width - textX), Height);
                }
            }
            else
            {
                int boxSize = Math.Max(8, (int)Math.Round(14 * ratio));
                if (Height > 4 && boxSize > Height - 2) boxSize = Height - 2;
                int boxY = (Height - boxSize) / 2;
                Rectangle boxRect = new Rectangle(1, boxY, boxSize, boxSize);

                bool boxHover = isHovered && (!TextActsAsActionLink || !isTextHovered);
                Color boxBg = !Enabled
                    ? (isChecked ? UiTheme.Blend(UiTheme.Surface3, accentColor, 0.25f) : UiTheme.Surface2)
                    : (isChecked ? (boxHover ? ControlPaint.Light(accentColor, 0.12f) : accentColor) : (boxHover ? UiTheme.Surface3 : UiTheme.Surface2));
                Color boxBorder = !Enabled
                    ? UiTheme.Border
                    : (isChecked ? accentColor : (boxHover ? UiTheme.BorderStrong : UiTheme.Border));

                int cornerR = Math.Max(2, (int)Math.Round(3.5f * ratio));
                using (GraphicsPath path = RoundedCard.GetRoundedRectangle(boxRect, cornerR))
                {
                    using (SolidBrush brush = new SolidBrush(boxBg)) g.FillPath(brush, path);
                    using (Pen pen = new Pen(boxBorder, 1f)) g.DrawPath(pen, path);
                }

                if (isChecked)
                {
                    float bScale = boxSize / 16.0f;
                    Color checkPenColor = !Enabled ? UiTheme.Faint : (UiTheme.IsBrightColor(accentColor) ? Color.FromArgb(24, 24, 27) : Color.White);
                    using (Pen checkPen = new Pen(checkPenColor, Math.Max(1.1f, 2.0f * bScale)))
                    {
                        checkPen.StartCap = LineCap.Round;
                        checkPen.EndCap = LineCap.Round;
                        PointF[] checkPoints = new PointF[]
                        {
                            new PointF(boxRect.Left + 3.5f * bScale, boxRect.Top + 8.5f * bScale),
                            new PointF(boxRect.Left + 6.5f * bScale, boxRect.Top + 11.5f * bScale),
                            new PointF(boxRect.Left + 12.5f * bScale, boxRect.Top + 4.5f * bScale)
                        };
                        g.DrawLines(checkPen, checkPoints);
                    }
                }
                textX = boxRect.Right + Math.Max(3, (int)Math.Round(5 * ratio));
                textRect = new Rectangle(textX, 0, Math.Max(4, Width - textX), Height);
            }

            if (!string.IsNullOrEmpty(Text) && textRect.Width > 2)
            {
                TextRenderer.DrawText(g, Text, Font, textRect, textCol, textAlignFlags);
            }
        }
    }
}
