// ============================================================================
// 模块名称: OpenMouseSidebar.cs
// 所属区域: UI/Controls (OpenMouse Control 左侧导航与设备列表栏)
// 核心职责:
//   复刻 OpenMouse Control (.om-sidebar) 左侧可折叠导航栏：
//   顶部品牌标识与折叠按钮、主导航 (设备 / 游戏联动 / 界面设置)、
//   实时设备列表 (含类别矢量图、在线绿点与微型电池电量读数) 及底部快捷操作区 (主题切换 / 排序 / 添加 / 关于)。
// 依赖关系: UiTheme, ModernThemeHelper, RoundedCard, Models.MouseBatteryInfo
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改导航结构或绘图布局时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值，必须使用 string.Format 或 + 拼接）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public class OpenMouseSidebar : Control
    {
        public event Action<int> NavSelected;
        public event Action<string> DeviceSelected;
        public event Action CollapseToggled;
        public event Action ThemeCycleClicked;
        public event Action PriorityClicked;
        public event Action AddDeviceClicked;
        public event Action AboutClicked;

        private float dpiScale = 1.0f;
        private bool collapsed = false;
        private int activeNavIndex = 0; // 0 = 设备, 1 = 游戏联动, 2 = 界面设置
        private bool showGameActiveDot = false;
        private Color accentColor = UiTheme.Primary;
        private string versionText = "v2.0";

        private List<MouseBatteryInfo> devices = new List<MouseBatteryInfo>();
        private string selectedDeviceId = null;

        private Bitmap cachedAppIcon = null;
        private int hoveredHitId = -1;
        private readonly List<HitTarget> hitTargets = new List<HitTarget>();

        private const int HIT_COLLAPSE = 100;
        private const int HIT_NAV_BASE = 200;    // 200, 201, 202
        private const int HIT_DEV_BASE = 300;    // 300 + idx
        private const int HIT_FOOT_THEME = 400;
        private const int HIT_FOOT_PRIO = 401;
        private const int HIT_FOOT_ADD = 402;
        private const int HIT_FOOT_ABOUT = 403;

        private struct HitTarget
        {
            public int Id;
            public Rectangle Bounds;
            public string DeviceId;
        }

        public float DpiScale
        {
            get { return dpiScale; }
            set { dpiScale = value > 0.4f ? value : 1.0f; Invalidate(); }
        }

        public bool Collapsed
        {
            get { return collapsed; }
            set
            {
                if (collapsed != value)
                {
                    collapsed = value;
                    hoveredHitId = -1;
                    Invalidate();
                }
            }
        }

        public int ActiveNavIndex
        {
            get { return activeNavIndex; }
            set { if (activeNavIndex != value) { activeNavIndex = value; Invalidate(); } }
        }

        public bool ShowGameActiveDot
        {
            get { return showGameActiveDot; }
            set { if (showGameActiveDot != value) { showGameActiveDot = value; Invalidate(); } }
        }

        public Color AccentColor
        {
            get { return accentColor; }
            set { if (accentColor != value) { accentColor = value; Invalidate(); } }
        }

        public string VersionText
        {
            get { return versionText; }
            set { versionText = value ?? ""; Invalidate(); }
        }

        public OpenMouseSidebar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Default;
            TryLoadAppIcon();
        }

        private void TryLoadAppIcon()
        {
            try
            {
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
                if (File.Exists(icoPath))
                {
                    using (Icon ic = new Icon(icoPath, 32, 32))
                    {
                        cachedAppIcon = ic.ToBitmap();
                        return;
                    }
                }
                string cwdIco = Path.Combine(Environment.CurrentDirectory, "app.ico");
                if (File.Exists(cwdIco))
                {
                    using (Icon ic = new Icon(cwdIco, 32, 32))
                    {
                        cachedAppIcon = ic.ToBitmap();
                        return;
                    }
                }
            }
            catch { cachedAppIcon = null; }
        }

        private void DrawBrandMark(Graphics g, Rectangle rc, Color accent)
        {
            if (cachedAppIcon != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(cachedAppIcon, rc);
                return;
            }
            using (GraphicsPath bp = RoundedCard.GetRoundedRectangle(rc, Math.Max(4, S(5))))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(12, 12, 14)))
            using (Pen bpen = new Pen(UiTheme.BorderStrong, 1f))
            {
                g.FillPath(bg, bp);
                g.DrawPath(bpen, bp);
            }
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            float u = rc.Width * 0.22f;
            using (Pen p = new Pen(Color.White, Math.Max(1.6f, 2.0f * dpiScale)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[] {
                    new PointF(cx - u * 1.1f, cy + u * 0.1f),
                    new PointF(cx - u * 0.15f, cy + u * 0.1f),
                    new PointF(cx - u * 0.15f, cy + u * 1.1f)
                });
                g.DrawLines(p, new PointF[] {
                    new PointF(cx + u * 0.15f, cy - u * 1.1f),
                    new PointF(cx + u * 0.15f, cy - u * 0.1f),
                    new PointF(cx + u * 1.1f, cy - u * 0.1f)
                });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && cachedAppIcon != null)
            {
                cachedAppIcon.Dispose();
                cachedAppIcon = null;
            }
            base.Dispose(disposing);
        }

        public void SetDevices(List<MouseBatteryInfo> list, MouseBatteryInfo selected)
        {
            devices = (list != null) ? new List<MouseBatteryInfo>(list) : new List<MouseBatteryInfo>();
            selectedDeviceId = (selected != null) ? selected.DeviceId : null;
            Invalidate();
        }

        private int S(float px)
        {
            return Math.Max(1, (int)Math.Round(px * dpiScale));
        }

        private int FindHitAt(Point pt)
        {
            for (int i = 0; i < hitTargets.Count; i++)
            {
                if (hitTargets[i].Bounds.Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = FindHitAt(e.Location);
            int newId = (idx >= 0) ? hitTargets[idx].Id : -1;
            if (newId != hoveredHitId)
            {
                hoveredHitId = newId;
                Cursor = (hoveredHitId >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredHitId != -1)
            {
                hoveredHitId = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = FindHitAt(e.Location);
            if (idx < 0) return;

            HitTarget hit = hitTargets[idx];
            if (hit.Id == HIT_COLLAPSE)
            {
                if (CollapseToggled != null) CollapseToggled();
            }
            else if (hit.Id >= HIT_NAV_BASE && hit.Id < HIT_NAV_BASE + 10)
            {
                int navIdx = hit.Id - HIT_NAV_BASE;
                activeNavIndex = navIdx;
                Invalidate();
                if (NavSelected != null) NavSelected(navIdx);
            }
            else if (hit.Id >= HIT_DEV_BASE && hit.Id < HIT_FOOT_THEME)
            {
                if (!string.IsNullOrEmpty(hit.DeviceId) && DeviceSelected != null)
                {
                    DeviceSelected(hit.DeviceId);
                }
            }
            else if (hit.Id == HIT_FOOT_THEME)
            {
                if (ThemeCycleClicked != null) ThemeCycleClicked();
            }
            else if (hit.Id == HIT_FOOT_PRIO)
            {
                if (PriorityClicked != null) PriorityClicked();
            }
            else if (hit.Id == HIT_FOOT_ADD)
            {
                if (AddDeviceClicked != null) AddDeviceClicked();
            }
            else if (hit.Id == HIT_FOOT_ABOUT)
            {
                if (AboutClicked != null) AboutClicked();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            hitTargets.Clear();

            Color bg = UiTheme.SidebarBg;
            Color border = UiTheme.Border;
            Color surfActive = UiTheme.Surface2;
            Color surfHover = UiTheme.IsLightMode ? Color.FromArgb(242, 242, 238) : UiTheme.Blend(bg, UiTheme.Text, 0.045f);
            Color text1 = UiTheme.Text;
            Color text2 = UiTheme.Muted;
            Color text3 = UiTheme.Faint;
            Color readableAccent = UiTheme.GetReadableTextAccent(accentColor);

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                g.FillRectangle(bgBrush, ClientRectangle);
            }
            using (Pen rightBorder = new Pen(border, 1f))
            {
                g.DrawLine(rightBorder, Width - 1, 0, Width - 1, Height);
            }

            int padX = S(10);
            int innerW = Math.Max(24, Width - padX * 2 - 1);
            int rSm = Math.Max(4, S(6));
            int y = S(14);

            // ---------------- 1. BRAND HEADER & COLLAPSE TOGGLE ----------------
            int headH = S(38);
            int toggleSz = S(26);
            if (!collapsed)
            {
                int iconSz = S(24);
                int iconY = y + (headH - iconSz) / 2;
                DrawBrandMark(g, new Rectangle(padX + S(4), iconY, iconSz, iconSz), readableAccent);

                int tx = padX + S(36);
                int tw = Math.Max(30, innerW - S(36) - toggleSz - S(4));
                using (Font fBrand = new Font(this.Font.FontFamily, Math.Max(7.5f, this.Font.Size * 1.12f), FontStyle.Bold))
                using (Font fSub = new Font(this.Font.FontFamily, Math.Max(6.5f, this.Font.Size * 0.78f), FontStyle.Regular))
                {
                    TextRenderer.DrawText(g, "FerrisPulse", fBrand,
                        new Rectangle(tx, y + S(1), tw, S(20)), text1,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, versionText, fSub,
                        new Rectangle(tx, y + S(20), tw, S(15)), text3,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                }

                Rectangle rcToggle = new Rectangle(Width - padX - toggleSz - 1, y + (headH - toggleSz) / 2, toggleSz, toggleSz);
                hitTargets.Add(new HitTarget { Id = HIT_COLLAPSE, Bounds = rcToggle });
                DrawIconButton(g, rcToggle, hoveredHitId == HIT_COLLAPSE, surfHover, text3, text1, false);
                y += headH + S(12);
            }
            else
            {
                int iconSz = S(24);
                int iconX = (Width - 1 - iconSz) / 2;
                DrawBrandMark(g, new Rectangle(iconX, y, iconSz, iconSz), readableAccent);
                y += iconSz + S(8);
                Rectangle rcToggle = new Rectangle((Width - 1 - toggleSz) / 2, y, toggleSz, toggleSz);
                hitTargets.Add(new HitTarget { Id = HIT_COLLAPSE, Bounds = rcToggle });
                DrawIconButton(g, rcToggle, hoveredHitId == HIT_COLLAPSE, surfHover, text3, text1, true);
                y += toggleSz + S(12);
            }

            // ---------------- 2. PRIMARY NAVIGATION ----------------
            string[] navLabels = new string[] { Localization.Get("nav.devices"), Localization.Get("nav.games"), Localization.Get("nav.settings") };
            int navH = S(34);
            int navGap = S(3);

            for (int i = 0; i < navLabels.Length; i++)
            {
                Rectangle rc = new Rectangle(padX, y, innerW, navH);
                int id = HIT_NAV_BASE + i;
                hitTargets.Add(new HitTarget { Id = id, Bounds = rc });

                bool isAct = (activeNavIndex == i);
                bool isHov = (hoveredHitId == id);
                DrawNavPill(g, rc, rSm, isAct, isHov, surfActive, surfHover, border);

                Color iconCol = isAct ? readableAccent : (isHov ? text2 : text3);
                Color lblCol = isAct ? text1 : (isHov ? text1 : text2);

                int icoSz = S(16);
                int icoX = collapsed ? (rc.X + (rc.Width - icoSz) / 2) : (rc.X + S(10));
                int icoY = rc.Y + (rc.Height - icoSz) / 2;
                DrawNavVectorIcon(g, i, new Rectangle(icoX, icoY, icoSz, icoSz), iconCol);

                if (!collapsed)
                {
                    Rectangle rcText = new Rectangle(icoX + icoSz + S(10), rc.Y, Math.Max(20, rc.Right - (icoX + icoSz + S(18))), rc.Height);
                    using (Font fNav = new Font(this.Font.FontFamily, Math.Max(7.0f, this.Font.Size * 0.96f), isAct ? FontStyle.Bold : FontStyle.Regular))
                    {
                        TextRenderer.DrawText(g, navLabels[i], fNav, rcText, lblCol,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    }
                    if (i == 1 && showGameActiveDot)
                    {
                        int dotSz = S(6);
                        using (SolidBrush db = new SolidBrush(UiTheme.Ok))
                        {
                            g.FillEllipse(db, rc.Right - S(12) - dotSz, rc.Y + (rc.Height - dotSz) / 2, dotSz, dotSz);
                        }
                    }
                }
                else if (i == 1 && showGameActiveDot)
                {
                    int dotSz = S(5);
                    using (SolidBrush db = new SolidBrush(UiTheme.Ok))
                    {
                        g.FillEllipse(db, rc.Right - S(7), rc.Y + S(5), dotSz, dotSz);
                    }
                }

                y += navH + navGap;
            }

            // ---------------- 3. FOOTER METRICS (COMPUTED BOTTOM-UP) ----------------
            int footItemH = S(30);
            int footGap = S(2);
            int footCount = 4; // Theme, Priority, Add, About
            int footTotalH = S(12) + footCount * footItemH + (footCount - 1) * footGap + S(10);
            int footTopY = Height - footTotalH;

            // ---------------- 4. YOUR DEVICES LIST ----------------
            y += S(12);
            if (!collapsed && y + S(20) < footTopY)
            {
                using (Font fHead = new Font(this.Font.FontFamily, Math.Max(6.5f, this.Font.Size * 0.80f), FontStyle.Bold))
                {
                    TextRenderer.DrawText(g, Localization.Get("nav.your_devices"), fHead, new Rectangle(padX + S(8), y, innerW - S(8), S(18)), text3,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
                y += S(22);
            }

            int devRowH = S(44);
            int devGap = S(3);
            int maxDevBottom = footTopY - S(8);
            if (devices != null)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (y + devRowH > maxDevBottom) break;
                    MouseBatteryInfo dev = devices[i];
                    if (dev == null) continue;

                    Rectangle rc = new Rectangle(padX, y, innerW, devRowH);
                    int id = HIT_DEV_BASE + i;
                    hitTargets.Add(new HitTarget { Id = id, Bounds = rc, DeviceId = dev.DeviceId });

                    bool isSel = !string.IsNullOrEmpty(selectedDeviceId) &&
                                 string.Equals(dev.DeviceId, selectedDeviceId, StringComparison.OrdinalIgnoreCase);
                    bool isHov = (hoveredHitId == id);
                    DrawNavPill(g, rc, rSm, isSel, isHov, surfActive, surfHover, border);

                    int tileSz = S(32);
                    int tileX = collapsed ? (rc.X + (rc.Width - tileSz) / 2) : (rc.X + S(6));
                    int tileY = rc.Y + (rc.Height - tileSz) / 2;
                    Rectangle rcTile = new Rectangle(tileX, tileY, tileSz, tileSz);
                    using (GraphicsPath tp = RoundedCard.GetRoundedRectangle(rcTile, Math.Max(3, S(6))))
                    using (SolidBrush tb = new SolidBrush(UiTheme.Surface3))
                    {
                        g.FillPath(tb, tp);
                    }

                    Color devAcc = UiTheme.ResolveEffectiveAccent(dev);
                    int icoPad = S(6);
                    ModernThemeHelper.DrawModernDeviceIcon(g,
                        new Rectangle(rcTile.X + icoPad, rcTile.Y + icoPad, rcTile.Width - icoPad * 2, rcTile.Height - icoPad * 2),
                        dev.Category, devAcc);

                    if (dev.IsConnected)
                    {
                        int dotSz = S(8);
                        int dx = rcTile.Right - dotSz + S(1);
                        int dy = rcTile.Bottom - dotSz + S(1);
                        using (SolidBrush ring = new SolidBrush(isSel ? surfActive : bg))
                        using (SolidBrush dot = new SolidBrush(dev.IsSleeping ? UiTheme.Warn : UiTheme.Ok))
                        {
                            g.FillEllipse(ring, dx - S(2), dy - S(2), dotSz + S(4), dotSz + S(4));
                            g.FillEllipse(dot, dx, dy, dotSz, dotSz);
                        }
                    }

                    if (!collapsed)
                    {
                        int tx = rcTile.Right + S(9);
                        int tw = Math.Max(20, rc.Right - tx - S(6));
                        using (Font fName = new Font(this.Font.FontFamily, Math.Max(7.0f, this.Font.Size * 0.90f), FontStyle.Bold))
                        using (Font fSub = new Font(this.Font.FontFamily, Math.Max(6.5f, this.Font.Size * 0.78f), FontStyle.Regular))
                        {
                            TextRenderer.DrawText(g, dev.DisplayName ?? Localization.Get("nav.devices"), fName,
                                new Rectangle(tx, rc.Y + S(5), tw, S(18)), isSel ? text1 : text2,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

                            string subTxt;
                            Color subCol = text3;
                            if (!dev.IsConnected)
                            {
                                subTxt = Localization.T("已离线", "Offline");
                            }
                            else if (dev.IsSleeping)
                            {
                                subTxt = (dev.BatteryPercent > 0 ? dev.BatteryPercent + "% · " : "") + Localization.T("休眠中", "Sleeping");
                            }
                            else if (dev.BatteryPercent >= 0)
                            {
                                subTxt = dev.BatteryPercent + (dev.IsCharging ? Localization.T("% · 充电中", "% · Charging") : "%");
                                if (dev.IsCharging) subCol = UiTheme.Ok;
                                else if (dev.BatteryPercent <= 20) subCol = UiTheme.Err;
                            }
                            else
                            {
                                subTxt = Localization.T("已连接", "Connected");
                            }

                            int subX = tx;
                            if (dev.IsConnected && dev.BatteryPercent >= 0)
                            {
                                int bw = S(16);
                                int bh = S(9);
                                int by = rc.Y + S(27);
                                DrawMiniBatteryIcon(g, new Rectangle(subX, by, bw, bh), dev.BatteryPercent, dev.IsCharging, text2);
                                subX += bw + S(5);
                            }

                            TextRenderer.DrawText(g, subTxt, fSub,
                                new Rectangle(subX, rc.Y + S(23), Math.Max(10, rc.Right - subX - S(6)), S(16)), subCol,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                        }
                    }

                    y += devRowH + devGap;
                }
            }

            // ---------------- 5. FOOTER ACTIONS ----------------
            using (Pen topSep = new Pen(border, 1f))
            {
                g.DrawLine(topSep, padX, footTopY, Width - padX - 1, footTopY);
            }

            int fy = footTopY + S(10);
            string themeName = UiTheme.GetThemeDisplayName(UiTheme.CurrentTheme);
            int[] footIds = new int[] { HIT_FOOT_THEME, HIT_FOOT_PRIO, HIT_FOOT_ADD, HIT_FOOT_ABOUT };
            string[] footLabels = new string[] { Localization.Get("nav.theme_prefix") + themeName, Localization.Get("nav.priority"), Localization.Get("nav.add_device"), Localization.Get("nav.about") };

            for (int i = 0; i < footIds.Length; i++)
            {
                Rectangle rc = new Rectangle(padX, fy, innerW, footItemH);
                int id = footIds[i];
                hitTargets.Add(new HitTarget { Id = id, Bounds = rc });

                bool isHov = (hoveredHitId == id);
                if (isHov)
                {
                    using (GraphicsPath hp = RoundedCard.GetRoundedRectangle(rc, rSm))
                    using (SolidBrush hb = new SolidBrush(surfHover))
                    {
                        g.FillPath(hb, hp);
                    }
                }

                int icoSz = S(14);
                int icoX = collapsed ? (rc.X + (rc.Width - icoSz) / 2) : (rc.X + S(10));
                int icoY = rc.Y + (rc.Height - icoSz) / 2;
                DrawFooterIcon(g, i, new Rectangle(icoX, icoY, icoSz, icoSz), isHov ? text1 : text3, readableAccent);

                if (!collapsed)
                {
                    Rectangle rcTxt = new Rectangle(icoX + icoSz + S(10), rc.Y, Math.Max(20, rc.Right - (icoX + icoSz + S(14))), rc.Height);
                    using (Font fFoot = new Font(this.Font.FontFamily, Math.Max(6.8f, this.Font.Size * 0.88f), FontStyle.Regular))
                    {
                        TextRenderer.DrawText(g, footLabels[i], fFoot, rcTxt, isHov ? text1 : text2,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    }
                }

                fy += footItemH + footGap;
            }
        }

        private void DrawNavPill(Graphics g, Rectangle rc, int radius, bool isActive, bool isHover, Color activeBg, Color hoverBg, Color borderCol)
        {
            if (!isActive && !isHover) return;
            using (GraphicsPath p = RoundedCard.GetRoundedRectangle(rc, radius))
            using (SolidBrush b = new SolidBrush(isActive ? activeBg : hoverBg))
            {
                g.FillPath(b, p);
                if (isActive)
                {
                    using (Pen pen = new Pen(borderCol, 1f))
                    {
                        g.DrawPath(pen, p);
                    }
                    if (!UiTheme.IsOledMode && UiTheme.TopSheen != Color.Transparent)
                    {
                        using (Pen sheen = new Pen(UiTheme.TopSheen, 1f))
                        {
                            g.DrawLine(sheen, rc.X + radius, rc.Y + 1, rc.Right - radius, rc.Y + 1);
                        }
                    }
                }
            }
        }

        private void DrawIconButton(Graphics g, Rectangle rc, bool isHover, Color hoverBg, Color fg, Color hoverFg, bool pointRight)
        {
            if (isHover)
            {
                using (GraphicsPath p = RoundedCard.GetRoundedRectangle(rc, Math.Max(3, S(5))))
                using (SolidBrush b = new SolidBrush(hoverBg))
                {
                    g.FillPath(b, p);
                }
            }
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            float d = Math.Max(2.5f, 3.5f * dpiScale);
            using (Pen pen = new Pen(isHover ? hoverFg : fg, Math.Max(1.4f, 1.6f * dpiScale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (pointRight)
                {
                    g.DrawLines(pen, new PointF[] {
                        new PointF(cx - d * 0.5f, cy - d),
                        new PointF(cx + d * 0.6f, cy),
                        new PointF(cx - d * 0.5f, cy + d)
                    });
                }
                else
                {
                    g.DrawLines(pen, new PointF[] {
                        new PointF(cx + d * 0.5f, cy - d),
                        new PointF(cx - d * 0.6f, cy),
                        new PointF(cx + d * 0.5f, cy + d)
                    });
                }
            }
        }

        private void DrawNavVectorIcon(Graphics g, int index, Rectangle rc, Color color)
        {
            float sw = Math.Max(1.3f, 1.6f * dpiScale);
            using (Pen pen = new Pen(color, sw))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                if (index == 0) // LayoutGrid (Devices)
                {
                    int gap = Math.Max(2, S(2));
                    int cell = Math.Max(3, (rc.Width - gap) / 2);
                    g.DrawRectangle(pen, rc.X, rc.Y, cell, cell);
                    g.DrawRectangle(pen, rc.X + cell + gap, rc.Y, cell, cell);
                    g.DrawRectangle(pen, rc.X, rc.Y + cell + gap, cell, cell);
                    g.DrawRectangle(pen, rc.X + cell + gap, rc.Y + cell + gap, cell, cell);
                }
                else if (index == 1) // Gamepad (Games)
                {
                    Rectangle body = new Rectangle(rc.X, rc.Y + S(2), rc.Width, rc.Height - S(4));
                    using (GraphicsPath bp = RoundedCard.GetRoundedRectangle(body, Math.Max(2, S(4))))
                    {
                        g.DrawPath(pen, bp);
                    }
                    int lx = rc.X + S(4);
                    int cy = rc.Y + rc.Height / 2;
                    g.DrawLine(pen, lx, cy - S(2), lx, cy + S(2));
                    g.DrawLine(pen, lx - S(2), cy, lx + S(2), cy);
                    using (SolidBrush b = new SolidBrush(color))
                    {
                        int r = Math.Max(2, S(2));
                        g.FillEllipse(b, rc.Right - S(6), cy - S(2), r, r);
                        g.FillEllipse(b, rc.Right - S(4), cy + S(0.5f), r, r);
                    }
                }
                else // Sliders / Gear (Settings)
                {
                    float cx = rc.X + rc.Width / 2f;
                    float cy = rc.Y + rc.Height / 2f;
                    float rIn = rc.Width * 0.22f;
                    float rOut = rc.Width * 0.42f;
                    g.DrawEllipse(pen, cx - rIn, cy - rIn, rIn * 2f, rIn * 2f);
                    for (int k = 0; k < 6; k++)
                    {
                        double ang = k * Math.PI / 3.0;
                        float x1 = cx + (float)(Math.Cos(ang) * (rIn + sw * 0.6f));
                        float y1 = cy + (float)(Math.Sin(ang) * (rIn + sw * 0.6f));
                        float x2 = cx + (float)(Math.Cos(ang) * rOut);
                        float y2 = cy + (float)(Math.Sin(ang) * rOut);
                        g.DrawLine(pen, x1, y1, x2, y2);
                    }
                }
            }
        }

        private void DrawMiniBatteryIcon(Graphics g, Rectangle rc, int percent, bool charging, Color baseCol)
        {
            Color col = charging ? UiTheme.Ok : (percent <= 20 ? UiTheme.Err : baseCol);
            Rectangle body = new Rectangle(rc.X, rc.Y, rc.Width - S(2), rc.Height);
            using (Pen p = new Pen(col, Math.Max(1f, 1.1f * dpiScale)))
            {
                g.DrawRectangle(p, body);
            }
            using (SolidBrush cap = new SolidBrush(col))
            {
                g.FillRectangle(cap, body.Right + 1, body.Y + Math.Max(1, body.Height / 4), Math.Max(1, S(2)), Math.Max(2, body.Height / 2));
                int maxFill = Math.Max(1, body.Width - 3);
                int clamped = Math.Max(0, Math.Min(100, percent));
                int fw = (int)Math.Round(maxFill * (clamped / 100.0));
                if (fw > 0)
                {
                    g.FillRectangle(cap, body.X + 2, body.Y + 2, fw, Math.Max(1, body.Height - 3));
                }
            }
        }

        private void DrawFooterIcon(Graphics g, int index, Rectangle rc, Color color, Color accent)
        {
            float sw = Math.Max(1.2f, 1.45f * dpiScale);
            using (Pen pen = new Pen(color, sw))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = rc.X + rc.Width / 2f;
                float cy = rc.Y + rc.Height / 2f;

                if (index == 0) // Theme swatch ring
                {
                    g.DrawEllipse(pen, rc.X + 1, rc.Y + 1, rc.Width - 2, rc.Height - 2);
                    using (SolidBrush b = new SolidBrush(accent))
                    {
                        g.FillPie(b, rc.X + 2, rc.Y + 2, rc.Width - 4, rc.Height - 4, -90, 180);
                    }
                }
                else if (index == 1) // Priority sort bars
                {
                    float xL = rc.X + 1;
                    g.DrawLine(pen, xL, cy - rc.Height * 0.30f, rc.Right - 1, cy - rc.Height * 0.30f);
                    g.DrawLine(pen, xL, cy, rc.Right - rc.Width * 0.22f, cy);
                    g.DrawLine(pen, xL, cy + rc.Height * 0.30f, rc.Right - rc.Width * 0.44f, cy + rc.Height * 0.30f);
                }
                else if (index == 2) // Add (+)
                {
                    float arm = rc.Width * 0.36f;
                    g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
                    g.DrawLine(pen, cx, cy - arm, cx, cy + arm);
                }
                else // Info (i)
                {
                    g.DrawEllipse(pen, rc.X + 1, rc.Y + 1, rc.Width - 2, rc.Height - 2);
                    using (SolidBrush b = new SolidBrush(color))
                    {
                        float d = Math.Max(1.5f, 1.8f * dpiScale);
                        g.FillEllipse(b, cx - d / 2f, rc.Y + rc.Height * 0.24f, d, d);
                    }
                    g.DrawLine(pen, cx, cy - 0.5f, cx, rc.Bottom - rc.Height * 0.24f);
                }
            }
        }
    }
}
