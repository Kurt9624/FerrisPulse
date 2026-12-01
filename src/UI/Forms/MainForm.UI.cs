// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 1. 目标平台与编译规范：严格维持 C# 5.0 语法标准与 .NET Framework 4.0 兼容性。严禁引入任何第三方包或依赖。
// 2. 编码规范：所有文件严格保存为 UTF-8 带签名（BOM）格式，防止中文字符乱码。
// 3. 架构规范：本文件属于 MainForm 的分部类 (partial class) 之一。修改时请保持职责清晰，任何新增方法或逻辑请同步维护 ARCHITECTURE.md。
// 模块描述: MainForm 界面树装配 (InitializeFormUI)、卡片动画折叠与二级对话框路由
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public partial class MainForm : Form
    {
        private void InitializeFormUI()
        {
            this.Text = "FerrisPulse · 灵脉";
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.KeyPreview = true;
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = UiTheme.Bg;
            this.ForeColor = UiTheme.Text;
            this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.ShowInTaskbar = true;
            this.DoubleBuffered = true;
            this.LocationChanged += (s, e) => {
                if (switcherFlyout != null && !switcherFlyout.IsDisposed && switcherFlyout.Visible)
                {
                    switcherFlyout.Close();
                }
                if (!isRestoringPosition && this.WindowState == FormWindowState.Normal && this.Visible && this.Location.X > -3000 && this.Location.Y > -3000)
                {
                    savedWindowX = this.Location.X;
                    savedWindowY = this.Location.Y;
                }
            };
            this.ResizeEnd += (s, e) => {
                if (!isRestoringPosition && this.WindowState == FormWindowState.Normal && this.Visible && this.Location.X > -3000 && this.Location.Y > -3000)
                {
                    savedWindowX = this.Location.X;
                    savedWindowY = this.Location.Y;
                    SaveConfig();
                }
            };

            int baseW = (int)(880 * dpiScale);
            int baseH = (int)(580 * dpiScale);
            int sideW = (int)((sidebarCollapsed ? 60 : 214) * dpiScale);
            int padX = (int)(24 * dpiScale);
            int workX = sideW + padX;
            int cardW = baseW - sideW - (padX * 2);

            toolTipTop = new ToolTip();

            // ================= OPENMOUSE LEFT SIDEBAR (.om-sidebar) =================
            openMouseSidebar = new OpenMouseSidebar();
            openMouseSidebar.DpiScale = dpiScale;
            openMouseSidebar.Collapsed = sidebarCollapsed;
            Version asmVer = typeof(MainForm).Assembly.GetName().Version;
            openMouseSidebar.VersionText = (asmVer != null) ? string.Format("v{0}.{1}.{2}", asmVer.Major, asmVer.Minor, asmVer.Build) : "v2.0";
            openMouseSidebar.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular, GraphicsUnit.Point);
            openMouseSidebar.Location = new Point(0, 0);
            openMouseSidebar.Size = new Size(sideW, baseH);
            openMouseSidebar.NavSelected += (navIdx) => { SelectMainTab(navIdx); };
            openMouseSidebar.DeviceSelected += (devId) => { SelectDevice(devId); };
            openMouseSidebar.CollapseToggled += () => { ToggleSidebarCollapsed(); };
            openMouseSidebar.ThemeCycleClicked += () => { SetUiTheme(UiTheme.GetNextTheme(UiTheme.CurrentTheme)); };
            openMouseSidebar.PriorityClicked += () => { OpenPriorityManager(); };
            openMouseSidebar.AddDeviceClicked += () => { OpenAddDeviceWizard(); };
            openMouseSidebar.AboutClicked += () => { OpenAboutForm(); };
            this.Controls.Add(openMouseSidebar);

            // Hidden legacy compatibility controls (kept instantiated for non-null safety)
            pnlTopBar = new Panel();
            pnlTopBar.Visible = false;
            focusDeviceSelector = new FocusDeviceSelector();
            focusDeviceSelector.Visible = false;
            btnTopTheme = new ModernButton();
            btnTopTheme.Visible = false;
            btnTopPriority = new ModernButton();
            btnTopPriority.Visible = false;
            btnTopAddDevice = new ModernButton();
            btnTopAddDevice.Visible = false;
            btnTopAbout = new ModernButton();
            btnTopAbout.Visible = false;
            hyperTabBar = new HyperTabBar();
            hyperTabBar.Visible = false;

            // ================= RIGHT WORKSPACE HEADER (DEVICE BREADCRUMB + TITLE + QUICK ACTIONS) =================
            lblBreadcrumb = new Label();
            lblBreadcrumb.Text = "设备  ›  正在检测";
            lblBreadcrumb.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            lblBreadcrumb.ForeColor = UiTheme.Faint;
            lblBreadcrumb.BackColor = Color.Transparent;
            lblBreadcrumb.Location = new Point(workX, (int)(16 * dpiScale));
            lblBreadcrumb.AutoSize = true;
            this.Controls.Add(lblBreadcrumb);

            lblDeviceName = new Label();
            lblDeviceName.Text = "正在检测设备...";
            lblDeviceName.Font = new Font("Microsoft YaHei UI", 15.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblDeviceName.ForeColor = UiTheme.Text;
            lblDeviceName.BackColor = Color.Transparent;
            lblDeviceName.Location = new Point(workX, (int)(34 * dpiScale));
            lblDeviceName.AutoSize = false;
            lblDeviceName.Size = new Size(Math.Max(160, cardW - (int)(250 * dpiScale)), (int)(28 * dpiScale));
            lblDeviceName.AutoEllipsis = true;
            lblDeviceName.Cursor = Cursors.Hand;
            lblDeviceName.Click += (s, e) => OpenPersonalizeDialogForCurrentDevice();
            toolTipTop.SetToolTip(lblDeviceName, "点击即可个性化设置当前设备 (名称 / 主题色 / 托盘色)");
            this.Controls.Add(lblDeviceName);

            pillStatus = new StatusPill();
            pillStatus.Location = new Point(workX, (int)(66 * dpiScale));
            pillStatus.Size = new Size((int)(88 * dpiScale), (int)(24 * dpiScale));
            pillStatus.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold, GraphicsUnit.Point);
            pillStatus.SetStatus("● 正常运行", UiTheme.Ok);
            this.Controls.Add(pillStatus);

            badgePrimary = new StatusPill();
            badgePrimary.Location = new Point(workX + (int)(98 * dpiScale), (int)(66 * dpiScale));
            badgePrimary.Size = new Size((int)(104 * dpiScale), (int)(24 * dpiScale));
            badgePrimary.Font = new Font("Microsoft YaHei UI", 8.0F, FontStyle.Bold, GraphicsUnit.Point);
            badgePrimary.SetStatus("● 任务栏常驻", UiTheme.Ok);
            badgePrimary.Visible = false;
            this.Controls.Add(badgePrimary);

            // Page header for Games / Settings views
            lblPageTitle = new Label();
            lblPageTitle.Text = "游戏联动";
            lblPageTitle.Font = new Font("Microsoft YaHei UI", 15.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblPageTitle.ForeColor = UiTheme.Text;
            lblPageTitle.BackColor = Color.Transparent;
            lblPageTitle.Location = new Point(workX, (int)(20 * dpiScale));
            lblPageTitle.AutoSize = true;
            lblPageTitle.Visible = false;
            this.Controls.Add(lblPageTitle);

            lblPageSub = new Label();
            lblPageSub.Text = "";
            lblPageSub.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            lblPageSub.ForeColor = UiTheme.Faint;
            lblPageSub.BackColor = Color.Transparent;
            lblPageSub.Location = new Point(workX, (int)(48 * dpiScale));
            lblPageSub.AutoSize = true;
            lblPageSub.Visible = false;
            this.Controls.Add(lblPageSub);

            // Top-right header action buttons (Personalize / Refresh / Hide to Tray)
            int actBtnH = (int)(30 * dpiScale);
            int actGap = (int)(8 * dpiScale);
            int trayBtnW = (int)(58 * dpiScale);
            int refBtnW = (int)(86 * dpiScale);
            int persBtnW = (int)(76 * dpiScale);
            int actY = (int)(30 * dpiScale);

            btnPersonalize = new ModernButton();
            btnPersonalize.Text = "外观配色";
            btnPersonalize.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular, GraphicsUnit.Point);
            btnPersonalize.NormalColor = UiTheme.Surface;
            btnPersonalize.HoverColor = UiTheme.Surface2;
            btnPersonalize.PressedColor = UiTheme.Surface3;
            btnPersonalize.BorderColor = UiTheme.BorderStrong;
            btnPersonalize.TextColor = UiTheme.Text;
            btnPersonalize.CornerRadius = (int)(6 * dpiScale);
            btnPersonalize.Size = new Size(persBtnW, actBtnH);
            btnPersonalize.Location = new Point(workX + cardW - trayBtnW - refBtnW - persBtnW - actGap * 2, actY);
            btnPersonalize.Click += (s, e) => OpenPersonalizeDialogForCurrentDevice();
            toolTipTop.SetToolTip(btnPersonalize, "自定义当前设备的显示名称、主界面强调色与托盘颜色");
            this.Controls.Add(btnPersonalize);

            // Recessed OpenMouse Device Sub-Tab Well (.om-tabs: 概览 | 性能调节)
            openMouseTabWell = new OpenMouseTabWell();
            openMouseTabWell.DpiScale = dpiScale;
            openMouseTabWell.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular, GraphicsUnit.Point);
            openMouseTabWell.Location = new Point(workX, (int)(98 * dpiScale));
            openMouseTabWell.Size = new Size((int)(224 * dpiScale), (int)(36 * dpiScale));
            openMouseTabWell.TabChanged += (subIdx) => { SelectDeviceSubTab(subIdx); };
            this.Controls.Add(openMouseTabWell);

            // ================= TAB 0 (OVERVIEW) - OPENMOUSE CURRENT SETUP HERO =================
            int contentY = (int)(146 * dpiScale);

            openMouseSetupHero = new OpenMouseSetupHero();
            openMouseSetupHero.DpiScale = dpiScale;
            openMouseSetupHero.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular, GraphicsUnit.Point);
            openMouseSetupHero.Location = new Point(workX, contentY);
            openMouseSetupHero.Size = new Size(cardW, (int)(188 * dpiScale));
            openMouseSetupHero.DpiStageChipClicked += (stageIdx) => { SwitchDpiStageByIndex(stageIdx); };
            openMouseSetupHero.OpenPerformanceClicked += () => { SelectDeviceSubTab(1); };
            this.Controls.Add(openMouseSetupHero);

            // ================= TAB 0 (OVERVIEW) - BATTERY & TELEMETRY PANEL =================
            int card1Y = contentY + (int)(202 * dpiScale);
            int card1H = (int)(146 * dpiScale);

            cardBattery = new RoundedCard();
            cardBattery.Location = new Point(workX, card1Y);
            cardBattery.Size = new Size(cardW, card1H);
            cardBattery.CornerRadius = (int)(10 * dpiScale);
            cardBattery.CardColor = UiTheme.Surface;
            cardBattery.BorderColor = UiTheme.Border;
            this.Controls.Add(cardBattery);

            lblBatteryCardTitle = new Label();
            lblBatteryCardTitle.UseMnemonic = false;
            lblBatteryCardTitle.Text = "电池与连接遥测";
            lblBatteryCardTitle.Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblBatteryCardTitle.ForeColor = UiTheme.Text;
            lblBatteryCardTitle.BackColor = Color.Transparent;
            lblBatteryCardTitle.Location = new Point((int)(18 * dpiScale), (int)(13 * dpiScale));
            lblBatteryCardTitle.AutoSize = true;
            cardBattery.Controls.Add(lblBatteryCardTitle);

            lblUpdateTime = new Label();
            lblUpdateTime.Text = "最后同步: --:--:--";
            lblUpdateTime.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            lblUpdateTime.ForeColor = UiTheme.Faint;
            lblUpdateTime.BackColor = Color.Transparent;
            lblUpdateTime.TextAlign = ContentAlignment.MiddleRight;
            lblUpdateTime.Location = new Point(cardW - (int)(260 * dpiScale), (int)(13 * dpiScale));
            lblUpdateTime.Size = new Size((int)(242 * dpiScale), (int)(20 * dpiScale));
            cardBattery.Controls.Add(lblUpdateTime);

            lblBatteryBig = new Label();
            lblBatteryBig.Text = "--%";
            lblBatteryBig.Font = new Font("Segoe UI", 28F, FontStyle.Bold, GraphicsUnit.Point);
            lblBatteryBig.ForeColor = UiTheme.Ok;
            lblBatteryBig.BackColor = Color.Transparent;
            lblBatteryBig.Location = new Point((int)(16 * dpiScale), (int)(40 * dpiScale));
            lblBatteryBig.AutoSize = true;
            cardBattery.Controls.Add(lblBatteryBig);

            barBattery = new ModernProgressBar();
            barBattery.Location = new Point((int)(18 * dpiScale), (int)(98 * dpiScale));
            barBattery.Size = new Size(cardW - (int)(36 * dpiScale), (int)(8 * dpiScale));
            barBattery.Value = 0;
            barBattery.TrackColor = UiTheme.Well;
            barBattery.ProgressColor = UiTheme.Ok;
            cardBattery.Controls.Add(barBattery);

            lblBatteryCardHint = new Label();
            lblBatteryCardHint.Text = "提示：点击左侧设备列表秒切外设；点击顶部设备名称或「外观配色」可自定义专属主题色";
            lblBatteryCardHint.Font = new Font("Microsoft YaHei UI", 8.0F, FontStyle.Regular, GraphicsUnit.Point);
            lblBatteryCardHint.ForeColor = UiTheme.Faint;
            lblBatteryCardHint.BackColor = Color.Transparent;
            lblBatteryCardHint.Location = new Point((int)(18 * dpiScale), (int)(116 * dpiScale));
            lblBatteryCardHint.AutoSize = true;
            cardBattery.Controls.Add(lblBatteryCardHint);

            // ================= SCROLL HOST FOR TALL WORKSPACE CARDS =================
            pnlWorkScroll = new SmoothScrollHost();
            pnlWorkScroll.DpiScale = dpiScale;
            pnlWorkScroll.Location = new Point(workX, contentY);
            pnlWorkScroll.Size = new Size(cardW, baseH - contentY - (int)(14 * dpiScale));
            pnlWorkScroll.Visible = false;
            this.Controls.Add(pnlWorkScroll);

            // ================= TAB 0 (PERFORMANCE) - HARDWARE TUNING CARD =================
            int card2Y = contentY;
            int card2H = (int)(128 * dpiScale);

            cardPerformance = new RoundedCard();
            cardPerformance.Location = new Point(workX, card2Y);
            cardPerformance.Size = new Size(cardW, card2H);
            cardPerformance.CornerRadius = (int)(10 * dpiScale);
            cardPerformance.CardColor = UiTheme.Surface;
            cardPerformance.BorderColor = UiTheme.Border;
            this.Controls.Add(cardPerformance);

            int cPad = (int)(16 * dpiScale);
            int secW = cardW - (cPad * 2);

            lblPerfTitle = new Label();
            lblPerfTitle.UseMnemonic = false;
            lblPerfTitle.Text = "鼠标性能与传感器调节";
            lblPerfTitle.Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblPerfTitle.ForeColor = UiTheme.Text;
            lblPerfTitle.BackColor = Color.Transparent;
            lblPerfTitle.Location = new Point(cPad, (int)(12 * dpiScale));
            lblPerfTitle.AutoSize = true;
            cardPerformance.Controls.Add(lblPerfTitle);

            lblLiveRateBadge = new Label();
            lblLiveRateBadge.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            lblLiveRateBadge.ForeColor = UiTheme.Muted;
            lblLiveRateBadge.BackColor = Color.Transparent;
            lblLiveRateBadge.TextAlign = ContentAlignment.MiddleRight;
            lblLiveRateBadge.Location = new Point(cardW - cPad - (int)(320 * dpiScale), (int)(11 * dpiScale));
            lblLiveRateBadge.Size = new Size((int)(320 * dpiScale), (int)(22 * dpiScale));
            lblLiveRateBadge.Visible = false;
            cardPerformance.Controls.Add(lblLiveRateBadge);

            // Row 1: DPI 档位
            int r1Y = (int)(48 * dpiScale);
            int lblW = MeasurePerfLabelColumnW();
            int segH = (int)(28 * dpiScale);

            lblDpiTitle = new Label();
            lblDpiTitle.Text = "DPI 档位";
            lblDpiTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblDpiTitle.ForeColor = UiTheme.Muted;
            lblDpiTitle.BackColor = Color.Transparent;
            lblDpiTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblDpiTitle.Location = new Point(cPad, r1Y);
            lblDpiTitle.Size = new Size(lblW, segH);
            cardPerformance.Controls.Add(lblDpiTitle);

            btnDpiStages = new ModernSegmentButton[8];
            for (int i = 0; i < btnDpiStages.Length; i++)
            {
                int index = i;
                var btn = new ModernSegmentButton();
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Click += (s, e) => {
                    SwitchDpiStageByIndex(index);
                };
                cardPerformance.Controls.Add(btn);
                btnDpiStages[i] = btn;
            }

            btnDpiManage = new ModernButton();
            btnDpiManage.IsGearButton = true;
            btnDpiManage.NormalColor = UiTheme.Surface2;
            btnDpiManage.HoverColor = UiTheme.Surface3;
            btnDpiManage.PressedColor = UiTheme.Border;
            btnDpiManage.BorderColor = UiTheme.Border;
            btnDpiManage.ForeColor = UiTheme.Muted;
            btnDpiManage.CornerRadius = (int)(6 * dpiScale);
            btnDpiManage.Cursor = Cursors.Hand;
            btnDpiManage.Visible = false;
            btnDpiManage.Click += (s, e) => OpenDpiManagementDialog();
            toolTipTop.SetToolTip(btnDpiManage, "自定义 DPI 档位与板载设置");
            cardPerformance.Controls.Add(btnDpiManage);

            RelayoutDpiButtons();

            // Row 2: 回报率
            int r2Y = (int)(88 * dpiScale);

            lblRateTitle = new Label();
            lblRateTitle.Text = "常规回报率";
            lblRateTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblRateTitle.ForeColor = UiTheme.Muted;
            lblRateTitle.BackColor = Color.Transparent;
            lblRateTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblRateTitle.Location = new Point(cPad, r2Y);
            lblRateTitle.Size = new Size(lblW, segH);
            cardPerformance.Controls.Add(lblRateTitle);

            btnRates = new ModernSegmentButton[8];
            for (int i = 0; i < 8; i++)
            {
                int index = i;
                var btn = new ModernSegmentButton();
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Click += (s, e) => {
                    if (pollingRateValues != null && index < pollingRateValues.Length)
                    {
                        SetPollingRateFromUI(pollingRateValues[index]);
                    }
                };
                cardPerformance.Controls.Add(btn);
                btnRates[i] = btn;
            }

            btnRateManage = new ModernButton();
            btnRateManage.IsGearButton = true;
            btnRateManage.NormalColor = UiTheme.Surface2;
            btnRateManage.HoverColor = UiTheme.Surface3;
            btnRateManage.PressedColor = UiTheme.Border;
            btnRateManage.BorderColor = UiTheme.Border;
            btnRateManage.ForeColor = UiTheme.Muted;
            btnRateManage.CornerRadius = (int)(6 * dpiScale);
            btnRateManage.Cursor = Cursors.Hand;
            btnRateManage.Visible = false;
            btnRateManage.Click += (s, e) => OpenPollingRateManagementDialog();
            toolTipTop.SetToolTip(btnRateManage, "自定义常用回报率档位与快捷设置");
            cardPerformance.Controls.Add(btnRateManage);

            RelayoutRateButtons();

            // Row 2b (按能力显隐): 竞技模式手切 (≥20000FPS 静态帧率扫描，兼容 2K/4K/8K)
            lblCompModeTitle = new Label();
            lblCompModeTitle.Text = "竞技模式";
            lblCompModeTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblCompModeTitle.ForeColor = UiTheme.Muted;
            lblCompModeTitle.BackColor = Color.Transparent;
            lblCompModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblCompModeTitle.Visible = false;
            cardPerformance.Controls.Add(lblCompModeTitle);

            btnCompModeOff = new ModernSegmentButton();
            btnCompModeOff.Text = "标准模式";
            btnCompModeOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnCompModeOff.Visible = false;
            btnCompModeOff.Click += (s, e) => { SetCompetitiveModeFromUI(false); };
            cardPerformance.Controls.Add(btnCompModeOff);

            btnCompModeOn = new ModernSegmentButton();
            btnCompModeOn.Text = "⚡ 竞技开启 (≥20K)";
            btnCompModeOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnCompModeOn.Visible = false;
            btnCompModeOn.Click += (s, e) => { SetCompetitiveModeFromUI(true); };
            cardPerformance.Controls.Add(btnCompModeOn);

            // Row 2c (按能力显隐): 静默高度 LOD 手动切换 (0.7mm / 1mm / 2mm)
            lblLodTitle = new Label();
            lblLodTitle.Text = "静默高度";
            lblLodTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblLodTitle.ForeColor = UiTheme.Muted;
            lblLodTitle.BackColor = Color.Transparent;
            lblLodTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblLodTitle.Visible = false;
            cardPerformance.Controls.Add(lblLodTitle);

            btnLodOptions = new ModernSegmentButton[4];
            for (int i = 0; i < btnLodOptions.Length; i++)
            {
                int lodIdx = i;
                var btn = new ModernSegmentButton();
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    if (lodOptionValues != null && lodIdx < lodOptionValues.Length)
                    {
                        SetLodFromUI(lodOptionValues[lodIdx]);
                    }
                };
                cardPerformance.Controls.Add(btn);
                btnLodOptions[i] = btn;
            }

            // Row 2d (按能力显隐): Hyper Mode 独立开关行（主标题 + 浅灰副标题 + 右侧圆角药丸 Toggle）
            lblHyperModeTitle = new Label();
            lblHyperModeTitle.Text = "Hyper Mode";
            lblHyperModeTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblHyperModeTitle.ForeColor = UiTheme.Text;
            lblHyperModeTitle.BackColor = Color.Transparent;
            lblHyperModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblHyperModeTitle.Visible = false;
            cardPerformance.Controls.Add(lblHyperModeTitle);

            lblHyperModeSub = new Label();
            lblHyperModeSub.Text = "传感器高性能扫描模式，降低追踪延迟";
            lblHyperModeSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblHyperModeSub.ForeColor = UiTheme.Faint;
            lblHyperModeSub.BackColor = Color.Transparent;
            lblHyperModeSub.TextAlign = ContentAlignment.MiddleLeft;
            lblHyperModeSub.Visible = false;
            cardPerformance.Controls.Add(lblHyperModeSub);

            chkHyperMode = new ModernCheckBox();
            chkHyperMode.Text = "";
            chkHyperMode.UsePillSwitch = true;
            chkHyperMode.PillOnRight = true;
            chkHyperMode.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            chkHyperMode.ForeColor = UiTheme.Text;
            chkHyperMode.Visible = false;
            chkHyperMode.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetHyperModeFromUI(chkHyperMode.Checked);
            };
            cardPerformance.Controls.Add(chkHyperMode);

            // Row 2e (按能力显隐): Speed Click 双独立开关行（主标题 + 浅灰副标题 + 右侧左键/右键独立药丸 Toggle）
            lblSpeedClickTitle = new Label();
            lblSpeedClickTitle.Text = "Speed Click";
            lblSpeedClickTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblSpeedClickTitle.ForeColor = UiTheme.Text;
            lblSpeedClickTitle.BackColor = Color.Transparent;
            lblSpeedClickTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblSpeedClickTitle.Visible = false;
            cardPerformance.Controls.Add(lblSpeedClickTitle);

            lblSpeedClickSub = new Label();
            lblSpeedClickSub.Text = "按键离点瞬时触发，降低点击延迟";
            lblSpeedClickSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblSpeedClickSub.ForeColor = UiTheme.Faint;
            lblSpeedClickSub.BackColor = Color.Transparent;
            lblSpeedClickSub.TextAlign = ContentAlignment.MiddleLeft;
            lblSpeedClickSub.Visible = false;
            cardPerformance.Controls.Add(lblSpeedClickSub);

            chkSpeedClickSlot1 = new ModernCheckBox();
            chkSpeedClickSlot1.Text = "左键 / Slot 1";
            chkSpeedClickSlot1.UsePillSwitch = true;
            chkSpeedClickSlot1.PillOnRight = true;
            chkSpeedClickSlot1.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkSpeedClickSlot1.ForeColor = UiTheme.Muted;
            chkSpeedClickSlot1.Visible = false;
            chkSpeedClickSlot1.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetSpeedClickFromUI(chkSpeedClickSlot1.Checked, chkSpeedClickSlot2 != null && chkSpeedClickSlot2.Checked);
            };
            cardPerformance.Controls.Add(chkSpeedClickSlot1);

            chkSpeedClickSlot2 = new ModernCheckBox();
            chkSpeedClickSlot2.Text = "右键 / Slot 2";
            chkSpeedClickSlot2.UsePillSwitch = true;
            chkSpeedClickSlot2.PillOnRight = true;
            chkSpeedClickSlot2.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkSpeedClickSlot2.ForeColor = UiTheme.Muted;
            chkSpeedClickSlot2.Visible = false;
            chkSpeedClickSlot2.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetSpeedClickFromUI(chkSpeedClickSlot1 != null && chkSpeedClickSlot1.Checked, chkSpeedClickSlot2.Checked);
            };
            cardPerformance.Controls.Add(chkSpeedClickSlot2);

            // Row 2f (按能力显隐): Debounce Time 按键去抖延迟 (0ms / 1ms / 2ms / 4ms / 8ms)
            lblDebounceTitle = new Label();
            lblDebounceTitle.Text = "Debounce Time";
            lblDebounceTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblDebounceTitle.ForeColor = UiTheme.Text;
            lblDebounceTitle.BackColor = Color.Transparent;
            lblDebounceTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblDebounceTitle.Visible = false;
            cardPerformance.Controls.Add(lblDebounceTitle);

            lblDebounceSub = new Label();
            lblDebounceSub.Text = "按键去抖延迟，越低触发越快，官方默认 4ms";
            lblDebounceSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblDebounceSub.ForeColor = UiTheme.Faint;
            lblDebounceSub.BackColor = Color.Transparent;
            lblDebounceSub.TextAlign = ContentAlignment.MiddleLeft;
            lblDebounceSub.Visible = false;
            cardPerformance.Controls.Add(lblDebounceSub);

            btnDebounceOptions = new ModernSegmentButton[5];
            for (int i = 0; i < btnDebounceOptions.Length; i++)
            {
                int dbIdx = i;
                var btn = new ModernSegmentButton();
                btn.Text = debounceValues[i] + "ms";
                btn.Font = new Font("Segoe UI", 8.2F, FontStyle.Bold, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    if (debounceValues != null && dbIdx < debounceValues.Length)
                    {
                        SetDebounceTimeFromUI(debounceValues[dbIdx]);
                    }
                };
                cardPerformance.Controls.Add(btn);
                btnDebounceOptions[i] = btn;
            }

            // Row 2g (按能力显隐): Motion Sync 移动同步开关
            lblMotionSyncTitle = new Label();
            lblMotionSyncTitle.Text = "Motion Sync";
            lblMotionSyncTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblMotionSyncTitle.ForeColor = UiTheme.Text;
            lblMotionSyncTitle.BackColor = Color.Transparent;
            lblMotionSyncTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblMotionSyncTitle.Visible = false;
            cardPerformance.Controls.Add(lblMotionSyncTitle);

            lblMotionSyncSub = new Label();
            lblMotionSyncSub.Text = "同步传感器采样与 USB 轮询周期，追踪更平滑";
            lblMotionSyncSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblMotionSyncSub.ForeColor = UiTheme.Faint;
            lblMotionSyncSub.BackColor = Color.Transparent;
            lblMotionSyncSub.TextAlign = ContentAlignment.MiddleLeft;
            lblMotionSyncSub.Visible = false;
            cardPerformance.Controls.Add(lblMotionSyncSub);

            chkMotionSync = new ModernCheckBox();
            chkMotionSync.Text = "";
            chkMotionSync.UsePillSwitch = true;
            chkMotionSync.PillOnRight = true;
            chkMotionSync.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            chkMotionSync.ForeColor = UiTheme.Text;
            chkMotionSync.Visible = false;
            chkMotionSync.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetMotionSyncFromUI(chkMotionSync.Checked);
            };
            cardPerformance.Controls.Add(chkMotionSync);

            // Row 2h (按能力显隐): Ripple Control 波纹修正开关
            lblRippleControlTitle = new Label();
            lblRippleControlTitle.Text = "Ripple Control";
            lblRippleControlTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblRippleControlTitle.ForeColor = UiTheme.Text;
            lblRippleControlTitle.BackColor = Color.Transparent;
            lblRippleControlTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblRippleControlTitle.Visible = false;
            cardPerformance.Controls.Add(lblRippleControlTitle);

            lblRippleControlSub = new Label();
            lblRippleControlSub.Text = "高 DPI 下抑制微抖与波纹，提升轨迹稳定性";
            lblRippleControlSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblRippleControlSub.ForeColor = UiTheme.Faint;
            lblRippleControlSub.BackColor = Color.Transparent;
            lblRippleControlSub.TextAlign = ContentAlignment.MiddleLeft;
            lblRippleControlSub.Visible = false;
            cardPerformance.Controls.Add(lblRippleControlSub);

            chkRippleControl = new ModernCheckBox();
            chkRippleControl.Text = "";
            chkRippleControl.UsePillSwitch = true;
            chkRippleControl.PillOnRight = true;
            chkRippleControl.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            chkRippleControl.ForeColor = UiTheme.Text;
            chkRippleControl.Visible = false;
            chkRippleControl.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetRippleControlFromUI(chkRippleControl.Checked);
            };
            cardPerformance.Controls.Add(chkRippleControl);

            // Row 2i (按能力显隐): Angle Snap 直线修正开关
            lblAngleSnapTitle = new Label();
            lblAngleSnapTitle.Text = "Angle Snap";
            lblAngleSnapTitle.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Bold, GraphicsUnit.Point);
            lblAngleSnapTitle.ForeColor = UiTheme.Text;
            lblAngleSnapTitle.BackColor = Color.Transparent;
            lblAngleSnapTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblAngleSnapTitle.Visible = false;
            cardPerformance.Controls.Add(lblAngleSnapTitle);

            lblAngleSnapSub = new Label();
            lblAngleSnapSub.Text = "水平与垂直移动直线修正，适合绘图与办公";
            lblAngleSnapSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblAngleSnapSub.ForeColor = UiTheme.Faint;
            lblAngleSnapSub.BackColor = Color.Transparent;
            lblAngleSnapSub.TextAlign = ContentAlignment.MiddleLeft;
            lblAngleSnapSub.Visible = false;
            cardPerformance.Controls.Add(lblAngleSnapSub);

            chkAngleSnap = new ModernCheckBox();
            chkAngleSnap.Text = "";
            chkAngleSnap.UsePillSwitch = true;
            chkAngleSnap.PillOnRight = true;
            chkAngleSnap.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            chkAngleSnap.ForeColor = UiTheme.Text;
            chkAngleSnap.Visible = false;
            chkAngleSnap.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAngleSnapFromUI(chkAngleSnap.Checked);
            };
            cardPerformance.Controls.Add(chkAngleSnap);

            // ================= TAB 1 - CARD: AUTO GAME OPTIMIZATION =================
            int pageCardY = (int)(82 * dpiScale);
            cardGameOpt = new RoundedCard();
            cardGameOpt.Location = new Point(workX, pageCardY);
            cardGameOpt.Size = new Size(cardW, (int)(260 * dpiScale));
            cardGameOpt.CornerRadius = (int)(10 * dpiScale);
            cardGameOpt.CardColor = UiTheme.Surface;
            cardGameOpt.BorderColor = UiTheme.Border;
            cardGameOpt.Visible = false;
            this.Controls.Add(cardGameOpt);

            lblGameOptTitle = new Label();
            lblGameOptTitle.Text = "全屏游戏自动优化";
            lblGameOptTitle.Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblGameOptTitle.ForeColor = UiTheme.Text;
            lblGameOptTitle.BackColor = Color.Transparent;
            lblGameOptTitle.Location = new Point(cPad, (int)(12 * dpiScale));
            lblGameOptTitle.AutoSize = true;
            cardGameOpt.Controls.Add(lblGameOptTitle);

            lblGameOptSub = new Label();
            lblGameOptSub.Text = "进入游戏自动应用以下配置，退出后恢复默认";
            lblGameOptSub.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            lblGameOptSub.ForeColor = UiTheme.Muted;
            lblGameOptSub.BackColor = Color.Transparent;
            lblGameOptSub.Location = new Point(cPad, (int)(33 * dpiScale));
            lblGameOptSub.AutoSize = true;
            cardGameOpt.Controls.Add(lblGameOptSub);

            lblGameOptEmpty = new Label();
            lblGameOptEmpty.Text = "当前选中设备不支持游戏联动\n切换至支持的鼠标即可配置全屏游戏自动切换";
            lblGameOptEmpty.Font = new Font("Microsoft YaHei UI", 9.0F, FontStyle.Regular, GraphicsUnit.Point);
            lblGameOptEmpty.ForeColor = UiTheme.Muted;
            lblGameOptEmpty.BackColor = Color.Transparent;
            lblGameOptEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblGameOptEmpty.Location = new Point(cPad, (int)(68 * dpiScale));
            lblGameOptEmpty.Size = new Size(secW, (int)(70 * dpiScale));
            lblGameOptEmpty.Visible = false;
            cardGameOpt.Controls.Add(lblGameOptEmpty);

            // Row 1 inside cardGameOpt: 总开关 + 游戏管理按钮
            int gameSwY = (int)(64 * dpiScale);
            int gap = (int)(6 * dpiScale);
            int chkOptW = (int)(178 * dpiScale);
            int btnMgrW = secW - chkOptW - gap;

            chkAutoGameOpt = new ModernCheckBox();
            chkAutoGameOpt.Text = "全屏游戏自动优化";
            chkAutoGameOpt.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameOpt.ForeColor = UiTheme.Text;
            chkAutoGameOpt.Location = new Point(cPad, gameSwY);
            chkAutoGameOpt.Size = new Size(chkOptW, (int)(28 * dpiScale));
            chkAutoGameOpt.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameOptEnabled(chkAutoGameOpt.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameOpt);

            btnManageGames = new ModernButton();
            UpdateManageGamesButtonText();
            btnManageGames.Font = new Font("Microsoft YaHei UI", 8.4F, FontStyle.Regular, GraphicsUnit.Point);
            btnManageGames.NormalColor = UiTheme.Surface2;
            btnManageGames.HoverColor = UiTheme.Surface3;
            btnManageGames.PressedColor = UiTheme.Border;
            btnManageGames.BorderColor = UiTheme.BorderStrong;
            btnManageGames.TextColor = UiTheme.Text;
            btnManageGames.CornerRadius = (int)(6 * dpiScale);
            btnManageGames.Cursor = Cursors.Hand;
            int btnMgrX = cPad + chkOptW + gap;
            btnManageGames.Location = new Point(btnMgrX, gameSwY);
            btnManageGames.Size = new Size(btnMgrW, (int)(28 * dpiScale));
            btnManageGames.Click += (s, e) => OpenGameProcessManager();
            cardGameOpt.Controls.Add(btnManageGames);

            // Row 2 inside cardGameOpt: DPI 档位选择
            chkAutoGameDpi = new ModernCheckBox();
            chkAutoGameDpi.Text = "DPI";
            chkAutoGameDpi.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameDpi.ForeColor = UiTheme.Text;
            chkAutoGameDpi.Location = new Point(cPad, (int)(106 * dpiScale));
            chkAutoGameDpi.Size = new Size(lblW, (int)(28 * dpiScale));
            chkAutoGameDpi.Visible = false;
            chkAutoGameDpi.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameDpiEnabled(chkAutoGameDpi.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameDpi);

            lblGameDpiTitle = new Label();
            lblGameDpiTitle.Visible = false;

            btnGameDpiStages = new ModernSegmentButton[6];
            for (int i = 0; i < btnGameDpiStages.Length; i++)
            {
                int stageNum = i + 1;
                var btn = new ModernSegmentButton();
                btn.Text = "第" + stageNum + "档";
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    SetGameDpiStageFromUI(stageNum);
                };
                cardGameOpt.Controls.Add(btn);
                btnGameDpiStages[i] = btn;
            }

            // Row 3 inside cardGameOpt: 回报率选择
            chkAutoGameRate = new ModernCheckBox();
            chkAutoGameRate.Text = "回报率";
            chkAutoGameRate.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameRate.ForeColor = UiTheme.Text;
            chkAutoGameRate.Location = new Point(cPad, (int)(148 * dpiScale));
            chkAutoGameRate.Size = new Size(lblW, (int)(28 * dpiScale));
            chkAutoGameRate.Visible = false;
            chkAutoGameRate.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameRateEnabled(chkAutoGameRate.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameRate);

            lblGameRateTitle = new Label();
            lblGameRateTitle.Visible = false;

            btnGameRates = new ModernSegmentButton[8];
            for (int i = 0; i < 8; i++)
            {
                int index = i;
                var btn = new ModernSegmentButton();
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    if (pollingRateValues != null && index < pollingRateValues.Length)
                    {
                        SetGamePollingRateFromUI(pollingRateValues[index]);
                    }
                };
                cardGameOpt.Controls.Add(btn);
                btnGameRates[i] = btn;
            }

            // Row 4 inside cardGameOpt (按能力显隐): 竞技模式 (≥20K FPS) 联动开关
            chkAutoGameCompMode = new ModernCheckBox();
            chkAutoGameCompMode.Text = "竞技模式";
            chkAutoGameCompMode.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameCompMode.ForeColor = UiTheme.Text;
            chkAutoGameCompMode.Visible = false;
            chkAutoGameCompMode.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameCompModeEnabled(chkAutoGameCompMode.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameCompMode);

            btnGameCompOff = new ModernSegmentButton();
            btnGameCompOff.Text = "关闭";
            btnGameCompOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameCompOff.Visible = false;
            btnGameCompOff.Click += (s, e) => { SetGameCompetitiveModeFromUI(false); };
            cardGameOpt.Controls.Add(btnGameCompOff);

            btnGameCompOn = new ModernSegmentButton();
            btnGameCompOn.Text = "开启 (≥20K)";
            btnGameCompOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameCompOn.Visible = false;
            btnGameCompOn.Click += (s, e) => { SetGameCompetitiveModeFromUI(true); };
            cardGameOpt.Controls.Add(btnGameCompOn);

            // Row 5 inside cardGameOpt (按能力显隐): Hyper Mode 联动开关
            chkAutoGameHyperMode = new ModernCheckBox();
            chkAutoGameHyperMode.Text = "Hyper Mode";
            chkAutoGameHyperMode.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameHyperMode.ForeColor = UiTheme.Text;
            chkAutoGameHyperMode.Visible = false;
            chkAutoGameHyperMode.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameHyperModeEnabled(chkAutoGameHyperMode.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameHyperMode);

            btnGameHyperOff = new ModernSegmentButton();
            btnGameHyperOff.Text = "关闭";
            btnGameHyperOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameHyperOff.Visible = false;
            btnGameHyperOff.Click += (s, e) => { SetGameHyperModeFromUI(false); };
            cardGameOpt.Controls.Add(btnGameHyperOff);

            btnGameHyperOn = new ModernSegmentButton();
            btnGameHyperOn.Text = "开启";
            btnGameHyperOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameHyperOn.Visible = false;
            btnGameHyperOn.Click += (s, e) => { SetGameHyperModeFromUI(true); };
            cardGameOpt.Controls.Add(btnGameHyperOn);

            // Row 5 inside cardGameOpt (按能力显隐): Speed Click 联动开关（左键 / 右键独立目标开关）
            chkAutoGameSpeedClick = new ModernCheckBox();
            chkAutoGameSpeedClick.Text = "Speed Click";
            chkAutoGameSpeedClick.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameSpeedClick.ForeColor = UiTheme.Text;
            chkAutoGameSpeedClick.Visible = false;
            chkAutoGameSpeedClick.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameSpeedClickEnabled(chkAutoGameSpeedClick.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameSpeedClick);

            chkGameSpeedClickSlot1 = new ModernCheckBox();
            chkGameSpeedClickSlot1.Text = "左键 / Slot 1";
            chkGameSpeedClickSlot1.UsePillSwitch = true;
            chkGameSpeedClickSlot1.PillOnRight = true;
            chkGameSpeedClickSlot1.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkGameSpeedClickSlot1.ForeColor = UiTheme.Muted;
            chkGameSpeedClickSlot1.Visible = false;
            chkGameSpeedClickSlot1.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetGameSpeedClickFromUI(chkGameSpeedClickSlot1.Checked, chkGameSpeedClickSlot2 != null && chkGameSpeedClickSlot2.Checked);
            };
            cardGameOpt.Controls.Add(chkGameSpeedClickSlot1);

            chkGameSpeedClickSlot2 = new ModernCheckBox();
            chkGameSpeedClickSlot2.Text = "右键 / Slot 2";
            chkGameSpeedClickSlot2.UsePillSwitch = true;
            chkGameSpeedClickSlot2.PillOnRight = true;
            chkGameSpeedClickSlot2.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkGameSpeedClickSlot2.ForeColor = UiTheme.Muted;
            chkGameSpeedClickSlot2.Visible = false;
            chkGameSpeedClickSlot2.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetGameSpeedClickFromUI(chkGameSpeedClickSlot1 != null && chkGameSpeedClickSlot1.Checked, chkGameSpeedClickSlot2.Checked);
            };
            cardGameOpt.Controls.Add(chkGameSpeedClickSlot2);

            // Row 6 inside cardGameOpt (按能力显隐): LOD 联动开关
            chkAutoGameLod = new ModernCheckBox();
            chkAutoGameLod.Text = "LOD";
            chkAutoGameLod.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameLod.ForeColor = UiTheme.Text;
            chkAutoGameLod.Visible = false;
            chkAutoGameLod.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameLodEnabled(chkAutoGameLod.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameLod);

            btnGameLodOptions = new ModernSegmentButton[4];
            for (int i = 0; i < btnGameLodOptions.Length; i++)
            {
                int lodIdx = i;
                var btn = new ModernSegmentButton();
                btn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    if (lodOptionValues != null && lodIdx < lodOptionValues.Length)
                    {
                        SetGameLodFromUI(lodOptionValues[lodIdx]);
                    }
                };
                cardGameOpt.Controls.Add(btn);
                btnGameLodOptions[i] = btn;
            }

            // Row 6b inside cardGameOpt (按能力显隐): Debounce Time 联动
            chkAutoGameDebounce = new ModernCheckBox();
            chkAutoGameDebounce.Text = "Debounce Time";
            chkAutoGameDebounce.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameDebounce.ForeColor = UiTheme.Text;
            chkAutoGameDebounce.Visible = false;
            chkAutoGameDebounce.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameDebounceEnabled(chkAutoGameDebounce.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameDebounce);

            btnGameDebounceOptions = new ModernSegmentButton[5];
            for (int i = 0; i < btnGameDebounceOptions.Length; i++)
            {
                int dbIdx = i;
                var btn = new ModernSegmentButton();
                btn.Text = debounceValues[i] + "ms";
                btn.Font = new Font("Segoe UI", 8.2F, FontStyle.Bold, GraphicsUnit.Point);
                btn.Visible = false;
                btn.Click += (s, e) => {
                    if (debounceValues != null && dbIdx < debounceValues.Length)
                    {
                        SetGameDebounceTimeFromUI(debounceValues[dbIdx]);
                    }
                };
                cardGameOpt.Controls.Add(btn);
                btnGameDebounceOptions[i] = btn;
            }

            // Row 6c inside cardGameOpt (按能力显隐): Motion Sync 联动
            chkAutoGameMotionSync = new ModernCheckBox();
            chkAutoGameMotionSync.Text = "Motion Sync";
            chkAutoGameMotionSync.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameMotionSync.ForeColor = UiTheme.Text;
            chkAutoGameMotionSync.Visible = false;
            chkAutoGameMotionSync.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameMotionSyncEnabled(chkAutoGameMotionSync.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameMotionSync);

            btnGameMotionSyncOff = new ModernSegmentButton();
            btnGameMotionSyncOff.Text = "关闭";
            btnGameMotionSyncOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameMotionSyncOff.Visible = false;
            btnGameMotionSyncOff.Click += (s, e) => { SetGameMotionSyncFromUI(false); };
            cardGameOpt.Controls.Add(btnGameMotionSyncOff);

            btnGameMotionSyncOn = new ModernSegmentButton();
            btnGameMotionSyncOn.Text = "开启";
            btnGameMotionSyncOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameMotionSyncOn.Visible = false;
            btnGameMotionSyncOn.Click += (s, e) => { SetGameMotionSyncFromUI(true); };
            cardGameOpt.Controls.Add(btnGameMotionSyncOn);

            // Row 6d inside cardGameOpt (按能力显隐): Ripple Control 联动
            chkAutoGameRippleControl = new ModernCheckBox();
            chkAutoGameRippleControl.Text = "Ripple Control";
            chkAutoGameRippleControl.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameRippleControl.ForeColor = UiTheme.Text;
            chkAutoGameRippleControl.Visible = false;
            chkAutoGameRippleControl.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameRippleControlEnabled(chkAutoGameRippleControl.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameRippleControl);

            btnGameRippleOff = new ModernSegmentButton();
            btnGameRippleOff.Text = "关闭";
            btnGameRippleOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameRippleOff.Visible = false;
            btnGameRippleOff.Click += (s, e) => { SetGameRippleControlFromUI(false); };
            cardGameOpt.Controls.Add(btnGameRippleOff);

            btnGameRippleOn = new ModernSegmentButton();
            btnGameRippleOn.Text = "开启";
            btnGameRippleOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameRippleOn.Visible = false;
            btnGameRippleOn.Click += (s, e) => { SetGameRippleControlFromUI(true); };
            cardGameOpt.Controls.Add(btnGameRippleOn);

            // Row 6e inside cardGameOpt (按能力显隐): Angle Snap 联动
            chkAutoGameAngleSnap = new ModernCheckBox();
            chkAutoGameAngleSnap.Text = "Angle Snap";
            chkAutoGameAngleSnap.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoGameAngleSnap.ForeColor = UiTheme.Text;
            chkAutoGameAngleSnap.Visible = false;
            chkAutoGameAngleSnap.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) SetAutoGameAngleSnapEnabled(chkAutoGameAngleSnap.Checked);
            };
            cardGameOpt.Controls.Add(chkAutoGameAngleSnap);

            btnGameAngleSnapOff = new ModernSegmentButton();
            btnGameAngleSnapOff.Text = "关闭";
            btnGameAngleSnapOff.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameAngleSnapOff.Visible = false;
            btnGameAngleSnapOff.Click += (s, e) => { SetGameAngleSnapFromUI(false); };
            cardGameOpt.Controls.Add(btnGameAngleSnapOff);

            btnGameAngleSnapOn = new ModernSegmentButton();
            btnGameAngleSnapOn.Text = "开启";
            btnGameAngleSnapOn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnGameAngleSnapOn.Visible = false;
            btnGameAngleSnapOn.Click += (s, e) => { SetGameAngleSnapFromUI(true); };
            cardGameOpt.Controls.Add(btnGameAngleSnapOn);

            // Row 6 inside cardGameOpt: 提醒方式设置
            int gameNotifY = (int)(190 * dpiScale);
            lblNotifyModeTitle = new Label();
            lblNotifyModeTitle.Text = "切换提醒";
            lblNotifyModeTitle.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            lblNotifyModeTitle.ForeColor = UiTheme.Muted;
            lblNotifyModeTitle.BackColor = Color.Transparent;
            lblNotifyModeTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblNotifyModeTitle.Location = new Point(cPad, gameNotifY);
            lblNotifyModeTitle.Size = new Size(lblW, (int)(24 * dpiScale));
            lblNotifyModeTitle.Visible = false;
            cardGameOpt.Controls.Add(lblNotifyModeTitle);

            int notifStartX = cPad + lblW;
            int notifW = (secW - lblW) / 3;

            chkNotifyOsd = new ModernCheckBox();
            chkNotifyOsd.Text = "OSD菜单";
            chkNotifyOsd.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkNotifyOsd.ForeColor = UiTheme.Text;
            chkNotifyOsd.Location = new Point(notifStartX, gameNotifY);
            chkNotifyOsd.Size = new Size(notifW, (int)(24 * dpiScale));
            chkNotifyOsd.Visible = false;
            chkNotifyOsd.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) { gameRateNotifyOsd = chkNotifyOsd.Checked; SaveConfig(); }
            };
            cardGameOpt.Controls.Add(chkNotifyOsd);

            chkNotifyToast = new ModernCheckBox();
            chkNotifyToast.Text = "系统通知";
            chkNotifyToast.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkNotifyToast.ForeColor = UiTheme.Text;
            chkNotifyToast.Location = new Point(notifStartX + notifW, gameNotifY);
            chkNotifyToast.Size = new Size(notifW, (int)(24 * dpiScale));
            chkNotifyToast.Visible = false;
            chkNotifyToast.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) { gameRateNotifyToast = chkNotifyToast.Checked; SaveConfig(); }
            };
            cardGameOpt.Controls.Add(chkNotifyToast);

            chkNotifySound = new ModernCheckBox();
            chkNotifySound.Text = "柔和提示音";
            chkNotifySound.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            chkNotifySound.ForeColor = UiTheme.Text;
            chkNotifySound.Location = new Point(notifStartX + notifW * 2, gameNotifY);
            chkNotifySound.Size = new Size(notifW, (int)(24 * dpiScale));
            chkNotifySound.Visible = false;
            chkNotifySound.CheckedChanged += (s, e) => {
                if (!isUpdatingUI) { gameRateNotifySound = chkNotifySound.Checked; SaveConfig(); }
            };
            cardGameOpt.Controls.Add(chkNotifySound);
            RelayoutPerformanceControls();

            // Rapoo Status Tile (Displayed when Rapoo device is selected - full width, DPI only)
            int tileH = (int)(74 * dpiScale);

            tileRapooDpi = new RapooStatusTile();
            tileRapooDpi.DpiScale = dpiScale;
            tileRapooDpi.Location = new Point(cPad, (int)(38 * dpiScale));
            tileRapooDpi.Size = new Size(secW, tileH);
            tileRapooDpi.Title = "当前实时 DPI";
            tileRapooDpi.Badge = "";
            tileRapooDpi.ValueText = "1600";
            tileRapooDpi.UnitText = "DPI";
            tileRapooDpi.Footnote = "按机身 DPI 键切档同步";
            tileRapooDpi.Visible = false;
            cardPerformance.Controls.Add(tileRapooDpi);

            tileHeadsetAudio = new HeadsetStatusTile();
            tileHeadsetAudio.DpiScale = dpiScale;
            tileHeadsetAudio.Location = new Point(cPad, (int)(38 * dpiScale));
            tileHeadsetAudio.Size = new Size(secW, tileH);
            tileHeadsetAudio.Title = "蓝牙音频连接";
            tileHeadsetAudio.Footnote = "蓝牙音频已连接";
            tileHeadsetAudio.Visible = false;
            cardPerformance.Controls.Add(tileHeadsetAudio);

            // Gamepad Interactive Controls
            btnGamepadVibrate = new ModernButton();
            btnGamepadVibrate.Text = "🎮 触发双震区触觉测试";
            btnGamepadVibrate.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            btnGamepadVibrate.NormalColor = Color.FromArgb(40, 48, 68);
            btnGamepadVibrate.HoverColor = Color.FromArgb(60, 72, 100);
            btnGamepadVibrate.PressedColor = Color.FromArgb(30, 36, 52);
            btnGamepadVibrate.BorderColor = Color.FromArgb(80, 100, 140);
            btnGamepadVibrate.TextColor = Color.FromArgb(235, 240, 255);
            btnGamepadVibrate.CornerRadius = (int)(6 * dpiScale);
            btnGamepadVibrate.Cursor = Cursors.Hand;
            btnGamepadVibrate.Visible = false;
            btnGamepadVibrate.Click += (s, e) => {
                XInputHelper.TriggerGamepadVibration(400);
            };
            cardPerformance.Controls.Add(btnGamepadVibrate);

            btnGamepadJoyCpl = new ModernButton();
            btnGamepadJoyCpl.Text = "🕹️ 打开游戏控制器校准 (joy.cpl)";
            btnGamepadJoyCpl.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnGamepadJoyCpl.NormalColor = Color.FromArgb(28, 32, 44);
            btnGamepadJoyCpl.HoverColor = Color.FromArgb(42, 48, 64);
            btnGamepadJoyCpl.PressedColor = Color.FromArgb(20, 24, 34);
            btnGamepadJoyCpl.BorderColor = Color.FromArgb(50, 58, 76);
            btnGamepadJoyCpl.TextColor = Color.FromArgb(190, 200, 220);
            btnGamepadJoyCpl.CornerRadius = (int)(6 * dpiScale);
            btnGamepadJoyCpl.Cursor = Cursors.Hand;
            btnGamepadJoyCpl.Visible = false;
            btnGamepadJoyCpl.Click += (s, e) => {
                try { System.Diagnostics.Process.Start("joy.cpl"); } catch { }
            };
            cardPerformance.Controls.Add(btnGamepadJoyCpl);

            // Universal Keyboard Interactive Controls
            hudThreeLocks = new ThreeLocksHudControl();
            hudThreeLocks.DpiScale = dpiScale;
            hudThreeLocks.Visible = false;
            cardPerformance.Controls.Add(hudThreeLocks);

            btnUniversalWinLock = new ModernButton();
            btnUniversalWinLock.Text = "🛡️ Win 键防误触: 未锁定";
            btnUniversalWinLock.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnUniversalWinLock.NormalColor = Color.FromArgb(28, 32, 44);
            btnUniversalWinLock.HoverColor = Color.FromArgb(42, 48, 64);
            btnUniversalWinLock.PressedColor = Color.FromArgb(20, 24, 34);
            btnUniversalWinLock.BorderColor = Color.FromArgb(50, 58, 76);
            btnUniversalWinLock.TextColor = Color.FromArgb(190, 200, 220);
            btnUniversalWinLock.CornerRadius = (int)(6 * dpiScale);
            btnUniversalWinLock.Cursor = Cursors.Hand;
            btnUniversalWinLock.Visible = false;
            btnUniversalWinLock.Click += (s, e) => {
                bool nextState = !UniversalWinLockHelper.IsLocked;
                UniversalWinLockHelper.SetLock(nextState);
                if (UniversalWinLockHelper.IsLocked)
                {
                    btnUniversalWinLock.Text = "🔒 Win 键已锁定 (防误触)";
                    btnUniversalWinLock.NormalColor = Color.FromArgb(40, 20, 24);
                    btnUniversalWinLock.BorderColor = Color.FromArgb(255, 82, 82);
                    btnUniversalWinLock.TextColor = Color.FromArgb(255, 100, 100);
                }
                else
                {
                    btnUniversalWinLock.Text = "🛡️ Win 键防误触: 未锁定";
                    btnUniversalWinLock.NormalColor = Color.FromArgb(28, 32, 44);
                    btnUniversalWinLock.BorderColor = Color.FromArgb(50, 58, 76);
                    btnUniversalWinLock.TextColor = Color.FromArgb(190, 200, 220);
                }
            };
            cardPerformance.Controls.Add(btnUniversalWinLock);

            btnKeyTestSpeed = new ModernButton();
            btnKeyTestSpeed.Text = "⚡ 全键无冲与触发测速仪 (NKRO)";
            btnKeyTestSpeed.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            btnKeyTestSpeed.NormalColor = Color.FromArgb(36, 44, 62);
            btnKeyTestSpeed.HoverColor = Color.FromArgb(50, 62, 88);
            btnKeyTestSpeed.PressedColor = Color.FromArgb(26, 32, 46);
            btnKeyTestSpeed.BorderColor = Color.FromArgb(70, 90, 130);
            btnKeyTestSpeed.TextColor = Color.FromArgb(230, 240, 255);
            btnKeyTestSpeed.CornerRadius = (int)(6 * dpiScale);
            btnKeyTestSpeed.Cursor = Cursors.Hand;
            btnKeyTestSpeed.Visible = false;
            btnKeyTestSpeed.Click += (s, e) => {
                using (var dlg = new KeyRolloverSpeedForm(dpiScale))
                {
                    dlg.ShowDialog(this);
                }
            };
            cardPerformance.Controls.Add(btnKeyTestSpeed);

            btnKeyboardSettings = new ModernButton();
            btnKeyboardSettings.Text = "⌨️ 打开 Windows 键盘属性设置";
            btnKeyboardSettings.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnKeyboardSettings.NormalColor = Color.FromArgb(28, 32, 44);
            btnKeyboardSettings.HoverColor = Color.FromArgb(42, 48, 64);
            btnKeyboardSettings.PressedColor = Color.FromArgb(20, 24, 34);
            btnKeyboardSettings.BorderColor = Color.FromArgb(50, 58, 76);
            btnKeyboardSettings.TextColor = Color.FromArgb(190, 200, 220);
            btnKeyboardSettings.CornerRadius = (int)(6 * dpiScale);
            btnKeyboardSettings.Cursor = Cursors.Hand;
            btnKeyboardSettings.Visible = false;
            btnKeyboardSettings.Click += (s, e) => {
                if (selectedDevice != null && selectedDevice.Brand == "VGN" &&
                    VgnKeyboardHelper.IsVgnNeon75(selectedDevice.DeviceId))
                {
                    using (var dlg = new VgnKeyboardForm(this.dpiScale))
                    {
                        dlg.ShowDialog(this);
                    }
                    return;
                }
                ThreadPool.QueueUserWorkItem(_ => {
                    try
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo("control.exe", "main.cpl,@1")
                        {
                            UseShellExecute = true
                        };
                        System.Diagnostics.Process.Start(psi);
                    }
                    catch
                    {
                        try
                        {
                            var psi = new System.Diagnostics.ProcessStartInfo("ms-settings:keyboard")
                            {
                                UseShellExecute = true
                            };
                            System.Diagnostics.Process.Start(psi);
                        }
                        catch { }
                    }
                });
            };
            cardPerformance.Controls.Add(btnKeyboardSettings);
            InitializeAtkLightingControl();

            // Audio Controls
            btnAudioSetDefault = new ModernButton();
            btnAudioSetDefault.Text = "🎯 设为系统默认音频输出";
            btnAudioSetDefault.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnAudioSetDefault.NormalColor = Color.FromArgb(28, 32, 44);
            btnAudioSetDefault.HoverColor = Color.FromArgb(42, 48, 64);
            btnAudioSetDefault.PressedColor = Color.FromArgb(20, 24, 34);
            btnAudioSetDefault.BorderColor = Color.FromArgb(50, 58, 76);
            btnAudioSetDefault.TextColor = Color.FromArgb(190, 200, 220);
            btnAudioSetDefault.CornerRadius = (int)(6 * dpiScale);
            btnAudioSetDefault.Cursor = Cursors.Hand;
            btnAudioSetDefault.Visible = false;
            btnAudioSetDefault.Click += (s, e) => {
                AudioDeviceHelper.SetDefaultAudioDevice(selectedDevice != null ? (selectedDevice.CustomName ?? selectedDevice.DeviceName ?? "") : "");
            };
            cardPerformance.Controls.Add(btnAudioSetDefault);

            btnVolumeMixer = new ModernButton();
            btnVolumeMixer.Text = "🎚️ 独立音量合成器 (sndvol)";
            btnVolumeMixer.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnVolumeMixer.NormalColor = Color.FromArgb(28, 32, 44);
            btnVolumeMixer.HoverColor = Color.FromArgb(42, 48, 64);
            btnVolumeMixer.PressedColor = Color.FromArgb(20, 24, 34);
            btnVolumeMixer.BorderColor = Color.FromArgb(50, 58, 76);
            btnVolumeMixer.TextColor = Color.FromArgb(190, 200, 220);
            btnVolumeMixer.CornerRadius = (int)(6 * dpiScale);
            btnVolumeMixer.Cursor = Cursors.Hand;
            btnVolumeMixer.Visible = false;
            btnVolumeMixer.Click += (s, e) => {
                AudioDeviceHelper.OpenVolumeMixer();
            };
            cardPerformance.Controls.Add(btnVolumeMixer);

            btnAudioSettings = new ModernButton();
            btnAudioSettings.Text = "🔊 打开系统声音与空间音效";
            btnAudioSettings.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnAudioSettings.NormalColor = Color.FromArgb(28, 32, 44);
            btnAudioSettings.HoverColor = Color.FromArgb(42, 48, 64);
            btnAudioSettings.PressedColor = Color.FromArgb(20, 24, 34);
            btnAudioSettings.BorderColor = Color.FromArgb(50, 58, 76);
            btnAudioSettings.TextColor = Color.FromArgb(190, 200, 220);
            btnAudioSettings.CornerRadius = (int)(6 * dpiScale);
            btnAudioSettings.Cursor = Cursors.Hand;
            btnAudioSettings.Visible = false;
            btnAudioSettings.Click += (s, e) => {
                try { System.Diagnostics.Process.Start("ms-settings:sound"); }
                catch { try { System.Diagnostics.Process.Start("mmsys.cpl"); } catch { } }
            };
            cardPerformance.Controls.Add(btnAudioSettings);

            // Generic Mouse Controls
            btnMouseRateTest = new ModernButton();
            btnMouseRateTest.Text = "⚡ 鼠标回报率实测 (RawInput)";
            btnMouseRateTest.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            btnMouseRateTest.NormalColor = Color.FromArgb(36, 44, 62);
            btnMouseRateTest.HoverColor = Color.FromArgb(50, 62, 88);
            btnMouseRateTest.PressedColor = Color.FromArgb(26, 32, 46);
            btnMouseRateTest.BorderColor = Color.FromArgb(70, 90, 130);
            btnMouseRateTest.TextColor = Color.FromArgb(230, 240, 255);
            btnMouseRateTest.CornerRadius = (int)(6 * dpiScale);
            btnMouseRateTest.Cursor = Cursors.Hand;
            btnMouseRateTest.Visible = false;
            btnMouseRateTest.Click += (s, e) => {
                using (var dlg = new MouseRateTestDialog(dpiScale))
                {
                    dlg.ShowDialog(this);
                }
            };
            cardPerformance.Controls.Add(btnMouseRateTest);

            // NuPhy Hardware Console Controls

            // Row 1: 自动休眠 + Win键锁定
            int dualBtnGap = (int)(8 * dpiScale);
            int dualBtnW = (secW - dualBtnGap) / 2;

            btnNuphyAutoSleep = new ModernButton();
            btnNuphyAutoSleep.Text = "🌙 自动休眠: 开启";
            btnNuphyAutoSleep.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold, GraphicsUnit.Point);
            btnNuphyAutoSleep.Location = new Point(cPad, r1Y);
            btnNuphyAutoSleep.Size = new Size(dualBtnW, segH);
            btnNuphyAutoSleep.CornerRadius = (int)(6 * dpiScale);
            btnNuphyAutoSleep.Cursor = Cursors.Hand;
            btnNuphyAutoSleep.Visible = false;
            btnNuphyAutoSleep.Click += (s, e) => {
                var dev = selectedDevice ?? GetPrimaryDevice();
                var act = GetDeviceToggleAction(dev, 0, "auto_sleep");
                bool newEn = act != null ? !(act.BoolValue || act.IntValue != 0) : true;
                if (act != null) { act.BoolValue = newEn; act.IntValue = newEn ? 1 : 0; }
                string actId = act != null ? act.ActionId : "auto_sleep";
                ThreadPool.QueueUserWorkItem(_ => {
                    HardwareCommandBus.ExecuteCustomAction(dev, actId, newEn ? 1 : 0);
                    try
                    {
                        this.BeginInvoke(new Action(() => {
                            ApplyNuphySettingsToUI();
                            UpdateTrayDeviceMenuItems();
                        }));
                    }
                    catch { }
                });
            };
            cardPerformance.Controls.Add(btnNuphyAutoSleep);

            btnNuphyWinLock = new ModernButton();
            btnNuphyWinLock.Text = "🔓 Win键锁定: 关闭";
            btnNuphyWinLock.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold, GraphicsUnit.Point);
            btnNuphyWinLock.Location = new Point(cPad + dualBtnW + dualBtnGap, r1Y);
            btnNuphyWinLock.Size = new Size(dualBtnW, segH);
            btnNuphyWinLock.CornerRadius = (int)(6 * dpiScale);
            btnNuphyWinLock.Cursor = Cursors.Hand;
            btnNuphyWinLock.Visible = false;
            btnNuphyWinLock.Click += (s, e) => {
                var dev = selectedDevice ?? GetPrimaryDevice();
                var act = GetDeviceToggleAction(dev, 1, "win_lock");
                bool newLock = act != null ? !(act.BoolValue || act.IntValue != 0) : true;
                if (act != null) { act.BoolValue = newLock; act.IntValue = newLock ? 1 : 0; }
                string actId = act != null ? act.ActionId : "win_lock";
                ThreadPool.QueueUserWorkItem(_ => {
                    HardwareCommandBus.ExecuteCustomAction(dev, actId, newLock ? 1 : 0);
                    try
                    {
                        this.BeginInvoke(new Action(() => {
                            ApplyNuphySettingsToUI();
                            UpdateTrayDeviceMenuItems();
                        }));
                    }
                    catch { }
                });
            };
            cardPerformance.Controls.Add(btnNuphyWinLock);

            // Row 2: 键盘背光开关 + 前置灯带开关
            btnNuphyBacklight = new ModernButton();
            btnNuphyBacklight.Text = "💡 键盘背光: 开";
            btnNuphyBacklight.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold, GraphicsUnit.Point);
            btnNuphyBacklight.Location = new Point(cPad, r2Y);
            btnNuphyBacklight.Size = new Size(dualBtnW, segH);
            btnNuphyBacklight.CornerRadius = (int)(6 * dpiScale);
            btnNuphyBacklight.Cursor = Cursors.Hand;
            btnNuphyBacklight.Visible = false;
            btnNuphyBacklight.Click += (s, e) => {
                var dev = selectedDevice ?? GetPrimaryDevice();
                var act = GetDeviceToggleAction(dev, 2, "backlight_toggle");
                bool newBack = act != null ? !(act.BoolValue || act.IntValue != 0) : true;
                if (act != null) { act.BoolValue = newBack; act.IntValue = newBack ? 1 : 0; }
                string actId = act != null ? act.ActionId : "backlight_toggle";
                ThreadPool.QueueUserWorkItem(_ => {
                    HardwareCommandBus.ExecuteCustomAction(dev, actId, newBack ? 1 : 0);
                    try
                    {
                        this.BeginInvoke(new Action(() => {
                            ApplyNuphySettingsToUI();
                            UpdateTrayDeviceMenuItems();
                        }));
                    }
                    catch { }
                });
            };
            cardPerformance.Controls.Add(btnNuphyBacklight);

            btnNuphySidelight = new ModernButton();
            btnNuphySidelight.Text = "✨ 前置灯带: 开";
            btnNuphySidelight.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold, GraphicsUnit.Point);
            btnNuphySidelight.Location = new Point(cPad + dualBtnW + dualBtnGap, r2Y);
            btnNuphySidelight.Size = new Size(dualBtnW, segH);
            btnNuphySidelight.CornerRadius = (int)(6 * dpiScale);
            btnNuphySidelight.Cursor = Cursors.Hand;
            btnNuphySidelight.Visible = false;
            btnNuphySidelight.Click += (s, e) => {
                var dev = selectedDevice ?? GetPrimaryDevice();
                var act = GetDeviceToggleAction(dev, 3, "sidelight_toggle");
                bool newSide = act != null ? !(act.BoolValue || act.IntValue != 0) : true;
                if (act != null) { act.BoolValue = newSide; act.IntValue = newSide ? 1 : 0; }
                string actId = act != null ? act.ActionId : "sidelight_toggle";
                ThreadPool.QueueUserWorkItem(_ => {
                    HardwareCommandBus.ExecuteCustomAction(dev, actId, newSide ? 1 : 0);
                    try
                    {
                        this.BeginInvoke(new Action(() => {
                            ApplyNuphySettingsToUI();
                            UpdateTrayDeviceMenuItems();
                        }));
                    }
                    catch { }
                });
            };
            cardPerformance.Controls.Add(btnNuphySidelight);

            // Row 3: 背光亮度滑块 (TactileSmoothSliderControl)
            int r3Y = (int)(112 * dpiScale);
            lblNuphyBrightTitle = new Label();
            lblNuphyBrightTitle.Text = "背光亮度";
            lblNuphyBrightTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblNuphyBrightTitle.ForeColor = Color.FromArgb(160, 168, 185);
            lblNuphyBrightTitle.BackColor = Color.Transparent;
            lblNuphyBrightTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblNuphyBrightTitle.Location = new Point(cPad, r3Y);
            lblNuphyBrightTitle.Size = new Size(lblW, segH);
            lblNuphyBrightTitle.Visible = false;
            cardPerformance.Controls.Add(lblNuphyBrightTitle);

            int sliderX = cPad + lblW;
            int valBadgeW = (int)(50 * dpiScale);
            int sliderW = secW - lblW - valBadgeW - (int)(6 * dpiScale);

            sliderNuphyBrightness = new TactileSmoothSliderControl();
            sliderNuphyBrightness.DpiScale = dpiScale;
            sliderNuphyBrightness.Location = new Point(sliderX, r3Y);
            sliderNuphyBrightness.Size = new Size(sliderW, segH);
            sliderNuphyBrightness.Visible = false;
            sliderNuphyBrightness.ValueChanged += (s, e) => {
                if (lblNuphyBrightVal != null) lblNuphyBrightVal.Text = sliderNuphyBrightness.Value + "%";
                QueueNuphyBrightnessThrottled(sliderNuphyBrightness.Value);
            };
            sliderNuphyBrightness.ValueCommitted += (s, e) => {
                int finalB = sliderNuphyBrightness.Value;
                var dev = selectedDevice ?? GetPrimaryDevice();
                var sliderAct = GetDeviceSliderAction(dev, "backlight_brightness");
                if (sliderAct != null) sliderAct.IntValue = finalB;
                QueueNuphyBrightnessThrottled(finalB);
                ApplyNuphySettingsToUI();
            };
            cardPerformance.Controls.Add(sliderNuphyBrightness);

            lblNuphyBrightVal = new Label();
            lblNuphyBrightVal.Text = "100%";
            lblNuphyBrightVal.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblNuphyBrightVal.ForeColor = Color.FromArgb(0, 229, 255);
            lblNuphyBrightVal.BackColor = Color.Transparent;
            lblNuphyBrightVal.TextAlign = ContentAlignment.MiddleRight;
            lblNuphyBrightVal.Location = new Point(sliderX + sliderW + (int)(6 * dpiScale), r3Y);
            lblNuphyBrightVal.Size = new Size(valBadgeW, segH);
            lblNuphyBrightVal.Visible = false;
            cardPerformance.Controls.Add(lblNuphyBrightVal);

            // ================= TAB 2 - CARD A: OPENMOUSE VISUAL THEME PICKER (MONO / OLED / LIGHT) =================
            int themeCardY = (int)(82 * dpiScale);
            int themeCardH = (int)(144 * dpiScale);

            cardThemeSettings = new RoundedCard();
            cardThemeSettings.Location = new Point(workX, themeCardY);
            cardThemeSettings.Size = new Size(cardW, themeCardH);
            cardThemeSettings.CornerRadius = (int)(10 * dpiScale);
            cardThemeSettings.CardColor = UiTheme.Surface;
            cardThemeSettings.BorderColor = UiTheme.Border;
            cardThemeSettings.Visible = false;
            this.Controls.Add(cardThemeSettings);

            lblThemeCardTitle = new Label();
            lblThemeCardTitle.Text = "外观主题";
            lblThemeCardTitle.Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblThemeCardTitle.ForeColor = UiTheme.Text;
            lblThemeCardTitle.BackColor = Color.Transparent;
            lblThemeCardTitle.Location = new Point(cPad, (int)(12 * dpiScale));
            lblThemeCardTitle.AutoSize = true;
            cardThemeSettings.Controls.Add(lblThemeCardTitle);

            lblThemeCardSub = new Label();
            lblThemeCardSub.Text = "Mono / OLED / Light · 单设备自定义颜色仍可自动同步";
            lblThemeCardSub.Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Regular, GraphicsUnit.Point);
            lblThemeCardSub.ForeColor = UiTheme.Faint;
            lblThemeCardSub.BackColor = Color.Transparent;
            lblThemeCardSub.TextAlign = ContentAlignment.MiddleRight;
            lblThemeCardSub.Location = new Point(cardW - cPad - (int)(320 * dpiScale), (int)(12 * dpiScale));
            lblThemeCardSub.Size = new Size((int)(320 * dpiScale), (int)(20 * dpiScale));
            cardThemeSettings.Controls.Add(lblThemeCardSub);

            openMouseThemePicker = new OpenMouseThemePicker();
            openMouseThemePicker.DpiScale = dpiScale;
            openMouseThemePicker.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular, GraphicsUnit.Point);
            openMouseThemePicker.Location = new Point(cPad, (int)(40 * dpiScale));
            openMouseThemePicker.Size = new Size(secW, (int)(92 * dpiScale));
            openMouseThemePicker.ThemeSelected += (kind) => SetUiTheme(kind);
            cardThemeSettings.Controls.Add(openMouseThemePicker);

            // Hidden legacy theme toggle controls (synced silently for backwards compatibility)
            lblThemeTitle = new Label(); lblThemeTitle.Visible = false;
            btnThemeDark = new ModernSegmentButton(); btnThemeDark.Visible = false; btnThemeDark.Selected = !UiTheme.IsLightMode;
            btnThemeLight = new ModernSegmentButton(); btnThemeLight.Visible = false; btnThemeLight.Selected = UiTheme.IsLightMode;

            // ================= TAB 2 - CARD B: TRAY, OSD & SYSTEM PREFERENCES =================
            int card3Y = themeCardY + themeCardH + (int)(12 * dpiScale);
            int card3H = (int)(324 * dpiScale);

            cardSettings = new RoundedCard();
            cardSettings.Location = new Point(workX, card3Y);
            cardSettings.Size = new Size(cardW, card3H);
            cardSettings.CornerRadius = (int)(10 * dpiScale);
            cardSettings.CardColor = UiTheme.Surface;
            cardSettings.BorderColor = UiTheme.Border;
            cardSettings.Visible = false;
            this.Controls.Add(cardSettings);

            lblSettingsTitle = new Label();
            lblSettingsTitle.UseMnemonic = false;
            lblSettingsTitle.Text = "托盘、浮窗与系统偏好";
            lblSettingsTitle.Font = new Font("Microsoft YaHei UI", 9.8F, FontStyle.Bold, GraphicsUnit.Point);
            lblSettingsTitle.ForeColor = UiTheme.Text;
            lblSettingsTitle.BackColor = Color.Transparent;
            lblSettingsTitle.Location = new Point(cPad, (int)(12 * dpiScale));
            lblSettingsTitle.AutoSize = true;
            cardSettings.Controls.Add(lblSettingsTitle);

            int lblTitleW = (int)(118 * dpiScale);
            int card3SegH = (int)(28 * dpiScale);
            int seg1Gap = (int)(6 * dpiScale);
            int seg1X = cPad + lblTitleW;
            int segRightW = secW - lblTitleW;

            // Row 1: 托盘图标样式 (Capsule / Badge)
            int row1Y = (int)(48 * dpiScale);

            lblStyleTitle = new Label();
            lblStyleTitle.Text = "托盘图标样式";
            lblStyleTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblStyleTitle.ForeColor = UiTheme.Muted;
            lblStyleTitle.BackColor = Color.Transparent;
            lblStyleTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblStyleTitle.Location = new Point(cPad, row1Y);
            lblStyleTitle.Size = new Size(lblTitleW, card3SegH);
            cardSettings.Controls.Add(lblStyleTitle);

            int seg1W = (segRightW - (seg1Gap * 2)) / 3;

            btnStyleCapsule = new ModernSegmentButton();
            btnStyleCapsule.Text = "胶囊电池";
            btnStyleCapsule.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnStyleCapsule.Location = new Point(seg1X, row1Y);
            btnStyleCapsule.Size = new Size(seg1W, card3SegH);
            btnStyleCapsule.Click += (s, e) => SetTrayStyle(0, false);
            cardSettings.Controls.Add(btnStyleCapsule);

            btnStyleNum = new ModernSegmentButton();
            btnStyleNum.Text = "数字能量";
            btnStyleNum.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnStyleNum.Location = new Point(seg1X + seg1W + seg1Gap, row1Y);
            btnStyleNum.Size = new Size(seg1W, card3SegH);
            btnStyleNum.Click += (s, e) => SetTrayStyle(1, false);
            cardSettings.Controls.Add(btnStyleNum);

            btnStylePureNum = new ModernSegmentButton();
            btnStylePureNum.Text = "纯数字";
            btnStylePureNum.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnStylePureNum.Location = new Point(seg1X + (seg1W + seg1Gap) * 2, row1Y);
            btnStylePureNum.Size = new Size(segRightW - (seg1W + seg1Gap) * 2, card3SegH);
            btnStylePureNum.Click += (s, e) => SetTrayStyle(2, false);
            cardSettings.Controls.Add(btnStylePureNum);

            // Row 2: 自动刷新频率 (30s / 1m / 5m)
            int row2Y = (int)(90 * dpiScale);

            lblIntervalTitle = new Label();
            lblIntervalTitle.Text = "自动刷新频率";
            lblIntervalTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblIntervalTitle.ForeColor = UiTheme.Muted;
            lblIntervalTitle.BackColor = Color.Transparent;
            lblIntervalTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblIntervalTitle.Location = new Point(cPad, row2Y);
            lblIntervalTitle.Size = new Size(lblTitleW, card3SegH);
            cardSettings.Controls.Add(lblIntervalTitle);

            int seg2Gap = seg1Gap;
            int seg2W = seg1W;

            btnInt30s = new ModernSegmentButton();
            btnInt30s.Text = "30 秒";
            btnInt30s.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnInt30s.Location = new Point(seg1X, row2Y);
            btnInt30s.Size = new Size(seg2W, card3SegH);
            btnInt30s.Click += (s, e) => SetInterval(30000, false);
            cardSettings.Controls.Add(btnInt30s);

            btnInt1m = new ModernSegmentButton();
            btnInt1m.Text = "1 分钟";
            btnInt1m.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnInt1m.Location = new Point(seg1X + seg2W + seg2Gap, row2Y);
            btnInt1m.Size = new Size(seg2W, card3SegH);
            btnInt1m.Click += (s, e) => SetInterval(60000, false);
            cardSettings.Controls.Add(btnInt1m);

            btnInt5m = new ModernSegmentButton();
            btnInt5m.Text = "5 分钟";
            btnInt5m.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnInt5m.Location = new Point(seg1X + (seg2W + seg2Gap) * 2, row2Y);
            btnInt5m.Size = new Size(segRightW - (seg2W + seg2Gap) * 2, card3SegH);
            btnInt5m.Click += (s, e) => SetInterval(300000, false);
            cardSettings.Controls.Add(btnInt5m);

            // Row 3: DPI 浮窗样式 (居中胶囊 / 阶梯能量 / 顶置微标)
            int row3Y = (int)(132 * dpiScale);

            lblOsdStyleTitle = new Label();
            lblOsdStyleTitle.Text = "DPI 浮窗样式";
            lblOsdStyleTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblOsdStyleTitle.ForeColor = UiTheme.Muted;
            lblOsdStyleTitle.BackColor = Color.Transparent;
            lblOsdStyleTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblOsdStyleTitle.Location = new Point(cPad, row3Y);
            lblOsdStyleTitle.Size = new Size(lblTitleW, card3SegH);
            cardSettings.Controls.Add(lblOsdStyleTitle);

            btnOsdStyleCapsule = new ModernSegmentButton();
            btnOsdStyleCapsule.Text = "居中胶囊";
            btnOsdStyleCapsule.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnOsdStyleCapsule.Location = new Point(seg1X, row3Y);
            btnOsdStyleCapsule.Size = new Size(seg2W, card3SegH);
            btnOsdStyleCapsule.Click += (s, e) => SetOsdStyle(0, true);
            cardSettings.Controls.Add(btnOsdStyleCapsule);

            btnOsdStyleGauge = new ModernSegmentButton();
            btnOsdStyleGauge.Text = "阶梯能量";
            btnOsdStyleGauge.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnOsdStyleGauge.Location = new Point(seg1X + seg2W + seg2Gap, row3Y);
            btnOsdStyleGauge.Size = new Size(seg2W, card3SegH);
            btnOsdStyleGauge.Click += (s, e) => SetOsdStyle(1, true);
            cardSettings.Controls.Add(btnOsdStyleGauge);

            btnOsdStyleCompact = new ModernSegmentButton();
            btnOsdStyleCompact.Text = "顶置微标";
            btnOsdStyleCompact.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            btnOsdStyleCompact.Location = new Point(seg1X + (seg2W + seg2Gap) * 2, row3Y);
            btnOsdStyleCompact.Size = new Size(segRightW - (seg2W + seg2Gap) * 2, card3SegH);
            btnOsdStyleCompact.Click += (s, e) => SetOsdStyle(2, true);
            cardSettings.Controls.Add(btnOsdStyleCompact);

            // Row 4: 界面缩放比例 (小 80% / 中 90% / 大 115% / 推荐)
            int row4Y = (int)(174 * dpiScale);
            lblZoomTitle = new Label();
            lblZoomTitle.Text = "界面缩放比例";
            lblZoomTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblZoomTitle.ForeColor = UiTheme.Muted;
            lblZoomTitle.BackColor = Color.Transparent;
            lblZoomTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblZoomTitle.Location = new Point(cPad, row4Y);
            lblZoomTitle.Size = new Size(lblTitleW, card3SegH);
            cardSettings.Controls.Add(lblZoomTitle);

            int seg4Gap = seg1Gap;
            int seg4W = (segRightW - (seg4Gap * 3)) / 4;

            btnZoomSmall = new ModernSegmentButton();
            btnZoomSmall.Text = "小 80%";
            btnZoomSmall.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnZoomSmall.Location = new Point(seg1X, row4Y);
            btnZoomSmall.Size = new Size(seg4W, card3SegH);
            btnZoomSmall.Click += (s, e) => SetWindowScalePreset(0.80f);
            cardSettings.Controls.Add(btnZoomSmall);

            btnZoomMedium = new ModernSegmentButton();
            btnZoomMedium.Text = "中 90%";
            btnZoomMedium.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnZoomMedium.Location = new Point(seg1X + seg4W + seg4Gap, row4Y);
            btnZoomMedium.Size = new Size(seg4W, card3SegH);
            btnZoomMedium.Click += (s, e) => SetWindowScalePreset(0.90f);
            cardSettings.Controls.Add(btnZoomMedium);

            btnZoomLarge = new ModernSegmentButton();
            btnZoomLarge.Text = "大 115%";
            btnZoomLarge.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnZoomLarge.Location = new Point(seg1X + (seg4W + seg4Gap) * 2, row4Y);
            btnZoomLarge.Size = new Size(seg4W, card3SegH);
            btnZoomLarge.Click += (s, e) => SetWindowScalePreset(1.15f);
            cardSettings.Controls.Add(btnZoomLarge);

            btnZoomReset = new ModernSegmentButton();
            btnZoomReset.Text = string.Format("{0}%", GetRecommendedScalePercent());
            btnZoomReset.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnZoomReset.Location = new Point(seg1X + (seg4W + seg4Gap) * 3, row4Y);
            btnZoomReset.Size = new Size(segRightW - (seg4W + seg4Gap) * 3, card3SegH);
            btnZoomReset.Click += (s, e) => ResetWindowScale();
            cardSettings.Controls.Add(btnZoomReset);
            toolTipTop.SetToolTip(btnZoomReset, "一键重置为当前屏幕最佳推荐缩放比例 (快捷键: Ctrl + 0)");
            UpdateZoomPresetButtonSelection();

            // Row 5: 界面语言 / Language (中文 / English)
            int row5Y = (int)(214 * dpiScale);
            lblSettingsLangTitle = new Label();
            lblSettingsLangTitle.Text = "界面语言";
            lblSettingsLangTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            lblSettingsLangTitle.ForeColor = UiTheme.Muted;
            lblSettingsLangTitle.BackColor = Color.Transparent;
            lblSettingsLangTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblSettingsLangTitle.Location = new Point(cPad, row5Y);
            lblSettingsLangTitle.Size = new Size(lblTitleW, card3SegH);
            cardSettings.Controls.Add(lblSettingsLangTitle);

            int seg5W = (segRightW - seg1Gap) / 2;
            btnLangZh = new ModernSegmentButton();
            btnLangZh.Text = "简体中文";
            btnLangZh.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnLangZh.Location = new Point(seg1X, row5Y);
            btnLangZh.Size = new Size(seg5W, card3SegH);
            btnLangZh.Selected = !Localization.IsEnglish;
            btnLangZh.Click += (s, e) => SetUiLanguage(AppLanguage.ZhCn);
            cardSettings.Controls.Add(btnLangZh);

            btnLangEn = new ModernSegmentButton();
            btnLangEn.Text = "English";
            btnLangEn.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnLangEn.Location = new Point(seg1X + seg5W + seg1Gap, row5Y);
            btnLangEn.Size = new Size(segRightW - seg5W - seg1Gap, card3SegH);
            btnLangEn.Selected = Localization.IsEnglish;
            btnLangEn.Click += (s, e) => SetUiLanguage(AppLanguage.EnUs);
            cardSettings.Controls.Add(btnLangEn);

            divSettings = new SubtleDivider();
            divSettings.Visible = false;
            cardSettings.Controls.Add(divSettings);

            cardSettings.DividerYPositions = new int[] {
                (int)(40 * dpiScale),
                (int)(83 * dpiScale),
                (int)(125 * dpiScale),
                (int)(167 * dpiScale),
                (int)(207 * dpiScale),
                (int)(250 * dpiScale)
            };

            // Row 6: OpenMouse Pill Toggle Switches in 2x2 grid
            int chkY1 = (int)(260 * dpiScale);
            int chkY2 = (int)(290 * dpiScale);
            int chkGap = (int)(16 * dpiScale);
            int chkW = (secW - chkGap) / 2;
            int chkH = (int)(24 * dpiScale);

            chkAutoStart = new ModernCheckBox();
            chkAutoStart.Text = "开机自动启动";
            chkAutoStart.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoStart.Location = new Point(cPad, chkY1);
            chkAutoStart.Size = new Size(chkW, chkH);
            chkAutoStart.CheckedChanged += (s, e) => {
                if (isUpdatingUI) return;
                SetAutoStart(chkAutoStart.Checked);
            };
            cardSettings.Controls.Add(chkAutoStart);

            chkAutoStartShowUI = new ModernCheckBox();
            chkAutoStartShowUI.Text = "开机弹出主窗口";
            chkAutoStartShowUI.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkAutoStartShowUI.Location = new Point(cPad + chkW + chkGap, chkY1);
            chkAutoStartShowUI.Size = new Size(chkW, chkH);
            chkAutoStartShowUI.CheckedChanged += (s, e) => {
                if (isUpdatingUI) return;
                SetAutoStartShowUI(chkAutoStartShowUI.Checked, true);
            };
            cardSettings.Controls.Add(chkAutoStartShowUI);

            chkLowAlert = new ModernCheckBox();
            chkLowAlert.Text = "低电量提醒 (≤20%)";
            chkLowAlert.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkLowAlert.Location = new Point(cPad, chkY2);
            chkLowAlert.Size = new Size(chkW, chkH);
            chkLowAlert.TextActsAsActionLink = true;
            chkLowAlert.TextLinkClicked += (s, e) => OpenLowBatteryAlertSettingsDialog();
            chkLowAlert.CheckedChanged += (s, e) => {
                if (isUpdatingUI) return;
                SetLowBatteryAlert(chkLowAlert.Checked);
            };
            toolTipTop.SetToolTip(chkLowAlert, "点击左侧开关启停提醒；点击文字自定义通知/主界面变色/托盘变色");
            cardSettings.Controls.Add(chkLowAlert);

            chkDpiOsd = new ModernCheckBox();
            chkDpiOsd.Text = "DPI 切换屏幕提示 (OSD)";
            chkDpiOsd.Font = new Font("Microsoft YaHei UI", 8.6F, FontStyle.Regular, GraphicsUnit.Point);
            chkDpiOsd.Location = new Point(cPad + chkW + chkGap, chkY2);
            chkDpiOsd.Size = new Size(chkW, chkH);
            chkDpiOsd.CheckedChanged += (s, e) => {
                if (isUpdatingUI) return;
                SetDpiOsdEnabled(chkDpiOsd.Checked);
            };
            cardSettings.Controls.Add(chkDpiOsd);

            lblSettingsTip = new Label();
            lblSettingsTip.Text = "";
            lblSettingsTip.Visible = false;
            cardSettings.Controls.Add(lblSettingsTip);

            // ================= HEADER RIGHT ACTIONS: REFRESH & MINIMIZE TO TRAY =================
            btnRefresh = new ModernButton();
            btnRefresh.Text = "立即刷新";
            btnRefresh.Size = new Size(refBtnW, actBtnH);
            btnRefresh.Location = new Point(workX + cardW - trayBtnW - refBtnW - actGap, actY);
            btnRefresh.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            btnRefresh.NormalColor = UiTheme.Primary;
            btnRefresh.HoverColor = UiTheme.PrimaryHover;
            btnRefresh.PressedColor = UiTheme.Primary;
            btnRefresh.ForeColor = UiTheme.OnPrimary;
            btnRefresh.CornerRadius = (int)(6 * dpiScale);
            btnRefresh.Click += (s, e) => {
                if ((DateTime.Now - lastManualRefreshTime).TotalMilliseconds < 400) return;
                lastManualRefreshTime = DateTime.Now;
                RefreshBatteryStatus(true);
                SyncAllDevicesPhysicalState();
            };
            this.Controls.Add(btnRefresh);

            btnHideToTray = new ModernButton();
            btnHideToTray.Text = "托盘";
            btnHideToTray.Size = new Size(trayBtnW, actBtnH);
            btnHideToTray.Location = new Point(workX + cardW - trayBtnW, actY);
            btnHideToTray.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnHideToTray.NormalColor = UiTheme.Surface;
            btnHideToTray.HoverColor = UiTheme.Surface2;
            btnHideToTray.PressedColor = UiTheme.Surface3;
            btnHideToTray.BorderColor = UiTheme.BorderStrong;
            btnHideToTray.ForeColor = UiTheme.Text;
            btnHideToTray.CornerRadius = (int)(6 * dpiScale);
            btnHideToTray.Click += (s, e) => {
                this.Hide();
            };
            toolTipTop.SetToolTip(btnHideToTray, "最小化到系统托盘后台常驻");
            this.Controls.Add(btnHideToTray);

            ApplyUiTheme();
            ApplyLocalization();
            SelectMainTab(0);
        }

        // 左列「标签 / 开关」栏的宽度：按真实文字实测动态计算。
        // 固定 82px 在「电竞回报率」这类较长文案下会把最后一个字压到右侧
        // 档位按钮底下——ModernCheckBox 的文字从控件内 x=25 起绘（1px 留白
        // + 16px 方框 + 8px 间距），68px 宽文本实际需要 97px 控件宽度，
        // 而右侧第一个回报率按钮正好紧贴该栏右边缘起排。故此处按最宽文案实测取值。
        private int MeasurePerfLabelColumnW()
        {
            int boxAndGap = (int)Math.Ceiling(32 * dpiScale); // Pill switch track (~26px) + gap (6px)
            int breathing = (int)Math.Ceiling(6 * dpiScale);
            int widest = 0;

            if (lblDpiTitle != null) { int w = TextRenderer.MeasureText(lblDpiTitle.Text, lblDpiTitle.Font).Width; if (w > widest) widest = w; }
            if (lblRateTitle != null) { int w = TextRenderer.MeasureText(lblRateTitle.Text, lblRateTitle.Font).Width; if (w > widest) widest = w; }
            if (lblCompModeTitle != null) { int w = TextRenderer.MeasureText(lblCompModeTitle.Text, lblCompModeTitle.Font).Width; if (w > widest) widest = w; }
            if (lblLodTitle != null) { int w = TextRenderer.MeasureText(lblLodTitle.Text, lblLodTitle.Font).Width; if (w > widest) widest = w; }
            if (lblNuphyBrightTitle != null) { int w = TextRenderer.MeasureText(lblNuphyBrightTitle.Text, lblNuphyBrightTitle.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameDpi != null) { int w = TextRenderer.MeasureText(chkAutoGameDpi.Text, chkAutoGameDpi.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameRate != null) { int w = TextRenderer.MeasureText(chkAutoGameRate.Text, chkAutoGameRate.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameCompMode != null) { int w = TextRenderer.MeasureText(chkAutoGameCompMode.Text, chkAutoGameCompMode.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameHyperMode != null) { int w = TextRenderer.MeasureText(chkAutoGameHyperMode.Text, chkAutoGameHyperMode.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameSpeedClick != null) { int w = TextRenderer.MeasureText(chkAutoGameSpeedClick.Text, chkAutoGameSpeedClick.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameLod != null) { int w = TextRenderer.MeasureText(chkAutoGameLod.Text, chkAutoGameLod.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameDebounce != null) { int w = TextRenderer.MeasureText(chkAutoGameDebounce.Text, chkAutoGameDebounce.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameMotionSync != null) { int w = TextRenderer.MeasureText(chkAutoGameMotionSync.Text, chkAutoGameMotionSync.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameRippleControl != null) { int w = TextRenderer.MeasureText(chkAutoGameRippleControl.Text, chkAutoGameRippleControl.Font).Width; if (w > widest) widest = w; }
            if (chkAutoGameAngleSnap != null) { int w = TextRenderer.MeasureText(chkAutoGameAngleSnap.Text, chkAutoGameAngleSnap.Font).Width; if (w > widest) widest = w; }

            if (widest <= 0) widest = 68;

            int needed = widest + boxAndGap + breathing;
            int minW = (int)Math.Ceiling(96 * dpiScale);
            return (needed > minW) ? needed : minW;
        }

        private void RelayoutDpiButtons()
        {
            if (cardPerformance == null || btnDpiStages == null || btnDpiManage == null) return;
            if (!IsSelectedDeviceSupportingAutoGameRate())
            {
                for (int i = 0; i < btnDpiStages.Length; i++)
                {
                    if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                }
                btnDpiManage.Visible = false;
                return;
            }

            int cPad = (int)(16 * dpiScale);
            int secW = cardPerformance.ClientSize.Width - (cPad * 2);
            int r1Y = (int)(48 * dpiScale);
            int lblW = MeasurePerfLabelColumnW();
            int segH = (int)(28 * dpiScale);

            int dpiStartX = cPad + lblW;
            int availableW = secW - lblW;
            int gap = (int)(5 * dpiScale);
            int manageBtnW = segH;

            // 严格按板载实际档位数量渲染：有多少档就显示多少，绝不用 Math.Max(1, ...) 伪造出档位。
            int count = Math.Min(btnDpiStages.Length, dpiStageList.Count);
            if (selectedDevice != null && selectedDevice.SupportsDpiWrite == false && selectedDevice.DpiStageCount == 0) count = 0;
            if (count < 0) count = 0;
            int remainingW = availableW - manageBtnW - gap;
            int stageW = (count > 0) ? ((remainingW - (count - 1) * gap) / count) : remainingW;

            dpiStageValues = dpiStageList.ToArray();

            for (int i = 0; i < btnDpiStages.Length; i++)
            {
                if (i < count)
                {
                    btnDpiStages[i].Visible = true;
                    int valX = dpiStageList[i];
                    int valY = (selectedDevice != null && selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length > i) ? selectedDevice.DpiStagesY[i] : valX;
                    bool isDiffXy = (selectedDevice != null && selectedDevice.IsXyIndependent && valX != valY);

                    if (isDiffXy)
                    {
                        btnDpiStages[i].Text = string.Format("{0}×{1}", valX, valY);
                        int tLen = btnDpiStages[i].Text.Length;
                        float fSize = (tLen <= 7) ? 7.2F : ((tLen <= 9) ? 6.4F : 5.6F);
                        btnDpiStages[i].Font = DpiScaleHelper.GetCachedScaledFont("Segoe UI", fSize, FontStyle.Bold, dpiScale, systemDpiScale);
                    }
                    else
                    {
                        btnDpiStages[i].Text = valX.ToString();
                        btnDpiStages[i].Font = DpiScaleHelper.GetCachedScaledFont("Segoe UI", 8.8F, FontStyle.Bold, dpiScale, systemDpiScale);
                    }
                    btnDpiStages[i].Location = new Point(dpiStartX + i * (stageW + gap), r1Y);
                    btnDpiStages[i].Size = new Size(stageW, segH);
                    if (selectedDevice != null && selectedDevice.IsXyIndependent && selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length > i)
                    {
                        if (!isUserSizingDrag) toolTipTop.SetToolTip(btnDpiStages[i], string.Format("第 {0} 档: X={1}, Y={2} DPI", i + 1, dpiStageList[i], selectedDevice.DpiStagesY[i]));
                    }
                    else
                    {
                        if (!isUserSizingDrag) toolTipTop.SetToolTip(btnDpiStages[i], string.Format("第 {0} 档: {1} DPI", i + 1, dpiStageList[i]));
                    }
                    btnDpiStages[i].Invalidate();
                }
                else
                {
                    btnDpiStages[i].Visible = false;
                }
            }

            btnDpiManage.Visible = (selectedDevice == null || selectedDevice.SupportsDpiWrite != false) &&
                                   !(selectedDevice != null && !selectedDevice.IsConnected && count == 0);
            btnDpiManage.Location = new Point(dpiStartX + count * (stageW + gap), r1Y);
            btnDpiManage.Size = new Size(manageBtnW, segH);

            if (!isUserSizingDrag && dpiMenu != null && selectedDevice != null && selectedDevice.Category == DeviceCategory.Mouse)
            {
                dpiMenu.DropDownItems.Clear();
                for (int i = 0; i < dpiStageList.Count; i++)
                {
                    int stageIdx = i;
                    int valX = dpiStageList[i];
                    int valY = (selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length > i) ? selectedDevice.DpiStagesY[i] : valX;
                    string itemText = (selectedDevice.IsXyIndependent && valX != valY)
                        ? string.Format("档位 {0}: {1} × {2} DPI", i + 1, valX, valY)
                        : string.Format("档位 {0}: {1} DPI", i + 1, valX);
                    var sub = new ToolStripMenuItem(itemText, null, (s, e) => SwitchDpiStageByIndex(stageIdx));
                    sub.Tag = valX;
                    if (selectedDevice.Dpi == valX || (selectedDevice.DpiStage == (i + 1))) sub.Checked = true;
                    dpiMenu.DropDownItems.Add(sub);
                }
            }
        }

        private void ApplyGameRateButtonState(ModernSegmentButton btn)
        {
            if (btn == null) return;
            bool rateLocked = (selectedDevice != null && selectedDevice.SupportsPollingRateWrite == false);
            btn.IsReadOnly = rateLocked || !autoGameRateEnabled;
            btn.Enabled = autoGameRateEnabled || rateLocked;
        }

        private void RelayoutRateButtons()
        {
            if (cardPerformance == null || btnRates == null || btnRateManage == null) return;
            if (!IsSelectedDeviceSupportingAutoGameRate())
            {
                for (int i = 0; i < btnRates.Length; i++)
                {
                    if (btnRates[i] != null) btnRates[i].Visible = false;
                }
                btnRateManage.Visible = false;
                return;
            }

            int cPad = (int)(16 * dpiScale);
            int secW = cardPerformance.ClientSize.Width - (cPad * 2);
            int r2Y = (int)(88 * dpiScale);
            int lblW = MeasurePerfLabelColumnW();
            int segH = (int)(28 * dpiScale);

            int hzStartX = cPad + lblW;
            int availableW = secW - lblW;
            int gap = (int)(5 * dpiScale);
            int manageBtnW = segH;

            int count = (pollingRateValues != null) ? Math.Min(5, Math.Min(btnRates.Length, pollingRateValues.Length)) : 0;

            int remainingW = availableW - manageBtnW - gap;
            int hzSegW = (count > 0) ? ((remainingW - (count - 1) * gap) / count) : remainingW;

            for (int i = 0; i < btnRates.Length; i++)
            {
                if (i < count && pollingRateValues != null && i < pollingRateValues.Length)
                {
                    int hzVal = pollingRateValues[i];
                    btnRates[i].Visible = true;
                    if (hzSegW < (int)(46 * dpiScale) && hzVal >= 1000)
                    {
                        btnRates[i].Text = (hzVal / 1000) + "K";
                    }
                    else
                    {
                        btnRates[i].Text = hzVal + " Hz";
                    }
                    btnRates[i].Location = new Point(hzStartX + i * (hzSegW + gap), r2Y);
                    btnRates[i].Size = new Size(hzSegW, segH);
                    bool rateWritable = !(selectedDevice != null && selectedDevice.SupportsPollingRateWrite == false);
                    btnRates[i].IsReadOnly = !rateWritable;
                    btnRates[i].Enabled = true;
                    btnRates[i].Cursor = rateWritable ? Cursors.Hand : Cursors.Default;
                    string tipText = string.Format("{0} Hz · 响应延迟 {1:F3} ms", hzVal, 1000.0 / hzVal);
                    if (!rateWritable) tipText = tipText + "\n该设备不支持修改回报率，当前档位由设备自身配置决定";
                    if (!isUserSizingDrag) toolTipTop.SetToolTip(btnRates[i], tipText);
                    btnRates[i].Invalidate();
                }
                else
                {
                    btnRates[i].Visible = false;
                }
            }

            btnRateManage.Visible = !(selectedDevice != null && !selectedDevice.IsConnected && count == 0);
            btnRateManage.Location = new Point(hzStartX + count * (hzSegW + gap), r2Y);
            btnRateManage.Size = new Size(manageBtnW, segH);
            bool manageWritable = !(selectedDevice != null && selectedDevice.SupportsPollingRateWrite == false);
            btnRateManage.Enabled = manageWritable;
            btnRateManage.Cursor = manageWritable ? Cursors.Hand : Cursors.Default;
            if (!isUserSizingDrag) toolTipTop.SetToolTip(btnRateManage, manageWritable ? "自定义回报率档位" : "该设备不支持修改回报率");
        }

        private void RelayoutPerformanceControls()
        {
            if (cardPerformance == null) return;
            int cPad = (int)(16 * dpiScale);
            int secW = cardPerformance.ClientSize.Width - (cPad * 2);
            int lblW = MeasurePerfLabelColumnW();
            int segH = (int)(28 * dpiScale);

            if (lblLiveRateBadge != null)
            {
                lblLiveRateBadge.Location = new Point(cardPerformance.ClientSize.Width - cPad - (int)(290 * dpiScale), (int)(11 * dpiScale));
                lblLiveRateBadge.Size = new Size((int)(290 * dpiScale), (int)(22 * dpiScale));
            }

            int r1Y = (int)(48 * dpiScale);
            if (lblDpiTitle != null)
            {
                lblDpiTitle.TextAlign = ContentAlignment.MiddleLeft;
                lblDpiTitle.Location = new Point(cPad, r1Y);
                lblDpiTitle.Size = new Size(lblW, segH);
            }
            RelayoutDpiButtons();

            int r2Y = (int)(88 * dpiScale);
            if (lblRateTitle != null)
            {
                lblRateTitle.TextAlign = ContentAlignment.MiddleLeft;
                lblRateTitle.Location = new Point(cPad, r2Y);
                lblRateTitle.Size = new Size(lblW, segH);
            }
            RelayoutRateButtons();

            bool supportsAutoGameRate = IsSelectedDeviceSupportingAutoGameRate();
            bool supportsCompMode = IsSelectedDeviceSupportingCompetitiveMode();
            bool supportsHyperMode = IsSelectedDeviceSupportingHyperMode();
            bool supportsSpeedClick = IsSelectedDeviceSupportingSpeedClick();
            bool supportsLod = IsSelectedDeviceSupportingLod();
            bool supportsDebounce = IsSelectedDeviceSupportingDebounceTime();
            bool supportsMotionSync = IsSelectedDeviceSupportingMotionSync();
            bool supportsRipple = IsSelectedDeviceSupportingRippleControl();
            bool supportsAngleSnap = IsSelectedDeviceSupportingAngleSnap();
            bool hasOfflineData = (selectedDevice == null || selectedDevice.IsConnected ||
                                   (dpiStageList != null && dpiStageList.Count > 0) ||
                                   (pollingRateValues != null && pollingRateValues.Length > 0));
            if (!supportsAutoGameRate || !hasOfflineData)
            {
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                supportsAutoGameRate = false;
                supportsCompMode = false;
                supportsHyperMode = false;
                supportsSpeedClick = false;
                supportsLod = false;
                supportsDebounce = false;
                supportsMotionSync = false;
                supportsRipple = false;
                supportsAngleSnap = false;
            }
            else if (selectedDevice != null && !selectedDevice.IsConnected && (dpiStageList == null || dpiStageList.Count == 0))
            {
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
            }

            int gap = (int)(6 * dpiScale);
            int availableW = secW - lblW;
            int hzStartX = cPad + lblW;
            int hwRowStep = (int)(40 * dpiScale);
            int hwTallRowStep = (int)(52 * dpiScale);

            // Hardware Card Dividers
            List<int> hwDivs = new List<int>();
            if (supportsAutoGameRate)
            {
                hwDivs.Add((int)(40 * dpiScale));
                hwDivs.Add((int)(80 * dpiScale));
            }

            // Row 3 in cardPerformance (仅支持竞技模式的设备显示): 竞技模式手动切换
            int compRowY = (int)(128 * dpiScale);
            int topExtraOffset = 0;
            if (lblCompModeTitle != null)
            {
                lblCompModeTitle.TextAlign = ContentAlignment.MiddleLeft;
                lblCompModeTitle.Location = new Point(cPad, compRowY);
                lblCompModeTitle.Size = new Size(lblW, segH);
                lblCompModeTitle.Visible = supportsCompMode;
            }
            int compSegW = (availableW - gap) / 2;
            if (btnCompModeOff != null)
            {
                btnCompModeOff.Location = new Point(hzStartX, compRowY);
                btnCompModeOff.Size = new Size(compSegW, segH);
                btnCompModeOff.Visible = supportsCompMode;
                if (supportsCompMode && !isUserSizingDrag) toolTipTop.SetToolTip(btnCompModeOff, "标准功耗模式（关闭 ≥20000FPS 静态帧率扫描）");
            }
            if (btnCompModeOn != null)
            {
                btnCompModeOn.Location = new Point(hzStartX + compSegW + gap, compRowY);
                btnCompModeOn.Size = new Size(availableW - compSegW - gap, segH);
                btnCompModeOn.Visible = supportsCompMode;
                if (supportsCompMode && !isUserSizingDrag) toolTipTop.SetToolTip(btnCompModeOn, "竞技模式：传感器以 ≥20000FPS 静态帧率扫描，延迟更低（兼容 2K/4K/8K，功耗略增）");
            }
            if (supportsCompMode)
            {
                hwDivs.Add((int)(120 * dpiScale));
                topExtraOffset += hwRowStep;
            }

            // Row 4 in cardPerformance (仅支持 LOD 的设备显示): 静默高度手动切换
            int lodRowY = (int)(128 * dpiScale) + topExtraOffset;
            if (supportsLod)
            {
                lodOptionValues = GetSupportedLodOptionsForDevice(selectedDevice);
                hwDivs.Add(lodRowY - (int)(8 * dpiScale));
            }
            if (lblLodTitle != null)
            {
                lblLodTitle.TextAlign = ContentAlignment.MiddleLeft;
                lblLodTitle.Location = new Point(cPad, lodRowY);
                lblLodTitle.Size = new Size(lblW, segH);
                lblLodTitle.Visible = supportsLod;
            }
            if (btnLodOptions != null)
            {
                int lodCount = (supportsLod && lodOptionValues != null) ? Math.Min(btnLodOptions.Length, lodOptionValues.Length) : 0;
                int lodSegW = (lodCount > 0) ? ((availableW - (lodCount - 1) * gap) / lodCount) : availableW;
                for (int i = 0; i < btnLodOptions.Length; i++)
                {
                    if (btnLodOptions[i] != null)
                    {
                        if (i < lodCount)
                        {
                            int lv = lodOptionValues[i];
                            btnLodOptions[i].Text = MouseBatteryInfo.FormatLodTenthsMm(lv);
                            btnLodOptions[i].Location = new Point(hzStartX + i * (lodSegW + gap), lodRowY);
                            btnLodOptions[i].Size = new Size(lodSegW, segH);
                            btnLodOptions[i].Visible = true;
                            if (!isUserSizingDrag) toolTipTop.SetToolTip(btnLodOptions[i], "静默高度 (LOD): " + btnLodOptions[i].Text + "（抬起鼠标超过该高度后停止响应）");
                        }
                        else
                        {
                            btnLodOptions[i].Visible = false;
                        }
                    }
                }
            }
            if (supportsLod)
            {
                topExtraOffset += hwRowStep;
            }

            // Row 5 in cardPerformance (按能力显隐): Hyper Mode 独立开关行（主标题 + 浅灰副标题 + 右侧圆角药丸开关）
            int hyperRowY = (int)(128 * dpiScale) + topExtraOffset;
            int hyperToggleW = (int)(52 * dpiScale);
            int hyperTextW = Math.Max((int)(120 * dpiScale), secW - hyperToggleW - (int)(12 * dpiScale));
            if (supportsHyperMode)
            {
                hwDivs.Add(hyperRowY - (int)(8 * dpiScale));
            }
            if (lblHyperModeTitle != null)
            {
                lblHyperModeTitle.Location = new Point(cPad, hyperRowY);
                lblHyperModeTitle.Size = new Size(hyperTextW, (int)(20 * dpiScale));
                lblHyperModeTitle.Visible = supportsHyperMode;
            }
            if (lblHyperModeSub != null)
            {
                lblHyperModeSub.Location = new Point(cPad, hyperRowY + (int)(21 * dpiScale));
                lblHyperModeSub.Size = new Size(hyperTextW, (int)(17 * dpiScale));
                lblHyperModeSub.Visible = supportsHyperMode;
            }
            if (chkHyperMode != null)
            {
                chkHyperMode.Location = new Point(cPad + secW - hyperToggleW, hyperRowY + (int)(6 * dpiScale));
                chkHyperMode.Size = new Size(hyperToggleW, (int)(26 * dpiScale));
                chkHyperMode.Visible = supportsHyperMode;
                if (supportsHyperMode && !isUserSizingDrag) toolTipTop.SetToolTip(chkHyperMode, "Hyper Mode：原厂固件传感器高性能模式");
            }
            if (supportsHyperMode)
            {
                topExtraOffset += hwTallRowStep;
            }

            // Row 6 in cardPerformance (按能力显隐): Speed Click 双独立开关行（左键 / Slot 1 与 右键 / Slot 2）
            int speedRowY = (int)(128 * dpiScale) + topExtraOffset;
            int scGap = (int)(12 * dpiScale);
            int scSwW = (int)(124 * dpiScale);
            if (chkSpeedClickSlot1 != null)
            {
                int m1 = TextRenderer.MeasureText(chkSpeedClickSlot1.Text, chkSpeedClickSlot1.Font).Width + (int)(40 * dpiScale);
                if (m1 > scSwW) scSwW = m1;
            }
            if (chkSpeedClickSlot2 != null)
            {
                int m2 = TextRenderer.MeasureText(chkSpeedClickSlot2.Text, chkSpeedClickSlot2.Font).Width + (int)(40 * dpiScale);
                if (m2 > scSwW) scSwW = m2;
            }
            int scPairW = scSwW * 2 + scGap;
            if (scPairW > (int)(secW * 0.56f))
            {
                scSwW = Math.Max((int)(96 * dpiScale), ((int)(secW * 0.56f) - scGap) / 2);
                scPairW = scSwW * 2 + scGap;
            }
            int scTextW = Math.Max((int)(120 * dpiScale), secW - scPairW - (int)(10 * dpiScale));
            if (supportsSpeedClick)
            {
                hwDivs.Add(speedRowY - (int)(8 * dpiScale));
            }
            if (lblSpeedClickTitle != null)
            {
                lblSpeedClickTitle.Location = new Point(cPad, speedRowY);
                lblSpeedClickTitle.Size = new Size(scTextW, (int)(20 * dpiScale));
                lblSpeedClickTitle.Visible = supportsSpeedClick;
            }
            if (lblSpeedClickSub != null)
            {
                lblSpeedClickSub.Location = new Point(cPad, speedRowY + (int)(21 * dpiScale));
                lblSpeedClickSub.Size = new Size(scTextW, (int)(17 * dpiScale));
                lblSpeedClickSub.Visible = supportsSpeedClick;
            }
            int scRightEdge = cPad + secW;
            if (chkSpeedClickSlot2 != null)
            {
                chkSpeedClickSlot2.Location = new Point(scRightEdge - scSwW, speedRowY + (int)(6 * dpiScale));
                chkSpeedClickSlot2.Size = new Size(scSwW, (int)(26 * dpiScale));
                chkSpeedClickSlot2.Visible = supportsSpeedClick;
                if (supportsSpeedClick && !isUserSizingDrag) toolTipTop.SetToolTip(chkSpeedClickSlot2, "右键 (Slot 2) Speed Click 开关");
            }
            if (chkSpeedClickSlot1 != null)
            {
                chkSpeedClickSlot1.Location = new Point(scRightEdge - scSwW * 2 - scGap, speedRowY + (int)(6 * dpiScale));
                chkSpeedClickSlot1.Size = new Size(scSwW, (int)(26 * dpiScale));
                chkSpeedClickSlot1.Visible = supportsSpeedClick;
                if (supportsSpeedClick && !isUserSizingDrag) toolTipTop.SetToolTip(chkSpeedClickSlot1, "左键 (Slot 1) Speed Click 开关");
            }
            if (supportsSpeedClick)
            {
                topExtraOffset += hwTallRowStep;
            }

            // Row 7 in cardPerformance (按能力显隐): Debounce Time 按键去抖延迟分段选择器
            int dbRowY = (int)(128 * dpiScale) + topExtraOffset;
            if (supportsDebounce)
            {
                debounceValues = GetSupportedDebounceTimesForDevice(selectedDevice);
                hwDivs.Add(dbRowY - (int)(8 * dpiScale));
            }
            int dbCount = (supportsDebounce && debounceValues != null) ? Math.Min(btnDebounceOptions != null ? btnDebounceOptions.Length : 0, debounceValues.Length) : 0;
            int dbBtnGap = (int)(5 * dpiScale);
            int dbBtnW = (int)(48 * dpiScale);
            int dbGroupW = (dbCount > 0) ? (dbCount * dbBtnW + (dbCount - 1) * dbBtnGap) : 0;
            int dbTextW = Math.Max((int)(140 * dpiScale), secW - dbGroupW - (int)(12 * dpiScale));
            if (lblDebounceTitle != null)
            {
                lblDebounceTitle.Location = new Point(cPad, dbRowY);
                lblDebounceTitle.Size = new Size(dbTextW, (int)(20 * dpiScale));
                lblDebounceTitle.Visible = supportsDebounce;
            }
            if (lblDebounceSub != null)
            {
                lblDebounceSub.Location = new Point(cPad, dbRowY + (int)(21 * dpiScale));
                lblDebounceSub.Size = new Size(dbTextW, (int)(17 * dpiScale));
                lblDebounceSub.Visible = supportsDebounce;
            }
            if (btnDebounceOptions != null)
            {
                int dbStartX = cPad + secW - dbGroupW;
                int dbBtnY = dbRowY + (int)(5 * dpiScale);
                for (int i = 0; i < btnDebounceOptions.Length; i++)
                {
                    if (btnDebounceOptions[i] != null)
                    {
                        if (i < dbCount)
                        {
                            btnDebounceOptions[i].Text = debounceValues[i] + "ms";
                            btnDebounceOptions[i].Location = new Point(dbStartX + i * (dbBtnW + dbBtnGap), dbBtnY);
                            btnDebounceOptions[i].Size = new Size(dbBtnW, segH);
                            btnDebounceOptions[i].Visible = true;
                            if (!isUserSizingDrag) toolTipTop.SetToolTip(btnDebounceOptions[i], "Debounce Time: " + debounceValues[i] + " ms");
                        }
                        else
                        {
                            btnDebounceOptions[i].Visible = false;
                        }
                    }
                }
            }
            if (supportsDebounce)
            {
                topExtraOffset += hwTallRowStep;
            }

            // Row 8 in cardPerformance (按能力显隐): Motion Sync 移动同步
            int msRowY = (int)(128 * dpiScale) + topExtraOffset;
            if (supportsMotionSync)
            {
                hwDivs.Add(msRowY - (int)(8 * dpiScale));
            }
            if (lblMotionSyncTitle != null)
            {
                lblMotionSyncTitle.Location = new Point(cPad, msRowY);
                lblMotionSyncTitle.Size = new Size(hyperTextW, (int)(20 * dpiScale));
                lblMotionSyncTitle.Visible = supportsMotionSync;
            }
            if (lblMotionSyncSub != null)
            {
                lblMotionSyncSub.Location = new Point(cPad, msRowY + (int)(21 * dpiScale));
                lblMotionSyncSub.Size = new Size(hyperTextW, (int)(17 * dpiScale));
                lblMotionSyncSub.Visible = supportsMotionSync;
            }
            if (chkMotionSync != null)
            {
                chkMotionSync.Location = new Point(cPad + secW - hyperToggleW, msRowY + (int)(6 * dpiScale));
                chkMotionSync.Size = new Size(hyperToggleW, (int)(26 * dpiScale));
                chkMotionSync.Visible = supportsMotionSync;
            }
            if (supportsMotionSync)
            {
                topExtraOffset += hwTallRowStep;
            }

            // Row 9 in cardPerformance (按能力显隐): Ripple Control 波纹修正
            int rpRowY = (int)(128 * dpiScale) + topExtraOffset;
            if (supportsRipple)
            {
                hwDivs.Add(rpRowY - (int)(8 * dpiScale));
            }
            if (lblRippleControlTitle != null)
            {
                lblRippleControlTitle.Location = new Point(cPad, rpRowY);
                lblRippleControlTitle.Size = new Size(hyperTextW, (int)(20 * dpiScale));
                lblRippleControlTitle.Visible = supportsRipple;
            }
            if (lblRippleControlSub != null)
            {
                lblRippleControlSub.Location = new Point(cPad, rpRowY + (int)(21 * dpiScale));
                lblRippleControlSub.Size = new Size(hyperTextW, (int)(17 * dpiScale));
                lblRippleControlSub.Visible = supportsRipple;
            }
            if (chkRippleControl != null)
            {
                chkRippleControl.Location = new Point(cPad + secW - hyperToggleW, rpRowY + (int)(6 * dpiScale));
                chkRippleControl.Size = new Size(hyperToggleW, (int)(26 * dpiScale));
                chkRippleControl.Visible = supportsRipple;
            }
            if (supportsRipple)
            {
                topExtraOffset += hwTallRowStep;
            }

            // Row 10 in cardPerformance (按能力显隐): Angle Snap 直线修正
            int asRowY = (int)(128 * dpiScale) + topExtraOffset;
            if (supportsAngleSnap)
            {
                hwDivs.Add(asRowY - (int)(8 * dpiScale));
            }
            if (lblAngleSnapTitle != null)
            {
                lblAngleSnapTitle.Location = new Point(cPad, asRowY);
                lblAngleSnapTitle.Size = new Size(hyperTextW, (int)(20 * dpiScale));
                lblAngleSnapTitle.Visible = supportsAngleSnap;
            }
            if (lblAngleSnapSub != null)
            {
                lblAngleSnapSub.Location = new Point(cPad, asRowY + (int)(21 * dpiScale));
                lblAngleSnapSub.Size = new Size(hyperTextW, (int)(17 * dpiScale));
                lblAngleSnapSub.Visible = supportsAngleSnap;
            }
            if (chkAngleSnap != null)
            {
                chkAngleSnap.Location = new Point(cPad + secW - hyperToggleW, asRowY + (int)(6 * dpiScale));
                chkAngleSnap.Size = new Size(hyperToggleW, (int)(26 * dpiScale));
                chkAngleSnap.Visible = supportsAngleSnap;
            }
            if (supportsAngleSnap)
            {
                topExtraOffset += hwTallRowStep;
            }

            cardPerformance.DividerYPositions = hwDivs.Count > 0 ? hwDivs.ToArray() : null;
            cardPerformance.Invalidate();

            // ================= TAB 1: cardGameOpt LAYOUT =================
            if (cardGameOpt == null) return;
            int gSecW = cardGameOpt.ClientSize.Width - (cPad * 2);
            int gAvailW = gSecW - lblW;
            int gStartX = cPad + lblW;
            int gRowStep = (int)(42 * dpiScale);

            if (lblGameOptTitle != null) lblGameOptTitle.Location = new Point(cPad, (int)(12 * dpiScale));
            if (lblGameOptSub != null) lblGameOptSub.Location = new Point(cPad, (int)(33 * dpiScale));

            if (lblGameOptEmpty != null)
            {
                lblGameOptEmpty.Location = new Point(cPad, (int)(66 * dpiScale));
                lblGameOptEmpty.Size = new Size(gSecW, (int)(76 * dpiScale));
                lblGameOptEmpty.Visible = !supportsAutoGameRate;
            }

            List<int> gDivs = new List<int>();
            gDivs.Add((int)(56 * dpiScale));

            int gameSwY = (int)(64 * dpiScale);
            bool isOptExpanded = IsAutoGameOptExpandedForSelectedDevice();
            bool showExpanded = supportsAutoGameRate && isOptExpanded;
            int chkOptW = showExpanded ? (int)(178 * dpiScale) : gSecW;
            int btnMgrW = gSecW - (int)(178 * dpiScale) - gap;

            if (chkAutoGameOpt != null)
            {
                chkAutoGameOpt.Location = new Point(cPad, gameSwY);
                chkAutoGameOpt.Size = new Size(chkOptW, segH);
                chkAutoGameOpt.Visible = supportsAutoGameRate;
            }
            if (btnManageGames != null)
            {
                int btnMgrX = cPad + (int)(178 * dpiScale) + gap;
                btnManageGames.Location = new Point(btnMgrX, gameSwY);
                btnManageGames.Size = new Size(btnMgrW, segH);
                btnManageGames.CornerRadius = (int)(6 * dpiScale);
                btnManageGames.Visible = showExpanded;
            }

            // Row 2 in cardGameOpt: 电竞 DPI 档位
            int r4Y = (int)(106 * dpiScale);
            if (showExpanded) gDivs.Add(r4Y - (int)(8 * dpiScale));
            if (chkAutoGameDpi != null)
            {
                chkAutoGameDpi.Location = new Point(cPad, r4Y);
                chkAutoGameDpi.Size = new Size(lblW, segH);
                chkAutoGameDpi.Visible = showExpanded;
            }
            if (btnGameDpiStages != null)
            {
                int dpiCount = Math.Min(btnGameDpiStages.Length, dpiStageList.Count);
                int stageW = (dpiCount > 0) ? ((gAvailW - (dpiCount - 1) * gap) / dpiCount) : gAvailW;
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null)
                    {
                        if (i < dpiCount)
                        {
                            btnGameDpiStages[i].Location = new Point(gStartX + i * (stageW + gap), r4Y);
                            btnGameDpiStages[i].Size = new Size(stageW, segH);
                            int valX = (dpiStageList != null && i < dpiStageList.Count) ? dpiStageList[i] : 0;
                            int valY = (selectedDevice != null && selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length > i) ? selectedDevice.DpiStagesY[i] : valX;
                            bool isDiffXy = (selectedDevice != null && selectedDevice.IsXyIndependent && valX != valY);
                            if (isDiffXy)
                            {
                                btnGameDpiStages[i].Text = string.Format("{0}×{1}", valX, valY);
                                int tLen = btnGameDpiStages[i].Text.Length;
                                float fSize = (tLen <= 7) ? 7.2F : ((tLen <= 9) ? 6.4F : 5.6F);
                                btnGameDpiStages[i].Font = DpiScaleHelper.GetCachedScaledFont("Segoe UI", fSize, FontStyle.Bold, dpiScale, systemDpiScale);
                                if (!isUserSizingDrag) toolTipTop.SetToolTip(btnGameDpiStages[i], string.Format("全屏电竞第 {0} 档: X={1}, Y={2} DPI", i + 1, valX, valY));
                            }
                            else
                            {
                                btnGameDpiStages[i].Text = valX.ToString();
                                btnGameDpiStages[i].Font = DpiScaleHelper.GetCachedScaledFont("Segoe UI", 8.8F, FontStyle.Bold, dpiScale, systemDpiScale);
                                if (!isUserSizingDrag) toolTipTop.SetToolTip(btnGameDpiStages[i], string.Format("全屏电竞第 {0} 档: {1} DPI", i + 1, valX));
                            }
                            btnGameDpiStages[i].Enabled = autoGameDpiEnabled;
                            btnGameDpiStages[i].Visible = showExpanded;
                        }
                        else
                        {
                            btnGameDpiStages[i].Visible = false;
                        }
                    }
                }
                UpdateGameDpiButtonSelection(gameDpiStage);
            }

            // Row 3 in cardGameOpt: 电竞回报率
            int r5Y = (int)(148 * dpiScale);
            if (showExpanded) gDivs.Add(r5Y - (int)(8 * dpiScale));
            if (chkAutoGameRate != null)
            {
                chkAutoGameRate.Location = new Point(cPad, r5Y);
                chkAutoGameRate.Size = new Size(lblW, segH);
                chkAutoGameRate.Visible = showExpanded;
                bool rateLocked = (selectedDevice != null && selectedDevice.SupportsPollingRateWrite == false);
                chkAutoGameRate.Enabled = !rateLocked;
                chkAutoGameRate.Cursor = rateLocked ? Cursors.Default : Cursors.Hand;
                if (!isUserSizingDrag) toolTipTop.SetToolTip(chkAutoGameRate, rateLocked
                    ? "该设备不支持修改回报率，电竞回报率已自动关闭"
                    : "进入全屏游戏时自动切换到下方回报率档位");
            }
            if (btnGameRates != null)
            {
                int rateCount = (pollingRateValues != null) ? Math.Min(5, Math.Min(btnGameRates.Length, pollingRateValues.Length)) : 0;
                int gameSegW = (rateCount > 0) ? ((gAvailW - (rateCount - 1) * gap) / rateCount) : gAvailW;
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (btnGameRates[i] != null)
                    {
                        if (i < rateCount && pollingRateValues != null && i < pollingRateValues.Length)
                        {
                            int hzVal = pollingRateValues[i];
                            btnGameRates[i].Location = new Point(gStartX + i * (gameSegW + gap), r5Y);
                            btnGameRates[i].Size = new Size(gameSegW, segH);
                            if (gameSegW < (int)(46 * dpiScale) && hzVal >= 1000)
                            {
                                btnGameRates[i].Text = (hzVal / 1000) + "K";
                            }
                            else
                            {
                                btnGameRates[i].Text = hzVal + " Hz";
                            }
                            bool rateLockedForGame = (selectedDevice != null && selectedDevice.SupportsPollingRateWrite == false);
                            string tip = string.Format("全屏电竞回报率: {0} Hz · 延迟 {1:F3} ms", hzVal, 1000.0 / hzVal);
                            if (rateLockedForGame) tip = tip + "\n该设备不支持修改回报率";
                            if (!isUserSizingDrag) toolTipTop.SetToolTip(btnGameRates[i], tip);
                            bool gameRateEditable = autoGameRateEnabled && !rateLockedForGame;
                            ApplyGameRateButtonState(btnGameRates[i]);
                            btnGameRates[i].Cursor = gameRateEditable ? Cursors.Hand : Cursors.Default;
                            btnGameRates[i].Visible = showExpanded;
                        }
                        else
                        {
                            btnGameRates[i].Visible = false;
                        }
                    }
                }
            }

            // Row 4 in cardGameOpt (仅支持 20K 竞技模式的设备显示): 竞技模式联动
            int gameExtraOffset = 0;
            int r5aY = (int)(190 * dpiScale);
            bool showGameComp = showExpanded && supportsCompMode;
            int gCompSegW = (gAvailW - gap) / 2;
            if (showGameComp) gDivs.Add(r5aY - (int)(8 * dpiScale));
            if (chkAutoGameCompMode != null)
            {
                chkAutoGameCompMode.Location = new Point(cPad, r5aY);
                chkAutoGameCompMode.Size = new Size(lblW, segH);
                chkAutoGameCompMode.Visible = showGameComp;
                if (showGameComp && !isUserSizingDrag) toolTipTop.SetToolTip(chkAutoGameCompMode, "进入全屏游戏时自动切换 20K 竞技模式，切回桌面后恢复默认");
            }
            if (btnGameCompOff != null)
            {
                btnGameCompOff.Location = new Point(gStartX, r5aY);
                btnGameCompOff.Size = new Size(gCompSegW, segH);
                btnGameCompOff.Enabled = autoGameCompModeEnabled;
                btnGameCompOff.Visible = showGameComp;
            }
            if (btnGameCompOn != null)
            {
                btnGameCompOn.Location = new Point(gStartX + gCompSegW + gap, r5aY);
                btnGameCompOn.Size = new Size(gAvailW - gCompSegW - gap, segH);
                btnGameCompOn.Enabled = autoGameCompModeEnabled;
                btnGameCompOn.Visible = showGameComp;
            }
            if (supportsCompMode) gameExtraOffset += gRowStep;

            // Row 5 in cardGameOpt (仅支持 Hyper Mode 的设备显示): Hyper Mode 联动
            int r5bY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameHyper = showExpanded && supportsHyperMode;
            int gHyperSegW = (gAvailW - gap) / 2;
            if (showGameHyper) gDivs.Add(r5bY - (int)(8 * dpiScale));
            if (chkAutoGameHyperMode != null)
            {
                chkAutoGameHyperMode.Location = new Point(cPad, r5bY);
                chkAutoGameHyperMode.Size = new Size(lblW, segH);
                chkAutoGameHyperMode.Visible = showGameHyper;
                if (showGameHyper && !isUserSizingDrag) toolTipTop.SetToolTip(chkAutoGameHyperMode, "进入全屏游戏时自动切换 Hyper Mode，切回桌面后恢复默认");
            }
            if (btnGameHyperOff != null)
            {
                btnGameHyperOff.Location = new Point(gStartX, r5bY);
                btnGameHyperOff.Size = new Size(gHyperSegW, segH);
                btnGameHyperOff.Enabled = autoGameHyperModeEnabled;
                btnGameHyperOff.Visible = showGameHyper;
            }
            if (btnGameHyperOn != null)
            {
                btnGameHyperOn.Location = new Point(gStartX + gHyperSegW + gap, r5bY);
                btnGameHyperOn.Size = new Size(gAvailW - gHyperSegW - gap, segH);
                btnGameHyperOn.Enabled = autoGameHyperModeEnabled;
                btnGameHyperOn.Visible = showGameHyper;
            }
            if (supportsHyperMode) gameExtraOffset += gRowStep;

            // Row 5 in cardGameOpt (仅支持 Speed Click 的设备显示): Speed Click 双按键独立目标开关
            int r5sY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameSpeed = showExpanded && supportsSpeedClick;
            if (showGameSpeed) gDivs.Add(r5sY - (int)(8 * dpiScale));
            if (chkAutoGameSpeedClick != null)
            {
                chkAutoGameSpeedClick.Location = new Point(cPad, r5sY);
                chkAutoGameSpeedClick.Size = new Size(lblW, segH);
                chkAutoGameSpeedClick.Visible = showGameSpeed;
                if (showGameSpeed && !isUserSizingDrag) toolTipTop.SetToolTip(chkAutoGameSpeedClick, "进入全屏游戏时自动应用左键/右键 Speed Click 状态，切回桌面后恢复默认");
            }
            int gScGap = (int)(16 * dpiScale);
            int gScSwW = Math.Min((int)(142 * dpiScale), Math.Max((int)(96 * dpiScale), (gAvailW - gScGap) / 2));
            int gScRightEdge = cPad + gSecW;
            if (chkGameSpeedClickSlot2 != null)
            {
                chkGameSpeedClickSlot2.Location = new Point(gScRightEdge - gScSwW, r5sY);
                chkGameSpeedClickSlot2.Size = new Size(gScSwW, segH);
                chkGameSpeedClickSlot2.Enabled = autoGameSpeedClickEnabled;
                chkGameSpeedClickSlot2.Visible = showGameSpeed;
            }
            if (chkGameSpeedClickSlot1 != null)
            {
                chkGameSpeedClickSlot1.Location = new Point(gScRightEdge - gScSwW * 2 - gScGap, r5sY);
                chkGameSpeedClickSlot1.Size = new Size(gScSwW, segH);
                chkGameSpeedClickSlot1.Enabled = autoGameSpeedClickEnabled;
                chkGameSpeedClickSlot1.Visible = showGameSpeed;
            }
            if (supportsSpeedClick) gameExtraOffset += gRowStep;

            // Row 6 in cardGameOpt (仅支持 LOD 的设备显示): LOD 联动
            int r5cY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameLod = showExpanded && supportsLod;
            if (showGameLod) gDivs.Add(r5cY - (int)(8 * dpiScale));
            if (chkAutoGameLod != null)
            {
                chkAutoGameLod.Location = new Point(cPad, r5cY);
                chkAutoGameLod.Size = new Size(lblW, segH);
                chkAutoGameLod.Visible = showGameLod;
                if (showGameLod && !isUserSizingDrag) toolTipTop.SetToolTip(chkAutoGameLod, "进入全屏游戏时自动切换静默高度 (LOD)，切回桌面后恢复默认");
            }
            if (btnGameLodOptions != null)
            {
                int gLodCount = (showGameLod && lodOptionValues != null) ? Math.Min(btnGameLodOptions.Length, lodOptionValues.Length) : 0;
                int gLodSegW = (gLodCount > 0) ? ((gAvailW - (gLodCount - 1) * gap) / gLodCount) : gAvailW;
                for (int i = 0; i < btnGameLodOptions.Length; i++)
                {
                    if (btnGameLodOptions[i] != null)
                    {
                        if (i < gLodCount)
                        {
                            int lv = lodOptionValues[i];
                            btnGameLodOptions[i].Text = MouseBatteryInfo.FormatLodTenthsMm(lv);
                            btnGameLodOptions[i].Location = new Point(gStartX + i * (gLodSegW + gap), r5cY);
                            btnGameLodOptions[i].Size = new Size(gLodSegW, segH);
                            btnGameLodOptions[i].Enabled = autoGameLodEnabled;
                            btnGameLodOptions[i].Visible = true;
                        }
                        else
                        {
                            btnGameLodOptions[i].Visible = false;
                        }
                    }
                }
            }
            if (supportsLod) gameExtraOffset += gRowStep;

            // Row 6b in cardGameOpt (仅支持 Debounce Time 的设备显示)
            int r5dY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameDebounce = showExpanded && supportsDebounce;
            if (showGameDebounce) gDivs.Add(r5dY - (int)(8 * dpiScale));
            if (chkAutoGameDebounce != null)
            {
                chkAutoGameDebounce.Location = new Point(cPad, r5dY);
                chkAutoGameDebounce.Size = new Size(lblW, segH);
                chkAutoGameDebounce.Visible = showGameDebounce;
            }
            if (btnGameDebounceOptions != null)
            {
                int gDbCount = (showGameDebounce && debounceValues != null) ? Math.Min(btnGameDebounceOptions.Length, debounceValues.Length) : 0;
                int gDbSegW = (gDbCount > 0) ? ((gAvailW - (gDbCount - 1) * gap) / gDbCount) : gAvailW;
                for (int i = 0; i < btnGameDebounceOptions.Length; i++)
                {
                    if (btnGameDebounceOptions[i] != null)
                    {
                        if (i < gDbCount)
                        {
                            btnGameDebounceOptions[i].Text = debounceValues[i] + "ms";
                            btnGameDebounceOptions[i].Location = new Point(gStartX + i * (gDbSegW + gap), r5dY);
                            btnGameDebounceOptions[i].Size = new Size(gDbSegW, segH);
                            btnGameDebounceOptions[i].Enabled = autoGameDebounceEnabled;
                            btnGameDebounceOptions[i].Visible = true;
                        }
                        else
                        {
                            btnGameDebounceOptions[i].Visible = false;
                        }
                    }
                }
            }
            if (supportsDebounce) gameExtraOffset += gRowStep;

            // Row 6c in cardGameOpt (仅支持 Motion Sync 的设备显示)
            int r5eY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameMs = showExpanded && supportsMotionSync;
            if (showGameMs) gDivs.Add(r5eY - (int)(8 * dpiScale));
            if (chkAutoGameMotionSync != null)
            {
                chkAutoGameMotionSync.Location = new Point(cPad, r5eY);
                chkAutoGameMotionSync.Size = new Size(lblW, segH);
                chkAutoGameMotionSync.Visible = showGameMs;
            }
            if (btnGameMotionSyncOff != null)
            {
                btnGameMotionSyncOff.Location = new Point(gStartX, r5eY);
                btnGameMotionSyncOff.Size = new Size(gCompSegW, segH);
                btnGameMotionSyncOff.Enabled = autoGameMotionSyncEnabled;
                btnGameMotionSyncOff.Visible = showGameMs;
            }
            if (btnGameMotionSyncOn != null)
            {
                btnGameMotionSyncOn.Location = new Point(gStartX + gCompSegW + gap, r5eY);
                btnGameMotionSyncOn.Size = new Size(gAvailW - gCompSegW - gap, segH);
                btnGameMotionSyncOn.Enabled = autoGameMotionSyncEnabled;
                btnGameMotionSyncOn.Visible = showGameMs;
            }
            if (supportsMotionSync) gameExtraOffset += gRowStep;

            // Row 6d in cardGameOpt (仅支持 Ripple Control 的设备显示)
            int r5fY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameRp = showExpanded && supportsRipple;
            if (showGameRp) gDivs.Add(r5fY - (int)(8 * dpiScale));
            if (chkAutoGameRippleControl != null)
            {
                chkAutoGameRippleControl.Location = new Point(cPad, r5fY);
                chkAutoGameRippleControl.Size = new Size(lblW, segH);
                chkAutoGameRippleControl.Visible = showGameRp;
            }
            if (btnGameRippleOff != null)
            {
                btnGameRippleOff.Location = new Point(gStartX, r5fY);
                btnGameRippleOff.Size = new Size(gCompSegW, segH);
                btnGameRippleOff.Enabled = autoGameRippleControlEnabled;
                btnGameRippleOff.Visible = showGameRp;
            }
            if (btnGameRippleOn != null)
            {
                btnGameRippleOn.Location = new Point(gStartX + gCompSegW + gap, r5fY);
                btnGameRippleOn.Size = new Size(gAvailW - gCompSegW - gap, segH);
                btnGameRippleOn.Enabled = autoGameRippleControlEnabled;
                btnGameRippleOn.Visible = showGameRp;
            }
            if (supportsRipple) gameExtraOffset += gRowStep;

            // Row 6e in cardGameOpt (仅支持 Angle Snap 的设备显示)
            int r5gY = (int)(190 * dpiScale) + gameExtraOffset;
            bool showGameAs = showExpanded && supportsAngleSnap;
            if (showGameAs) gDivs.Add(r5gY - (int)(8 * dpiScale));
            if (chkAutoGameAngleSnap != null)
            {
                chkAutoGameAngleSnap.Location = new Point(cPad, r5gY);
                chkAutoGameAngleSnap.Size = new Size(lblW, segH);
                chkAutoGameAngleSnap.Visible = showGameAs;
            }
            if (btnGameAngleSnapOff != null)
            {
                btnGameAngleSnapOff.Location = new Point(gStartX, r5gY);
                btnGameAngleSnapOff.Size = new Size(gCompSegW, segH);
                btnGameAngleSnapOff.Enabled = autoGameAngleSnapEnabled;
                btnGameAngleSnapOff.Visible = showGameAs;
            }
            if (btnGameAngleSnapOn != null)
            {
                btnGameAngleSnapOn.Location = new Point(gStartX + gCompSegW + gap, r5gY);
                btnGameAngleSnapOn.Size = new Size(gAvailW - gCompSegW - gap, segH);
                btnGameAngleSnapOn.Enabled = autoGameAngleSnapEnabled;
                btnGameAngleSnapOn.Visible = showGameAs;
            }
            if (supportsAngleSnap) gameExtraOffset += gRowStep;

            // Row 7 in cardGameOpt: 切换提醒方式
            int r6Y = (int)(190 * dpiScale) + gameExtraOffset;
            if (showExpanded) gDivs.Add(r6Y - (int)(8 * dpiScale));
            if (lblNotifyModeTitle != null)
            {
                lblNotifyModeTitle.TextAlign = ContentAlignment.MiddleLeft;
                lblNotifyModeTitle.Location = new Point(cPad, r6Y);
                lblNotifyModeTitle.Size = new Size(lblW, (int)(24 * dpiScale));
                lblNotifyModeTitle.Visible = showExpanded;
            }
            int notifStartX = cPad + lblW;
            int notifW = (gSecW - lblW) / 3;
            if (chkNotifyOsd != null)
            {
                chkNotifyOsd.Location = new Point(notifStartX, r6Y);
                chkNotifyOsd.Size = new Size(notifW, (int)(24 * dpiScale));
                chkNotifyOsd.Visible = showExpanded;
            }
            if (chkNotifyToast != null)
            {
                chkNotifyToast.Location = new Point(notifStartX + notifW, r6Y);
                chkNotifyToast.Size = new Size(notifW, (int)(24 * dpiScale));
                chkNotifyToast.Visible = showExpanded;
            }
            if (chkNotifySound != null)
            {
                chkNotifySound.Location = new Point(notifStartX + notifW * 2, r6Y);
                chkNotifySound.Size = new Size(notifW, (int)(24 * dpiScale));
                chkNotifySound.Visible = showExpanded;
            }

            cardGameOpt.Height = (int)(GetGameOptCardBaseHeightForCurrentDevice() * dpiScale);
            cardGameOpt.DividerYPositions = gDivs.ToArray();
            cardGameOpt.Invalidate();
            if (openMouseSidebar != null)
            {
                openMouseSidebar.ShowGameActiveDot = showExpanded;
            }
            if (hyperTabBar != null)
            {
                hyperTabBar.ShowGameActiveDot = showExpanded;
            }
        }

        private void HighlightDpiStage(int stage)
        {
            if (btnDpiStages != null)
            {
                for (int i = 0; i < btnDpiStages.Length; i++)
                {
                    if (btnDpiStages[i] != null)
                    {
                        btnDpiStages[i].Selected = (i == (stage - 1));
                    }
                }
            }
        }

        internal void SwitchDpiStageByIndex(int index)
        {
            if (index < 0 || index >= dpiStageList.Count) return;
            int targetStage = index + 1;
            int targetDpi = dpiStageList[index];

            if (isGamingActive && autoGameDpiEnabled)
            {
                // 处于游戏运行中：上方的日常 DPI 仅作为“退出游戏后的恢复预设目标”
                // 绝不篡改 gameDpiStage，绝不向正在游戏中的鼠标硬件发送 SetDpi 指令打扰游戏
                desktopDpiStage = targetStage;
                SaveConfig();
                UpdatePollingRateDisplayStates();
                return;
            }

            desktopDpiStage = targetStage;
            SaveConfig();
            var curDev = selectedDevice;
            if (curDev != null)
            {
                int[] stagesX = (curDev.DpiStages != null && curDev.DpiStages.Length > 0) ? curDev.DpiStages : dpiStageList.ToArray();
                int[] stagesY = (curDev.DpiStagesY != null && curDev.DpiStagesY.Length == stagesX.Length) ? curDev.DpiStagesY : stagesX;
                int targetDpiY = (stagesY != null && stagesY.Length > index) ? stagesY[index] : targetDpi;
                string devId = curDev.DeviceId;
                string devBrand = curDev.Brand != null ? curDev.Brand : "Mouse";

                int prevDpi = curDev.Dpi;
                int prevDpiY = curDev.DpiY;
                int prevStage = curDev.DpiStage;

                // 1. 【零延迟乐观 UI 响应】点击瞬间立即更新内存状态、高亮选中档位与状态栏，绝不等待硬件通信
                curDev.Dpi = targetDpi;
                curDev.DpiY = targetDpiY;
                curDev.DpiStage = targetStage;
                HighlightDpiStage(targetStage);
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();

                // 2. 避让后台 DpiMonitor 极速轮询 1200ms，避开硬件锁冲突，防止读取瞬态旧报文导致 UI 闪烁回跳
                SuppressDpiMonitoring(1200);
                SyncMonitoredDpiState(targetDpi, targetStage, devId);

                // 3. 触发 OSD 提示（若启用）
                if (dpiOsdEnabled && osdForm != null && (DateTime.Now - lastGameOptOsdTime).TotalMilliseconds >= 2500)
                {
                    osdForm.ShowDpi(targetDpi, targetDpiY, targetStage, dpiStageList.Count, devBrand);
                }

                // 4. 【单任务防抖调度】向后台分发（经由 HardwareCommandBus.SetDpi），若失败则自动回滚原状态，防止多线程排队
                QueueDpiHardwareDispatch(curDev, targetDpi, targetDpiY, targetStage, devBrand, devId, prevDpi, prevDpiY, prevStage);
            }
            else
            {
                SetDpiFromUI(targetDpi);
            }
        }

        private void UpdateMainFormClientSize(int baseW, int targetClientH)
        {
            Screen screen = Screen.FromRectangle(this.Bounds);
            Rectangle workArea = (screen != null) ? screen.WorkingArea : Screen.PrimaryScreen.WorkingArea;

            // 彻底禁用原生滚动条，保持精致卡片视觉设计
            this.AutoScroll = false;
            this.AutoScrollMinSize = Size.Empty;
            if (this.isUserSizingDrag)
            {
                return;
            }
            this.ClientSize = new Size(baseW, targetClientH);

            int newTop = this.Top;
            if (newTop + this.Height > workArea.Bottom)
            {
                newTop = Math.Max(workArea.Top + (int)(8 * dpiScale), workArea.Bottom - this.Height);
            }
            if (newTop < workArea.Top)
            {
                newTop = workArea.Top + (int)(8 * dpiScale);
            }
            this.Top = newTop;
        }

        private void AdjustPerformanceCardHeight(int newCard2H)
        {
            if (cardPerformance == null || btnRefresh == null || btnHideToTray == null) return;
            if (cardPerformance.Height != newCard2H)
            {
                cardPerformance.Height = newCard2H;
            }
            LayoutActiveTabAndFooter();
        }

        internal void SelectMainTab(int tabIndex)
        {
            if (tabIndex < 0 || tabIndex > 2) tabIndex = 0;
            activeMainTab = tabIndex;
            if (openMouseSidebar != null) openMouseSidebar.ActiveNavIndex = tabIndex;
            if (hyperTabBar != null) hyperTabBar.SetSelectedIndexSilent(tabIndex);

            bool isDevPage = (tabIndex == 0);
            bool isGamesPage = (tabIndex == 1);
            bool isSettingsPage = (tabIndex == 2);

            if (lblBreadcrumb != null) lblBreadcrumb.Visible = isDevPage;
            if (lblDeviceName != null) lblDeviceName.Visible = isDevPage;
            if (pillStatus != null) pillStatus.Visible = isDevPage;
            if (badgePrimary != null) badgePrimary.Visible = isDevPage && selectedDevice != null && selectedDevice.IsPrimary;
            if (btnPersonalize != null) btnPersonalize.Visible = isDevPage;
            if (openMouseTabWell != null) openMouseTabWell.Visible = isDevPage;

            if (lblPageTitle != null)
            {
                lblPageTitle.Visible = !isDevPage;
                if (isGamesPage) lblPageTitle.Text = Localization.Get("hdr.games_title");
                else if (isSettingsPage) lblPageTitle.Text = Localization.Get("hdr.settings_title");
            }
            if (lblPageSub != null)
            {
                lblPageSub.Visible = !isDevPage;
                if (isGamesPage) lblPageSub.Text = Localization.Get("hdr.games_sub");
                else if (isSettingsPage) lblPageSub.Text = Localization.Get("hdr.settings_sub");
            }

            if (pnlWorkScroll != null) pnlWorkScroll.ResetScroll();
            if (cardGameOpt != null) cardGameOpt.Visible = isGamesPage;
            if (cardThemeSettings != null) cardThemeSettings.Visible = isSettingsPage;
            if (cardSettings != null) cardSettings.Visible = isSettingsPage;

            if (isDevPage)
            {
                ApplyDeviceSubTabVisibility();
                UpdateOpenMouseHeroData();
            }
            else
            {
                if (openMouseSetupHero != null) openMouseSetupHero.Visible = false;
                if (cardBattery != null) cardBattery.Visible = false;
                if (cardPerformance != null) cardPerformance.Visible = false;
            }

            if (isGamesPage)
            {
                RelayoutPerformanceControls();
                SetGameRateControlsVisibility(IsAutoGameOptExpandedForSelectedDevice());
                UpdatePollingRateDisplayStates();
            }
            else if (isSettingsPage)
            {
                UpdateZoomPresetButtonSelection();
                if (openMouseThemePicker != null) openMouseThemePicker.Invalidate();
            }

            LayoutActiveTabAndFooter();
            this.Invalidate(true);
        }

        internal void SelectDeviceSubTab(int subIdx)
        {
            if (subIdx < 0 || subIdx > 1) subIdx = 0;
            deviceSubTab = subIdx;
            if (openMouseTabWell != null) openMouseTabWell.SetSelectedIndexSilent(subIdx);
            if (activeMainTab != 0)
            {
                SelectMainTab(0);
                return;
            }
            ApplyDeviceSubTabVisibility();
            if (deviceSubTab == 0)
            {
                UpdateOpenMouseHeroData();
            }
            else
            {
                RelayoutPerformanceControls();
                RelayoutActiveDevicePerformanceControls();
                UpdatePollingRateDisplayStates();
            }
            LayoutActiveTabAndFooter();
            this.Invalidate(true);
        }

        private void ApplyDeviceSubTabVisibility()
        {
            if (activeMainTab != 0) return;
            bool isMouse = (selectedDevice == null || selectedDevice.Category == DeviceCategory.Mouse);
            if (deviceSubTab == 0)
            {
                if (openMouseSetupHero != null) openMouseSetupHero.Visible = isMouse;
                if (cardBattery != null) cardBattery.Visible = true;
                if (cardPerformance != null) cardPerformance.Visible = !isMouse;
            }
            else
            {
                if (openMouseSetupHero != null) openMouseSetupHero.Visible = false;
                if (cardBattery != null) cardBattery.Visible = false;
                if (cardPerformance != null) cardPerformance.Visible = true;
            }
        }

        public void ToggleSidebarCollapsed()
        {
            sidebarCollapsed = !sidebarCollapsed;
            if (openMouseSidebar != null) openMouseSidebar.Collapsed = sidebarCollapsed;
            ApplyDpiScaleToControls();
        }

        private void LayoutActiveTabAndFooter()
        {
            if (btnRefresh == null || btnHideToTray == null) return;

            this.SuspendLayout();
            try
            {
                int baseW = (int)(880 * dpiScale);
                int baseH = (int)(580 * dpiScale);
                int sideW = (int)((sidebarCollapsed ? 60 : 214) * dpiScale);
                int padX = (int)(24 * dpiScale);
                int workX = sideW + padX;
                int cardW = baseW - sideW - (padX * 2);

                if (openMouseSidebar != null)
                {
                    openMouseSidebar.Location = new Point(0, 0);
                    openMouseSidebar.Size = new Size(sideW, baseH);
                }

                // Header right actions stay docked cleanly at top-right of workspace
                int actBtnH = (int)(30 * dpiScale);
                int actGap = (int)(8 * dpiScale);
                int trayBtnW = (int)(58 * dpiScale);
                int refBtnW = (int)(86 * dpiScale);
                int persBtnW = (int)(76 * dpiScale);
                int actY = (int)((activeMainTab == 0 ? 30 : 24) * dpiScale);

                btnHideToTray.Size = new Size(trayBtnW, actBtnH);
                btnHideToTray.Location = new Point(workX + cardW - trayBtnW, actY);
                btnRefresh.Size = new Size(refBtnW, actBtnH);
                btnRefresh.Location = new Point(btnHideToTray.Left - refBtnW - actGap, actY);
                if (btnPersonalize != null)
                {
                    btnPersonalize.Size = new Size(persBtnW, actBtnH);
                    btnPersonalize.Location = new Point(btnRefresh.Left - persBtnW - actGap, actY);
                }

                if (activeMainTab == 0)
                {
                    int contentY = (int)(146 * dpiScale);
                    bool isMouse = (selectedDevice == null || selectedDevice.Category == DeviceCategory.Mouse);
                    if (deviceSubTab == 0)
                    {
                        if (pnlWorkScroll != null) pnlWorkScroll.Visible = false;
                        if (cardPerformance != null && cardPerformance.Parent != this) cardPerformance.Parent = this;
                        if (isMouse)
                        {
                            if (openMouseSetupHero != null)
                            {
                                openMouseSetupHero.Location = new Point(workX, contentY);
                                openMouseSetupHero.Size = new Size(cardW, (int)(188 * dpiScale));
                            }
                            if (cardBattery != null)
                            {
                                cardBattery.Location = new Point(workX, contentY + (int)(202 * dpiScale));
                                cardBattery.Size = new Size(cardW, (int)(146 * dpiScale));
                            }
                        }
                        else
                        {
                            if (cardBattery != null)
                            {
                                cardBattery.Location = new Point(workX, contentY);
                                cardBattery.Size = new Size(cardW, (int)(136 * dpiScale));
                            }
                            if (cardPerformance != null)
                            {
                                cardPerformance.Location = new Point(workX, contentY + (int)(148 * dpiScale));
                                cardPerformance.Width = cardW;
                            }
                        }
                    }
                    else
                    {
                        int perfH = (int)(GetHardwarePerfCardBaseHeightForCurrentDevice() * dpiScale);
                        if (pnlWorkScroll != null && cardPerformance != null)
                        {
                            int viewH = Math.Max((int)(180 * dpiScale), baseH - contentY - (int)(16 * dpiScale));
                            pnlWorkScroll.DpiScale = dpiScale;
                            pnlWorkScroll.Location = new Point(workX, contentY);
                            pnlWorkScroll.Size = new Size(cardW, viewH);
                            pnlWorkScroll.Visible = true;
                            if (cardGameOpt != null && cardGameOpt.Parent == pnlWorkScroll) cardGameOpt.Visible = false;
                            cardPerformance.Height = perfH;
                            pnlWorkScroll.SetHostedContent(cardPerformance, perfH);
                            int targetW = cardW - pnlWorkScroll.ScrollbarReserveWidth;
                            if (cardPerformance.Width != targetW)
                            {
                                cardPerformance.Width = targetW;
                                RelayoutPerformanceControls();
                                RelayoutActiveDevicePerformanceControls();
                            }
                            cardPerformance.Visible = true;
                        }
                        else if (cardPerformance != null)
                        {
                            cardPerformance.Location = new Point(workX, contentY);
                            cardPerformance.Width = cardW;
                        }
                    }
                }
                else if (activeMainTab == 1 && cardGameOpt != null)
                {
                    int pageY = (int)(82 * dpiScale);
                    int gameH = (int)(GetGameOptCardBaseHeightForCurrentDevice() * dpiScale);
                    if (pnlWorkScroll != null)
                    {
                        int viewH = Math.Max((int)(200 * dpiScale), baseH - pageY - (int)(16 * dpiScale));
                        pnlWorkScroll.DpiScale = dpiScale;
                        pnlWorkScroll.Location = new Point(workX, pageY);
                        pnlWorkScroll.Size = new Size(cardW, viewH);
                        pnlWorkScroll.Visible = true;
                        if (cardPerformance != null && cardPerformance.Parent == pnlWorkScroll) cardPerformance.Visible = false;
                        cardGameOpt.Height = gameH;
                        pnlWorkScroll.SetHostedContent(cardGameOpt, gameH);
                        int targetW = cardW - pnlWorkScroll.ScrollbarReserveWidth;
                        if (cardGameOpt.Width != targetW)
                        {
                            cardGameOpt.Width = targetW;
                            RelayoutPerformanceControls();
                        }
                        cardGameOpt.Visible = true;
                    }
                    else
                    {
                        cardGameOpt.Location = new Point(workX, pageY);
                        cardGameOpt.Width = cardW;
                        cardGameOpt.Height = gameH;
                    }
                }
                else
                {
                    if (pnlWorkScroll != null) pnlWorkScroll.Visible = false;
                }

                UpdateMainFormClientSize(baseW, baseH);
            }
            finally
            {
                this.ResumeLayout(false);
            }
        }

        public void ToggleUiThemeMode()
        {
            SetUiTheme(UiTheme.GetNextTheme(UiTheme.CurrentTheme));
        }

        public void SetUiTheme(UiThemeKind kind)
        {
            UiTheme.SetTheme(kind, !IsConfigSaveDisabledForTesting());
            ApplyUiTheme();
        }

        public void SetUiThemeLightMode(bool light)
        {
            SetUiTheme(light ? UiThemeKind.Light : UiThemeKind.Mono);
        }

        internal void UpdateOpenMouseHeroData()
        {
            if (openMouseSetupHero == null) return;
            var dev = selectedDevice;
            if (dev == null)
            {
                openMouseSetupHero.SetData(Localization.T("未检测到设备", "No device"),
                    Localization.T("DPI 灵敏度", "DPI"), "--", "DPI", "",
                    Localization.T("回报率", "Polling Rate"), "--", "Hz", "",
                    Localization.T("电池电量", "Battery"), "--", "%", Localization.T("未连接", "Offline"),
                    Localization.T("传感器", "Sensor"), "--", "", "",
                    new string[0], -1, false);
                return;
            }

            bool isMouse = (dev.Category == DeviceCategory.Mouse);
            int activeStageIdx = -1;
            int liveDpi = dev.Dpi;
            string[] stageChips = new string[0];

            if (isMouse && dpiStageList != null && dpiStageList.Count > 0)
            {
                int stageCount = Math.Min(6, dpiStageList.Count);
                stageChips = new string[stageCount];
                for (int i = 0; i < stageCount; i++)
                {
                    int vx = dpiStageList[i];
                    int vy = (dev.DpiStagesY != null && dev.DpiStagesY.Length > i) ? dev.DpiStagesY[i] : vx;
                    stageChips[i] = (dev.IsXyIndependent && vx != vy) ? (vx + "×" + vy) : vx.ToString();
                }
                int curStage = (dev.DpiStage > 0) ? dev.DpiStage : ((desktopDpiStage > 0) ? desktopDpiStage : 1);
                activeStageIdx = Math.Max(0, Math.Min(stageCount - 1, curStage - 1));
                if (liveDpi <= 0) liveDpi = dpiStageList[activeStageIdx];
            }

            string dpiVal = (liveDpi > 0) ? liveDpi.ToString("N0") : "--";
            string dpiSub = (stageChips.Length > 0 && activeStageIdx >= 0)
                ? string.Format(Localization.T("第 {0} / {1} 档", "Stage {0} / {1}"), activeStageIdx + 1, stageChips.Length)
                : (isMouse ? Localization.T("实时读取", "Live") : Localization.T("不适用", "N/A"));

            int liveHz = (isGamingActive && autoGameRateEnabled && inGameRuntimePollingRate > 0)
                ? inGameRuntimePollingRate
                : (dev.PollingRate > 0 ? dev.PollingRate : desktopPollingRate);
            int maxHz = 0;
            if (dev.SupportedPollingRates != null)
            {
                for (int i = 0; i < dev.SupportedPollingRates.Length; i++)
                {
                    if (dev.SupportedPollingRates[i] > maxHz) maxHz = dev.SupportedPollingRates[i];
                }
            }
            string hzVal = (liveHz > 0) ? liveHz.ToString("N0") : "--";
            string hzSub = (maxHz > 0) ? (Localization.T("最高 ", "Max ") + maxHz.ToString("N0") + " Hz") : "USB / 2.4G";

            string batVal = (dev.BatteryPercent >= 0) ? dev.BatteryPercent.ToString() : "--";
            string batSub = !dev.IsConnected ? Localization.T("已离线", "Offline")
                : (dev.IsSleeping ? Localization.T("休眠中", "Sleeping")
                : (dev.IsCharging ? Localization.T("正在充电", "Charging")
                : (!string.IsNullOrEmpty(dev.Transport) ? dev.Transport : Localization.T("无线连接", "Wireless"))));

            bool suppHyper = IsDeviceSupportingHyperMode(dev);
            bool suppLod = IsDeviceSupportingLod(dev);
            string s4Lbl = (suppHyper && suppLod) ? "Hyper / LOD" : (suppHyper ? "Hyper Mode" : (suppLod ? "LOD" : Localization.T("连接方式", "Connection")));
            string s4Val;
            string s4Sub;
            if (suppHyper || suppLod)
            {
                bool hyperOn = (isGamingActive && autoGameHyperModeEnabled && inGameRuntimeHyperMode.HasValue)
                    ? inGameRuntimeHyperMode.Value
                    : dev.HyperMode;
                int lodT = (isGamingActive && autoGameLodEnabled && inGameRuntimeLodTenthsMm > 0)
                    ? inGameRuntimeLodTenthsMm
                    : (dev.LodTenthsMm > 0 ? dev.LodTenthsMm : desktopLodTenthsMm);
                s4Val = suppHyper ? (hyperOn ? Localization.Get("common.on") : Localization.Get("common.off")) : MouseBatteryInfo.FormatLodTenthsMm(lodT);
                s4Sub = (suppHyper && suppLod) ? ("LOD " + MouseBatteryInfo.FormatLodTenthsMm(lodT)) : (suppHyper ? Localization.T("传感器模式", "Sensor Mode") : Localization.T("静默高度", "Lift-Off"));
            }
            else
            {
                s4Val = !string.IsNullOrEmpty(dev.Transport) ? dev.Transport : Localization.T("在线", "Online");
                s4Sub = dev.Brand ?? "";
            }

            string meta = !dev.IsConnected ? Localization.T("离线记忆", "Cached")
                : (isGamingActive ? (Localization.T("游戏联动生效", "Game Link Active") + (!string.IsNullOrEmpty(inGameActiveGameTitle) ? (" · " + inGameActiveGameTitle) : ""))
                : Localization.T("实时硬件同步", "Live Sync"));

            openMouseSetupHero.SetData(meta,
                Localization.T("DPI 灵敏度", "DPI"), dpiVal, "DPI", dpiSub,
                Localization.T("回报率", "Polling Rate"), hzVal, "Hz", hzSub,
                Localization.T("电池电量", "Battery"), batVal, "%", batSub,
                s4Lbl, s4Val, "", s4Sub,
                stageChips, activeStageIdx, isMouse);
        }

        internal void ApplyUiTheme()
        {
            this.BackColor = UiTheme.Bg;
            this.ForeColor = UiTheme.Text;
            if (this.IsHandleCreated)
            {
                ModernThemeHelper.ApplyModernWin11Theme(this.Handle, UiTheme.IsLightMode);
            }

            if (openMouseSidebar != null) openMouseSidebar.Invalidate();
            if (openMouseTabWell != null) openMouseTabWell.Invalidate();
            if (openMouseSetupHero != null) openMouseSetupHero.Invalidate();
            if (openMouseThemePicker != null) openMouseThemePicker.Invalidate();

            if (lblBreadcrumb != null) lblBreadcrumb.ForeColor = UiTheme.Faint;
            if (lblDeviceName != null) lblDeviceName.ForeColor = UiTheme.Text;
            if (lblPageTitle != null) lblPageTitle.ForeColor = UiTheme.Text;
            if (lblPageSub != null) lblPageSub.ForeColor = UiTheme.Faint;
            if (lblBatteryCardTitle != null) lblBatteryCardTitle.ForeColor = UiTheme.Text;
            if (lblBatteryCardHint != null) lblBatteryCardHint.ForeColor = UiTheme.Faint;
            if (lblThemeCardTitle != null) lblThemeCardTitle.ForeColor = UiTheme.Text;
            if (lblThemeCardSub != null) lblThemeCardSub.ForeColor = UiTheme.Faint;

            RoundedCard[] cards = new RoundedCard[] { cardBattery, cardPerformance, cardGameOpt, cardThemeSettings, cardSettings };
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i] != null)
                {
                    cards[i].CardColor = UiTheme.Surface;
                    cards[i].BorderColor = UiTheme.Border;
                    cards[i].Invalidate();
                }
            }

            if (lblUpdateTime != null) lblUpdateTime.ForeColor = UiTheme.Faint;
            if (barBattery != null) { barBattery.TrackColor = UiTheme.Well; barBattery.Invalidate(); }

            Color effAccent = UiTheme.ResolveEffectiveAccent(selectedDevice);

            if (lblBatteryBig != null)
            {
                if (selectedDevice != null && selectedDevice.IsConnected)
                {
                    Color bCol = effAccent;
                    if (IsEffectiveLowBatteryUiColorEnabled() && selectedDevice.BatteryPercent >= 0 && selectedDevice.BatteryPercent <= 20 && !selectedDevice.IsCharging)
                    {
                        bCol = (selectedDevice.BatteryPercent > 10) ? UiTheme.Warn : UiTheme.Err;
                    }
                    lblBatteryBig.ForeColor = UiTheme.GetReadableTextAccent(bCol);
                }
                else
                {
                    lblBatteryBig.ForeColor = UiTheme.Muted;
                }
            }
            if (pillStatus != null) pillStatus.Invalidate();
            if (badgePrimary != null) badgePrimary.Invalidate();

            if (lblPerfTitle != null) lblPerfTitle.ForeColor = UiTheme.Text;
            if (lblDpiTitle != null) lblDpiTitle.ForeColor = UiTheme.Muted;
            if (lblRateTitle != null) lblRateTitle.ForeColor = UiTheme.Muted;
            if (lblCompModeTitle != null) lblCompModeTitle.ForeColor = UiTheme.Muted;
            if (lblLodTitle != null) lblLodTitle.ForeColor = UiTheme.Muted;
            if (lblHyperModeTitle != null) lblHyperModeTitle.ForeColor = UiTheme.Text;
            if (lblHyperModeSub != null) lblHyperModeSub.ForeColor = UiTheme.Faint;
            if (lblSpeedClickTitle != null) lblSpeedClickTitle.ForeColor = UiTheme.Text;
            if (lblSpeedClickSub != null) lblSpeedClickSub.ForeColor = UiTheme.Faint;
            if (lblDebounceTitle != null) lblDebounceTitle.ForeColor = UiTheme.Text;
            if (lblDebounceSub != null) lblDebounceSub.ForeColor = UiTheme.Faint;
            if (lblMotionSyncTitle != null) lblMotionSyncTitle.ForeColor = UiTheme.Text;
            if (lblMotionSyncSub != null) lblMotionSyncSub.ForeColor = UiTheme.Faint;
            if (lblRippleControlTitle != null) lblRippleControlTitle.ForeColor = UiTheme.Text;
            if (lblRippleControlSub != null) lblRippleControlSub.ForeColor = UiTheme.Faint;
            if (lblAngleSnapTitle != null) lblAngleSnapTitle.ForeColor = UiTheme.Text;
            if (lblAngleSnapSub != null) lblAngleSnapSub.ForeColor = UiTheme.Faint;
            if (pnlWorkScroll != null) { pnlWorkScroll.BackColor = UiTheme.Bg; pnlWorkScroll.Invalidate(); }
            if (lblNuphyBrightTitle != null) lblNuphyBrightTitle.ForeColor = UiTheme.Muted;

            ModernButton[] gearBtns = new ModernButton[] { btnDpiManage, btnRateManage };
            for (int i = 0; i < gearBtns.Length; i++)
            {
                if (gearBtns[i] != null)
                {
                    gearBtns[i].NormalColor = UiTheme.Surface2;
                    gearBtns[i].HoverColor = UiTheme.Surface3;
                    gearBtns[i].PressedColor = UiTheme.Border;
                    gearBtns[i].BorderColor = UiTheme.Border;
                    gearBtns[i].ForeColor = UiTheme.Muted;
                    gearBtns[i].Invalidate();
                }
            }

            if (lblGameOptTitle != null) lblGameOptTitle.ForeColor = UiTheme.Text;
            if (lblGameOptSub != null) lblGameOptSub.ForeColor = UiTheme.Muted;
            if (lblGameOptEmpty != null) lblGameOptEmpty.ForeColor = UiTheme.Muted;
            if (lblNotifyModeTitle != null) lblNotifyModeTitle.ForeColor = UiTheme.Muted;

            if (btnManageGames != null)
            {
                btnManageGames.NormalColor = UiTheme.Surface2;
                btnManageGames.HoverColor = UiTheme.Surface3;
                btnManageGames.PressedColor = UiTheme.Border;
                btnManageGames.BorderColor = UiTheme.BorderStrong;
                btnManageGames.Invalidate();
            }

            if (lblSettingsTitle != null) lblSettingsTitle.ForeColor = UiTheme.Text;
            if (lblStyleTitle != null) lblStyleTitle.ForeColor = UiTheme.Muted;
            if (lblIntervalTitle != null) lblIntervalTitle.ForeColor = UiTheme.Muted;
            if (lblOsdStyleTitle != null) lblOsdStyleTitle.ForeColor = UiTheme.Muted;
            if (lblZoomTitle != null) lblZoomTitle.ForeColor = UiTheme.Muted;
            if (lblSettingsLangTitle != null) lblSettingsLangTitle.ForeColor = UiTheme.Muted;
            if (btnThemeDark != null) btnThemeDark.Selected = !UiTheme.IsLightMode;
            if (btnThemeLight != null) btnThemeLight.Selected = UiTheme.IsLightMode;

            ModernButton[] secBtns = new ModernButton[] { btnPersonalize, btnHideToTray };
            for (int i = 0; i < secBtns.Length; i++)
            {
                if (secBtns[i] != null)
                {
                    secBtns[i].NormalColor = UiTheme.Surface;
                    secBtns[i].HoverColor = UiTheme.Surface2;
                    secBtns[i].PressedColor = UiTheme.Surface3;
                    secBtns[i].BorderColor = UiTheme.BorderStrong;
                    secBtns[i].TextColor = UiTheme.Text;
                    secBtns[i].ForeColor = UiTheme.Text;
                    secBtns[i].Invalidate();
                }
            }

            if (contextMenu != null)
            {
                contextMenu.BackColor = UiTheme.Surface;
                contextMenu.ForeColor = UiTheme.Text;
                contextMenu.Invalidate(true);
            }

            ApplyAccentThemeColor(effAccent);
            UpdatePollingRateDisplayStates();
            UpdateOpenMouseHeroData();
            this.Invalidate(true);
        }

        private void UpdateGameRateButtonSelection(int hz)
        {
            if (btnGameRates != null)
            {
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (i < pollingRateValues.Length)
                    {
                        btnGameRates[i].Selected = (pollingRateValues[i] == hz);
                    }
                }
            }

            if (gameRateSub != null)
            {
                foreach (ToolStripItem item in gameRateSub.DropDownItems)
                {
                    var mi = item as ToolStripMenuItem;
                    if (mi != null && mi.Tag != null)
                    {
                        mi.Checked = ((int)mi.Tag == hz);
                    }
                }
            }
            UpdatePollingRateDisplayStates();
        }

        private void UpdateGameDpiButtonSelection(int stage)
        {
            if (btnGameDpiStages != null)
            {
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null)
                    {
                        btnGameDpiStages[i].Selected = ((i + 1) == stage);
                    }
                }
            }

            if (gameDpiSub != null)
            {
                foreach (ToolStripItem item in gameDpiSub.DropDownItems)
                {
                    var mi = item as ToolStripMenuItem;
                    if (mi != null && mi.Tag != null)
                    {
                        mi.Checked = ((int)mi.Tag == stage);
                    }
                }
            }
            UpdatePollingRateDisplayStates();
        }

        private void UpdateDesktopRateButtonSelection(int hz)
        {
            if (btnRates != null)
            {
                for (int i = 0; i < btnRates.Length; i++)
                {
                    if (i < pollingRateValues.Length)
                    {
                        btnRates[i].Selected = (pollingRateValues[i] == hz);
                    }
                }
            }

            if (rateMenu != null)
            {
                foreach (ToolStripItem item in rateMenu.DropDownItems)
                {
                    var mi = item as ToolStripMenuItem;
                    if (mi != null && mi.Tag != null)
                    {
                        mi.Checked = ((int)mi.Tag == hz);
                    }
                }
            }
            UpdatePollingRateDisplayStates();
        }

        private void UpdatePollingRateDisplayStates()
        {
            if (btnRates == null) return;

            bool isAutoRateSupportedMouse = IsSelectedDeviceSupportingAutoGameRate();

            // 1. 标题文字保持恒定简洁，适配当前深色/浅色 Zinc 主题与双语模式
            if (lblRateTitle != null)
            {
                lblRateTitle.Text = Localization.Get("perf.polling");
                lblRateTitle.ForeColor = UiTheme.Muted;
            }
            if (lblDpiTitle != null)
            {
                lblDpiTitle.Text = Localization.Get("perf.dpi");
                lblDpiTitle.ForeColor = UiTheme.Muted;
            }
            if (chkAutoGameRate != null)
            {
                chkAutoGameRate.Text = Localization.Get("game.polling");
                chkAutoGameRate.ForeColor = Color.Empty;
            }
            if (chkAutoGameDpi != null)
            {
                chkAutoGameDpi.Text = Localization.Get("game.dpi");
                chkAutoGameDpi.ForeColor = Color.Empty;
            }

            // 2. 右上角硬件生效徽标：保留并增加中间点显示 DPI，支持独立 X/Y 轴呈现
            int measuredDesktopHz = (selectedDevice != null && selectedDevice.PollingRate > 0)
                ? selectedDevice.PollingRate
                : 0;
            int effectiveDesktopHz = (measuredDesktopHz > 0) ? measuredDesktopHz : desktopPollingRate;
            int effectiveGameHz = (inGameRuntimePollingRate > 0) ? inGameRuntimePollingRate : gamePollingRate;
            int currentActiveHz = (isGamingActive && autoGameRateEnabled) ? effectiveGameHz : effectiveDesktopHz;
            int desktopHighlightRate = (isGamingActive && autoGameRateEnabled) ? desktopPollingRate : effectiveDesktopHz;
            int currentActiveDpi = 0;
            int currentActiveDpiY = 0;
            int measuredDesktopStage = (selectedDevice != null && selectedDevice.DpiStage > 0)
                ? selectedDevice.DpiStage
                : 0;
            int effectiveDesktopStage = (measuredDesktopStage > 0) ? measuredDesktopStage : ((desktopDpiStage > 0) ? desktopDpiStage : 1);
            int effectiveGameStage = (inGameRuntimeDpiStage > 0 && inGameRuntimeDpiStage <= 5) ? inGameRuntimeDpiStage : gameDpiStage;
            int activeStage = (isGamingActive && autoGameDpiEnabled)
                ? effectiveGameStage
                : effectiveDesktopStage;

            if (dpiStageList != null && dpiStageList.Count > 0)
            {
                if (activeStage > 0 && activeStage <= dpiStageList.Count)
                {
                    currentActiveDpi = dpiStageList[activeStage - 1];
                    if (selectedDevice != null && selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length >= activeStage)
                    {
                        currentActiveDpiY = selectedDevice.DpiStagesY[activeStage - 1];
                    }
                    else
                    {
                        currentActiveDpiY = currentActiveDpi;
                    }
                }
                else if (selectedDevice != null && selectedDevice.Dpi > 0)
                {
                    currentActiveDpi = selectedDevice.Dpi;
                    currentActiveDpiY = (selectedDevice.DpiY > 0) ? selectedDevice.DpiY : selectedDevice.Dpi;
                }
            }
            else if (selectedDevice != null && selectedDevice.DpiStages != null && activeStage > 0 && activeStage <= selectedDevice.DpiStages.Length)
            {
                currentActiveDpi = selectedDevice.DpiStages[activeStage - 1];
                currentActiveDpiY = (selectedDevice.DpiStagesY != null && selectedDevice.DpiStagesY.Length >= activeStage)
                    ? selectedDevice.DpiStagesY[activeStage - 1]
                    : currentActiveDpi;
            }
            else if (selectedDevice != null && selectedDevice.Dpi > 0)
            {
                currentActiveDpi = selectedDevice.Dpi;
                currentActiveDpiY = (selectedDevice.DpiY > 0) ? selectedDevice.DpiY : selectedDevice.Dpi;
            }

            bool isDiffXy = (selectedDevice != null && selectedDevice.IsXyIndependent && currentActiveDpiY > 0 && currentActiveDpiY != currentActiveDpi);
            bool supportsCompMode = IsSelectedDeviceSupportingCompetitiveMode();
            bool supportsHyperMode = IsSelectedDeviceSupportingHyperMode();
            bool supportsSpeedClick = IsSelectedDeviceSupportingSpeedClick();
            bool supportsLod = IsSelectedDeviceSupportingLod();
            bool effectiveDesktopComp = (selectedDevice != null) ? selectedDevice.CompetitiveMode : desktopCompetitiveMode;
            bool effectiveGameComp = inGameRuntimeCompetitiveMode.HasValue ? inGameRuntimeCompetitiveMode.Value : gameCompetitiveMode;
            bool currentActiveComp = (isGamingActive && autoGameCompModeEnabled) ? effectiveGameComp : effectiveDesktopComp;
            bool desktopHighlightComp = (isGamingActive && autoGameCompModeEnabled) ? desktopCompetitiveMode : effectiveDesktopComp;
            bool effectiveDesktopHyper = (selectedDevice != null) ? selectedDevice.HyperMode : desktopHyperMode;
            bool effectiveGameHyper = inGameRuntimeHyperMode.HasValue ? inGameRuntimeHyperMode.Value : gameHyperMode;
            bool currentActiveHyper = (isGamingActive && autoGameHyperModeEnabled) ? effectiveGameHyper : effectiveDesktopHyper;
            bool desktopHighlightHyper = (isGamingActive && autoGameHyperModeEnabled) ? desktopHyperMode : effectiveDesktopHyper;
            bool effectiveDesktopSc1 = (selectedDevice != null) ? selectedDevice.SpeedClickSlot1 : desktopSpeedClickSlot1;
            bool effectiveDesktopSc2 = (selectedDevice != null) ? selectedDevice.SpeedClickSlot2 : desktopSpeedClickSlot2;
            bool desktopHighlightSc1 = (isGamingActive && autoGameSpeedClickEnabled) ? desktopSpeedClickSlot1 : effectiveDesktopSc1;
            bool desktopHighlightSc2 = (isGamingActive && autoGameSpeedClickEnabled) ? desktopSpeedClickSlot2 : effectiveDesktopSc2;
            int effectiveDesktopLod = (selectedDevice != null && selectedDevice.LodTenthsMm > 0) ? selectedDevice.LodTenthsMm : desktopLodTenthsMm;
            int effectiveGameLod = (inGameRuntimeLodTenthsMm > 0) ? inGameRuntimeLodTenthsMm : gameLodTenthsMm;
            int currentActiveLod = (isGamingActive && autoGameLodEnabled) ? effectiveGameLod : effectiveDesktopLod;
            int desktopHighlightLod = (isGamingActive && autoGameLodEnabled) ? desktopLodTenthsMm : effectiveDesktopLod;

            if (lblLiveRateBadge != null)
            {
                bool showBadge = isAutoRateSupportedMouse && (
                    autoGameRateEnabled || autoGameDpiEnabled ||
                    (supportsCompMode && (autoGameCompModeEnabled || currentActiveComp)) ||
                    (supportsHyperMode && (autoGameHyperModeEnabled || currentActiveHyper)) ||
                    (supportsSpeedClick && autoGameSpeedClickEnabled) ||
                    (supportsLod && autoGameLodEnabled));
                lblLiveRateBadge.Visible = showBadge;
                if (showBadge)
                {
                    string badgeText;
                    if (selectedDevice != null && !selectedDevice.IsConnected)
                    {
                        if (measuredDesktopHz > 0)
                        {
                            badgeText = Localization.T("● 离线记忆: ", "● Cached: ") + measuredDesktopHz + " Hz";
                            if (currentActiveDpi > 0)
                            {
                                badgeText += isDiffXy
                                    ? (" · " + currentActiveDpi + "×" + currentActiveDpiY + " DPI")
                                    : (" · " + currentActiveDpi + " DPI");
                            }
                            if (supportsHyperMode && currentActiveHyper)
                            {
                                badgeText += " · Hyper";
                            }
                            else if (supportsCompMode && currentActiveComp)
                            {
                                badgeText += Localization.T(" · 竞技", " · Comp");
                            }
                        }
                        else
                        {
                            badgeText = (currentActiveDpi > 0)
                                ? (Localization.T("● 离线记忆: ", "● Cached: ") + currentActiveDpi + " DPI")
                                : Localization.T("● 设备离线 (待接入同步)", "● Offline (Waiting)");
                        }
                        lblLiveRateBadge.ForeColor = Color.FromArgb(145, 155, 175);
                    }
                    else
                    {
                        badgeText = Localization.T("● 硬件生效: ", "● Live: ") + currentActiveHz + " Hz";
                        if (currentActiveDpi > 0)
                        {
                            if (isDiffXy)
                            {
                                badgeText += " · " + currentActiveDpi + "×" + currentActiveDpiY + " DPI";
                            }
                            else
                            {
                                badgeText += " · " + currentActiveDpi + " DPI";
                            }
                        }
                        if (supportsHyperMode && currentActiveHyper)
                        {
                            badgeText += " · Hyper";
                        }
                        if (supportsCompMode && currentActiveComp)
                        {
                            badgeText += Localization.T(" · 竞技", " · Comp");
                        }
                        if (isGamingActive)
                        {
                            if (!string.IsNullOrEmpty(inGameActiveGameTitle))
                            {
                                badgeText += Localization.T(" (专属: ", " (Custom: ") + inGameActiveGameTitle + ")";
                            }
                            else
                            {
                                badgeText += Localization.T(" (游戏)", " (Game)");
                            }
                        }
                        lblLiveRateBadge.ForeColor = isGamingActive
                            ? UiTheme.GetReadableTextAccent((selectedDevice != null) ? selectedDevice.BrandColor : UiTheme.Ok)
                            : UiTheme.Muted;
                    }
                    lblLiveRateBadge.Text = badgeText;
                }
            }

            Color activeAccent = UiTheme.ResolveEffectiveAccent(selectedDevice);

            // 3. 回报率按钮分段高光联动：未使用时暗色预设 (IsPreset = true)，生效时亮色激活 (IsPreset = false)
            for (int i = 0; i < btnRates.Length; i++)
            {
                if (btnRates[i] != null && pollingRateValues != null && i < pollingRateValues.Length)
                {
                    btnRates[i].AccentColor = activeAccent;
                    bool isSel = (pollingRateValues[i] == desktopHighlightRate);
                    btnRates[i].Selected = isSel;
                    btnRates[i].IsPreset = (isSel && isGamingActive && autoGameRateEnabled);
                }
            }

            if (btnGameRates != null)
            {
                int targetGameRateHighlight = isGamingActive ? effectiveGameHz : gamePollingRate;
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (btnGameRates[i] != null && pollingRateValues != null && i < pollingRateValues.Length)
                    {
                        btnGameRates[i].AccentColor = activeAccent;
                        bool isSel = (pollingRateValues[i] == targetGameRateHighlight);
                        btnGameRates[i].Selected = isSel;
                        btnGameRates[i].IsPreset = (isSel && !isGamingActive);
                        ApplyGameRateButtonState(btnGameRates[i]);
                    }
                }
            }

            // 4. DPI 档位按钮分段高光联动
            int desktopHighlightStage = (isGamingActive && autoGameDpiEnabled)
                ? (desktopDpiStage > 0 ? desktopDpiStage : effectiveDesktopStage)
                : effectiveDesktopStage;
            if (btnDpiStages != null)
            {
                for (int i = 0; i < btnDpiStages.Length; i++)
                {
                    if (btnDpiStages[i] != null && dpiStageList != null && i < dpiStageList.Count)
                    {
                        btnDpiStages[i].AccentColor = activeAccent;
                        bool isCur = (i == (desktopHighlightStage - 1));
                        btnDpiStages[i].Selected = isCur;
                        btnDpiStages[i].IsPreset = (isCur && isGamingActive && autoGameDpiEnabled);
                    }
                }
            }

            if (btnGameDpiStages != null)
            {
                int targetGameStageHighlight = isGamingActive ? effectiveGameStage : gameDpiStage;
                int gameDpiStageCap = (dpiStageList != null && dpiStageList.Count > 0)
                    ? dpiStageList.Count
                    : ((selectedDevice != null && selectedDevice.DpiStages != null) ? selectedDevice.DpiStages.Length : 0);
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null && i < gameDpiStageCap)
                    {
                        btnGameDpiStages[i].AccentColor = activeAccent;
                        bool isSel = ((i + 1) == targetGameStageHighlight);
                        btnGameDpiStages[i].Selected = isSel;
                        btnGameDpiStages[i].IsPreset = (isSel && !isGamingActive);
                        btnGameDpiStages[i].Enabled = autoGameDpiEnabled;
                    }
                }
            }

            // 5. 竞技模式按钮高光（桌面态 vs 游戏态）
            if (supportsCompMode)
            {
                Color accentCol = activeAccent;
                if (btnCompModeOff != null)
                {
                    btnCompModeOff.AccentColor = accentCol;
                    bool isSel = !desktopHighlightComp;
                    btnCompModeOff.Selected = isSel;
                    btnCompModeOff.IsPreset = (isSel && isGamingActive && autoGameCompModeEnabled);
                }
                if (btnCompModeOn != null)
                {
                    btnCompModeOn.AccentColor = accentCol;
                    bool isSel = desktopHighlightComp;
                    btnCompModeOn.Selected = isSel;
                    btnCompModeOn.IsPreset = (isSel && isGamingActive && autoGameCompModeEnabled);
                }
                bool targetGameCompHighlight = isGamingActive ? effectiveGameComp : gameCompetitiveMode;
                if (btnGameCompOff != null)
                {
                    btnGameCompOff.AccentColor = accentCol;
                    bool isSel = !targetGameCompHighlight;
                    btnGameCompOff.Selected = isSel;
                    btnGameCompOff.IsPreset = (isSel && !isGamingActive);
                    btnGameCompOff.Enabled = autoGameCompModeEnabled;
                }
                if (btnGameCompOn != null)
                {
                    btnGameCompOn.AccentColor = accentCol;
                    bool isSel = targetGameCompHighlight;
                    btnGameCompOn.Selected = isSel;
                    btnGameCompOn.IsPreset = (isSel && !isGamingActive);
                    btnGameCompOn.Enabled = autoGameCompModeEnabled;
                }
                if (competitiveModeMenuItem != null)
                {
                    competitiveModeMenuItem.Checked = currentActiveComp;
                }
            }

            // 5b. Hyper Mode 开关与游戏联动状态同步
            if (supportsHyperMode)
            {
                bool prevUpdating = isUpdatingUI;
                isUpdatingUI = true;
                try
                {
                    if (chkHyperMode != null)
                    {
                        chkHyperMode.AccentColor = activeAccent;
                        chkHyperMode.Checked = desktopHighlightHyper;
                    }
                }
                finally
                {
                    isUpdatingUI = prevUpdating;
                }
                bool targetGameHyperHighlight = isGamingActive ? effectiveGameHyper : gameHyperMode;
                if (btnGameHyperOff != null)
                {
                    btnGameHyperOff.AccentColor = activeAccent;
                    bool isSel = !targetGameHyperHighlight;
                    btnGameHyperOff.Selected = isSel;
                    btnGameHyperOff.IsPreset = (isSel && !isGamingActive);
                    btnGameHyperOff.Enabled = autoGameHyperModeEnabled;
                }
                if (btnGameHyperOn != null)
                {
                    btnGameHyperOn.AccentColor = activeAccent;
                    bool isSel = targetGameHyperHighlight;
                    btnGameHyperOn.Selected = isSel;
                    btnGameHyperOn.IsPreset = (isSel && !isGamingActive);
                    btnGameHyperOn.Enabled = autoGameHyperModeEnabled;
                }
                if (hyperModeMenuItem != null)
                {
                    hyperModeMenuItem.Checked = currentActiveHyper;
                }
            }

            // 5c. Speed Click 双独立开关与游戏联动状态同步
            if (supportsSpeedClick)
            {
                bool targetGameSc1 = (isGamingActive && inGameRuntimeSpeedClickSlot1.HasValue) ? inGameRuntimeSpeedClickSlot1.Value : gameSpeedClickSlot1;
                bool targetGameSc2 = (isGamingActive && inGameRuntimeSpeedClickSlot2.HasValue) ? inGameRuntimeSpeedClickSlot2.Value : gameSpeedClickSlot2;
                bool prevUpdating = isUpdatingUI;
                isUpdatingUI = true;
                try
                {
                    if (chkSpeedClickSlot1 != null)
                    {
                        chkSpeedClickSlot1.AccentColor = activeAccent;
                        chkSpeedClickSlot1.Checked = desktopHighlightSc1;
                    }
                    if (chkSpeedClickSlot2 != null)
                    {
                        chkSpeedClickSlot2.AccentColor = activeAccent;
                        chkSpeedClickSlot2.Checked = desktopHighlightSc2;
                    }
                    if (chkGameSpeedClickSlot1 != null)
                    {
                        chkGameSpeedClickSlot1.AccentColor = activeAccent;
                        chkGameSpeedClickSlot1.Checked = targetGameSc1;
                        chkGameSpeedClickSlot1.Enabled = autoGameSpeedClickEnabled;
                    }
                    if (chkGameSpeedClickSlot2 != null)
                    {
                        chkGameSpeedClickSlot2.AccentColor = activeAccent;
                        chkGameSpeedClickSlot2.Checked = targetGameSc2;
                        chkGameSpeedClickSlot2.Enabled = autoGameSpeedClickEnabled;
                    }
                }
                finally
                {
                    isUpdatingUI = prevUpdating;
                }
            }

            // 6. 静默高度 (LOD) 按钮高光联动（桌面态 vs 游戏态）
            if (supportsLod && lodOptionValues != null)
            {
                if (btnLodOptions != null)
                {
                    for (int i = 0; i < btnLodOptions.Length; i++)
                    {
                        if (btnLodOptions[i] != null && i < lodOptionValues.Length)
                        {
                            btnLodOptions[i].AccentColor = activeAccent;
                            bool isSel = (lodOptionValues[i] == desktopHighlightLod);
                            btnLodOptions[i].Selected = isSel;
                            btnLodOptions[i].IsPreset = (isSel && isGamingActive && autoGameLodEnabled);
                        }
                    }
                }
                if (btnGameLodOptions != null)
                {
                    int targetGameLodHighlight = isGamingActive ? effectiveGameLod : gameLodTenthsMm;
                    for (int i = 0; i < btnGameLodOptions.Length; i++)
                    {
                        if (btnGameLodOptions[i] != null && i < lodOptionValues.Length)
                        {
                            btnGameLodOptions[i].AccentColor = activeAccent;
                            bool isSel = (lodOptionValues[i] == targetGameLodHighlight);
                            btnGameLodOptions[i].Selected = isSel;
                            btnGameLodOptions[i].IsPreset = (isSel && !isGamingActive);
                            btnGameLodOptions[i].Enabled = autoGameLodEnabled;
                        }
                    }
                }
                if (lodMenu != null)
                {
                    foreach (ToolStripItem item in lodMenu.DropDownItems)
                    {
                        var mi = item as ToolStripMenuItem;
                        if (mi != null && mi.Tag is int)
                        {
                            mi.Checked = ((int)mi.Tag == currentActiveLod);
                        }
                    }
                }
            }

            // 7. Debounce Time / Motion Sync / Ripple Control / Angle Snap 状态同步
            bool supportsDebounce = IsSelectedDeviceSupportingDebounceTime();
            bool supportsMotionSync = IsSelectedDeviceSupportingMotionSync();
            bool supportsRipple = IsSelectedDeviceSupportingRippleControl();
            bool supportsAngleSnap = IsSelectedDeviceSupportingAngleSnap();

            if (supportsDebounce && debounceValues != null)
            {
                int effectiveDesktopDb = (selectedDevice != null && selectedDevice.DebounceTimeMs >= 0) ? selectedDevice.DebounceTimeMs : desktopDebounceTimeMs;
                int desktopHighlightDb = (isGamingActive && autoGameDebounceEnabled) ? desktopDebounceTimeMs : effectiveDesktopDb;
                int effectiveGameDb = (inGameRuntimeDebounceTimeMs >= 0) ? inGameRuntimeDebounceTimeMs : gameDebounceTimeMs;
                int targetGameDbHighlight = isGamingActive ? effectiveGameDb : gameDebounceTimeMs;
                if (btnDebounceOptions != null)
                {
                    for (int i = 0; i < btnDebounceOptions.Length; i++)
                    {
                        if (btnDebounceOptions[i] != null && i < debounceValues.Length)
                        {
                            btnDebounceOptions[i].AccentColor = activeAccent;
                            bool isSel = (debounceValues[i] == desktopHighlightDb);
                            btnDebounceOptions[i].Selected = isSel;
                            btnDebounceOptions[i].IsPreset = (isSel && isGamingActive && autoGameDebounceEnabled);
                        }
                    }
                }
                if (btnGameDebounceOptions != null)
                {
                    for (int i = 0; i < btnGameDebounceOptions.Length; i++)
                    {
                        if (btnGameDebounceOptions[i] != null && i < debounceValues.Length)
                        {
                            btnGameDebounceOptions[i].AccentColor = activeAccent;
                            bool isSel = (debounceValues[i] == targetGameDbHighlight);
                            btnGameDebounceOptions[i].Selected = isSel;
                            btnGameDebounceOptions[i].IsPreset = (isSel && !isGamingActive);
                            btnGameDebounceOptions[i].Enabled = autoGameDebounceEnabled;
                        }
                    }
                }
            }

            if (supportsMotionSync)
            {
                bool effectiveDesktopMs = (selectedDevice != null) ? selectedDevice.MotionSync : desktopMotionSync;
                bool desktopHighlightMs = (isGamingActive && autoGameMotionSyncEnabled) ? desktopMotionSync : effectiveDesktopMs;
                bool targetGameMsHighlight = (isGamingActive && inGameRuntimeMotionSync.HasValue) ? inGameRuntimeMotionSync.Value : gameMotionSync;
                bool prevUpd = isUpdatingUI;
                isUpdatingUI = true;
                try
                {
                    if (chkMotionSync != null) { chkMotionSync.AccentColor = activeAccent; chkMotionSync.Checked = desktopHighlightMs; }
                }
                finally { isUpdatingUI = prevUpd; }
                if (btnGameMotionSyncOff != null) { btnGameMotionSyncOff.AccentColor = activeAccent; btnGameMotionSyncOff.Selected = !targetGameMsHighlight; btnGameMotionSyncOff.IsPreset = (!targetGameMsHighlight && !isGamingActive); btnGameMotionSyncOff.Enabled = autoGameMotionSyncEnabled; }
                if (btnGameMotionSyncOn != null) { btnGameMotionSyncOn.AccentColor = activeAccent; btnGameMotionSyncOn.Selected = targetGameMsHighlight; btnGameMotionSyncOn.IsPreset = (targetGameMsHighlight && !isGamingActive); btnGameMotionSyncOn.Enabled = autoGameMotionSyncEnabled; }
            }

            if (supportsRipple)
            {
                bool effectiveDesktopRp = (selectedDevice != null) ? selectedDevice.RippleControl : desktopRippleControl;
                bool desktopHighlightRp = (isGamingActive && autoGameRippleControlEnabled) ? desktopRippleControl : effectiveDesktopRp;
                bool targetGameRpHighlight = (isGamingActive && inGameRuntimeRippleControl.HasValue) ? inGameRuntimeRippleControl.Value : gameRippleControl;
                bool prevUpd = isUpdatingUI;
                isUpdatingUI = true;
                try
                {
                    if (chkRippleControl != null) { chkRippleControl.AccentColor = activeAccent; chkRippleControl.Checked = desktopHighlightRp; }
                }
                finally { isUpdatingUI = prevUpd; }
                if (btnGameRippleOff != null) { btnGameRippleOff.AccentColor = activeAccent; btnGameRippleOff.Selected = !targetGameRpHighlight; btnGameRippleOff.IsPreset = (!targetGameRpHighlight && !isGamingActive); btnGameRippleOff.Enabled = autoGameRippleControlEnabled; }
                if (btnGameRippleOn != null) { btnGameRippleOn.AccentColor = activeAccent; btnGameRippleOn.Selected = targetGameRpHighlight; btnGameRippleOn.IsPreset = (targetGameRpHighlight && !isGamingActive); btnGameRippleOn.Enabled = autoGameRippleControlEnabled; }
            }

            if (supportsAngleSnap)
            {
                bool effectiveDesktopAs = (selectedDevice != null) ? selectedDevice.AngleSnap : desktopAngleSnap;
                bool desktopHighlightAs = (isGamingActive && autoGameAngleSnapEnabled) ? desktopAngleSnap : effectiveDesktopAs;
                bool targetGameAsHighlight = (isGamingActive && inGameRuntimeAngleSnap.HasValue) ? inGameRuntimeAngleSnap.Value : gameAngleSnap;
                bool prevUpd = isUpdatingUI;
                isUpdatingUI = true;
                try
                {
                    if (chkAngleSnap != null) { chkAngleSnap.AccentColor = activeAccent; chkAngleSnap.Checked = desktopHighlightAs; }
                }
                finally { isUpdatingUI = prevUpd; }
                if (btnGameAngleSnapOff != null) { btnGameAngleSnapOff.AccentColor = activeAccent; btnGameAngleSnapOff.Selected = !targetGameAsHighlight; btnGameAngleSnapOff.IsPreset = (!targetGameAsHighlight && !isGamingActive); btnGameAngleSnapOff.Enabled = autoGameAngleSnapEnabled; }
                if (btnGameAngleSnapOn != null) { btnGameAngleSnapOn.AccentColor = activeAccent; btnGameAngleSnapOn.Selected = targetGameAsHighlight; btnGameAngleSnapOn.IsPreset = (targetGameAsHighlight && !isGamingActive); btnGameAngleSnapOn.Enabled = autoGameAngleSnapEnabled; }
            }
            UpdateOpenMouseHeroData();
        }

        private void SetGameRateControlsVisibility(bool visible)
        {
            bool supportsAutoGameRate = IsSelectedDeviceSupportingAutoGameRate();
            bool supportsCompMode = IsSelectedDeviceSupportingCompetitiveMode();
            bool supportsHyperMode = IsSelectedDeviceSupportingHyperMode();
            bool supportsSpeedClick = IsSelectedDeviceSupportingSpeedClick();
            bool supportsLod = IsSelectedDeviceSupportingLod();

            // Row 4, 5, 5b, 6 仅在卡片展开且功能开启时展示
            bool isOptExpanded = IsAutoGameOptExpandedForSelectedDevice();
            bool showExpanded = visible && supportsAutoGameRate && isOptExpanded;

            // Row 3: 总开关始终伴随支持设备展示；游戏管理按钮仅在展开时展示
            if (chkAutoGameOpt != null) chkAutoGameOpt.Visible = supportsAutoGameRate;
            if (btnManageGames != null) btnManageGames.Visible = showExpanded;

            if (chkAutoGameDpi != null) chkAutoGameDpi.Visible = showExpanded;
            if (lblGameDpiTitle != null) lblGameDpiTitle.Visible = false;
            if (btnGameDpiStages != null)
            {
                // 严格按板载实际档位数量渲染：有多少档就显示多少，不得凭空造出一个档位。
                int count = (dpiStageList != null && dpiStageList.Count > 0)
                    ? Math.Min(5, dpiStageList.Count) : 0;
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null)
                    {
                        btnGameDpiStages[i].Visible = showExpanded && (i < count);
                        btnGameDpiStages[i].Enabled = autoGameDpiEnabled;
                    }
                }
            }

            if (chkAutoGameRate != null) chkAutoGameRate.Visible = showExpanded;
            if (lblGameRateTitle != null) lblGameRateTitle.Visible = false;
            if (btnGameRates != null)
            {
                // 回报率同样按设备实际上报数量渲染，不补默认值。
                int count = (pollingRateValues != null && pollingRateValues.Length > 0)
                    ? Math.Min(5, Math.Min(btnGameRates.Length, pollingRateValues.Length)) : 0;
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (btnGameRates[i] != null)
                    {
                        btnGameRates[i].Visible = showExpanded && (i < count);
                        ApplyGameRateButtonState(btnGameRates[i]);
                    }
                }
            }

            bool showGameComp = showExpanded && supportsCompMode;
            if (chkAutoGameCompMode != null) chkAutoGameCompMode.Visible = showGameComp;
            if (btnGameCompOff != null)
            {
                btnGameCompOff.Visible = showGameComp;
                btnGameCompOff.Enabled = autoGameCompModeEnabled;
            }
            if (btnGameCompOn != null)
            {
                btnGameCompOn.Visible = showGameComp;
                btnGameCompOn.Enabled = autoGameCompModeEnabled;
            }

            bool showGameHyper = showExpanded && supportsHyperMode;
            if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Visible = showGameHyper;
            if (btnGameHyperOff != null)
            {
                btnGameHyperOff.Visible = showGameHyper;
                btnGameHyperOff.Enabled = autoGameHyperModeEnabled;
            }
            if (btnGameHyperOn != null)
            {
                btnGameHyperOn.Visible = showGameHyper;
                btnGameHyperOn.Enabled = autoGameHyperModeEnabled;
            }

            bool showGameSpeed = showExpanded && supportsSpeedClick;
            if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Visible = showGameSpeed;
            if (chkGameSpeedClickSlot1 != null)
            {
                chkGameSpeedClickSlot1.Visible = showGameSpeed;
                chkGameSpeedClickSlot1.Enabled = autoGameSpeedClickEnabled;
            }
            if (chkGameSpeedClickSlot2 != null)
            {
                chkGameSpeedClickSlot2.Visible = showGameSpeed;
                chkGameSpeedClickSlot2.Enabled = autoGameSpeedClickEnabled;
            }

            bool showGameLod = showExpanded && supportsLod;
            if (chkAutoGameLod != null) chkAutoGameLod.Visible = showGameLod;
            if (btnGameLodOptions != null)
            {
                int lCount = (showGameLod && lodOptionValues != null) ? Math.Min(btnGameLodOptions.Length, lodOptionValues.Length) : 0;
                for (int i = 0; i < btnGameLodOptions.Length; i++)
                {
                    if (btnGameLodOptions[i] != null)
                    {
                        btnGameLodOptions[i].Visible = showGameLod && (i < lCount);
                        btnGameLodOptions[i].Enabled = autoGameLodEnabled;
                    }
                }
            }

            bool showGameDb = showExpanded && IsSelectedDeviceSupportingDebounceTime();
            if (chkAutoGameDebounce != null) chkAutoGameDebounce.Visible = showGameDb;
            if (btnGameDebounceOptions != null)
            {
                int dbCount = (showGameDb && debounceValues != null) ? Math.Min(btnGameDebounceOptions.Length, debounceValues.Length) : 0;
                for (int i = 0; i < btnGameDebounceOptions.Length; i++)
                {
                    if (btnGameDebounceOptions[i] != null)
                    {
                        btnGameDebounceOptions[i].Visible = showGameDb && (i < dbCount);
                        btnGameDebounceOptions[i].Enabled = autoGameDebounceEnabled;
                    }
                }
            }

            bool showGameMs = showExpanded && IsSelectedDeviceSupportingMotionSync();
            if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.Visible = showGameMs;
            if (btnGameMotionSyncOff != null) { btnGameMotionSyncOff.Visible = showGameMs; btnGameMotionSyncOff.Enabled = autoGameMotionSyncEnabled; }
            if (btnGameMotionSyncOn != null) { btnGameMotionSyncOn.Visible = showGameMs; btnGameMotionSyncOn.Enabled = autoGameMotionSyncEnabled; }

            bool showGameRp = showExpanded && IsSelectedDeviceSupportingRippleControl();
            if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.Visible = showGameRp;
            if (btnGameRippleOff != null) { btnGameRippleOff.Visible = showGameRp; btnGameRippleOff.Enabled = autoGameRippleControlEnabled; }
            if (btnGameRippleOn != null) { btnGameRippleOn.Visible = showGameRp; btnGameRippleOn.Enabled = autoGameRippleControlEnabled; }

            bool showGameAs = showExpanded && IsSelectedDeviceSupportingAngleSnap();
            if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.Visible = showGameAs;
            if (btnGameAngleSnapOff != null) { btnGameAngleSnapOff.Visible = showGameAs; btnGameAngleSnapOff.Enabled = autoGameAngleSnapEnabled; }
            if (btnGameAngleSnapOn != null) { btnGameAngleSnapOn.Visible = showGameAs; btnGameAngleSnapOn.Enabled = autoGameAngleSnapEnabled; }

            if (lblNotifyModeTitle != null) lblNotifyModeTitle.Visible = showExpanded;
            if (chkNotifyOsd != null) chkNotifyOsd.Visible = showExpanded;
            if (chkNotifyToast != null) chkNotifyToast.Visible = showExpanded;
            if (chkNotifySound != null) chkNotifySound.Visible = showExpanded;
        }

        private void AnimatePerformanceCardHeight(int targetH)
        {
            if (cardPerformance == null) return;
            animTargetCardH = targetH;

            // 1. 若窗体未显示或处于最小化状态，直接原子同步重排，不消耗计时器
            if (!this.Visible || this.WindowState == FormWindowState.Minimized)
            {
                if (cardAnimTimer != null && cardAnimTimer.Enabled) cardAnimTimer.Stop();
                SetGameRateControlsVisibility(IsAutoGameOptExpandedForSelectedDevice());
                AdjustPerformanceCardHeight(targetH);
                return;
            }

            // 2. 若高度已然吻合，直接校准可见性并退出
            if (cardPerformance.Height == targetH)
            {
                if (cardAnimTimer != null && cardAnimTimer.Enabled) cardAnimTimer.Stop();
                SetGameRateControlsVisibility(IsAutoGameOptExpandedForSelectedDevice());
                return;
            }

            // 3. 卷帘门遮罩式动效生命周期：
            // 展开开始时立即点亮子控件，配合卡片容器硬件裁剪 (WS_CLIPCHILDREN) 像卷帘门一样随着底边拉伸自然向下露出；
            // 收回过程中保持子控件可见，随着底边向上收拢自然被裁切遮盖，待完全缩入卡片底边后才彻底设为 false。
            if (IsAutoGameOptExpandedForSelectedDevice())
            {
                SetGameRateControlsVisibility(true);
            }

            animStartCardH = cardPerformance.Height;
            animStartTime = DateTime.UtcNow;

            if (cardAnimTimer == null)
            {
                cardAnimTimer = new System.Windows.Forms.Timer();
                cardAnimTimer.Interval = 15; // 约 66 FPS
                cardAnimTimer.Tick += (s, e) => {
                    if (cardPerformance == null) { cardAnimTimer.Stop(); return; }

                    double elapsed = (DateTime.UtcNow - animStartTime).TotalMilliseconds;
                    float progress = (float)(elapsed / ANIM_DURATION_MS);

                    if (progress >= 1.0f)
                    {
                        cardAnimTimer.Stop();
                        AdjustPerformanceCardHeight(animTargetCardH);

                        // 收起彻底完成时关闭可见性，避免折叠状态下的无效命中或焦点捕获
                        SetGameRateControlsVisibility(IsAutoGameOptExpandedForSelectedDevice());

                        // 终点全量深度刷新：彻底抹除所有历史脏矩形残留
                        this.Invalidate(true);
                        this.Update();
                        return;
                    }

                    // Cubic Ease-Out 平滑减速缓动曲线: 启程轻快、收尾极度平滑
                    float rem = 1.0f - progress;
                    float ease = 1.0f - (rem * rem * rem);
                    int nextH = (int)Math.Round(animStartCardH + (animTargetCardH - animStartCardH) * ease);
                    AdjustPerformanceCardHeight(nextH);
                };
            }

            cardAnimTimer.Start();
        }

        public bool IsDeviceSupportingCompetitiveMode(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsCompetitiveMode;
        }

        public bool IsSelectedDeviceSupportingCompetitiveMode()
        {
            return IsDeviceSupportingCompetitiveMode(selectedDevice);
        }

        public bool IsDeviceSupportingHyperMode(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsHyperMode;
        }

        public bool IsSelectedDeviceSupportingHyperMode()
        {
            return IsDeviceSupportingHyperMode(selectedDevice);
        }

        public bool IsDeviceSupportingSpeedClick(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsSpeedClick;
        }

        public bool IsSelectedDeviceSupportingSpeedClick()
        {
            return IsDeviceSupportingSpeedClick(selectedDevice);
        }

        public bool IsDeviceSupportingLod(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsLod;
        }

        public bool IsSelectedDeviceSupportingLod()
        {
            return IsDeviceSupportingLod(selectedDevice);
        }

        public int[] GetSupportedLodOptionsForDevice(MouseBatteryInfo dev)
        {
            if (dev != null)
            {
                HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
                if (dev.SupportedLodTenthsMm != null && dev.SupportedLodTenthsMm.Length > 0) return dev.SupportedLodTenthsMm;
                if (dev.Capabilities != null && dev.Capabilities.SupportedLodTenthsMm != null && dev.Capabilities.SupportedLodTenthsMm.Length > 0)
                    return dev.Capabilities.SupportedLodTenthsMm;
            }
            return new int[] { 7, 10, 20 };
        }

        public bool IsDeviceSupportingDebounceTime(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsDebounceTime;
        }

        public bool IsSelectedDeviceSupportingDebounceTime()
        {
            return IsDeviceSupportingDebounceTime(selectedDevice);
        }

        public int[] GetSupportedDebounceTimesForDevice(MouseBatteryInfo dev)
        {
            if (dev != null)
            {
                HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
                if (dev.SupportedDebounceTimesMs != null && dev.SupportedDebounceTimesMs.Length > 0) return dev.SupportedDebounceTimesMs;
                if (dev.Capabilities != null && dev.Capabilities.SupportedDebounceTimesMs != null && dev.Capabilities.SupportedDebounceTimesMs.Length > 0)
                    return dev.Capabilities.SupportedDebounceTimesMs;
            }
            return new int[] { 0, 1, 2, 4, 8 };
        }

        public bool IsDeviceSupportingMotionSync(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsMotionSync;
        }

        public bool IsSelectedDeviceSupportingMotionSync()
        {
            return IsDeviceSupportingMotionSync(selectedDevice);
        }

        public bool IsDeviceSupportingRippleControl(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsRippleControl;
        }

        public bool IsSelectedDeviceSupportingRippleControl()
        {
            return IsDeviceSupportingRippleControl(selectedDevice);
        }

        public bool IsDeviceSupportingAngleSnap(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null && dev.Capabilities.SupportsAngleSnap;
        }

        public bool IsSelectedDeviceSupportingAngleSnap()
        {
            return IsDeviceSupportingAngleSnap(selectedDevice);
        }

        internal bool IsAutoGameOptExpandedForSelectedDevice()
        {
            return autoGameRateEnabled || autoGameDpiEnabled ||
                   (IsSelectedDeviceSupportingCompetitiveMode() && autoGameCompModeEnabled) ||
                   (IsSelectedDeviceSupportingHyperMode() && autoGameHyperModeEnabled) ||
                   (IsSelectedDeviceSupportingSpeedClick() && autoGameSpeedClickEnabled) ||
                   (IsSelectedDeviceSupportingLod() && autoGameLodEnabled) ||
                   (IsSelectedDeviceSupportingDebounceTime() && autoGameDebounceEnabled) ||
                   (IsSelectedDeviceSupportingMotionSync() && autoGameMotionSyncEnabled) ||
                   (IsSelectedDeviceSupportingRippleControl() && autoGameRippleControlEnabled) ||
                   (IsSelectedDeviceSupportingAngleSnap() && autoGameAngleSnapEnabled);
        }

        internal static int GetHardwarePerfCardBaseHeight(bool supportsCompMode, bool supportsLod)
        {
            return GetHardwarePerfCardBaseHeight(supportsCompMode, supportsLod, false, false, false, false, false, false);
        }

        internal static int GetHardwarePerfCardBaseHeight(bool supportsCompMode, bool supportsLod, bool supportsHyperMode, bool supportsSpeedClick)
        {
            return GetHardwarePerfCardBaseHeight(supportsCompMode, supportsLod, supportsHyperMode, supportsSpeedClick, false, false, false, false);
        }

        internal static int GetHardwarePerfCardBaseHeight(bool supportsCompMode, bool supportsLod, bool supportsHyperMode, bool supportsSpeedClick,
            bool supportsDebounce, bool supportsMotionSync, bool supportsRipple, bool supportsAngleSnap)
        {
            int h = 128;
            if (supportsCompMode) h += 40;
            if (supportsLod) h += 40;
            if (supportsHyperMode) h += 52;
            if (supportsSpeedClick) h += 52;
            if (supportsDebounce) h += 52;
            if (supportsMotionSync) h += 52;
            if (supportsRipple) h += 52;
            if (supportsAngleSnap) h += 52;
            return h;
        }

        internal int GetHardwarePerfCardBaseHeightForCurrentDevice()
        {
            var dev = selectedDevice;
            if (dev != null)
            {
                if (dev.Category == DeviceCategory.Gamepad) return 168;
                if (dev.Category == DeviceCategory.Headset || dev.Category == DeviceCategory.Earbuds) return 196;
                if (dev.Category == DeviceCategory.Keyboard) return (dev.Brand == "NuPhy") ? 196 : 228;
                if (dev.Category == DeviceCategory.Dongle) return 120;
                if (IsSelectedDeviceSupportingAutoGameRate())
                {
                    return GetHardwarePerfCardBaseHeight(
                        IsSelectedDeviceSupportingCompetitiveMode(),
                        IsSelectedDeviceSupportingLod(),
                        IsSelectedDeviceSupportingHyperMode(),
                        IsSelectedDeviceSupportingSpeedClick(),
                        IsSelectedDeviceSupportingDebounceTime(),
                        IsSelectedDeviceSupportingMotionSync(),
                        IsSelectedDeviceSupportingRippleControl(),
                        IsSelectedDeviceSupportingAngleSnap());
                }
                return (dev.Category == DeviceCategory.Mouse) ? 160 : 120;
            }
            return 128;
        }

        internal static int GetGameOptCardBaseHeight(bool supportsHyperMode, bool supportsLod, bool isOptExpanded)
        {
            return GetGameOptCardBaseHeight(false, supportsHyperMode, false, supportsLod, false, false, false, false, isOptExpanded);
        }

        internal static int GetGameOptCardBaseHeight(bool supportsHyperMode, bool supportsSpeedClick, bool supportsLod, bool isOptExpanded)
        {
            return GetGameOptCardBaseHeight(false, supportsHyperMode, supportsSpeedClick, supportsLod, false, false, false, false, isOptExpanded);
        }

        internal static int GetGameOptCardBaseHeight(bool supportsCompMode, bool supportsHyperMode, bool supportsSpeedClick, bool supportsLod, bool isOptExpanded)
        {
            return GetGameOptCardBaseHeight(supportsCompMode, supportsHyperMode, supportsSpeedClick, supportsLod, false, false, false, false, isOptExpanded);
        }

        internal static int GetGameOptCardBaseHeight(bool supportsCompMode, bool supportsHyperMode, bool supportsSpeedClick, bool supportsLod,
            bool supportsDebounce, bool supportsMotionSync, bool supportsRipple, bool supportsAngleSnap, bool isOptExpanded)
        {
            if (!isOptExpanded) return 106;
            int extraCaps = (supportsCompMode ? 1 : 0) + (supportsHyperMode ? 1 : 0) + (supportsSpeedClick ? 1 : 0) + (supportsLod ? 1 : 0) +
                            (supportsDebounce ? 1 : 0) + (supportsMotionSync ? 1 : 0) + (supportsRipple ? 1 : 0) + (supportsAngleSnap ? 1 : 0);
            return 226 + extraCaps * 42;
        }

        internal int GetGameOptCardBaseHeightForCurrentDevice()
        {
            if (!IsSelectedDeviceSupportingAutoGameRate()) return 156;
            return GetGameOptCardBaseHeight(
                IsSelectedDeviceSupportingCompetitiveMode(),
                IsSelectedDeviceSupportingHyperMode(),
                IsSelectedDeviceSupportingSpeedClick(),
                IsSelectedDeviceSupportingLod(),
                IsSelectedDeviceSupportingDebounceTime(),
                IsSelectedDeviceSupportingMotionSync(),
                IsSelectedDeviceSupportingRippleControl(),
                IsSelectedDeviceSupportingAngleSnap(),
                IsAutoGameOptExpandedForSelectedDevice());
        }

        internal static int GetPerformanceCardBaseHeight(bool supportsCompMode, bool isOptExpanded)
        {
            return GetPerformanceCardBaseHeight(supportsCompMode, false, isOptExpanded);
        }

        internal static int GetPerformanceCardBaseHeight(bool supportsCompMode, bool supportsLod, bool isOptExpanded)
        {
            int extraCaps = (supportsCompMode ? 1 : 0) + (supportsLod ? 1 : 0);
            if (isOptExpanded)
            {
                return 255 + extraCaps * 74;
            }
            return 148 + extraCaps * 37;
        }

        public bool IsDeviceSupportingAutoGameRate(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse) return false;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(dev);
            return dev.Capabilities != null &&
                   (dev.Capabilities.SupportsPollingRate || dev.Capabilities.SupportsDpiStages || dev.Capabilities.SupportsDpi);
        }

        public bool IsSelectedDeviceSupportingAutoGameRate()
        {
            return IsDeviceSupportingAutoGameRate(selectedDevice);
        }

        public MouseBatteryInfo GetActiveMouseDevice()
        {
            if (selectedDevice != null && selectedDevice.Category == DeviceCategory.Mouse && IsDeviceSupportingAutoGameRate(selectedDevice))
            {
                return selectedDevice;
            }
            if (activeDevices != null)
            {
                for (int i = 0; i < activeDevices.Count; i++)
                {
                    var d = activeDevices[i];
                    if (d != null && d.Category == DeviceCategory.Mouse && IsDeviceSupportingAutoGameRate(d))
                    {
                        return d;
                    }
                }
            }
            return selectedDevice;
        }

        private void ApplyAccentThemeColor(Color accent)
        {
            if (accent.IsEmpty) accent = Color.FromArgb(0, 230, 118);

            // 1. 性能卡片全部按钮与复选框
            if (btnDpiStages != null)
            {
                for (int i = 0; i < btnDpiStages.Length; i++)
                {
                    if (btnDpiStages[i] != null) btnDpiStages[i].AccentColor = accent;
                }
            }
            if (btnRates != null)
            {
                for (int i = 0; i < btnRates.Length; i++)
                {
                    if (btnRates[i] != null) btnRates[i].AccentColor = accent;
                }
            }
            if (btnGameDpiStages != null)
            {
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null) btnGameDpiStages[i].AccentColor = accent;
                }
            }
            if (btnGameRates != null)
            {
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (btnGameRates[i] != null) btnGameRates[i].AccentColor = accent;
                }
            }
            if (btnCompModeOff != null) btnCompModeOff.AccentColor = accent;
            if (btnCompModeOn != null) btnCompModeOn.AccentColor = accent;
            if (btnGameCompOff != null) btnGameCompOff.AccentColor = accent;
            if (btnGameCompOn != null) btnGameCompOn.AccentColor = accent;
            if (chkHyperMode != null) chkHyperMode.AccentColor = accent;
            if (chkSpeedClickSlot1 != null) chkSpeedClickSlot1.AccentColor = accent;
            if (chkSpeedClickSlot2 != null) chkSpeedClickSlot2.AccentColor = accent;
            if (btnGameHyperOff != null) btnGameHyperOff.AccentColor = accent;
            if (btnGameHyperOn != null) btnGameHyperOn.AccentColor = accent;
            if (chkGameSpeedClickSlot1 != null) chkGameSpeedClickSlot1.AccentColor = accent;
            if (chkGameSpeedClickSlot2 != null) chkGameSpeedClickSlot2.AccentColor = accent;
            if (btnLodOptions != null)
            {
                for (int i = 0; i < btnLodOptions.Length; i++)
                {
                    if (btnLodOptions[i] != null) btnLodOptions[i].AccentColor = accent;
                }
            }
            if (btnGameLodOptions != null)
            {
                for (int i = 0; i < btnGameLodOptions.Length; i++)
                {
                    if (btnGameLodOptions[i] != null) btnGameLodOptions[i].AccentColor = accent;
                }
            }
            if (btnDebounceOptions != null)
            {
                for (int i = 0; i < btnDebounceOptions.Length; i++)
                {
                    if (btnDebounceOptions[i] != null) btnDebounceOptions[i].AccentColor = accent;
                }
            }
            if (chkMotionSync != null) chkMotionSync.AccentColor = accent;
            if (chkRippleControl != null) chkRippleControl.AccentColor = accent;
            if (chkAngleSnap != null) chkAngleSnap.AccentColor = accent;
            if (btnGameDebounceOptions != null)
            {
                for (int i = 0; i < btnGameDebounceOptions.Length; i++)
                {
                    if (btnGameDebounceOptions[i] != null) btnGameDebounceOptions[i].AccentColor = accent;
                }
            }
            if (btnGameMotionSyncOff != null) btnGameMotionSyncOff.AccentColor = accent;
            if (btnGameMotionSyncOn != null) btnGameMotionSyncOn.AccentColor = accent;
            if (btnGameRippleOff != null) btnGameRippleOff.AccentColor = accent;
            if (btnGameRippleOn != null) btnGameRippleOn.AccentColor = accent;
            if (btnGameAngleSnapOff != null) btnGameAngleSnapOff.AccentColor = accent;
            if (btnGameAngleSnapOn != null) btnGameAngleSnapOn.AccentColor = accent;
            if (btnManageGames != null)
            {
                btnManageGames.TextColor = UiTheme.GetReadableTextAccent(accent);
                btnManageGames.Invalidate();
            }

            if (openMouseSidebar != null) openMouseSidebar.AccentColor = accent;
            if (openMouseTabWell != null) openMouseTabWell.AccentColor = accent;
            if (openMouseSetupHero != null) openMouseSetupHero.AccentColor = accent;
            if (openMouseThemePicker != null) openMouseThemePicker.AccentColor = accent;

            if (hyperTabBar != null)
            {
                hyperTabBar.AccentColor = accent;
            }

            if (chkAutoGameOpt != null) chkAutoGameOpt.AccentColor = accent;
            if (chkAutoGameDpi != null) chkAutoGameDpi.AccentColor = accent;
            if (chkAutoGameRate != null) chkAutoGameRate.AccentColor = accent;
            if (chkAutoGameCompMode != null) chkAutoGameCompMode.AccentColor = accent;
            if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.AccentColor = accent;
            if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.AccentColor = accent;
            if (chkAutoGameLod != null) chkAutoGameLod.AccentColor = accent;
            if (chkAutoGameDebounce != null) chkAutoGameDebounce.AccentColor = accent;
            if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.AccentColor = accent;
            if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.AccentColor = accent;
            if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.AccentColor = accent;
            if (chkNotifyOsd != null) chkNotifyOsd.AccentColor = accent;
            if (chkNotifyToast != null) chkNotifyToast.AccentColor = accent;
            if (chkNotifySound != null) chkNotifySound.AccentColor = accent;

            // 2. 设置与偏好卡片全部按钮与复选框
            if (btnThemeDark != null) btnThemeDark.AccentColor = accent;
            if (btnThemeLight != null) btnThemeLight.AccentColor = accent;
            if (btnStyleCapsule != null) btnStyleCapsule.AccentColor = accent;
            if (btnStyleNum != null) btnStyleNum.AccentColor = accent;
            if (btnStylePureNum != null) btnStylePureNum.AccentColor = accent;
            if (btnInt30s != null) btnInt30s.AccentColor = accent;
            if (btnInt1m != null) btnInt1m.AccentColor = accent;
            if (btnInt5m != null) btnInt5m.AccentColor = accent;
            if (btnOsdStyleCapsule != null) btnOsdStyleCapsule.AccentColor = accent;
            if (btnOsdStyleGauge != null) btnOsdStyleGauge.AccentColor = accent;
            if (btnOsdStyleCompact != null) btnOsdStyleCompact.AccentColor = accent;
            if (btnZoomSmall != null) btnZoomSmall.AccentColor = accent;
            if (btnZoomMedium != null) btnZoomMedium.AccentColor = accent;
            if (btnZoomLarge != null) btnZoomLarge.AccentColor = accent;
            if (btnZoomReset != null) btnZoomReset.AccentColor = accent;
            if (btnLangZh != null) btnLangZh.AccentColor = accent;
            if (btnLangEn != null) btnLangEn.AccentColor = accent;

            if (chkAutoStart != null) chkAutoStart.AccentColor = accent;
            if (chkAutoStartShowUI != null) chkAutoStartShowUI.AccentColor = accent;
            if (chkLowAlert != null) chkLowAlert.AccentColor = accent;
            if (chkDpiOsd != null) chkDpiOsd.AccentColor = accent;

            // 3. 底部「立即刷新」主按钮跟随主界面主题色（自动按亮度适配深/浅文字对比度）
            if (btnRefresh != null)
            {
                bool bright = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) > 145.0;
                btnRefresh.NormalColor = accent;
                btnRefresh.HoverColor = ControlPaint.Light(accent, 0.15f);
                btnRefresh.PressedColor = ControlPaint.Dark(accent, 0.12f);
                btnRefresh.BorderColor = accent;
                btnRefresh.TextColor = bright ? Color.FromArgb(10, 24, 15) : Color.White;
                btnRefresh.Invalidate();
            }
        }

        private void UpdatePerformanceCardHeightForCurrentDevice()
        {
            var dev = selectedDevice;
            if (dev != null && IsSelectedDeviceSupportingAutoGameRate())
            {
                int targetPerfH = (int)(GetHardwarePerfCardBaseHeightForCurrentDevice() * dpiScale);
                RelayoutPerformanceControls();
                RelayoutActiveDevicePerformanceControls();
                SetGameRateControlsVisibility(IsAutoGameOptExpandedForSelectedDevice());
                AdjustPerformanceCardHeight(targetPerfH);
            }
        }

        private void UpdateManageGamesButtonText()
        {
            if (btnManageGames != null)
            {
                btnManageGames.Text = "🎮 " + string.Format(Localization.Get("game.manage_fmt"), monitoredGameProcesses.Count);
            }
        }

        public void SetUiLanguage(AppLanguage lang)
        {
            Localization.SetLanguage(lang, !IsConfigSaveDisabledForTesting());
            ApplyLocalization();
        }

        public void ApplyLocalization()
        {
            bool isEn = Localization.IsEnglish;
            if (btnLangZh != null) btnLangZh.Selected = !isEn;
            if (btnLangEn != null) btnLangEn.Selected = isEn;

            if (btnPersonalize != null) btnPersonalize.Text = Localization.T("外观配色", "Style");
            if (btnRefresh != null) btnRefresh.Text = Localization.Get("hdr.refresh");
            if (btnHideToTray != null) btnHideToTray.Text = Localization.Get("hdr.tray");

            if (lblPageTitle != null)
            {
                if (activeMainTab == 1) lblPageTitle.Text = Localization.Get("hdr.games_title");
                else if (activeMainTab == 2) lblPageTitle.Text = Localization.Get("hdr.settings_title");
            }
            if (lblPageSub != null)
            {
                if (activeMainTab == 1) lblPageSub.Text = Localization.Get("hdr.games_sub");
                else if (activeMainTab == 2) lblPageSub.Text = Localization.Get("hdr.settings_sub");
            }

            if (lblBatteryCardTitle != null) lblBatteryCardTitle.Text = Localization.T("电池与连接遥测", "Battery & Telemetry");
            if (lblBatteryCardHint != null) lblBatteryCardHint.Text = Localization.T("提示：点击左侧设备列表秒切外设；点击顶部设备名称或「外观配色」可自定义专属主题色", "Tip: Click devices on the left to switch; click Style to customize accent color");

            if (lblPerfTitle != null) lblPerfTitle.Text = Localization.T("鼠标性能与传感器调节", "Sensor & Performance Tuning");
            if (lblDpiTitle != null) lblDpiTitle.Text = Localization.Get("perf.dpi");
            if (lblRateTitle != null) lblRateTitle.Text = Localization.Get("perf.polling");
            if (lblCompModeTitle != null) lblCompModeTitle.Text = Localization.Get("perf.comp");
            if (btnCompModeOff != null) btnCompModeOff.Text = Localization.T("标准模式", "Standard");
            if (btnCompModeOn != null) btnCompModeOn.Text = Localization.T("⚡ 竞技开启 (≥20K)", "⚡ Comp On (≥20K)");
            if (lblLodTitle != null) lblLodTitle.Text = Localization.Get("perf.lod");

            if (lblHyperModeTitle != null) lblHyperModeTitle.Text = Localization.Get("perf.hyper_title");
            if (lblHyperModeSub != null) lblHyperModeSub.Text = Localization.Get("perf.hyper_sub");
            if (lblSpeedClickTitle != null) lblSpeedClickTitle.Text = Localization.Get("perf.sc_title");
            if (lblSpeedClickSub != null) lblSpeedClickSub.Text = Localization.Get("perf.sc_sub");
            if (chkSpeedClickSlot1 != null) chkSpeedClickSlot1.Text = Localization.Get("perf.sc_slot1");
            if (chkSpeedClickSlot2 != null) chkSpeedClickSlot2.Text = Localization.Get("perf.sc_slot2");

            if (lblDebounceTitle != null) lblDebounceTitle.Text = Localization.Get("perf.debounce_title");
            if (lblDebounceSub != null) lblDebounceSub.Text = Localization.Get("perf.debounce_sub");
            if (lblMotionSyncTitle != null) lblMotionSyncTitle.Text = Localization.Get("perf.motion_title");
            if (lblMotionSyncSub != null) lblMotionSyncSub.Text = Localization.Get("perf.motion_sub");
            if (lblRippleControlTitle != null) lblRippleControlTitle.Text = Localization.Get("perf.ripple_title");
            if (lblRippleControlSub != null) lblRippleControlSub.Text = Localization.Get("perf.ripple_sub");
            if (lblAngleSnapTitle != null) lblAngleSnapTitle.Text = Localization.Get("perf.angle_title");
            if (lblAngleSnapSub != null) lblAngleSnapSub.Text = Localization.Get("perf.angle_sub");

            // Game Link Page
            if (lblGameOptTitle != null) lblGameOptTitle.Text = Localization.Get("game.card_title");
            if (lblGameOptSub != null) lblGameOptSub.Text = Localization.Get("game.card_sub");
            if (lblGameOptEmpty != null) lblGameOptEmpty.Text = Localization.T("当前选中设备不支持游戏联动\n切换至支持的鼠标即可配置全屏游戏自动切换", "Selected device does not support Game Link.\nSelect a supported mouse to configure auto profiles.");
            if (chkAutoGameOpt != null) chkAutoGameOpt.Text = Localization.T("全屏游戏自动优化", "Auto Game Profile");
            UpdateManageGamesButtonText();
            if (chkAutoGameDpi != null) chkAutoGameDpi.Text = Localization.Get("game.dpi");
            if (chkAutoGameRate != null) chkAutoGameRate.Text = Localization.Get("game.polling");
            if (chkAutoGameCompMode != null) chkAutoGameCompMode.Text = Localization.Get("game.comp");
            if (btnGameCompOff != null) btnGameCompOff.Text = Localization.Get("perf.comp_off");
            if (btnGameCompOn != null) btnGameCompOn.Text = Localization.Get("perf.comp_on");
            if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Text = Localization.Get("game.hyper");
            if (btnGameHyperOff != null) btnGameHyperOff.Text = Localization.Get("common.off");
            if (btnGameHyperOn != null) btnGameHyperOn.Text = Localization.Get("common.on");
            if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Text = Localization.Get("game.sc");
            if (chkGameSpeedClickSlot1 != null) chkGameSpeedClickSlot1.Text = Localization.Get("perf.sc_slot1");
            if (chkGameSpeedClickSlot2 != null) chkGameSpeedClickSlot2.Text = Localization.Get("perf.sc_slot2");
            if (chkAutoGameLod != null) chkAutoGameLod.Text = Localization.Get("game.lod");
            if (chkAutoGameDebounce != null) chkAutoGameDebounce.Text = Localization.Get("game.debounce");
            if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.Text = Localization.Get("game.motion");
            if (btnGameMotionSyncOff != null) btnGameMotionSyncOff.Text = Localization.Get("common.off");
            if (btnGameMotionSyncOn != null) btnGameMotionSyncOn.Text = Localization.Get("common.on");
            if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.Text = Localization.Get("game.ripple");
            if (btnGameRippleOff != null) btnGameRippleOff.Text = Localization.Get("common.off");
            if (btnGameRippleOn != null) btnGameRippleOn.Text = Localization.Get("common.on");
            if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.Text = Localization.Get("game.angle");
            if (btnGameAngleSnapOff != null) btnGameAngleSnapOff.Text = Localization.Get("common.off");
            if (btnGameAngleSnapOn != null) btnGameAngleSnapOn.Text = Localization.Get("common.on");
            if (lblNotifyModeTitle != null) lblNotifyModeTitle.Text = Localization.Get("game.notify");
            if (chkNotifyOsd != null) chkNotifyOsd.Text = Localization.Get("game.notify_osd");
            if (chkNotifyToast != null) chkNotifyToast.Text = Localization.Get("game.notify_toast");
            if (chkNotifySound != null) chkNotifySound.Text = Localization.Get("game.notify_chime");

            // Settings Page
            if (lblThemeCardTitle != null) lblThemeCardTitle.Text = Localization.Get("set.theme_title");
            if (lblThemeCardSub != null) lblThemeCardSub.Text = Localization.T("Mono / OLED / Light · 单设备自定义颜色仍可自动同步", "Mono / OLED / Light · Per-device accents auto-sync");
            if (lblSettingsTitle != null) lblSettingsTitle.Text = Localization.T("托盘、浮窗与系统偏好", "Tray, OSD & Preferences");
            if (lblStyleTitle != null) lblStyleTitle.Text = Localization.T("托盘图标样式", "Tray Style");
            if (btnStyleCapsule != null) btnStyleCapsule.Text = Localization.T("胶囊电池", "Capsule");
            if (btnStyleNum != null) btnStyleNum.Text = Localization.T("数字能量", "Badge");
            if (btnStylePureNum != null) btnStylePureNum.Text = Localization.T("纯数字", "Digits");
            if (lblIntervalTitle != null) lblIntervalTitle.Text = Localization.T("自动刷新频率", "Poll Interval");
            if (btnInt30s != null) btnInt30s.Text = Localization.T("30 秒", "30s");
            if (btnInt1m != null) btnInt1m.Text = Localization.T("1 分钟", "1 min");
            if (btnInt5m != null) btnInt5m.Text = Localization.T("5 分钟", "5 min");
            if (lblOsdStyleTitle != null) lblOsdStyleTitle.Text = Localization.T("DPI 浮窗样式", "OSD Style");
            if (btnOsdStyleCapsule != null) btnOsdStyleCapsule.Text = Localization.T("经典胶囊", "Capsule");
            if (btnOsdStyleGauge != null) btnOsdStyleGauge.Text = Localization.T("极客仪表", "Gauge");
            if (btnOsdStyleCompact != null) btnOsdStyleCompact.Text = Localization.T("极简数值", "Compact");
            if (lblZoomTitle != null) lblZoomTitle.Text = Localization.Get("set.scale_title");
            if (btnZoomSmall != null) btnZoomSmall.Text = Localization.T("小 80%", "80%");
            if (btnZoomMedium != null) btnZoomMedium.Text = Localization.T("中 90%", "90%");
            if (btnZoomLarge != null) btnZoomLarge.Text = Localization.T("大 115%", "115%");
            if (lblSettingsLangTitle != null) lblSettingsLangTitle.Text = Localization.Get("set.lang_title");
            if (chkAutoStart != null) chkAutoStart.Text = Localization.T("开机自动启动", "Launch at Startup");
            if (chkAutoStartShowUI != null) chkAutoStartShowUI.Text = Localization.T("开机弹出主窗口", "Show Window on Startup");
            if (chkLowAlert != null) chkLowAlert.Text = Localization.T("低电量提醒 (≤20%)", "Low Battery Alert (≤20%)");
            if (chkDpiOsd != null) chkDpiOsd.Text = Localization.T("DPI 切换屏幕提示 (OSD)", "DPI Switch OSD");

            RelayoutPerformanceControls();
            UpdatePollingRateDisplayStates();
            UpdateOpenMouseHeroData();
            if (lblBreadcrumb != null)
            {
                string brandTxt = (selectedDevice != null && !string.IsNullOrEmpty(selectedDevice.Brand))
                    ? selectedDevice.Brand
                    : Localization.T("正在检测", "Detecting");
                lblBreadcrumb.Text = Localization.Get("nav.devices") + "  ›  " + brandTxt;
            }
            if (lblUpdateTime != null && selectedDevice != null)
            {
                string ts = (selectedDevice.LastUpdated != DateTime.MinValue) ? selectedDevice.LastUpdated.ToString("HH:mm:ss") : "--:--:--";
                lblUpdateTime.Text = Localization.T("最后同步: ", "Last Sync: ") + ts;
            }
            if (openMouseSidebar != null) openMouseSidebar.Invalidate();
            if (openMouseTabWell != null) openMouseTabWell.Invalidate();
            if (openMouseSetupHero != null) openMouseSetupHero.Invalidate();
            if (openMouseThemePicker != null) openMouseThemePicker.Invalidate();
            this.Invalidate(true);
        }

        private void OpenDpiManagementDialog()
        {
            var curDev = selectedDevice;
            if (curDev == null || curDev.SupportsDpiWrite == false) return;
            if (!IsDeviceSupportingAutoGameRate(curDev)) return;
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(curDev);

            int curStage = curDev.DpiStage > 0 ? curDev.DpiStage : 1;
            int[] stagesX = (curDev.DpiStages != null && curDev.DpiStages.Length > 0) ? curDev.DpiStages : dpiStageList.ToArray();
            int[] stagesY = (curDev.DpiStagesY != null && curDev.DpiStagesY.Length == stagesX.Length) ? curDev.DpiStagesY : stagesX;
            bool isXy = curDev.IsXyIndependent;
            double xyRatio = (curDev.XyRatio > 0) ? curDev.XyRatio : 1.0;
            string devName = !string.IsNullOrEmpty(curDev.DisplayName) ? curDev.DisplayName : ((curDev.Brand ?? "Gaming") + " Mouse");

            int minDpi = (curDev.Capabilities != null && curDev.Capabilities.MinDpi > 0) ? curDev.Capabilities.MinDpi : 50;
            int maxDpi = (curDev.Capabilities != null && curDev.Capabilities.MaxDpi > 0) ? curDev.Capabilities.MaxDpi : 26000;
            int step = (curDev.Capabilities != null && curDev.Capabilities.DpiStep > 0) ? curDev.Capabilities.DpiStep : 50;
            string sensorDesc = (curDev.Capabilities != null && !string.IsNullOrEmpty(curDev.Capabilities.SensorDescription))
                ? curDev.Capabilities.SensorDescription
                : string.Format("{0} 高精度光学传感器 (最高 {1:N0} DPI)", curDev.Brand ?? "电竞", maxDpi);

            var cap = new RazerDeviceHelper.RazerDpiCapability
            {
                MinDpi = minDpi,
                MaxDpi = maxDpi,
                Step = step,
                Description = sensorDesc
            };

            using (var dlg = new DpiManagementDialog(devName, stagesX, stagesY, isXy, xyRatio, curStage, cap, this.dpiScale))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    int[] newStagesX = dlg.Stages;
                    int[] newStagesY = dlg.StagesY;
                    if (newStagesX == null || newStagesX.Length == 0) return;
                    if (newStagesY == null || newStagesY.Length != newStagesX.Length) newStagesY = newStagesX;

                    int activeStage = Math.Max(1, Math.Min(dlg.ActiveStage, newStagesX.Length));
                    int activeDpiX = newStagesX[activeStage - 1];
                    int activeDpiY = newStagesY[activeStage - 1];
                    bool newIsXy = dlg.IsXyIndependent;
                    double newRatio = dlg.XyRatio;

                    // 1. Immediately apply to in-memory state on UI thread
                    dpiStageList = new List<int>(newStagesX);
                    dpiStageValues = newStagesX;
                    SaveCustomDpiStages();

                    if (curDev != null)
                    {
                        curDev.DpiStages = newStagesX;
                        curDev.DpiStagesY = newStagesY;
                        curDev.IsXyIndependent = newIsXy;
                        curDev.XyRatio = newRatio;
                        curDev.DpiStageCount = newStagesX.Length;
                        curDev.DpiStage = activeStage;
                        curDev.Dpi = activeDpiX;
                        curDev.DpiY = activeDpiY;
                    }

                    // 2. Immediately relayout, re-render and highlight main form DPI buttons
                    RelayoutDpiButtons();
                    HighlightDpiStage(activeStage);
                    UpdatePollingRateDisplayStates();
                    UpdateStatusDisplay();

                    string targetDevId = curDev != null ? curDev.DeviceId : null;
                    string devBrand = curDev != null ? curDev.Brand : "Razer";
                    SuppressDpiMonitoring(1500);
                    SyncMonitoredDpiState(activeDpiX, activeStage, targetDevId);

                    if (dpiOsdEnabled && osdForm != null && (DateTime.Now - lastGameOptOsdTime).TotalMilliseconds >= 2500)
                    {
                        osdForm.ShowDpi(activeDpiX, activeDpiY, activeStage, newStagesX.Length, devBrand);
                    }

                    // 3. Persist to hardware in background thread via unified HardwareCommandBus
                    new Thread(() => {
                        SuppressDpiMonitoring(2000);
                        HardwareCommandBus.UpdateHardwareStages(curDev, activeStage, newStagesX, newStagesY);
                    }) { IsBackground = true }.Start();
                }
            }
        }

        private void SaveCustomDpiStages()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(ConfigRegistryKey))
                {
                    if (key != null)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < dpiStageList.Count; i++)
                        {
                            if (i > 0) sb.Append(",");
                            sb.Append(dpiStageList[i]);
                        }
                        key.SetValue("CustomDpiStages", sb.ToString());
                    }
                }
            }
            catch { }
        }

        private void OpenPollingRateManagementDialog()
        {
            var curDev = selectedDevice;
            if (curDev == null) return;

            string devName = !string.IsNullOrEmpty(curDev.DisplayName) ? curDev.DisplayName : (curDev.Brand + " 鼠标");
            // 严格按设备实际上报的回报率创建选项，不补全表。
            int[] supported = (curDev.SupportedPollingRates != null && curDev.SupportedPollingRates.Length > 0)
                ? curDev.SupportedPollingRates
                : ((curDev.PollingRate > 0) ? new int[] { curDev.PollingRate } : new int[0]);
            if (supported.Length == 0) return;

            int[] activeSelected = (pollingRateValues != null && pollingRateValues.Length > 0)
                ? pollingRateValues
                : supported;

            // 读不到就不编造 1000 Hz。
            int curHz = curDev.PollingRate > 0 ? curDev.PollingRate : (supported.Length > 0 ? supported[0] : 0);
            using (var dlg = new PollingRateManagementDialog(devName, supported, activeSelected, curHz, dpiScale))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    int[] newSelected = dlg.SelectedRates;
                    if (newSelected != null && newSelected.Length > 0)
                    {
                        if (newSelected.Length > 5)
                        {
                            List<int> clamp5 = new List<int>(newSelected);
                            clamp5.Sort();
                            while (clamp5.Count > 5) clamp5.RemoveAt(0);
                            newSelected = clamp5.ToArray();
                        }
                        pollingRateValues = newSelected;
                        SaveCustomPollingRates(curDev.DeviceId, newSelected);

                        // 档位变更后电竞回报率同步联动：若当前电竞回报率不在新档位列表中，自动吸附到最高档
                        if (Array.IndexOf(newSelected, gamePollingRate) == -1)
                        {
                            gamePollingRate = newSelected[newSelected.Length - 1];
                            SaveConfig();
                        }
                        // 若当前桌面回报率不在新档位列表中，自动吸附到第一档
                        if (Array.IndexOf(newSelected, desktopPollingRate) == -1)
                        {
                            desktopPollingRate = newSelected[0];
                            SaveConfig();
                        }

                        RelayoutPerformanceControls();
                RelayoutActiveDevicePerformanceControls();
                        SetGameRateControlsVisibility(autoGameRateEnabled);

                        curHz = curDev.PollingRate > 0 ? curDev.PollingRate : (newSelected.Length > 0 ? newSelected[0] : 0);
                        UpdateDesktopRateButtonSelection(curHz);
                        UpdateGameRateButtonSelection(gamePollingRate);
                        UpdatePollingRateDisplayStates();
                        UpdateStatusDisplay();
                    }
                }
            }
        }

        private int[] GetDefaultActivePollingRates(int[] supported)
        {
            if (supported == null || supported.Length == 0)
            {
                return new int[] { 1000 };
            }

            List<int> sorted = new List<int>();
            for (int i = 0; i < supported.Length; i++)
            {
                if (supported[i] > 0 && !sorted.Contains(supported[i]))
                {
                    sorted.Add(supported[i]);
                }
            }
            sorted.Sort();

            if (sorted.Count <= 4)
            {
                return sorted.ToArray();
            }

            // 如果超过4个档位，则将最高的4档显示出来，低档位则放在配置列表内，使用户可配置
            int skipCount = sorted.Count - 4;
            List<int> top4 = new List<int>();
            for (int i = skipCount; i < sorted.Count; i++)
            {
                top4.Add(sorted[i]);
            }
            return top4.ToArray();
        }

        private void SaveCustomPollingRates(string devId, int[] rates)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(ConfigRegistryKey + @"\CustomPollingRates"))
                {
                    if (key != null && rates != null && rates.Length > 0)
                    {
                        List<string> strList = new List<string>();
                        for (int i = 0; i < rates.Length; i++) strList.Add(rates[i].ToString());
                        string s = string.Join(",", strList.ToArray());
                        string k = string.IsNullOrEmpty(devId) ? "Default" : devId.Replace("\\", "_").Replace("/", "_");
                        key.SetValue(k, s);
                    }
                }
            }
            catch { }
        }

        private int[] LoadCustomPollingRates(string devId, int[] fallbackRates)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(ConfigRegistryKey + @"\CustomPollingRates"))
                {
                    if (key != null)
                    {
                        string k = string.IsNullOrEmpty(devId) ? "Default" : devId.Replace("\\", "_").Replace("/", "_");
                        object val = key.GetValue(k);
                        if (val != null)
                        {
                            string str = val.ToString();
                            string[] parts = str.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                            List<int> list = new List<int>();
                            for (int i = 0; i < parts.Length; i++)
                            {
                                int v;
                                if (int.TryParse(parts[i].Trim(), out v) && v > 0)
                                {
                                    list.Add(v);
                                }
                            }
                            if (list.Count > 0)
                            {
                                list.Sort();
                                while (list.Count > 5)
                                {
                                    list.RemoveAt(0); // 最多 5 档快捷显示，裁剪超额低档位
                                }
                                return list.ToArray();
                            }
                        }
                    }
                }
            }
            catch { }
            return fallbackRates;
        }

        private void OpenGameProcessManager()
        {
            var curDev = GetActiveMouseDevice();
            int[] dpis = dpiStageValues;
            int[] rates = (curDev != null && curDev.Capabilities != null && curDev.Capabilities.SupportedPollingRates != null)
                ? curDev.Capabilities.SupportedPollingRates
                : new int[] { 125, 500, 1000, 2000, 4000, 8000 };

            var dlg = new GameProcessManagerForm(dpiScale, monitoredGameProcesses, fallbackFullscreenEnabled, gameOptMode,
                gameProfiles, dpis, rates, (updatedList, fb, mode, updatedProfiles) => {
                monitoredGameProcesses = new List<string>(updatedList);
                fallbackFullscreenEnabled = fb;
                gameOptMode = mode;
                if (updatedProfiles != null)
                {
                    gameProfiles = new Dictionary<string, GameProfile>(updatedProfiles, StringComparer.OrdinalIgnoreCase);
                }
                SaveConfig();
                UpdateManageGamesButtonText();
            });
            dlg.SupportsCompetitiveMode = IsDeviceSupportingCompetitiveMode(curDev);
            dlg.SupportsHyperMode = IsDeviceSupportingHyperMode(curDev);
            dlg.SupportsSpeedClick = IsDeviceSupportingSpeedClick(curDev);
            dlg.SupportedLodTenthsMm = IsDeviceSupportingLod(curDev) ? GetSupportedLodOptionsForDevice(curDev) : null;
            dlg.SupportsDebounceTime = IsDeviceSupportingDebounceTime(curDev);
            dlg.SupportedDebounceTimesMs = IsDeviceSupportingDebounceTime(curDev) ? GetSupportedDebounceTimesForDevice(curDev) : null;
            dlg.SupportsMotionSync = IsDeviceSupportingMotionSync(curDev);
            dlg.SupportsRippleControl = IsDeviceSupportingRippleControl(curDev);
            dlg.SupportsAngleSnap = IsDeviceSupportingAngleSnap(curDev);
            dlg.ShowDialog(this);
        }

        private void OpenPriorityManager()
        {
            var priorityDevices = DeviceManager.GetAllKnownDevicesForPriority(activeDevices);
            using (var form = new DevicePriorityForm(priorityDevices, dpiScale))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    var prioList = DeviceManager.GetPriorityList();
                    activeDevices.Sort(delegate(MouseBatteryInfo a, MouseBatteryInfo b)
                    {
                        int ia = DeviceManager.FindPriorityIndex(prioList, a.DeviceId);
                        int ib = DeviceManager.FindPriorityIndex(prioList, b.DeviceId);
                        if (ia < 0) ia = 9999;
                        if (ib < 0) ib = 9999;
                        return ia.CompareTo(ib);
                    });
                    for (int i = 0; i < activeDevices.Count; i++) activeDevices[i].PriorityIndex = i + 1;

                    multiTrayMaxCount = form.ResultMultiTrayMaxCount;
                    ConfigManager.SetMultiTrayMaxCount(multiTrayMaxCount);
                    SetMultiTrayEnabled(form.ResultMultiTrayEnabled, true);
                }
                activeDevices.RemoveAll(d => DeviceManager.IsDeviceHidden(d.DeviceId) || (!string.IsNullOrEmpty(d.HardwareFingerprint) && DeviceManager.IsDeviceHidden(d.HardwareFingerprint)));
                DeviceManager.ApplyDeviceAppearances(activeDevices);
                if (lastInfo != null) DeviceManager.ApplyDeviceAppearances(new List<MouseBatteryInfo> { lastInfo });
                if (selectedDevice != null && selectedDevice != lastInfo) DeviceManager.ApplyDeviceAppearances(new List<MouseBatteryInfo> { selectedDevice });
                UpdateDeviceTabsUI();
                if (selectedDevice != null) UpdateUI(selectedDevice, false);
                RefreshBatteryStatus(false);
                if (multiTrayEnabled) RefreshMultiTrayHost();
            }
        }

        private void OpenAddDeviceWizard()
        {
            activeDevices.RemoveAll(d => DeviceManager.IsDeviceHidden(d.DeviceId) || (!string.IsNullOrEmpty(d.HardwareFingerprint) && DeviceManager.IsDeviceHidden(d.HardwareFingerprint)));
            using (var form = new AddDeviceWizardForm(activeDevices, dpiScale))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    RefreshBatteryStatus(true);
                    if (!string.IsNullOrEmpty(form.AddedDeviceId))
                    {
                        SelectDevice(form.AddedDeviceId);
                    }
                }
            }
        }

        private void OpenAboutForm()
        {
            float rec = GetRecommendedDefaultScale();
            float userZoomRatio = (rec > 0.01f) ? (this.dpiScale / rec) : 1.0f;
            using (AboutForm form = new AboutForm(userZoomRatio))
            {
                form.ChildDialogScale = this.dpiScale;
                form.ShowDialog(this);
            }
        }

        private void TriggerManualUpdateCheck()
        {
            // 已移除检查更新功能
        }

        private void StartPeriodicUpdateCheck()
        {
            // 已移除开机与后台自动检查更新功能
        }

        public List<MouseBatteryInfo> GetDeviceSwitcherDevices()
        {
            var known = DeviceManager.GetAllKnownDevicesForPriority(activeDevices);
            if (known == null) known = new List<MouseBatteryInfo>();
            DeviceManager.ApplyDeviceAppearances(known);
            return known;
        }

        private void ToggleDeviceSwitcherFlyout()
        {
            var switcherDevices = GetDeviceSwitcherDevices();
            if (switcherDevices == null || switcherDevices.Count == 0 || focusDeviceSelector == null) return;

            // Debounce toggle if clicked while flyout was closing
            if ((DateTime.Now - lastFlyoutCloseTime).TotalMilliseconds < 250)
            {
                return;
            }

            if (switcherFlyout != null && !switcherFlyout.IsDisposed && switcherFlyout.Visible)
            {
                switcherFlyout.Close();
                switcherFlyout = null;
                return;
            }

            switcherFlyout = new ModernDeviceSwitcherFlyout(dpiScale);
            switcherFlyout.Devices = switcherDevices;
            switcherFlyout.SelectedDevice = this.selectedDevice;
            switcherFlyout.OnSelectDevice = (d) => {
                SelectDeviceView(d);
            };

            int padX = (int)(18 * dpiScale);
            int cardW = this.ClientSize.Width - (padX * 2);
            switcherFlyout.CalcSize(cardW);

            Point pt = this.PointToScreen(new Point(padX, (int)(12 * dpiScale) + (int)(38 * dpiScale) + (int)(4 * dpiScale)));
            switcherFlyout.Location = pt;
            switcherFlyout.FormClosed += (s, e) => {
                lastFlyoutCloseTime = DateTime.Now;
                switcherFlyout = null;
            };
            switcherFlyout.Show(this);
        }

        private void ShowDeviceSwitcherMenu()
        {
            ToggleDeviceSwitcherFlyout();
        }

        private void RenameCurrentDevice()
        {
            OpenPersonalizeDialogForCurrentDevice();
        }

        public void OpenPersonalizeDialogForCurrentDevice()
        {
            var targetDev = selectedDevice ?? lastInfo;
            if (targetDev == null) return;

            using (var dlg = new DevicePersonalizeDialog(
                targetDev.DeviceName,
                targetDev.CustomName,
                targetDev.DefaultBrandColor,
                targetDev.CustomThemeColorHex,
                targetDev.CustomTrayColorHex,
                targetDev.LinkTrayColorToTheme,
                this.dpiScale))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    DeviceManager.SaveDeviceAppearance(
                        targetDev,
                        dlg.ResultCustomName,
                        dlg.ResultThemeColorHex,
                        dlg.ResultTrayColorHex,
                        dlg.ResultLinkTrayColorToTheme);

                    if (activeDevices != null)
                    {
                        DeviceManager.ApplyDeviceAppearances(activeDevices);
                    }
                    var syncList = new List<MouseBatteryInfo>();
                    syncList.Add(targetDev);
                    if (lastInfo != null && lastInfo != targetDev) syncList.Add(lastInfo);
                    if (selectedDevice != null && selectedDevice != targetDev && selectedDevice != lastInfo) syncList.Add(selectedDevice);
                    DeviceManager.ApplyDeviceAppearances(syncList);

                    if (lblDeviceName != null) lblDeviceName.Text = targetDev.DisplayName;
                    UpdateStatusDisplay();
                    UpdateDeviceTabsUI();
                    UpdateUI(targetDev, false);
                    UpdateTrayDeviceMenuItems();
                    if (multiTrayEnabled)
                    {
                        RefreshMultiTrayHost();
                    }
                    else if (lastInfo != null)
                    {
                        UpdateTrayIcon(lastInfo.BatteryPercent, lastInfo.IsCharging, lastInfo.IsConnected, lastInfo.IsSleeping, lastInfo.TrayAccentColor);
                    }
                }
            }
        }

        internal void ApplyDpiScaleToControls()
        {
            this.SuspendLayout();
            try
            {
                DpiScaleHelper.ApplyScaledFontsToControlTree(this, dpiScale, systemDpiScale);
                if (cardBattery != null) cardBattery.SuspendLayout();
                if (cardPerformance != null) cardPerformance.SuspendLayout();
                if (cardGameOpt != null) cardGameOpt.SuspendLayout();
                if (cardThemeSettings != null) cardThemeSettings.SuspendLayout();
                if (cardSettings != null) cardSettings.SuspendLayout();

                int baseW = (int)(880 * dpiScale);
                int baseH = (int)(580 * dpiScale);
                int sideW = (int)((sidebarCollapsed ? 60 : 214) * dpiScale);
                int padX = (int)(24 * dpiScale);
                int workX = sideW + padX;
                int cardW = baseW - sideW - (padX * 2);

                if (openMouseSidebar != null)
                {
                    openMouseSidebar.DpiScale = dpiScale;
                    openMouseSidebar.Location = new Point(0, 0);
                    openMouseSidebar.Size = new Size(sideW, baseH);
                }

                // Right Workspace Header
                if (lblBreadcrumb != null) lblBreadcrumb.Location = new Point(workX, (int)(16 * dpiScale));
                if (lblDeviceName != null)
                {
                    lblDeviceName.Location = new Point(workX, (int)(34 * dpiScale));
                    lblDeviceName.Size = new Size(Math.Max(140, cardW - (int)(250 * dpiScale)), (int)(28 * dpiScale));
                }
                if (pillStatus != null)
                {
                    pillStatus.Height = (int)(24 * dpiScale);
                    pillStatus.Location = new Point(workX, (int)(66 * dpiScale));
                }
                if (badgePrimary != null)
                {
                    badgePrimary.Height = (int)(24 * dpiScale);
                    int bx = (pillStatus != null) ? (pillStatus.Right + (int)(8 * dpiScale)) : (workX + (int)(98 * dpiScale));
                    badgePrimary.Location = new Point(bx, (int)(66 * dpiScale));
                }
                if (lblPageTitle != null) lblPageTitle.Location = new Point(workX, (int)(20 * dpiScale));
                if (lblPageSub != null) lblPageSub.Location = new Point(workX, (int)(48 * dpiScale));

                if (openMouseTabWell != null)
                {
                    openMouseTabWell.DpiScale = dpiScale;
                    openMouseTabWell.Location = new Point(workX, (int)(98 * dpiScale));
                    openMouseTabWell.Size = new Size((int)(224 * dpiScale), (int)(36 * dpiScale));
                }

                // Tab 0 - Setup Hero & Battery Telemetry Card
                int contentY = (int)(146 * dpiScale);
                if (openMouseSetupHero != null)
                {
                    openMouseSetupHero.DpiScale = dpiScale;
                    openMouseSetupHero.Location = new Point(workX, contentY);
                    openMouseSetupHero.Size = new Size(cardW, (int)(188 * dpiScale));
                }

                if (cardBattery != null)
                {
                    bool isMouse = (selectedDevice == null || selectedDevice.Category == DeviceCategory.Mouse);
                    cardBattery.Location = new Point(workX, isMouse ? (contentY + (int)(202 * dpiScale)) : contentY);
                    cardBattery.Size = new Size(cardW, (int)((isMouse ? 146 : 136) * dpiScale));
                    cardBattery.CornerRadius = (int)(10 * dpiScale);

                    if (lblBatteryCardTitle != null) lblBatteryCardTitle.Location = new Point((int)(18 * dpiScale), (int)(13 * dpiScale));
                    if (lblUpdateTime != null)
                    {
                        lblUpdateTime.Location = new Point(cardW - (int)(260 * dpiScale), (int)(13 * dpiScale));
                        lblUpdateTime.Size = new Size((int)(242 * dpiScale), (int)(20 * dpiScale));
                    }
                    if (lblBatteryBig != null) lblBatteryBig.Location = new Point((int)(16 * dpiScale), (int)(40 * dpiScale));
                    if (barBattery != null)
                    {
                        barBattery.Location = new Point((int)(18 * dpiScale), (int)(98 * dpiScale));
                        barBattery.Size = new Size(cardW - (int)(36 * dpiScale), (int)(8 * dpiScale));
                    }
                    if (lblBatteryCardHint != null) lblBatteryCardHint.Location = new Point((int)(18 * dpiScale), (int)(116 * dpiScale));
                }

                // Tab 0 (Performance) - cardPerformance
                int card2H = (int)(GetHardwarePerfCardBaseHeightForCurrentDevice() * dpiScale);
                if (cardPerformance != null)
                {
                    cardPerformance.Location = new Point(workX, contentY);
                    cardPerformance.Size = new Size(cardW, card2H);
                    cardPerformance.CornerRadius = (int)(10 * dpiScale);
                }

                int perfPad = (int)(16 * dpiScale);
                int perfSecW = cardW - (perfPad * 2);
                int perfSegH = (int)(28 * dpiScale);
                int perfLblW = (int)(96 * dpiScale);
                if (lblPerfTitle != null) lblPerfTitle.Location = new Point(perfPad, (int)(12 * dpiScale));
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.DpiScale = dpiScale;
                    tileRapooDpi.Location = new Point(perfPad, (int)(38 * dpiScale));
                    tileRapooDpi.Size = new Size(perfSecW, (int)(74 * dpiScale));
                }
                if (tileHeadsetAudio != null)
                {
                    tileHeadsetAudio.DpiScale = dpiScale;
                    tileHeadsetAudio.Location = new Point(perfPad, (int)(38 * dpiScale));
                    tileHeadsetAudio.Size = new Size(perfSecW, (int)(74 * dpiScale));
                }
                if (hudThreeLocks != null) hudThreeLocks.DpiScale = dpiScale;
                if (sliderNuphyBrightness != null) sliderNuphyBrightness.DpiScale = dpiScale;

                int dualBtnGap = (int)(8 * dpiScale);
                int dualBtnW = (perfSecW - dualBtnGap) / 2;
                int nuphyR1Y = (int)(38 * dpiScale);
                int nuphyR2Y = (int)(75 * dpiScale);
                int nuphyR3Y = (int)(112 * dpiScale);
                if (btnNuphyAutoSleep != null) { btnNuphyAutoSleep.Location = new Point(perfPad, nuphyR1Y); btnNuphyAutoSleep.Size = new Size(dualBtnW, perfSegH); btnNuphyAutoSleep.CornerRadius = (int)(6 * dpiScale); }
                if (btnNuphyWinLock != null) { btnNuphyWinLock.Location = new Point(perfPad + dualBtnW + dualBtnGap, nuphyR1Y); btnNuphyWinLock.Size = new Size(dualBtnW, perfSegH); btnNuphyWinLock.CornerRadius = (int)(6 * dpiScale); }
                if (btnNuphyBacklight != null) { btnNuphyBacklight.Location = new Point(perfPad, nuphyR2Y); btnNuphyBacklight.Size = new Size(dualBtnW, perfSegH); btnNuphyBacklight.CornerRadius = (int)(6 * dpiScale); }
                if (btnNuphySidelight != null) { btnNuphySidelight.Location = new Point(perfPad + dualBtnW + dualBtnGap, nuphyR2Y); btnNuphySidelight.Size = new Size(dualBtnW, perfSegH); btnNuphySidelight.CornerRadius = (int)(6 * dpiScale); }
                if (lblNuphyBrightTitle != null) { lblNuphyBrightTitle.TextAlign = ContentAlignment.MiddleLeft; lblNuphyBrightTitle.Location = new Point(perfPad, nuphyR3Y); lblNuphyBrightTitle.Size = new Size(perfLblW, perfSegH); }
                int sliderX = perfPad + perfLblW;
                int valBadgeW = (int)(50 * dpiScale);
                int sliderW = perfSecW - perfLblW - valBadgeW - (int)(6 * dpiScale);
                if (sliderNuphyBrightness != null) { sliderNuphyBrightness.Location = new Point(sliderX, nuphyR3Y); sliderNuphyBrightness.Size = new Size(sliderW, perfSegH); }
                if (lblNuphyBrightVal != null) { lblNuphyBrightVal.Location = new Point(sliderX + sliderW + (int)(6 * dpiScale), nuphyR3Y); lblNuphyBrightVal.Size = new Size(valBadgeW, perfSegH); }

                // Tab 1 - cardGameOpt
                int pageCardY = (int)(82 * dpiScale);
                if (cardGameOpt != null)
                {
                    cardGameOpt.Location = new Point(workX, pageCardY);
                    cardGameOpt.Size = new Size(cardW, (int)(GetGameOptCardBaseHeightForCurrentDevice() * dpiScale));
                    cardGameOpt.CornerRadius = (int)(10 * dpiScale);
                }

                // Tab 2 - cardThemeSettings + cardSettings
                int cPad = (int)(16 * dpiScale);
                int secW = cardW - (cPad * 2);
                int themeCardH = (int)(144 * dpiScale);
                if (cardThemeSettings != null)
                {
                    cardThemeSettings.Location = new Point(workX, pageCardY);
                    cardThemeSettings.Size = new Size(cardW, themeCardH);
                    cardThemeSettings.CornerRadius = (int)(10 * dpiScale);
                    if (lblThemeCardTitle != null) lblThemeCardTitle.Location = new Point(cPad, (int)(12 * dpiScale));
                    if (lblThemeCardSub != null)
                    {
                        lblThemeCardSub.Location = new Point(cardW - cPad - (int)(340 * dpiScale), (int)(12 * dpiScale));
                        lblThemeCardSub.Size = new Size((int)(340 * dpiScale), (int)(20 * dpiScale));
                    }
                    if (openMouseThemePicker != null)
                    {
                        openMouseThemePicker.DpiScale = dpiScale;
                        openMouseThemePicker.Location = new Point(cPad, (int)(40 * dpiScale));
                        openMouseThemePicker.Size = new Size(secW, (int)(92 * dpiScale));
                    }
                }

                int card3Y = pageCardY + themeCardH + (int)(12 * dpiScale);
                int card3H = (int)(324 * dpiScale);
                if (cardSettings != null)
                {
                    cardSettings.Location = new Point(workX, card3Y);
                    cardSettings.Width = cardW;
                    cardSettings.Height = card3H;
                    cardSettings.CornerRadius = (int)(10 * dpiScale);

                    int lblTitleW = (int)(118 * dpiScale);
                    int segGap = (int)(6 * dpiScale);
                    int segX = cPad + lblTitleW;
                    int segRightW = secW - lblTitleW;
                    int segH = (int)(28 * dpiScale);

                    if (lblSettingsTitle != null) lblSettingsTitle.Location = new Point(cPad, (int)(12 * dpiScale));

                    int row1Y = (int)(48 * dpiScale);
                    int seg1W = (segRightW - (segGap * 2)) / 3;
                    if (lblStyleTitle != null) { lblStyleTitle.TextAlign = ContentAlignment.MiddleLeft; lblStyleTitle.Location = new Point(cPad, row1Y); lblStyleTitle.Size = new Size(lblTitleW, segH); }
                    if (btnStyleCapsule != null) { btnStyleCapsule.Location = new Point(segX, row1Y); btnStyleCapsule.Size = new Size(seg1W, segH); }
                    if (btnStyleNum != null) { btnStyleNum.Location = new Point(segX + seg1W + segGap, row1Y); btnStyleNum.Size = new Size(seg1W, segH); }
                    if (btnStylePureNum != null) { btnStylePureNum.Location = new Point(segX + (seg1W + segGap) * 2, row1Y); btnStylePureNum.Size = new Size(segRightW - (seg1W + segGap) * 2, segH); }

                    int row2Y = (int)(90 * dpiScale);
                    if (lblIntervalTitle != null) { lblIntervalTitle.TextAlign = ContentAlignment.MiddleLeft; lblIntervalTitle.Location = new Point(cPad, row2Y); lblIntervalTitle.Size = new Size(lblTitleW, segH); }
                    if (btnInt30s != null) { btnInt30s.Location = new Point(segX, row2Y); btnInt30s.Size = new Size(seg1W, segH); }
                    if (btnInt1m != null) { btnInt1m.Location = new Point(segX + seg1W + segGap, row2Y); btnInt1m.Size = new Size(seg1W, segH); }
                    if (btnInt5m != null) { btnInt5m.Location = new Point(segX + (seg1W + segGap) * 2, row2Y); btnInt5m.Size = new Size(segRightW - (seg1W + segGap) * 2, segH); }

                    int row3Y = (int)(132 * dpiScale);
                    if (lblOsdStyleTitle != null) { lblOsdStyleTitle.TextAlign = ContentAlignment.MiddleLeft; lblOsdStyleTitle.Location = new Point(cPad, row3Y); lblOsdStyleTitle.Size = new Size(lblTitleW, segH); }
                    if (btnOsdStyleCapsule != null) { btnOsdStyleCapsule.Location = new Point(segX, row3Y); btnOsdStyleCapsule.Size = new Size(seg1W, segH); }
                    if (btnOsdStyleGauge != null) { btnOsdStyleGauge.Location = new Point(segX + seg1W + segGap, row3Y); btnOsdStyleGauge.Size = new Size(seg1W, segH); }
                    if (btnOsdStyleCompact != null) { btnOsdStyleCompact.Location = new Point(segX + (seg1W + segGap) * 2, row3Y); btnOsdStyleCompact.Size = new Size(segRightW - (seg1W + segGap) * 2, segH); }

                    int row4Y = (int)(174 * dpiScale);
                    int seg4W = (segRightW - (segGap * 3)) / 4;
                    if (lblZoomTitle != null) { lblZoomTitle.TextAlign = ContentAlignment.MiddleLeft; lblZoomTitle.Location = new Point(cPad, row4Y); lblZoomTitle.Size = new Size(lblTitleW, segH); }
                    if (btnZoomSmall != null) { btnZoomSmall.Location = new Point(segX, row4Y); btnZoomSmall.Size = new Size(seg4W, segH); }
                    if (btnZoomMedium != null) { btnZoomMedium.Location = new Point(segX + seg4W + segGap, row4Y); btnZoomMedium.Size = new Size(seg4W, segH); }
                    if (btnZoomLarge != null) { btnZoomLarge.Location = new Point(segX + (seg4W + segGap) * 2, row4Y); btnZoomLarge.Size = new Size(seg4W, segH); }
                    if (btnZoomReset != null) { btnZoomReset.Location = new Point(segX + (seg4W + segGap) * 3, row4Y); btnZoomReset.Size = new Size(segRightW - (seg4W + segGap) * 3, segH); }
                    UpdateZoomPresetButtonSelection();

                    int row5Y = (int)(214 * dpiScale);
                    int seg5W = (segRightW - segGap) / 2;
                    if (lblSettingsLangTitle != null) { lblSettingsLangTitle.TextAlign = ContentAlignment.MiddleLeft; lblSettingsLangTitle.Location = new Point(cPad, row5Y); lblSettingsLangTitle.Size = new Size(lblTitleW, segH); }
                    if (btnLangZh != null) { btnLangZh.Location = new Point(segX, row5Y); btnLangZh.Size = new Size(seg5W, segH); }
                    if (btnLangEn != null) { btnLangEn.Location = new Point(segX + seg5W + segGap, row5Y); btnLangEn.Size = new Size(segRightW - seg5W - segGap, segH); }

                    cardSettings.DividerYPositions = new int[] {
                        (int)(40 * dpiScale),
                        (int)(83 * dpiScale),
                        (int)(125 * dpiScale),
                        (int)(167 * dpiScale),
                        (int)(207 * dpiScale),
                        (int)(250 * dpiScale)
                    };

                    int chkY1 = (int)(260 * dpiScale);
                    int chkY2 = (int)(290 * dpiScale);
                    int chkGap = (int)(16 * dpiScale);
                    int chkW = (secW - chkGap) / 2;
                    int chkH = (int)(24 * dpiScale);
                    if (chkAutoStart != null) { chkAutoStart.Location = new Point(cPad, chkY1); chkAutoStart.Size = new Size(chkW, chkH); }
                    if (chkAutoStartShowUI != null) { chkAutoStartShowUI.Location = new Point(cPad + chkW + chkGap, chkY1); chkAutoStartShowUI.Size = new Size(chkW, chkH); }
                    if (chkLowAlert != null) { chkLowAlert.Location = new Point(cPad, chkY2); chkLowAlert.Size = new Size(chkW, chkH); }
                    if (chkDpiOsd != null) { chkDpiOsd.Location = new Point(cPad + chkW + chkGap, chkY2); chkDpiOsd.Size = new Size(chkW, chkH); }
                    if (lblSettingsTip != null) lblSettingsTip.Visible = false;
                }

                RelayoutPerformanceControls();
                RelayoutActiveDevicePerformanceControls();
                LayoutActiveTabAndFooter();
            }
            finally
            {
                if (cardBattery != null) cardBattery.ResumeLayout(false);
                if (cardPerformance != null) cardPerformance.ResumeLayout(false);
                if (cardGameOpt != null) cardGameOpt.ResumeLayout(false);
                if (cardThemeSettings != null) cardThemeSettings.ResumeLayout(false);
                if (cardSettings != null) cardSettings.ResumeLayout(false);
                this.ResumeLayout(true);
            }

            this.Invalidate(true);
            if (openMouseSidebar != null) openMouseSidebar.Invalidate();
            if (openMouseTabWell != null) openMouseTabWell.Invalidate();
            if (openMouseSetupHero != null) openMouseSetupHero.Invalidate();
            if (cardBattery != null) cardBattery.Invalidate(true);
            if (cardPerformance != null) cardPerformance.Invalidate(true);
            if (cardGameOpt != null) cardGameOpt.Invalidate(true);
            if (cardThemeSettings != null) cardThemeSettings.Invalidate(true);
            if (cardSettings != null) cardSettings.Invalidate(true);
            if (!isUserSizingDrag) this.Update();
        }

        private void RelayoutActiveDevicePerformanceControls()
        {
            var info = selectedDevice;
            if (info == null) return;

            int pad = (int)(16 * dpiScale);
            int secW = (cardPerformance != null) ? (cardPerformance.ClientSize.Width - (int)(32 * dpiScale)) : (int)(422 * dpiScale);
            if (secW < 40) secW = (int)(422 * dpiScale);

            if (info.Category == DeviceCategory.Gamepad)
            {
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Location = new Point(pad, (int)(38 * dpiScale));
                    tileRapooDpi.Size = new Size(secW, (int)(68 * dpiScale));
                }
                int btnW = (secW - (int)(8 * dpiScale)) / 2;
                int btnH = (int)(32 * dpiScale);
                int btnY = (int)(116 * dpiScale);
                if (btnGamepadVibrate != null) btnGamepadVibrate.SetBounds(pad, btnY, btnW, btnH);
                if (btnGamepadJoyCpl != null) btnGamepadJoyCpl.SetBounds(pad + btnW + (int)(8 * dpiScale), btnY, btnW, btnH);
            }
            else if (info.Category == DeviceCategory.Headset || info.Category == DeviceCategory.Earbuds)
            {
                if (tileHeadsetAudio != null)
                {
                    tileHeadsetAudio.Location = new Point(pad, (int)(36 * dpiScale));
                    tileHeadsetAudio.Size = new Size(secW, (int)(64 * dpiScale));
                }
                int btnW = (secW - (int)(8 * dpiScale)) / 2;
                int btnH = (int)(32 * dpiScale);
                int row1Y = (int)(110 * dpiScale);
                int row2Y = (int)(150 * dpiScale);
                if (btnAudioSetDefault != null) btnAudioSetDefault.SetBounds(pad, row1Y, btnW, btnH);
                if (btnVolumeMixer != null) btnVolumeMixer.SetBounds(pad + btnW + (int)(8 * dpiScale), row1Y, btnW, btnH);
                if (btnAudioSettings != null) btnAudioSettings.SetBounds(pad, row2Y, secW, btnH);
            }
            else if (info.Category == DeviceCategory.Keyboard)
            {
                if (info.Brand == "NuPhy")
                {
                    int btnW = (secW - (int)(8 * dpiScale)) / 2;
                    int btnH = (int)(32 * dpiScale);
                    int r4Y = (int)(150 * dpiScale);
                    if (btnKeyTestSpeed != null) btnKeyTestSpeed.SetBounds(pad, r4Y, btnW, btnH);
                    if (btnKeyboardSettings != null) btnKeyboardSettings.SetBounds(pad + btnW + (int)(8 * dpiScale), r4Y, btnW, btnH);
                }
                else
                {
                    if (tileRapooDpi != null)
                    {
                        tileRapooDpi.Location = new Point(pad, (int)(36 * dpiScale));
                        tileRapooDpi.Size = new Size(secW, (int)(62 * dpiScale));
                    }
                    if (hudThreeLocks != null)
                    {
                        hudThreeLocks.SetBounds(pad, (int)(104 * dpiScale), secW, (int)(28 * dpiScale));
                    }
                    int btnW = (secW - (int)(8 * dpiScale)) / 2;
                    int btnH = (int)(32 * dpiScale);
                    int row1Y = (int)(140 * dpiScale);
                    int row2Y = (int)(180 * dpiScale);
                    if (btnUniversalWinLock != null) btnUniversalWinLock.SetBounds(pad, row1Y, btnW, btnH);
                    if (btnKeyTestSpeed != null) btnKeyTestSpeed.SetBounds(pad + btnW + (int)(8 * dpiScale), row1Y, btnW, btnH);
                    if (btnKeyboardSettings != null) btnKeyboardSettings.SetBounds(pad, row2Y, secW, btnH);
                    ConfigureAtkLightingControl(info, secW, btnW, row2Y, btnH);
                }
            }
            else if (info.Category == DeviceCategory.Dongle)
            {
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Location = new Point(pad, (int)(38 * dpiScale));
                    tileRapooDpi.Size = new Size(secW, (int)(74 * dpiScale));
                }
            }
            else if (!IsSelectedDeviceSupportingAutoGameRate())
            {
                if (tileRapooDpi != null && tileRapooDpi.Visible)
                {
                    tileRapooDpi.Location = new Point(pad, (int)(36 * dpiScale));
                    tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                }
                if (btnMouseRateTest != null && btnMouseRateTest.Visible)
                {
                    btnMouseRateTest.SetBounds(pad, (int)(110 * dpiScale), secW, (int)(34 * dpiScale));
                }
            }
        }

        private void ApplyRapooDpiConfigurationFromUI(MouseBatteryInfo device, int stage, int[] stagesX, int[] stagesY, bool independent, double ratio)
        {
            new Thread(() => {
                if (!HardwareCommandBus.UpdateHardwareStages(device, stage, stagesX, stagesY)) return;
                try
                {
                    this.BeginInvoke(new Action(() => {
                        if (selectedDevice != device || IsDisposed) return;
                        dpiStageList = new List<int>(stagesX);
                        dpiStageValues = (int[])stagesX.Clone();
                        device.DpiStages = (int[])stagesX.Clone();
                        device.DpiStagesY = (int[])stagesY.Clone();
                        device.DpiStageCount = stagesX.Length;
                        device.DpiStage = stage;
                        device.Dpi = stagesX[stage - 1];
                        device.DpiY = stagesY[stage - 1];
                        device.IsXyIndependent = independent;
                        device.XyRatio = ratio;
                        SaveCustomDpiStages();
                        RelayoutDpiButtons();
                        HighlightDpiStage(stage);
                        OnDpiChanged("Rapoo", device.Dpi, stage, stagesX.Length, device.DeviceId, device.DpiY);
                        UpdatePerformanceSection(device, device.BrandColor);
                        UpdateStatusDisplay();
                    }));
                }
                catch (InvalidOperationException) { }
            }) { IsBackground = true }.Start();
        }

}
    }

