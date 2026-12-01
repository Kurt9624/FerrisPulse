// ============================================================================
// 模块名称: GameProfileSettingForm.cs
// 所属区域: UI/Forms (业务对话框层)
// 核心职责:
//   与主界面 OpenMouse Control (Mono / OLED / Light) 完全统一的游戏专属性能配置弹窗：
//   1. 支持指定游戏在「跟随默认配置」与「启用专属配置」之间一键切换
//   2. 严格按设备实际板载档位渲染 DPI 按钮（含跟随默认选项），绝不伪造多余档位
//   3. 完整支持 6 项硬件专属覆盖：DPI 档位、回报率、20K 竞技模式、Hyper Mode、
//      Speed Click (左键 Slot 1 / 右键 Slot 2 独立控制) 与静默高度 (LOD)
//   4. 全面接入 UiTheme (Mono / OLED / Light) 与 ModernSegmentButton，跨全套主题保持视觉一致
// 依赖关系: Controls.ModernButton, Controls.ModernSegmentButton, Controls.RoundedCard,
//           Theme.UiTheme, Models.GameProfile, Helpers.DpiScaleHelper
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改本文件逻辑、属性或布局时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值，必须使用 string.Format 或 + 拼接）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public class GameProfileSettingForm : DpiAwareForm
    {
        private string processName;
        private string gameTitle;
        private Image gameIcon;
        private GameProfile currentProfile;
        private int[] availableDpiValues;
        private int[] availablePollingRates;
        private Action<GameProfile> onSaveCallback;

        private bool isCustomMode;
        private int selectedStage; // 0=跟随默认, 1..N=档位
        private int selectedRate;  // 0=跟随默认, 125..8000
        private bool supportsCompetitiveMode;
        private int selectedCompetitiveMode; // 0=跟随默认, 1=开启, -1=关闭
        private bool supportsHyperMode;
        private int selectedHyperMode; // 0=跟随默认, 1=开启, -1=关闭
        private bool supportsSpeedClick;
        private int selectedSpeedClickSlot1; // 0=跟随默认, 1=开启, -1=关闭
        private int selectedSpeedClickSlot2; // 0=跟随默认, 1=开启, -1=关闭
        private int[] supportedLodTenthsMm;
        private int selectedLodTenthsMm; // 0=跟随默认, 7/10/20
        private int[] supportedDebounceTimesMs;
        private int selectedDebounceTimeMs; // -1=跟随默认, 0/1/2/4/8
        private bool supportsMotionSync;
        private int selectedMotionSync; // 0=跟随默认, 1=开启, -1=关闭
        private bool supportsRippleControl;
        private int selectedRippleControl; // 0=跟随默认, 1=开启, -1=关闭
        private bool supportsAngleSnap;
        private int selectedAngleSnap; // 0=跟随默认, 1=开启, -1=关闭

        private ModernSegmentButton btnModeDefault;
        private ModernSegmentButton btnModeCustom;
        private RoundedCard cardSettingsArea;
        private List<Label> rowLabels = new List<Label>();
        private Label lblHint;

        private List<ModernSegmentButton> stageButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> rateButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> compButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> hyperButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> sc1Buttons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> sc2Buttons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> lodButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> debounceButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> motionSyncButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> rippleButtons = new List<ModernSegmentButton>();
        private List<ModernSegmentButton> angleSnapButtons = new List<ModernSegmentButton>();

        private int S(int val) { return (int)Math.Round(val * dpiScale); }

        public GameProfileSettingForm(float scale, string processName, string gameTitle, Image icon,
                                      GameProfile initialProfile, int[] dpiValues, int[] pollingRates,
                                      Action<GameProfile> onSave)
            : this(scale, processName, gameTitle, icon, initialProfile, dpiValues, pollingRates, false, false, false, null, null, false, false, false, onSave)
        {
        }

        public GameProfileSettingForm(float scale, string processName, string gameTitle, Image icon,
                                      GameProfile initialProfile, int[] dpiValues, int[] pollingRates,
                                      bool supportsCompetitiveMode, Action<GameProfile> onSave)
            : this(scale, processName, gameTitle, icon, initialProfile, dpiValues, pollingRates, supportsCompetitiveMode, false, false, null, null, false, false, false, onSave)
        {
        }

        public GameProfileSettingForm(float scale, string processName, string gameTitle, Image icon,
                                      GameProfile initialProfile, int[] dpiValues, int[] pollingRates,
                                      bool supportsCompetitiveMode, int[] supportedLodTenthsMm,
                                      Action<GameProfile> onSave)
            : this(scale, processName, gameTitle, icon, initialProfile, dpiValues, pollingRates, supportsCompetitiveMode, false, false, supportedLodTenthsMm, null, false, false, false, onSave)
        {
        }

        public GameProfileSettingForm(float scale, string processName, string gameTitle, Image icon,
                                      GameProfile initialProfile, int[] dpiValues, int[] pollingRates,
                                      bool supportsCompetitiveMode, bool supportsHyperMode, bool supportsSpeedClick,
                                      int[] supportedLodTenthsMm,
                                      Action<GameProfile> onSave)
            : this(scale, processName, gameTitle, icon, initialProfile, dpiValues, pollingRates, supportsCompetitiveMode, supportsHyperMode, supportsSpeedClick, supportedLodTenthsMm, null, false, false, false, onSave)
        {
        }

        public GameProfileSettingForm(float scale, string processName, string gameTitle, Image icon,
                                      GameProfile initialProfile, int[] dpiValues, int[] pollingRates,
                                      bool supportsCompetitiveMode, bool supportsHyperMode, bool supportsSpeedClick,
                                      int[] supportedLodTenthsMm,
                                      int[] supportedDebounceTimesMs, bool supportsMotionSync, bool supportsRippleControl, bool supportsAngleSnap,
                                      Action<GameProfile> onSave)
            : base(scale)
        {
            this.processName = processName != null ? processName : "";
            this.gameTitle = !string.IsNullOrEmpty(gameTitle) ? gameTitle : this.processName;
            this.gameIcon = icon;
            this.currentProfile = initialProfile != null ? initialProfile : new GameProfile(this.processName);
            if (string.IsNullOrEmpty(this.currentProfile.FriendlyTitle) && !string.IsNullOrEmpty(this.gameTitle) && this.gameTitle != this.processName)
            {
                this.currentProfile.FriendlyTitle = this.gameTitle;
            }
            this.availableDpiValues = (dpiValues != null && dpiValues.Length > 0) ? dpiValues : new int[] { 800, 1600 };
            this.availablePollingRates = (pollingRates != null && pollingRates.Length > 0) ? pollingRates : new int[] { 125, 500, 1000, 2000, 4000, 8000 };
            this.supportsCompetitiveMode = supportsCompetitiveMode;
            this.supportsHyperMode = supportsHyperMode;
            this.supportsSpeedClick = supportsSpeedClick;
            this.supportedLodTenthsMm = (supportedLodTenthsMm != null && supportedLodTenthsMm.Length > 0) ? supportedLodTenthsMm : null;
            this.supportedDebounceTimesMs = (supportedDebounceTimesMs != null && supportedDebounceTimesMs.Length > 0) ? supportedDebounceTimesMs : null;
            this.supportsMotionSync = supportsMotionSync;
            this.supportsRippleControl = supportsRippleControl;
            this.supportsAngleSnap = supportsAngleSnap;
            this.onSaveCallback = onSave;

            this.isCustomMode = this.currentProfile.IsCustomConfigured;
            int maxStage = Math.Min(6, this.availableDpiValues.Length);
            this.selectedStage = (this.currentProfile.CustomDpiStage >= 1 && this.currentProfile.CustomDpiStage <= maxStage)
                ? this.currentProfile.CustomDpiStage : 0;
            this.selectedRate = (this.currentProfile.CustomPollingRate > 0) ? this.currentProfile.CustomPollingRate : 0;
            this.selectedCompetitiveMode = this.currentProfile.CustomCompetitiveMode;
            this.selectedHyperMode = this.currentProfile.CustomHyperMode;
            this.selectedSpeedClickSlot1 = this.currentProfile.CustomSpeedClickSlot1;
            this.selectedSpeedClickSlot2 = this.currentProfile.CustomSpeedClickSlot2;
            this.selectedLodTenthsMm = this.currentProfile.CustomLodTenthsMm;
            this.selectedDebounceTimeMs = this.currentProfile.CustomDebounceTimeMs;
            this.selectedMotionSync = this.currentProfile.CustomMotionSync;
            this.selectedRippleControl = this.currentProfile.CustomRippleControl;
            this.selectedAngleSnap = this.currentProfile.CustomAngleSnap;

            InitializeFormUI();
        }

        private void ActivateCustomAndRefresh()
        {
            if (!isCustomMode)
            {
                isCustomMode = true;
                UpdateModeDisplay();
            }
            else
            {
                UpdateButtonSelections();
            }
        }

        private void AddOptionRow(
            int rowY, int cardW, int cPad, int lblW, int segH, int gap,
            string title, string[] labels, int[] values, List<ModernSegmentButton> targetList,
            Action<int> onPicked)
        {
            Label lbl = new Label();
            lbl.Text = title;
            lbl.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            lbl.ForeColor = UiTheme.Muted;
            lbl.BackColor = Color.Transparent;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Location = new Point(cPad, rowY);
            lbl.Size = new Size(lblW, segH);
            cardSettingsArea.Controls.Add(lbl);
            rowLabels.Add(lbl);

            int startX = cPad + lblW;
            int availW = cardW - cPad * 2 - lblW;
            int count = labels.Length;
            int btnW = (count > 0) ? ((availW - gap * (count - 1)) / count) : availW;

            for (int i = 0; i < count; i++)
            {
                int val = values[i];
                int curW = (i == count - 1) ? (availW - i * (btnW + gap)) : btnW;
                ModernSegmentButton btn = new ModernSegmentButton();
                btn.Text = labels[i];
                btn.Tag = val;
                btn.AccentColor = UiTheme.Primary;
                btn.Font = new Font("Microsoft YaHei UI", (count >= 7) ? 7.6F : 8.2F, FontStyle.Regular, GraphicsUnit.Point);
                btn.Location = new Point(startX + i * (btnW + gap), rowY);
                btn.Size = new Size(curW, segH);
                btn.Click += (s, e) =>
                {
                    if (onPicked != null) onPicked(val);
                    ActivateCustomAndRefresh();
                };
                targetList.Add(btn);
                cardSettingsArea.Controls.Add(btn);
            }
        }

        private void InitializeFormUI()
        {
            this.Text = Localization.T("FerrisPulse · 专属游戏配置", "FerrisPulse · Game Profile");
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = UiTheme.Bg;
            this.ForeColor = UiTheme.Text;
            this.KeyPreview = true;

            int clientW = S(524);
            int pad = S(18);
            int cardW = clientW - pad * 2;
            int cPad = S(14);
            int lblW = S(104);
            int segH = S(24);
            int gap = S(5);
            int rowStep = S(34);

            // ================= 1. Game Identity Row =================
            int headerH = S(36);
            PictureBox picIcon = new PictureBox();
            picIcon.Location = new Point(pad, S(6));
            picIcon.Size = new Size(S(32), S(32));
            picIcon.SizeMode = PictureBoxSizeMode.Zoom;
            picIcon.BackColor = Color.Transparent;
            picIcon.Image = gameIcon;
            if (gameIcon == null)
            {
                picIcon.Paint += (s, e) =>
                {
                    Graphics g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Rectangle box = new Rectangle(1, 1, picIcon.Width - 3, picIcon.Height - 3);
                    using (GraphicsPath bp = RoundedCard.GetRoundedRectangle(box, S(7)))
                    using (SolidBrush br = new SolidBrush(UiTheme.Surface2))
                    using (Pen pen = new Pen(UiTheme.Border, 1f))
                    {
                        g.FillPath(br, bp);
                        g.DrawPath(pen, bp);
                    }
                    int d = Math.Max(5, S(7));
                    using (SolidBrush dot = new SolidBrush(UiTheme.Primary))
                    {
                        g.FillEllipse(dot, (picIcon.Width - d) / 2, (picIcon.Height - d) / 2, d, d);
                    }
                };
            }
            this.Controls.Add(picIcon);

            Label lblTitle = new Label();
            lblTitle.Text = gameTitle;
            lblTitle.Font = new Font("Microsoft YaHei UI", 10.2F, FontStyle.Bold, GraphicsUnit.Point);
            lblTitle.ForeColor = UiTheme.Text;
            lblTitle.BackColor = Color.Transparent;
            lblTitle.Location = new Point(pad + S(40), S(4));
            lblTitle.Size = new Size(cardW - S(40), S(20));
            this.Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = Localization.T("进入该游戏自动应用专属参数，退出后恢复桌面默认", "Apply custom settings when launching this game, restore on exit");
            lblSub.Font = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Regular, GraphicsUnit.Point);
            lblSub.ForeColor = UiTheme.Faint;
            lblSub.BackColor = Color.Transparent;
            lblSub.Location = new Point(pad + S(40), S(24));
            lblSub.Size = new Size(cardW - S(40), S(16));
            this.Controls.Add(lblSub);

            // ================= 2. Mode Toggle (Default vs Custom) =================
            int modeY = headerH + S(12);
            int modeW = (cardW - S(8)) / 2;
            int modeH = S(28);

            btnModeDefault = new ModernSegmentButton();
            btnModeDefault.Text = Localization.T("跟随默认配置", "Follow Global Game Profile");
            btnModeDefault.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            btnModeDefault.AccentColor = UiTheme.Primary;
            btnModeDefault.Location = new Point(pad, modeY);
            btnModeDefault.Size = new Size(modeW, modeH);
            btnModeDefault.Click += (s, e) => { isCustomMode = false; UpdateModeDisplay(); };
            this.Controls.Add(btnModeDefault);

            btnModeCustom = new ModernSegmentButton();
            btnModeCustom.Text = Localization.T("启用专属配置", "Use Custom Profile");
            btnModeCustom.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            btnModeCustom.AccentColor = UiTheme.Primary;
            btnModeCustom.Location = new Point(pad + modeW + S(8), modeY);
            btnModeCustom.Size = new Size(cardW - modeW - S(8), modeH);
            btnModeCustom.Click += (s, e) => { isCustomMode = true; UpdateModeDisplay(); };
            this.Controls.Add(btnModeCustom);

            // ================= 3. Unified Settings Card =================
            int cardY = modeY + modeH + S(10);
            bool hasLodOptions = (supportedLodTenthsMm != null && supportedLodTenthsMm.Length > 0);
            bool hasDebounceOptions = (supportedDebounceTimesMs != null && supportedDebounceTimesMs.Length > 0);
            int rowCount = 2
                + (supportsCompetitiveMode ? 1 : 0)
                + (supportsHyperMode ? 1 : 0)
                + (supportsSpeedClick ? 2 : 0)
                + (hasLodOptions ? 1 : 0)
                + (hasDebounceOptions ? 1 : 0)
                + (supportsMotionSync ? 1 : 0)
                + (supportsRippleControl ? 1 : 0)
                + (supportsAngleSnap ? 1 : 0);
            int cardH = S(12) + rowCount * rowStep + S(28);

            cardSettingsArea = new RoundedCard();
            cardSettingsArea.Location = new Point(pad, cardY);
            cardSettingsArea.Size = new Size(cardW, cardH);
            cardSettingsArea.CornerRadius = S(10);
            cardSettingsArea.CardColor = UiTheme.Surface;
            cardSettingsArea.BorderColor = UiTheme.Border;
            this.Controls.Add(cardSettingsArea);

            stageButtons.Clear();
            rateButtons.Clear();
            compButtons.Clear();
            hyperButtons.Clear();
            sc1Buttons.Clear();
            sc2Buttons.Clear();
            lodButtons.Clear();
            debounceButtons.Clear();
            motionSyncButtons.Clear();
            rippleButtons.Clear();
            angleSnapButtons.Clear();
            rowLabels.Clear();

            List<int> divs = new List<int>();
            int curRowY = S(10);
            string strDef = Localization.Get("common.default");
            string strFollow = Localization.Get("common.follow_default");
            string strOff = Localization.Get("common.off");
            string strOn = Localization.Get("common.on");

            // Row 1: DPI 档位（真实板载档位 + 跟随默认）
            int realStageCount = Math.Min(5, availableDpiValues != null ? availableDpiValues.Length : 0);
            List<string> dpiLbls = new List<string>();
            List<int> dpiVals = new List<int>();
            dpiLbls.Add(strDef);
            dpiVals.Add(0);
            for (int i = 0; i < realStageCount; i++)
            {
                dpiLbls.Add(availableDpiValues[i].ToString());
                dpiVals.Add(i + 1);
            }
            AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, Localization.Get("perf.dpi"), dpiLbls.ToArray(), dpiVals.ToArray(), stageButtons, (v) => { selectedStage = v; });
            curRowY += rowStep;
            divs.Add(curRowY - S(5));

            // Row 2: 回报率
            List<string> rateLbls = new List<string>();
            List<int> rateVals = new List<int>();
            rateLbls.Add(strDef);
            rateVals.Add(0);
            int rateCount = availablePollingRates != null ? Math.Min(7, availablePollingRates.Length) : 0;
            for (int i = 0; i < rateCount; i++)
            {
                int hz = availablePollingRates[i];
                rateLbls.Add(hz >= 1000 ? ((hz / 1000) + "K") : hz.ToString());
                rateVals.Add(hz);
            }
            AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, Localization.Get("perf.polling"), rateLbls.ToArray(), rateVals.ToArray(), rateButtons, (v) => { selectedRate = v; });
            curRowY += rowStep;

            // Row 3: 20K 竞技模式
            if (supportsCompetitiveMode)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, Localization.Get("perf.comp"),
                    new string[] { strFollow, strOff, Localization.Get("perf.comp_on") },
                    new int[] { 0, -1, 1 },
                    compButtons, (v) => { selectedCompetitiveMode = v; });
                curRowY += rowStep;
            }

            // Row 4: Hyper Mode
            if (supportsHyperMode)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "Hyper Mode",
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    hyperButtons, (v) => { selectedHyperMode = v; });
                curRowY += rowStep;
            }

            // Row 5 & 6: Speed Click (左键 Slot 1 / 右键 Slot 2 独立)
            if (supportsSpeedClick)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, Localization.T("Speed 左键", "Speed Click L"),
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    sc1Buttons, (v) => { selectedSpeedClickSlot1 = v; });
                curRowY += rowStep;

                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, Localization.T("Speed 右键", "Speed Click R"),
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    sc2Buttons, (v) => { selectedSpeedClickSlot2 = v; });
                curRowY += rowStep;
            }

            // Row 7: 静默高度 (LOD)
            if (hasLodOptions)
            {
                divs.Add(curRowY - S(5));
                List<string> lodLbls = new List<string>();
                List<int> lodVals = new List<int>();
                lodLbls.Add(strDef);
                lodVals.Add(0);
                for (int i = 0; i < supportedLodTenthsMm.Length; i++)
                {
                    if (supportedLodTenthsMm[i] > 0 && !lodVals.Contains(supportedLodTenthsMm[i]))
                    {
                        lodVals.Add(supportedLodTenthsMm[i]);
                        lodLbls.Add(MouseBatteryInfo.FormatLodTenthsMm(supportedLodTenthsMm[i]));
                    }
                }
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "LOD", lodLbls.ToArray(), lodVals.ToArray(), lodButtons, (v) => { selectedLodTenthsMm = v; });
                curRowY += rowStep;
            }

            // Row 8: Debounce Time
            if (hasDebounceOptions)
            {
                divs.Add(curRowY - S(5));
                List<string> dbLbls = new List<string>();
                List<int> dbVals = new List<int>();
                dbLbls.Add(strDef);
                dbVals.Add(-1);
                for (int i = 0; i < supportedDebounceTimesMs.Length; i++)
                {
                    if (supportedDebounceTimesMs[i] >= 0 && !dbVals.Contains(supportedDebounceTimesMs[i]))
                    {
                        dbVals.Add(supportedDebounceTimesMs[i]);
                        dbLbls.Add(supportedDebounceTimesMs[i] + "ms");
                    }
                }
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "Debounce Time", dbLbls.ToArray(), dbVals.ToArray(), debounceButtons, (v) => { selectedDebounceTimeMs = v; });
                curRowY += rowStep;
            }

            // Row 9: Motion Sync
            if (supportsMotionSync)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "Motion Sync",
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    motionSyncButtons, (v) => { selectedMotionSync = v; });
                curRowY += rowStep;
            }

            // Row 10: Ripple Control
            if (supportsRippleControl)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "Ripple Control",
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    rippleButtons, (v) => { selectedRippleControl = v; });
                curRowY += rowStep;
            }

            // Row 11: Angle Snap
            if (supportsAngleSnap)
            {
                divs.Add(curRowY - S(5));
                AddOptionRow(curRowY, cardW, cPad, lblW, segH, gap, "Angle Snap",
                    new string[] { strFollow, strOff, strOn },
                    new int[] { 0, -1, 1 },
                    angleSnapButtons, (v) => { selectedAngleSnap = v; });
                curRowY += rowStep;
            }

            divs.Add(curRowY - S(5));
            cardSettingsArea.DividerYPositions = divs.ToArray();

            lblHint = new Label();
            lblHint.Text = Localization.T("未指定的项将自动沿用「游戏联动」页面的全局目标配置", "Unspecified fields inherit your global Game Link targets");
            lblHint.Font = new Font("Microsoft YaHei UI", 7.6F, FontStyle.Regular, GraphicsUnit.Point);
            lblHint.ForeColor = UiTheme.Faint;
            lblHint.BackColor = Color.Transparent;
            lblHint.Location = new Point(cPad, curRowY + S(1));
            lblHint.Size = new Size(cardW - cPad * 2, S(18));
            cardSettingsArea.Controls.Add(lblHint);

            // ================= 4. Bottom Action Buttons =================
            int bottomY = cardY + cardH + S(12);
            int actionBtnW = S(96);
            int actionBtnH = S(30);

            ModernButton btnCancel = new ModernButton();
            btnCancel.Text = Localization.T("取消", "Cancel");
            btnCancel.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnCancel.NormalColor = UiTheme.Surface;
            btnCancel.HoverColor = UiTheme.Surface2;
            btnCancel.PressedColor = UiTheme.Surface3;
            btnCancel.BorderColor = UiTheme.BorderStrong;
            btnCancel.TextColor = UiTheme.Text;
            btnCancel.CornerRadius = S(6);
            btnCancel.Cursor = Cursors.Hand;
            btnCancel.Location = new Point(clientW - pad - actionBtnW * 2 - S(10), bottomY);
            btnCancel.Size = new Size(actionBtnW, actionBtnH);
            btnCancel.Click += (s, e) => { this.DialogResult = DialogResult.Cancel; this.Close(); };
            this.Controls.Add(btnCancel);

            Color prim = UiTheme.Primary;
            Color primTxt = UiTheme.IsBrightColor(prim) ? Color.FromArgb(13, 13, 14) : Color.White;
            ModernButton btnSave = new ModernButton();
            btnSave.Text = Localization.T("确定保存", "Save");
            btnSave.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            btnSave.NormalColor = prim;
            btnSave.HoverColor = UiTheme.IsLightMode ? ControlPaint.Dark(prim, 0.08f) : ControlPaint.Light(prim, 0.08f);
            btnSave.PressedColor = ControlPaint.Dark(prim, 0.14f);
            btnSave.BorderColor = prim;
            btnSave.TextColor = primTxt;
            btnSave.CornerRadius = S(6);
            btnSave.Cursor = Cursors.Hand;
            btnSave.Location = new Point(clientW - pad - actionBtnW, bottomY);
            btnSave.Size = new Size(actionBtnW, actionBtnH);
            btnSave.Click += (s, e) => SaveProfileAndClose();
            this.Controls.Add(btnSave);

            int clientH = bottomY + actionBtnH + pad;
            this.ClientSize = new Size(clientW, clientH);

            this.modernChromeTitlePadLeftBase = 18;
            AttachModernChrome(Localization.T("专属游戏配置", "Custom Game Profile"), null, 46, true, true);
            UpdateModeDisplay();
        }

        private void UpdateModeDisplay()
        {
            if (btnModeDefault != null)
            {
                btnModeDefault.AccentColor = UiTheme.Primary;
                btnModeDefault.Selected = !isCustomMode;
                btnModeDefault.Invalidate();
            }
            if (btnModeCustom != null)
            {
                btnModeCustom.AccentColor = UiTheme.Primary;
                btnModeCustom.Selected = isCustomMode;
                btnModeCustom.Invalidate();
            }

            Color lblCol = isCustomMode ? UiTheme.Text : UiTheme.Faint;
            for (int i = 0; i < rowLabels.Count; i++)
            {
                rowLabels[i].ForeColor = lblCol;
            }
            if (lblHint != null) lblHint.ForeColor = UiTheme.Faint;

            UpdateButtonSelections();
        }

        private void SyncGroupSelection(List<ModernSegmentButton> list, int selectedVal)
        {
            for (int i = 0; i < list.Count; i++)
            {
                ModernSegmentButton b = list[i];
                int tagVal = (b.Tag is int) ? (int)b.Tag : 0;
                bool isSel = (tagVal == selectedVal);
                b.AccentColor = UiTheme.Primary;
                b.Selected = isCustomMode && isSel;
                b.IsPreset = (!isCustomMode && isSel);
                b.Invalidate();
            }
        }

        private void UpdateButtonSelections()
        {
            SyncGroupSelection(stageButtons, selectedStage);
            SyncGroupSelection(rateButtons, selectedRate);
            SyncGroupSelection(compButtons, selectedCompetitiveMode);
            SyncGroupSelection(hyperButtons, selectedHyperMode);
            SyncGroupSelection(sc1Buttons, selectedSpeedClickSlot1);
            SyncGroupSelection(sc2Buttons, selectedSpeedClickSlot2);
            SyncGroupSelection(lodButtons, selectedLodTenthsMm);
            SyncGroupSelection(debounceButtons, selectedDebounceTimeMs);
            SyncGroupSelection(motionSyncButtons, selectedMotionSync);
            SyncGroupSelection(rippleButtons, selectedRippleControl);
            SyncGroupSelection(angleSnapButtons, selectedAngleSnap);
        }

        private void SaveProfileAndClose()
        {
            GameProfile result = new GameProfile(processName);
            result.ExePath = currentProfile != null ? currentProfile.ExePath : "";
            result.FriendlyTitle = currentProfile != null ? currentProfile.FriendlyTitle : "";
            if (isCustomMode)
            {
                result.CustomDpiStage = selectedStage;
                result.CustomPollingRate = selectedRate;
                result.CustomCompetitiveMode = supportsCompetitiveMode ? selectedCompetitiveMode : currentProfile.CustomCompetitiveMode;
                result.CustomHyperMode = supportsHyperMode ? selectedHyperMode : currentProfile.CustomHyperMode;
                result.CustomSpeedClickSlot1 = supportsSpeedClick ? selectedSpeedClickSlot1 : currentProfile.CustomSpeedClickSlot1;
                result.CustomSpeedClickSlot2 = supportsSpeedClick ? selectedSpeedClickSlot2 : currentProfile.CustomSpeedClickSlot2;
                result.CustomLodTenthsMm = (supportedLodTenthsMm != null && supportedLodTenthsMm.Length > 0) ? selectedLodTenthsMm : currentProfile.CustomLodTenthsMm;
                result.CustomDebounceTimeMs = (supportedDebounceTimesMs != null && supportedDebounceTimesMs.Length > 0) ? selectedDebounceTimeMs : currentProfile.CustomDebounceTimeMs;
                result.CustomMotionSync = supportsMotionSync ? selectedMotionSync : currentProfile.CustomMotionSync;
                result.CustomRippleControl = supportsRippleControl ? selectedRippleControl : currentProfile.CustomRippleControl;
                result.CustomAngleSnap = supportsAngleSnap ? selectedAngleSnap : currentProfile.CustomAngleSnap;
            }
            else
            {
                result.CustomDpiStage = 0;
                result.CustomPollingRate = 0;
                result.CustomCompetitiveMode = 0;
                result.CustomHyperMode = 0;
                result.CustomSpeedClickSlot1 = 0;
                result.CustomSpeedClickSlot2 = 0;
                result.CustomLodTenthsMm = 0;
                result.CustomDebounceTimeMs = -1;
                result.CustomMotionSync = 0;
                result.CustomRippleControl = 0;
                result.CustomAngleSnap = 0;
            }

            if (onSaveCallback != null)
            {
                onSaveCallback(result);
            }
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}
