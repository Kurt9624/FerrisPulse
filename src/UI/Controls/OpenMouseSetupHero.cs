// ============================================================================
// 模块名称: OpenMouseSetupHero.cs
// 所属区域: UI/Controls (OpenMouse Control 设备概览核心指标卡 .om-panel.is-lit.om-setup)
// 核心职责:
//   复刻 OpenMouse Control 概览页的 CurrentSetupPanel：
//   顶部微光渐变头栏 + 4 列纵线分隔关键指标 (DPI 灵敏度 / 回报率 Hz / 电量 % / 传感器模式)
//   + 底部交互式 DPI 档位快切芯片行 (.om-setup-stages)，点击芯片可直接下发硬件切档。
// 依赖关系: UiTheme, RoundedCard
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改指标列结构或芯片交互时，【必须】同步更新上方说明。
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
    public class OpenMouseSetupHero : Control
    {
        public event Action<int> DpiStageChipClicked;
        public event Action OpenPerformanceClicked;

        private float dpiScale = 1.0f;
        private Color accentColor = UiTheme.Primary;

        private string statusMeta = "实时硬件同步";
        private string kpi1Label = "DPI 灵敏度";
        private string kpi1Value = "--";
        private string kpi1Unit = "DPI";
        private string kpi1Sub = "";

        private string kpi2Label = "回报率";
        private string kpi2Value = "--";
        private string kpi2Unit = "Hz";
        private string kpi2Sub = "";

        private string kpi3Label = "电池电量";
        private string kpi3Value = "--";
        private string kpi3Unit = "%";
        private string kpi3Sub = "";

        private string kpi4Label = "传感器模式";
        private string kpi4Value = "标准";
        private string kpi4Unit = "";
        private string kpi4Sub = "";

        private string[] stageLabels = new string[0];
        private int activeStageIndex = -1;
        private bool showPerfShortcut = true;

        private Rectangle[] chipRects = new Rectangle[0];
        private Rectangle perfLinkRect = Rectangle.Empty;
        private int hoveredChip = -1;
        private bool hoveredPerfLink = false;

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

        public OpenMouseSetupHero()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetData(
            string meta,
            string l1, string v1, string u1, string s1,
            string l2, string v2, string u2, string s2,
            string l3, string v3, string u3, string s3,
            string l4, string v4, string u4, string s4,
            string[] stages, int activeStageIdx, bool showShortcut)
        {
            statusMeta = meta ?? "";
            kpi1Label = l1 ?? ""; kpi1Value = v1 ?? "--"; kpi1Unit = u1 ?? ""; kpi1Sub = s1 ?? "";
            kpi2Label = l2 ?? ""; kpi2Value = v2 ?? "--"; kpi2Unit = u2 ?? ""; kpi2Sub = s2 ?? "";
            kpi3Label = l3 ?? ""; kpi3Value = v3 ?? "--"; kpi3Unit = u3 ?? ""; kpi3Sub = s3 ?? "";
            kpi4Label = l4 ?? ""; kpi4Value = v4 ?? "--"; kpi4Unit = u4 ?? ""; kpi4Sub = s4 ?? "";
            stageLabels = stages ?? new string[0];
            activeStageIndex = activeStageIdx;
            showPerfShortcut = showShortcut;
            chipRects = new Rectangle[stageLabels.Length];
            Invalidate();
        }

        private int S(float px)
        {
            return Math.Max(1, (int)Math.Round(px * dpiScale));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int newChip = -1;
            for (int i = 0; i < chipRects.Length; i++)
            {
                if (chipRects[i].Contains(e.Location)) { newChip = i; break; }
            }
            bool newLink = showPerfShortcut && !perfLinkRect.IsEmpty && perfLinkRect.Contains(e.Location);
            if (newChip != hoveredChip || newLink != hoveredPerfLink)
            {
                hoveredChip = newChip;
                hoveredPerfLink = newLink;
                Cursor = (hoveredChip >= 0 || hoveredPerfLink) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredChip != -1 || hoveredPerfLink)
            {
                hoveredChip = -1;
                hoveredPerfLink = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (showPerfShortcut && !perfLinkRect.IsEmpty && perfLinkRect.Contains(e.Location))
            {
                if (OpenPerformanceClicked != null) OpenPerformanceClicked();
                return;
            }
            for (int i = 0; i < chipRects.Length; i++)
            {
                if (chipRects[i].Contains(e.Location))
                {
                    if (DpiStageChipClicked != null) DpiStageChipClicked(i);
                    return;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color parentBg = (Parent != null) ? Parent.BackColor : UiTheme.Bg;
            g.Clear(parentBg);

            int r = Math.Max(6, S(10));
            Rectangle rect = new Rectangle(0, 0, Math.Max(10, Width - 1), Math.Max(10, Height - 1));
            Color readableAccent = UiTheme.GetReadableTextAccent(accentColor);

            using (GraphicsPath path = RoundedCard.GetRoundedRectangle(rect, r))
            {
                using (SolidBrush bg = new SolidBrush(UiTheme.Surface))
                {
                    g.FillPath(bg, path);
                }

                // Subtle OpenMouse .is-lit top accent wash (disabled on pure OLED)
                if (!UiTheme.IsOledMode)
                {
                    GraphicsState st = g.Save();
                    g.SetClip(path);
                    int washH = Math.Max(20, (int)(Height * 0.45f));
                    int alpha = UiTheme.IsLightMode ? 16 : 18;
                    using (LinearGradientBrush lg = new LinearGradientBrush(
                        new Rectangle(0, 0, Width, washH),
                        Color.FromArgb(alpha, accentColor.R, accentColor.G, accentColor.B),
                        Color.FromArgb(0, accentColor.R, accentColor.G, accentColor.B),
                        90f))
                    {
                        g.FillRectangle(lg, 0, 0, Width, washH);
                    }
                    g.Restore(st);
                }

                using (Pen border = new Pen(UiTheme.Border, 1f))
                {
                    g.DrawPath(border, path);
                }
                if (!UiTheme.IsOledMode && UiTheme.TopSheen != Color.Transparent)
                {
                    using (Pen sheen = new Pen(UiTheme.TopSheen, 1f))
                    {
                        g.DrawLine(sheen, r, 1, Width - r - 1, 1);
                    }
                }
            }

            int pad = S(16);

            // Header row
            using (Font fHead = new Font(this.Font.FontFamily, Math.Max(8.0f, this.Font.Size * 1.08f), FontStyle.Bold))
            using (Font fMeta = new Font(this.Font.FontFamily, Math.Max(6.8f, this.Font.Size * 0.85f), FontStyle.Regular))
            {
                string heroTitle = Localization.T("当前配置", "Current Setup");
                Size titleSz = TextRenderer.MeasureText(g, heroTitle, fHead, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, heroTitle, fHead, new Rectangle(pad, S(12), titleSz.Width + 6, S(22)), UiTheme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

                TextRenderer.DrawText(g, statusMeta, fMeta,
                    new Rectangle(pad + titleSz.Width + S(10), S(13), Math.Max(60, Width - pad * 2 - titleSz.Width - S(120)), S(20)), UiTheme.Faint,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

                if (showPerfShortcut)
                {
                    string linkTxt = Localization.T("性能调节 →", "Performance →");
                    Size lsz = TextRenderer.MeasureText(g, linkTxt, fMeta, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    int lw = lsz.Width + S(16);
                    int lh = S(24);
                    perfLinkRect = new Rectangle(Width - pad - lw, S(11), lw, lh);
                    using (GraphicsPath lp = RoundedCard.GetRoundedRectangle(perfLinkRect, Math.Max(4, S(6))))
                    using (SolidBrush lb = new SolidBrush(hoveredPerfLink ? UiTheme.Surface3 : UiTheme.Surface2))
                    using (Pen lpen = new Pen(hoveredPerfLink ? UiTheme.BorderStrong : UiTheme.Border, 1f))
                    {
                        g.FillPath(lb, lp);
                        g.DrawPath(lpen, lp);
                    }
                    TextRenderer.DrawText(g, linkTxt, fMeta, perfLinkRect, hoveredPerfLink ? UiTheme.Text : UiTheme.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
                else
                {
                    perfLinkRect = Rectangle.Empty;
                }
            }

            // 4-Column KPI Strip
            bool hasStages = (stageLabels != null && stageLabels.Length > 0);
            int kpiTop = S(44);
            int stagesStripH = hasStages ? S(50) : 0;
            int kpiH = Math.Max(64, Height - kpiTop - stagesStripH - S(10));
            int colW = Math.Max(80, (Width - pad * 2) / 4);

            string[] labels = new string[] { kpi1Label, kpi2Label, kpi3Label, kpi4Label };
            string[] values = new string[] { kpi1Value, kpi2Value, kpi3Value, kpi4Value };
            string[] units = new string[] { kpi1Unit, kpi2Unit, kpi3Unit, kpi4Unit };
            string[] subs = new string[] { kpi1Sub, kpi2Sub, kpi3Sub, kpi4Sub };

            using (Font fLbl = new Font(this.Font.FontFamily, Math.Max(6.8f, this.Font.Size * 0.85f), FontStyle.Regular))
            using (Font fVal = new Font("Segoe UI", Math.Max(13.0f, this.Font.Size * 1.95f), FontStyle.Bold))
            using (Font fValSm = new Font(this.Font.FontFamily, Math.Max(10.0f, this.Font.Size * 1.38f), FontStyle.Bold))
            using (Font fUnit = new Font(this.Font.FontFamily, Math.Max(6.8f, this.Font.Size * 0.86f), FontStyle.Regular))
            using (Pen divPen = new Pen(UiTheme.Border, 1f))
            {
                for (int i = 0; i < 4; i++)
                {
                    int cx = pad + i * colW;
                    if (i > 0)
                    {
                        g.DrawLine(divPen, cx, kpiTop + S(2), cx, kpiTop + kpiH - S(4));
                    }
                    int tx = cx + (i > 0 ? S(14) : 0);
                    int tw = colW - (i > 0 ? S(18) : S(8));

                    TextRenderer.DrawText(g, labels[i], fLbl, new Rectangle(tx, kpiTop, tw, S(18)), UiTheme.Faint,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

                    // Value + unit inline
                    bool useSmallVal = (values[i].Length > 5);
                    Font useF = useSmallVal ? fValSm : fVal;
                    Color valCol = (i == 0 || i == 2) ? UiTheme.Text : UiTheme.Text;
                    Size vsz = TextRenderer.MeasureText(g, values[i], useF, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    int valY = kpiTop + S(20);
                    int valH = S(32);
                    TextRenderer.DrawText(g, values[i], useF, new Rectangle(tx, valY, Math.Min(tw, vsz.Width + 4), valH), valCol,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

                    if (!string.IsNullOrEmpty(units[i]) && vsz.Width + S(8) < tw)
                    {
                        TextRenderer.DrawText(g, units[i], fUnit,
                            new Rectangle(tx + vsz.Width + S(4), valY + S(6), Math.Max(12, tw - vsz.Width - S(4)), valH - S(6)), UiTheme.Faint,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    }

                    if (!string.IsNullOrEmpty(subs[i]))
                    {
                        TextRenderer.DrawText(g, subs[i], fLbl, new Rectangle(tx, valY + S(33), tw, S(18)), UiTheme.Muted,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    }
                }
            }

            // Bottom DPI Stages quick-switch chip bar (.om-setup-stages)
            if (hasStages)
            {
                int stripY = Height - stagesStripH;
                using (Pen topLine = new Pen(UiTheme.Border, 1f))
                {
                    g.DrawLine(topLine, 1, stripY, Width - 2, stripY);
                }

                using (Font fTag = new Font(this.Font.FontFamily, Math.Max(6.8f, this.Font.Size * 0.85f), FontStyle.Regular))
                using (Font fChip = new Font("Segoe UI", Math.Max(7.2f, this.Font.Size * 0.90f), FontStyle.Bold))
                {
                    string lblTxt = Localization.Get("perf.dpi");
                    Size lsz = TextRenderer.MeasureText(g, lblTxt, fTag, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, lblTxt, fTag, new Rectangle(pad, stripY, lsz.Width + 6, stagesStripH), UiTheme.Faint,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

                    int chipX = pad + lsz.Width + S(14);
                    int chipH = S(28);
                    int chipY = stripY + (stagesStripH - chipH) / 2;
                    int chipGap = S(6);
                    int chipR = Math.Max(4, S(6));

                    for (int i = 0; i < stageLabels.Length; i++)
                    {
                        bool isOn = (i == activeStageIndex);
                        bool isHov = (i == hoveredChip);
                        Size csz = TextRenderer.MeasureText(g, stageLabels[i], fChip, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                        int dotExtra = isOn ? S(11) : 0;
                        int cw = Math.Max(S(56), csz.Width + S(20) + dotExtra);
                        if (chipX + cw > Width - pad) break;

                        Rectangle rc = new Rectangle(chipX, chipY, cw, chipH);
                        chipRects[i] = rc;

                        Color cBg = isOn ? UiTheme.Key : (isHov ? UiTheme.Surface2 : UiTheme.Well);
                        Color cBorder = isOn ? UiTheme.BorderStrong : (isHov ? UiTheme.BorderStrong : UiTheme.Border);
                        Color cText = isOn ? UiTheme.Text : (isHov ? UiTheme.Text : UiTheme.Muted);

                        using (GraphicsPath cp = RoundedCard.GetRoundedRectangle(rc, chipR))
                        using (SolidBrush cb = new SolidBrush(cBg))
                        using (Pen cpen = new Pen(cBorder, 1f))
                        {
                            g.FillPath(cb, cp);
                            g.DrawPath(cpen, cp);
                        }

                        if (isOn)
                        {
                            int dotSz = S(6);
                            int contentW = dotSz + S(6) + csz.Width;
                            int sx = rc.X + (rc.Width - contentW) / 2;
                            using (SolidBrush db = new SolidBrush(readableAccent))
                            {
                                g.FillEllipse(db, sx, rc.Y + (rc.Height - dotSz) / 2, dotSz, dotSz);
                            }
                            TextRenderer.DrawText(g, stageLabels[i], fChip,
                                new Rectangle(sx + dotSz + S(6), rc.Y, csz.Width + 4, rc.Height), cText,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                        }
                        else
                        {
                            TextRenderer.DrawText(g, stageLabels[i], fChip, rc, cText,
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                        }

                        chipX += cw + chipGap;
                    }
                }
            }
        }
    }
}
