// ============================================================================
// 模块名称: ModernSegmentButton.cs
// 所属区域: UI/Controls (基础原子控件层)
// 核心职责:
//   分段按钮项（用于 DPI 档位选择、回报率选择等），具备选中/预设/悬停多种高光模式，支持长文本/双轴自适应缩放。
//   支持自定义品牌强调色（AccentColor）。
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
    public class ModernSegmentButton : Control
    {
        private bool isSelected = false;
        private bool isHovered = false;
        private bool isPreset = false;
        private Color accentColor = Color.FromArgb(0, 200, 83);

        public bool Selected
        {
            get { return isSelected; }
            set { if (isSelected != value) { isSelected = value; Invalidate(); } }
        }

        public bool IsPreset
        {
            get { return isPreset; }
            set { if (isPreset != value) { isPreset = value; Invalidate(); } }
        }

        public Color AccentColor
        {
            get { return accentColor; }
            set { if (accentColor != value) { accentColor = value; Invalidate(); } }
        }

        public ModernSegmentButton()
        {
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        // 只读态（设备固件不支持某项写入，例如回报率）：
        // 视觉上等同禁用（灰化、无 hover 高亮、无手型光标），但控件仍保持 Enabled=true，
        // 这样才能继续收到鼠标消息、由原生 ToolTip 在悬停时弹出说明、移开即消失。
        // 点击事件仍会派发，由业务层闸门拦截并给出提示，绝不下发硬件报文。
        private bool isReadOnly = false;
        public bool IsReadOnly
        {
            get { return isReadOnly; }
            set { if (isReadOnly != value) { isReadOnly = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { if (!Enabled || isReadOnly) return; base.OnMouseEnter(e); isHovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { if (!Enabled || isReadOnly) return; base.OnMouseLeave(e); isHovered = false; Invalidate(); }

        private static Color BlendColor(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }

        private static bool IsBrightColor(Color c)
        {
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 145.0;
        }

        private bool useKeyStyle = true;
        public bool UseKeyStyle
        {
            get { return useKeyStyle; }
            set { if (useKeyStyle != value) { useKeyStyle = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            base.OnPaint(pevent);
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color parentBg = (Parent is RoundedCard) ? ((RoundedCard)Parent).CardColor : (Parent != null ? Parent.BackColor : UiTheme.Surface);
            g.Clear(parentBg);

            Color bg;
            Color border;
            Color fg;
            bool isLight = UiTheme.IsLightMode;
            Color readableAccent = UiTheme.GetReadableTextAccent(accentColor);
            bool drawAccentBar = false;

            if (!Enabled || isReadOnly)
            {
                if (isSelected)
                {
                    bg = BlendColor(UiTheme.Well, UiTheme.Key, 0.55f);
                    border = BlendColor(UiTheme.Border, accentColor, isLight ? 0.35f : 0.28f);
                    fg = BlendColor(UiTheme.Faint, readableAccent, 0.45f);
                }
                else
                {
                    bg = UiTheme.Well;
                    border = UiTheme.Border;
                    fg = UiTheme.Faint;
                }
            }
            else if (isSelected)
            {
                if (isPreset)
                {
                    bg = isHovered ? BlendColor(UiTheme.Well, accentColor, isLight ? 0.16f : 0.18f) : BlendColor(UiTheme.Well, accentColor, isLight ? 0.10f : 0.12f);
                    border = isHovered ? readableAccent : BlendColor(UiTheme.BorderStrong, accentColor, 0.65f);
                    fg = isHovered ? UiTheme.Text : readableAccent;
                }
                else if (useKeyStyle)
                {
                    // OpenMouse elevated --key cap with crisp bottom accent bar indicator
                    bg = isHovered ? BlendColor(UiTheme.Key, UiTheme.Text, isLight ? 0.03f : 0.06f) : UiTheme.Key;
                    border = UiTheme.BorderStrong;
                    fg = UiTheme.Text;
                    drawAccentBar = true;
                }
                else
                {
                    bg = isHovered ? (isLight ? ControlPaint.Dark(accentColor, 0.06f) : ControlPaint.Light(accentColor, 0.12f)) : accentColor;
                    border = accentColor;
                    fg = IsBrightColor(accentColor) ? Color.FromArgb(24, 24, 27) : Color.FromArgb(250, 250, 250);
                }
            }
            else
            {
                bg = isHovered ? UiTheme.Surface2 : UiTheme.Well;
                border = isHovered ? UiTheme.BorderStrong : UiTheme.Border;
                fg = isHovered ? UiTheme.Text : UiTheme.Muted;
            }

            float ratio = Math.Max(0.55f, Height > 0 ? Height / 28.0f : 1.0f);
            int cornerR = Math.Max(3, (int)Math.Round(5 * ratio));
            Rectangle rect = new Rectangle(0, 0, Math.Max(4, Width - 1), Math.Max(4, Height - 1));
            using (GraphicsPath path = RoundedCard.GetRoundedRectangle(rect, cornerR))
            {
                using (SolidBrush brush = new SolidBrush(bg))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen(border, 1f))
                {
                    g.DrawPath(pen, path);
                }
            }

            if (drawAccentBar && Width >= 18 && Height >= 16)
            {
                if (!UiTheme.IsOledMode && UiTheme.TopSheen != Color.Transparent)
                {
                    using (Pen sheen = new Pen(UiTheme.TopSheen, 1f))
                    {
                        g.DrawLine(sheen, cornerR, 1, Width - cornerR - 1, 1);
                    }
                }
                int barW = Math.Max(10, Math.Min(22, (int)Math.Round(16 * ratio)));
                int barH = Math.Max(2, (int)Math.Round(2 * ratio));
                int barX = (Width - barW) / 2;
                int barY = Height - barH - Math.Max(2, (int)Math.Round(2 * ratio));
                using (SolidBrush ab = new SolidBrush(readableAccent))
                {
                    g.FillRectangle(ab, barX, barY, barW, barH);
                }
            }

            Font useFont = (isSelected && Font.Style != FontStyle.Bold) ? new Font(Font, FontStyle.Bold) : Font;
            Font drawFont = useFont;
            Font tempFont = null;
            try
            {
                int safeW = Math.Max(8, Width - 6);
                Size sz = TextRenderer.MeasureText(g, Text, drawFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                if (sz.Width > safeW && drawFont.Size > 4.0f)
                {
                    float targetSize = drawFont.Size * ((float)safeW / (float)sz.Width);
                    if (targetSize < 4.0f) targetSize = 4.0f;
                    tempFont = new Font(drawFont.FontFamily, targetSize, drawFont.Style);
                    drawFont = tempFont;
                }

                Rectangle textRect = drawAccentBar
                    ? new Rectangle(0, 0, Width, Math.Max(8, Height - Math.Max(2, (int)Math.Round(3 * ratio))))
                    : ClientRectangle;
                TextRenderer.DrawText(g, Text, drawFont, textRect, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
            finally
            {
                if (tempFont != null) tempFont.Dispose();
                if (useFont != null && useFont != Font) useFont.Dispose();
            }
        }
    }
}
