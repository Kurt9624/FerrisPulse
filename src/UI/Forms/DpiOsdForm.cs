// ============================================================================
// 模块名称: DpiOsdForm.cs
// 所属区域: UI/Forms (业务对话框层)
// 核心职责:
//   现代化屏幕悬浮 OSD 指示器，具备完全不抢占游戏前台焦点（WS_EX_NOACTIVATE | WS_EX_TOPMOST）、DPI/XY轴独立灵敏度与回报率变动实时屏幕居中或角落弹窗提示、支持雷蛇/雷柏/瓦尔基里品牌适配、支持居中胶囊、能量阶梯、微型指示段三套风格。
// 依赖关系: Theme.ModernThemeHelper, Controls.RoundedCard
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
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public class DpiOsdForm : DpiAwareForm
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_HIDEWINDOW = 0x0080;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private const uint SWP_NOSENDCHANGING = 0x0400;

        private int currentDpi = 3000;
        private int currentDpiY = 0;
        private int currentStage = 4;
        private int totalStages = 5;
        private int osdStyle = 0; // 0 = Centered Capsule, 1 = Stepped Gauge, 2 = Compact Top-Right
        private bool isRateMode = false;
        private bool isDualOptimizationMode = false;
        private bool isOptEnteringGame = true;

        private int currentRate = 1000;
        private string currentRateTitle = "回报率";
        private System.Windows.Forms.Timer displayTimer;
        private System.Windows.Forms.Timer fadeTimer;
        private string currentBrand = "Razer";

        public int OsdStyle
        {
            get { return osdStyle; }
            set { osdStyle = value; }
        }

        public bool IsDualOptimizationMode
        {
            get { return isDualOptimizationMode; }
        }

        public void UpdateDpiScale(float scale)
        {
            if (scale < DpiScaleHelper.MinScale) scale = DpiScaleHelper.MinScale;
            this.dpiScale = scale;
            this.Size = new Size((int)(160 * dpiScale), (int)(58 * dpiScale));
            UpdateOsdRegion(this.Width, this.Height);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE: never steal focus from full-screen games
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: hide from Alt+Tab
                cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST: render above foreground windows
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT: mouse clicks pass directly through to games
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEACTIVATE = 0x0021;
            const int MA_NOACTIVATE = 3;
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        private void UpdateOsdRegion(int w, int h)
        {
            try
            {
                using (GraphicsPath path = RoundedCard.GetRoundRectF(new RectangleF(0, 0, w, h), 10f * dpiScale))
                {
                    Region oldRgn = this.Region;
                    this.Region = new Region(path);
                    if (oldRgn != null)
                    {
                        oldRgn.Dispose();
                    }
                }
            }
            catch { }
        }

        protected override void OnDpiScaleChanged(float oldScale, float newScale)
        {
            base.OnDpiScaleChanged(oldScale, newScale);
            UpdateDpiScale(newScale);
        }

        public DpiOsdForm() : this(0f)
        {
        }

        public DpiOsdForm(float scale) : base(scale)
        {
            if (scale > 0f) this.dpiScale = scale;
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            // Note: Do NOT set this.TopMost = true; WinForms TopMost setter calls SetWindowPos without SWP_NOACTIVATE!
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = UiTheme.Surface;
            this.DoubleBuffered = true;
            this.Size = new Size((int)(160 * dpiScale), (int)(58 * dpiScale));
            UpdateOsdRegion(this.Width, this.Height);

            // Pre-create native HWND so it never incurs creation latency during gaming
            IntPtr forceHandle = this.Handle;

            displayTimer = new System.Windows.Forms.Timer();
            displayTimer.Interval = 2000;
            displayTimer.Tick += (s, e) =>
            {
                displayTimer.Stop();
                fadeTimer.Start();
            };

            fadeTimer = new System.Windows.Forms.Timer();
            fadeTimer.Interval = 20;
            fadeTimer.Tick += (s, e) =>
            {
                if (this.Opacity > 0.08)
                {
                    this.Opacity -= 0.12;
                }
                else
                {
                    fadeTimer.Stop();
                    HideOsd();
                }
            };
        }

        public void HideOsd()
        {
            try
            {
                this.isDualOptimizationMode = false;
                if (this.IsHandleCreated)
                {
                    SetWindowPos(this.Handle, IntPtr.Zero, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW | SWP_NOSENDCHANGING);
                }
            }
            catch { }
        }

        public void ShowDpi(int dpi, int stage, int count, string brand = "Razer")
        {
            ShowDpi(dpi, dpi, stage, count, brand);
        }

        public void ShowDpi(int dpiX, int dpiY, int stage, int count, string brand = "Razer")
        {
            if (this.isDualOptimizationMode && displayTimer != null && displayTimer.Enabled)
            {
                return;
            }
            this.isRateMode = false;
            this.isDualOptimizationMode = false;
            this.currentDpi = dpiX;
            this.currentDpiY = (dpiY > 0) ? dpiY : dpiX;
            this.currentStage = stage;
            this.totalStages = count > 0 ? count : 5;
            this.currentBrand = !string.IsNullOrEmpty(brand) ? brand : "Razer";

            displayTimer.Stop();
            fadeTimer.Stop();
            this.BackColor = UiTheme.Surface;
            this.Opacity = 1.0;

            bool isRapoo = (this.currentBrand == "Rapoo");
            bool showStageTrack = !isRapoo && (this.totalStages > 1);
            bool isXyDiff = (this.currentDpiY > 0 && this.currentDpiY != this.currentDpi);

            int targetW;
            int targetH;
            if (osdStyle == 0)
            {
                targetW = isXyDiff ? 200 : 160;
                targetH = showStageTrack ? 58 : 52;
            }
            else if (osdStyle == 1)
            {
                int maxD = Math.Max(dpiX, this.currentDpiY);
                int baseW = !showStageTrack ? ((maxD >= 10000) ? 156 : 144) : ((maxD >= 10000) ? 192 : 184);
                targetW = isXyDiff ? (baseW + 36) : baseW;
                targetH = showStageTrack ? 62 : 54;
            }
            else
            {
                int maxD = Math.Max(dpiX, this.currentDpiY);
                int baseW = !showStageTrack ? ((maxD >= 10000) ? 156 : 144) : ((maxD >= 10000) ? 178 : 170);
                targetW = isXyDiff ? (baseW + 36) : baseW;
                targetH = showStageTrack ? 62 : 54;
            }

            int scaledW = (int)(targetW * dpiScale);
            int scaledH = (int)(targetH * dpiScale);

            this.Size = new Size(scaledW, scaledH);
            UpdateOsdRegion(scaledW, scaledH);

            Screen targetScreen = Screen.FromPoint(Cursor.Position);
            if (targetScreen == null) targetScreen = Screen.PrimaryScreen;
            Rectangle wa = targetScreen.WorkingArea;
            int margin = (int)(24 * dpiScale);

            int targetX = wa.Right - scaledW - margin;
            int targetY = wa.Bottom - scaledH - margin;

            // Pure Win32 display without activation or Z-order change that could minimize full-screen games
            SetWindowPos(this.Handle, HWND_TOPMOST, targetX, targetY, scaledW, scaledH,
                SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSENDCHANGING);

            this.Invalidate();
            displayTimer.Start();
        }

        public void ShowRate(int hz, string modeTitle, string brand = "Razer")
        {
            if (this.isDualOptimizationMode && displayTimer != null && displayTimer.Enabled)
            {
                return;
            }
            this.isRateMode = true;
            this.isDualOptimizationMode = false;
            this.currentRate = hz;
            this.currentRateTitle = !string.IsNullOrEmpty(modeTitle) ? modeTitle.Replace("电竞", "游戏") : "回报率";
            this.currentBrand = !string.IsNullOrEmpty(brand) ? brand : "Razer";

            displayTimer.Stop();
            fadeTimer.Stop();
            this.BackColor = UiTheme.Surface;
            this.Opacity = 1.0;

            int targetW = 186;
            int targetH = 70;
            int scaledW = (int)(targetW * dpiScale);
            int scaledH = (int)(targetH * dpiScale);

            this.Size = new Size(scaledW, scaledH);
            UpdateOsdRegion(scaledW, scaledH);

            Screen targetScreen = Screen.FromPoint(Cursor.Position);
            if (targetScreen == null) targetScreen = Screen.PrimaryScreen;
            Rectangle wa = targetScreen.WorkingArea;
            int margin = (int)(24 * dpiScale);

            int targetX = wa.Right - scaledW - margin;
            int targetY = wa.Bottom - scaledH - margin;

            // Pure Win32 display without activation or Z-order change that could minimize full-screen games
            SetWindowPos(this.Handle, HWND_TOPMOST, targetX, targetY, scaledW, scaledH,
                SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSENDCHANGING);

            this.Invalidate();
            displayTimer.Start();
        }

        public void ShowGameOptimization(bool isEnteringGame, bool showDpi, int dpiX, int dpiY, int stage, int stageCount, bool showRate, int hz, string brand = "Razer")
        {
            if (showDpi && showRate)
            {
                this.isDualOptimizationMode = true;
                this.isRateMode = false;
                this.isOptEnteringGame = isEnteringGame;

                this.currentDpi = dpiX;
                this.currentDpiY = (dpiY > 0) ? dpiY : dpiX;
                this.currentStage = stage;
                this.totalStages = stageCount > 0 ? stageCount : 5;
                this.currentRate = hz;
                this.currentBrand = !string.IsNullOrEmpty(brand) ? brand : "Razer";

                displayTimer.Stop();
                fadeTimer.Stop();
                this.BackColor = UiTheme.Surface;
                this.Opacity = 1.0;

                int targetW = 248;
                int targetH = 76;
                int scaledW = (int)(targetW * dpiScale);
                int scaledH = (int)(targetH * dpiScale);

                this.Size = new Size(scaledW, scaledH);
                UpdateOsdRegion(scaledW, scaledH);

                Screen targetScreen = Screen.FromPoint(Cursor.Position);
                if (targetScreen == null) targetScreen = Screen.PrimaryScreen;
                Rectangle wa = targetScreen.WorkingArea;
                int margin = (int)(24 * dpiScale);

                int targetX = wa.Right - scaledW - margin;
                int targetY = wa.Bottom - scaledH - margin;

                SetWindowPos(this.Handle, HWND_TOPMOST, targetX, targetY, scaledW, scaledH,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSENDCHANGING);

                this.Invalidate();
                displayTimer.Start();
            }
            else if (showDpi)
            {
                ShowDpi(dpiX, dpiY, stage, stageCount, brand);
            }
            else if (showRate)
            {
                ShowRate(hz, isEnteringGame ? "游戏回报率" : "常规回报率", brand);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // 1. Unified OpenMouse Control Card Surface & Crisp Border (Mono / OLED / Light)
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = RoundedCard.GetRoundRectF(rect, 10f * dpiScale))
            {
                using (SolidBrush bgBrush = new SolidBrush(UiTheme.Surface))
                {
                    g.FillPath(bgBrush, path);
                }
                using (Pen borderPen = new Pen(UiTheme.BorderStrong, 1.0f))
                {
                    g.DrawPath(borderPen, path);
                }
            }

            Color primaryTextCol = UiTheme.Text;
            Color titleCol = UiTheme.Faint;
            Color subTitleCol = UiTheme.Muted;
            Color accentCol = UiTheme.Primary;
            Color unitCol = UiTheme.IsLightMode ? UiTheme.Primary : UiTheme.Muted;
            Color trackOffCol = UiTheme.BorderStrong;
            Color trackMidCol = UiTheme.Faint;

            using (FontFamily ffYaHei = new FontFamily("Microsoft YaHei UI"))
            using (FontFamily ffSegoe = new FontFamily("Segoe UI"))
            {
                StringFormat sf = StringFormat.GenericTypographic;
                bool isRapoo = (currentBrand == "Rapoo");
                bool isValkyrie = (currentBrand == "Valkyrie");
                bool isLogitech = (currentBrand == "Logitech" || currentBrand == "罗技");
                bool showStageTrack = !isRapoo && (totalStages > 1);
                string titleText = isRapoo ? "雷柏 DPI" : (isValkyrie ? "瓦尔基里 DPI" : (isLogitech ? "罗技 DPI" : "鼠标 DPI"));

                if (isDualOptimizationMode)
                {
                    Color statusDotCol = isOptEnteringGame ? UiTheme.Ok : UiTheme.Faint;
                    string optTitle = isOptEnteringGame ? "游戏配置已启用" : "已恢复桌面默认";

                    // 1. Top Title
                    float topY = 7.5f * dpiScale;
                    float titleSize = 9.0f * dpiScale;
                    using (GraphicsPath titlePath = new GraphicsPath())
                    {
                        titlePath.AddString(optTitle, ffYaHei, (int)FontStyle.Bold, titleSize, PointF.Empty, sf);
                        RectangleF titleBounds = titlePath.GetBounds();
                        float startX = (Width - titleBounds.Width) / 2f;
                        using (Matrix mTitle = new Matrix())
                        {
                            mTitle.Translate(startX - titleBounds.Left, topY - titleBounds.Top);
                            titlePath.Transform(mTitle);
                        }
                        using (SolidBrush titleBrush = new SolidBrush(subTitleCol))
                            g.FillPath(titleBrush, titlePath);
                    }

                    // 2. Middle Row: Left DPI | Right Polling Rate
                    float midY = 23f * dpiScale;
                    float midH = 26f * dpiScale;
                    float halfW = Width / 2f;

                    using (Pen pDiv = new Pen(UiTheme.Border, 1f))
                    {
                        g.DrawLine(pDiv, halfW, midY + 2f * dpiScale, halfW, midY + midH - 2f * dpiScale);
                    }

                    // Left: DPI
                    bool isXy = (currentDpiY > 0 && currentDpiY != currentDpi);
                    string dpiStr = isXy ? string.Format("{0}×{1}", currentDpi, currentDpiY) : currentDpi.ToString();
                    float dpiValSize = (isXy ? 13.5f : 18.5f) * dpiScale;
                    float dpiUnitSize = 8.5f * dpiScale;
                    using (GraphicsPath dPath = new GraphicsPath())
                    using (GraphicsPath uPath = new GraphicsPath())
                    {
                        dPath.AddString(dpiStr, ffSegoe, (int)FontStyle.Bold, dpiValSize, PointF.Empty, sf);
                        RectangleF dBounds = dPath.GetBounds();

                        uPath.AddString("DPI", ffSegoe, (int)FontStyle.Bold, dpiUnitSize, PointF.Empty, sf);
                        RectangleF uBounds = uPath.GetBounds();

                        float leftTotalW = dBounds.Width + 3.5f * dpiScale + uBounds.Width;
                        float leftStartX = (halfW - leftTotalW) / 2f;

                        float numY = midY + (midH - dBounds.Height) / 2f;
                        using (Matrix m = new Matrix())
                        {
                            m.Translate(leftStartX - dBounds.Left, numY - dBounds.Top);
                            dPath.Transform(m);
                        }
                        using (SolidBrush wb = new SolidBrush(primaryTextCol)) g.FillPath(wb, dPath);

                        float unitY = numY + dBounds.Height - uBounds.Height - 1.2f * dpiScale;
                        using (Matrix m = new Matrix())
                        {
                            m.Translate(leftStartX + dBounds.Width + 3.5f * dpiScale - uBounds.Left, unitY - uBounds.Top);
                            uPath.Transform(m);
                        }
                        using (SolidBrush ab = new SolidBrush(unitCol)) g.FillPath(ab, uPath);
                    }

                    // Right: Polling Rate
                    string rateStr = currentRate.ToString();
                    float rateValSize = 18.5f * dpiScale;
                    float rateUnitSize = 8.5f * dpiScale;
                    using (GraphicsPath rPath = new GraphicsPath())
                    using (GraphicsPath ruPath = new GraphicsPath())
                    {
                        rPath.AddString(rateStr, ffSegoe, (int)FontStyle.Bold, rateValSize, PointF.Empty, sf);
                        RectangleF rBounds = rPath.GetBounds();

                        ruPath.AddString("Hz", ffSegoe, (int)FontStyle.Bold, rateUnitSize, PointF.Empty, sf);
                        RectangleF ruBounds = ruPath.GetBounds();

                        float rightTotalW = rBounds.Width + 3.5f * dpiScale + ruBounds.Width;
                        float rightStartX = halfW + (halfW - rightTotalW) / 2f;

                        float numY = midY + (midH - rBounds.Height) / 2f;
                        using (Matrix m = new Matrix())
                        {
                            m.Translate(rightStartX - rBounds.Left, numY - rBounds.Top);
                            rPath.Transform(m);
                        }
                        using (SolidBrush wb = new SolidBrush(primaryTextCol)) g.FillPath(wb, rPath);

                        float unitY = numY + rBounds.Height - ruBounds.Height - 1.2f * dpiScale;
                        using (Matrix m = new Matrix())
                        {
                            m.Translate(rightStartX + rBounds.Width + 3.5f * dpiScale - ruBounds.Left, unitY - ruBounds.Top);
                            ruPath.Transform(m);
                        }
                        using (SolidBrush ab = new SolidBrush(unitCol)) g.FillPath(ab, ruPath);
                    }

                    // 3. Bottom Minimal Status Pill
                    string sub = isOptEnteringGame ? "已切换至游戏档位" : "已恢复常规桌面档位";
                    float subSize = 7.4f * dpiScale;
                    using (GraphicsPath sPath = new GraphicsPath())
                    {
                        sPath.AddString(sub, ffYaHei, (int)FontStyle.Regular, subSize, PointF.Empty, sf);
                        RectangleF sBounds = sPath.GetBounds();

                        float pillPadX = 7f * dpiScale;
                        float pillPadY = 2.2f * dpiScale;
                        float bDotD = 4f * dpiScale;
                        float bDotGap = 4.5f * dpiScale;
                        float pillW = bDotD + bDotGap + sBounds.Width + pillPadX * 2f;
                        float pillH = sBounds.Height + pillPadY * 2f;
                        float pillX = (Width - pillW) / 2f;
                        float pillY = 51.5f * dpiScale;

                        RectangleF pillRect = new RectangleF(pillX, pillY, pillW, pillH);
                        using (GraphicsPath pillPath = RoundedCard.GetRoundRectF(pillRect, 4f * dpiScale))
                        {
                            using (SolidBrush pillBgBrush = new SolidBrush(UiTheme.Surface2))
                            {
                                g.FillPath(pillBgBrush, pillPath);
                            }
                            using (Pen pillPen = new Pen(UiTheme.Border, 1f))
                            {
                                g.DrawPath(pillPen, pillPath);
                            }
                        }

                        float dotX = pillX + pillPadX;
                        float dotY = pillY + (pillH - bDotD) / 2f;
                        using (SolidBrush dotBrush = new SolidBrush(statusDotCol))
                        {
                            g.FillEllipse(dotBrush, dotX, dotY, bDotD, bDotD);
                        }

                        using (Matrix mSub = new Matrix())
                        {
                            mSub.Translate(dotX + bDotD + bDotGap - sBounds.Left, pillY + pillPadY - sBounds.Top);
                            sPath.Transform(mSub);
                        }
                        using (SolidBrush sb = new SolidBrush(subTitleCol))
                        {
                            g.FillPath(sb, sPath);
                        }
                    }
                    return;
                }

                if (isRateMode)
                {
                    bool isGaming = currentRateTitle.Contains("游戏") || currentRateTitle.Contains("电竞");
                    Color statusDotCol = isGaming ? UiTheme.Ok : UiTheme.Faint;

                    float topY = 7.5f * dpiScale;
                    float titleSize = 9.0f * dpiScale;
                    using (GraphicsPath titlePath = new GraphicsPath())
                    {
                        titlePath.AddString(currentRateTitle, ffYaHei, (int)FontStyle.Bold, titleSize, PointF.Empty, sf);
                        RectangleF titleBounds = titlePath.GetBounds();
                        float textStartX = (Width - titleBounds.Width) / 2f;

                        using (Matrix mTitle = new Matrix())
                        {
                            mTitle.Translate(textStartX - titleBounds.Left, topY - titleBounds.Top);
                            titlePath.Transform(mTitle);
                        }
                        using (SolidBrush titleBrush = new SolidBrush(subTitleCol))
                            g.FillPath(titleBrush, titlePath);
                    }

                    float numFontSize = 20.5f * dpiScale;
                    float unitFontSize = 9.5f * dpiScale;
                    using (GraphicsPath numPath = new GraphicsPath())
                    using (GraphicsPath unitPath = new GraphicsPath())
                    {
                        string numStr = currentRate.ToString();
                        numPath.AddString(numStr, ffSegoe, (int)FontStyle.Bold, numFontSize, PointF.Empty, sf);
                        RectangleF numBounds = numPath.GetBounds();

                        unitPath.AddString("Hz", ffSegoe, (int)FontStyle.Bold, unitFontSize, PointF.Empty, sf);
                        RectangleF unitBounds = unitPath.GetBounds();

                        float valGap = 4f * dpiScale;
                        float totalValW = numBounds.Width + valGap + unitBounds.Width;
                        float valStartX = (Width - totalValW) / 2f;

                        float targetNumTop = 23.5f * dpiScale;
                        using (Matrix mNum = new Matrix())
                        {
                            mNum.Translate(valStartX - numBounds.Left, targetNumTop - numBounds.Top);
                            numPath.Transform(mNum);
                        }
                        using (SolidBrush whiteBrush = new SolidBrush(primaryTextCol))
                            g.FillPath(whiteBrush, numPath);

                        float targetUnitTop = targetNumTop + numBounds.Height - unitBounds.Height;
                        using (Matrix mUnit = new Matrix())
                        {
                            mUnit.Translate(valStartX + numBounds.Width + valGap - unitBounds.Left, targetUnitTop - unitBounds.Top);
                            unitPath.Transform(mUnit);
                        }
                        using (SolidBrush accentBrush = new SolidBrush(unitCol))
                            g.FillPath(accentBrush, unitPath);
                    }

                    string subText = isGaming ? "HIGH POLLING" : "STANDARD MODE";
                    float subFontSize = 7.0f * dpiScale;
                    using (GraphicsPath subPath = new GraphicsPath())
                    {
                        subPath.AddString(subText, ffSegoe, (int)FontStyle.Bold, subFontSize, PointF.Empty, sf);
                        RectangleF subBounds = subPath.GetBounds();

                        float pillPadX = 7f * dpiScale;
                        float pillPadY = 2.2f * dpiScale;
                        float bDotD = 3.8f * dpiScale;
                        float bDotGap = 4.5f * dpiScale;
                        float pillW = bDotD + bDotGap + subBounds.Width + pillPadX * 2f;
                        float pillH = subBounds.Height + pillPadY * 2f;
                        float pillX = (Width - pillW) / 2f;
                        float pillY = 48.5f * dpiScale;

                        RectangleF pillRect = new RectangleF(pillX, pillY, pillW, pillH);
                        using (GraphicsPath pillPath = RoundedCard.GetRoundRectF(pillRect, 4f * dpiScale))
                        {
                            using (SolidBrush pillBgBrush = new SolidBrush(UiTheme.Surface2))
                            {
                                g.FillPath(pillBgBrush, pillPath);
                            }
                            using (Pen pillPen = new Pen(UiTheme.Border, 1f))
                            {
                                g.DrawPath(pillPen, pillPath);
                            }
                        }

                        float dotX = pillX + pillPadX;
                        float dotY = pillY + (pillH - bDotD) / 2f;
                        using (SolidBrush dotBrush = new SolidBrush(statusDotCol))
                        {
                            g.FillEllipse(dotBrush, dotX, dotY, bDotD, bDotD);
                        }

                        using (Matrix mSub = new Matrix())
                        {
                            mSub.Translate(dotX + bDotD + bDotGap - subBounds.Left, pillY + pillPadY - subBounds.Top);
                            subPath.Transform(mSub);
                        }
                        using (SolidBrush subBrush = new SolidBrush(subTitleCol))
                        {
                            g.FillPath(subBrush, subPath);
                        }
                    }
                    return;
                }

                if (osdStyle == 0)
                {
                    // ================= STYLE 0: 居中极简胶囊 =================
                    float topY = (showStageTrack ? 7f : 7.5f) * dpiScale;
                    float titleSize = 9.2f * dpiScale;
                    using (GraphicsPath titlePath = new GraphicsPath())
                    {
                        titlePath.AddString(titleText, ffYaHei, (int)FontStyle.Regular, titleSize, PointF.Empty, sf);
                        RectangleF titleBounds = titlePath.GetBounds();

                        float dotD = 4f * dpiScale;
                        float dotGap = 4.5f * dpiScale;
                        float topContentW = dotD + dotGap + titleBounds.Width;
                        float topStartX = (Width - topContentW) / 2f;

                        float dotY = topY + (titleBounds.Height - dotD) / 2f;
                        using (SolidBrush dotBrush = new SolidBrush(accentCol))
                            g.FillEllipse(dotBrush, topStartX, dotY, dotD, dotD);

                        using (Matrix mTitle = new Matrix())
                        {
                            mTitle.Translate(topStartX + dotD + dotGap - titleBounds.Left, topY - titleBounds.Top);
                            titlePath.Transform(mTitle);
                        }
                        using (SolidBrush titleBrush = new SolidBrush(titleCol))
                            g.FillPath(titleBrush, titlePath);

                        float segY = Height;
                        if (showStageTrack)
                        {
                            int segCount = totalStages;
                            float segW = 19f * dpiScale;
                            float segH = 3.2f * dpiScale;
                            float segGap = 4f * dpiScale;
                            float totalSegW = segCount * segW + (segCount - 1) * segGap;
                            float segStartX = (Width - totalSegW) / 2f;
                            float bottomMargin = 8f * dpiScale;
                            segY = Height - bottomMargin - segH;

                            for (int i = 1; i <= segCount; i++)
                            {
                                RectangleF segRect = new RectangleF(segStartX + (i - 1) * (segW + segGap), segY, segW, segH);
                                using (GraphicsPath sp = RoundedCard.GetRoundRectF(segRect, 1.6f * dpiScale))
                                {
                                    Color c = (i == currentStage) ? accentCol : trackOffCol;
                                    using (SolidBrush b = new SolidBrush(c))
                                        g.FillPath(b, sp);
                                }
                            }
                        }

                        bool isXyDiff = (currentDpiY > 0 && currentDpiY != currentDpi);
                        string numStr = isXyDiff ? string.Format("{0} × {1}", currentDpi, currentDpiY) : currentDpi.ToString();
                        float numFontSize = (isXyDiff ? 15.5f : 20f) * dpiScale;
                        float unitFontSize = (isXyDiff ? 9f : 9.5f) * dpiScale;

                        using (GraphicsPath numPath = new GraphicsPath())
                        using (GraphicsPath unitPath = new GraphicsPath())
                        {
                            numPath.AddString(numStr, ffSegoe, (int)FontStyle.Bold, numFontSize, PointF.Empty, sf);
                            RectangleF numBounds = numPath.GetBounds();

                            unitPath.AddString("DPI", ffSegoe, (int)FontStyle.Bold, unitFontSize, PointF.Empty, sf);
                            RectangleF unitBounds = unitPath.GetBounds();

                            float valGap = 4f * dpiScale;
                            float totalValW = numBounds.Width + valGap + unitBounds.Width;
                            float valStartX = (Width - totalValW) / 2f;

                            float midZoneTop = topY + titleBounds.Height;
                            float midZoneBottom = showStageTrack ? segY : (Height - 6f * dpiScale);
                            float midZoneH = midZoneBottom - midZoneTop;
                            float targetNumTop = midZoneTop + (midZoneH - numBounds.Height) / 2f;
                            float targetBaseline = targetNumTop + numBounds.Height;

                            using (Matrix mNum = new Matrix())
                            {
                                mNum.Translate(valStartX - numBounds.Left, targetNumTop - numBounds.Top);
                                numPath.Transform(mNum);
                            }
                            using (SolidBrush whiteBrush = new SolidBrush(primaryTextCol))
                                g.FillPath(whiteBrush, numPath);

                            float targetUnitTop = targetBaseline - unitBounds.Height;
                            using (Matrix mUnit = new Matrix())
                            {
                                mUnit.Translate(valStartX + numBounds.Width + valGap - unitBounds.Left, targetUnitTop - unitBounds.Top);
                                unitPath.Transform(mUnit);
                            }
                            using (SolidBrush accentBrush = new SolidBrush(unitCol))
                                g.FillPath(accentBrush, unitPath);
                        }
                    }
                }
                else if (osdStyle == 1)
                {
                    // ================= STYLE 1: 右侧阶梯能量计 =================
                    float padLeft = 14f * dpiScale;
                    float padRight = 14f * dpiScale;

                    float titleFontSize = 9.2f * dpiScale;
                    using (GraphicsPath titlePath = new GraphicsPath())
                    {
                        titlePath.AddString(titleText, ffYaHei, (int)FontStyle.Regular, titleFontSize, PointF.Empty, sf);
                        RectangleF titleBounds = titlePath.GetBounds();

                        bool isXyDiff = (currentDpiY > 0 && currentDpiY != currentDpi);
                        string numStr = isXyDiff ? string.Format("{0} × {1}", currentDpi, currentDpiY) : currentDpi.ToString();
                        int maxD = Math.Max(currentDpi, currentDpiY);
                        float numFontSize = isXyDiff
                            ? ((maxD >= 10000) ? 14.5f : 16.0f) * dpiScale
                            : ((currentDpi >= 10000 ? 19.5f : 21.5f) * dpiScale);
                        float unitFontSize = (isXyDiff ? 9f : 9.5f) * dpiScale;

                        using (GraphicsPath numPath = new GraphicsPath())
                        using (GraphicsPath unitPath = new GraphicsPath())
                        {
                            numPath.AddString(numStr, ffSegoe, (int)FontStyle.Bold, numFontSize, PointF.Empty, sf);
                            RectangleF numBounds = numPath.GetBounds();

                            unitPath.AddString("DPI", ffSegoe, (int)FontStyle.Bold, unitFontSize, PointF.Empty, sf);
                            RectangleF unitBounds = unitPath.GetBounds();

                            float rowGap = 3.5f * dpiScale;
                            float totalLeftBlockH = titleBounds.Height + rowGap + numBounds.Height;
                            float startY = (Height - totalLeftBlockH) / 2f;

                            float topY = startY;
                            float dotD = 4.2f * dpiScale;
                            float dotGap = 5f * dpiScale;
                            float dotX = padLeft;
                            float dotY = topY + (titleBounds.Height - dotD) / 2f;

                            using (SolidBrush dotBrush = new SolidBrush(accentCol))
                                g.FillEllipse(dotBrush, dotX, dotY, dotD, dotD);

                            float titleX = dotX + dotD + dotGap;
                            using (Matrix mTitle = new Matrix())
                            {
                                mTitle.Translate(titleX - titleBounds.Left, topY - titleBounds.Top);
                                titlePath.Transform(mTitle);
                            }
                            using (SolidBrush titleBrush = new SolidBrush(titleCol))
                                g.FillPath(titleBrush, titlePath);

                            float numY = topY + titleBounds.Height + rowGap;
                            float baselineY = numY + numBounds.Height;

                            using (Matrix mNum = new Matrix())
                            {
                                mNum.Translate(padLeft - numBounds.Left, numY - numBounds.Top);
                                numPath.Transform(mNum);
                            }
                            using (SolidBrush whiteBrush = new SolidBrush(primaryTextCol))
                                g.FillPath(whiteBrush, numPath);

                            float valGap = 4f * dpiScale;
                            float unitX = padLeft + numBounds.Width + valGap;
                            float unitY = baselineY - unitBounds.Height;

                            using (Matrix mUnit = new Matrix())
                            {
                                mUnit.Translate(unitX - unitBounds.Left, unitY - unitBounds.Top);
                                unitPath.Transform(mUnit);
                            }
                            using (SolidBrush accentBrush = new SolidBrush(unitCol))
                                g.FillPath(accentBrush, unitPath);

                            if (showStageTrack)
                            {
                                int barCount = totalStages;
                                float barW = 4.2f * dpiScale;
                                float barGap = 4f * dpiScale;
                                float totalBarsW = barCount * barW + (barCount - 1) * barGap;
                                float barStartX = Width - padRight - totalBarsW;
                                float barBaseY = baselineY + (0.5f * dpiScale);

                                float minH = 8f * dpiScale;
                                float maxH = 25f * dpiScale;
                                float stepH = (barCount > 1) ? ((maxH - minH) / (barCount - 1)) : 0f;

                                for (int i = 1; i <= barCount; i++)
                                {
                                    float barH = minH + (i - 1) * stepH;
                                    float barY = barBaseY - barH;
                                    RectangleF barRect = new RectangleF(barStartX + (i - 1) * (barW + barGap), barY, barW, barH);
                                    using (GraphicsPath bp = RoundedCard.GetRoundRectF(barRect, 1.6f * dpiScale))
                                    {
                                        Color c;
                                        if (i == currentStage)
                                            c = accentCol;
                                        else if (i < currentStage)
                                            c = trackMidCol;
                                        else
                                            c = trackOffCol;

                                        using (SolidBrush b = new SolidBrush(c))
                                            g.FillPath(b, bp);
                                    }
                                }
                            }
                        }
                    }
                }
                else
                {
                    // ================= STYLE 2: 顶置微型指示段 =================
                    float padLeft = 14f * dpiScale;
                    float padRight = 14f * dpiScale;

                    float titleFontSize = 9.2f * dpiScale;
                    using (GraphicsPath titlePath = new GraphicsPath())
                    {
                        titlePath.AddString(titleText, ffYaHei, (int)FontStyle.Regular, titleFontSize, PointF.Empty, sf);
                        RectangleF titleBounds = titlePath.GetBounds();

                        bool isXyDiff = (currentDpiY > 0 && currentDpiY != currentDpi);
                        string numStr = isXyDiff ? string.Format("{0} × {1}", currentDpi, currentDpiY) : currentDpi.ToString();
                        int maxD = Math.Max(currentDpi, currentDpiY);
                        float numFontSize = isXyDiff
                            ? ((maxD >= 10000) ? 14.5f : 16.0f) * dpiScale
                            : ((currentDpi >= 10000 ? 19.5f : 21.5f) * dpiScale);
                        float unitFontSize = (isXyDiff ? 9f : 9.5f) * dpiScale;

                        using (GraphicsPath numPath = new GraphicsPath())
                        using (GraphicsPath unitPath = new GraphicsPath())
                        {
                            numPath.AddString(numStr, ffSegoe, (int)FontStyle.Bold, numFontSize, PointF.Empty, sf);
                            RectangleF numBounds = numPath.GetBounds();

                            unitPath.AddString("DPI", ffSegoe, (int)FontStyle.Bold, unitFontSize, PointF.Empty, sf);
                            RectangleF unitBounds = unitPath.GetBounds();

                            float rowGap = 3.5f * dpiScale;
                            float totalLeftBlockH = titleBounds.Height + rowGap + numBounds.Height;
                            float startY = (Height - totalLeftBlockH) / 2f;
                            float topY = startY;

                            float barW = 2.8f * dpiScale;
                            float barGap = 5.5f * dpiScale;
                            float barH = titleBounds.Height - 1f * dpiScale;
                            RectangleF pillRect = new RectangleF(padLeft, topY + 0.5f * dpiScale, barW, barH);
                            using (GraphicsPath vp = RoundedCard.GetRoundRectF(pillRect, 1.25f * dpiScale))
                            using (SolidBrush vb = new SolidBrush(accentCol))
                                g.FillPath(vb, vp);

                            float titleX = padLeft + barW + barGap;
                            using (Matrix mTitle = new Matrix())
                            {
                                mTitle.Translate(titleX - titleBounds.Left, topY - titleBounds.Top);
                                titlePath.Transform(mTitle);
                            }
                            using (SolidBrush titleBrush = new SolidBrush(titleCol))
                                g.FillPath(titleBrush, titlePath);

                            if (showStageTrack)
                            {
                                int segCount = totalStages;
                                float segW = 11f * dpiScale;
                                float segH = 3.8f * dpiScale;
                                float segGap = 3.5f * dpiScale;
                                float totalSegW = segCount * segW + (segCount - 1) * segGap;
                                float segStartX = Width - padRight - totalSegW;
                                float segY = topY + (titleBounds.Height - segH) / 2f;

                                for (int i = 1; i <= segCount; i++)
                                {
                                    RectangleF segRect = new RectangleF(segStartX + (i - 1) * (segW + segGap), segY, segW, segH);
                                    using (GraphicsPath sp = RoundedCard.GetRoundRectF(segRect, 1.6f * dpiScale))
                                    {
                                        Color c = (i == currentStage) ? accentCol : trackOffCol;
                                        using (SolidBrush b = new SolidBrush(c))
                                            g.FillPath(b, sp);
                                    }
                                }
                            }

                            float numY = topY + titleBounds.Height + rowGap;
                            float baselineY = numY + numBounds.Height;

                            using (Matrix mNum = new Matrix())
                            {
                                mNum.Translate(padLeft - numBounds.Left, numY - numBounds.Top);
                                numPath.Transform(mNum);
                            }
                            using (SolidBrush whiteBrush = new SolidBrush(primaryTextCol))
                                g.FillPath(whiteBrush, numPath);

                            float valGap = 4f * dpiScale;
                            float unitX = padLeft + numBounds.Width + valGap;
                            float unitY = baselineY - unitBounds.Height;

                            using (Matrix mUnit = new Matrix())
                            {
                                mUnit.Translate(unitX - unitBounds.Left, unitY - unitBounds.Top);
                                unitPath.Transform(mUnit);
                            }
                            using (SolidBrush accentBrush = new SolidBrush(unitCol))
                                g.FillPath(accentBrush, unitPath);
                        }
                    }
                }
            }
        }
    }
}