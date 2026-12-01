// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 1. 目标平台与编译规范：严格维持 C# 5.0 语法标准与 .NET Framework 4.0 兼容性。严禁引入任何第三方包或依赖。
// 2. 编码规范：所有文件严格保存为 UTF-8 带签名（BOM）格式，防止中文字符乱码。
// 3. 架构规范：本文件属于 MainForm 的分部类 (partial class) 之一。修改时请保持职责清晰，任何新增方法或逻辑请同步维护 ARCHITECTURE.md。
// 模块描述: MainForm 硬件通信调度、后台状态轮询、DPI实时监听、游戏全屏感知与界面状态同步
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
        private void StartDpiMonitor()
        {
            if (dpiMonitorThread != null && dpiMonitorThread.IsAlive) return;
            isDpiMonitorRunning = true;
            dpiMonitorThread = new Thread(DpiMonitorWorker);
            dpiMonitorThread.IsBackground = true;
            dpiMonitorThread.Name = "RazerDpiMonitorWorker";
            dpiMonitorThread.Start();
        }

        private void StopDpiMonitor()
        {
            isDpiMonitorRunning = false;
            try { dpiMonitorWakeEvent.Set(); } catch { }
            RapooDeviceHelper.CloseRapooStream();
        }

        public static int CalculateAdaptiveDpiPollInterval(double idleSeconds, bool isSleeping, string brand)
        {
            return CalculateAdaptiveDpiPollInterval(idleSeconds, isSleeping, brand, false, 0);
        }

        public static int CalculateAdaptiveDpiPollInterval(double idleSeconds, bool isSleeping, string brand, bool isGamingActive, long burstUntilTicks = 0)
        {
            if (isSleeping) return 2000;
            bool isBurstActive = (burstUntilTicks > 0 && DateTime.UtcNow.Ticks < burstUntilTicks);
            if (isGamingActive || isBurstActive)
            {
                if (!string.IsNullOrEmpty(brand) && brand.Equals("CRDRAKO", StringComparison.OrdinalIgnoreCase))
                {
                    return 500;
                }
                if (!string.IsNullOrEmpty(brand) && (brand.Equals("Rapoo", StringComparison.OrdinalIgnoreCase) || brand.Equals("雷柏", StringComparison.OrdinalIgnoreCase)))
                {
                    return 200;
                }
                return 50;
            }
            if (idleSeconds >= 30.0) return 1000;
            if (!string.IsNullOrEmpty(brand) && brand.Equals("CRDRAKO", StringComparison.OrdinalIgnoreCase))
            {
                return 500;
            }
            if (!string.IsNullOrEmpty(brand) && (brand.Equals("Rapoo", StringComparison.OrdinalIgnoreCase) || brand.Equals("雷柏", StringComparison.OrdinalIgnoreCase)))
            {
                return 200;
            }
            return 50;
        }

        public static bool EvaluateDpiCalibrationResult(int hwDpi, int hwStage, int recordedDpi, int recordedStage)
        {
            if (hwDpi <= 0 || hwStage <= 0) return false;
            if (recordedDpi <= 0) return true;
            return (hwDpi != recordedDpi || hwStage != recordedStage);
        }

        private void PerformInstantDpiCalibration(MouseBatteryInfo cur)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return;
            if (cur == null || cur.Category != DeviceCategory.Mouse) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    int qDpi, qDpiY, qStage, qCount;
                    if (HardwareCommandBus.FastQueryDpi(cur, out qDpi, out qDpiY, out qStage, out qCount))
                    {
                        if (EvaluateDpiCalibrationResult(qDpi, qStage, cur.Dpi, cur.DpiStage))
                        {
                            this.SafeBeginInvoke(new Action(() =>
                            {
                                OnDpiChanged(cur.Brand ?? "Mouse", qDpi, qStage, qCount, cur.DeviceId, qDpiY);
                            }));
                        }
                    }
                }
                catch { }
            });
        }

        private void DpiMonitorWorker()
        {
            EnableMouseWakeDetector(true);
            DateTime workerStartUtc = DateTime.UtcNow;
            DateTime lastCrdrakoDpiPollTime = DateTime.MinValue;
            while (isDpiMonitorRunning)
            {
                try
                {
                    // 0a. 若用户已手动开启「暂停设备通信 (释放给网页驱动)」，立即彻底静默，绝不触碰任何 HID 通道
                    if (HardwareCommandBus.IsCommunicationPaused)
                    {
                        isDpiMonitorSleeping = true;
                        dpiMonitorWakeEvent.WaitOne(500);
                        continue;
                    }

                    // 0. 启动缓冲期：等待首轮 DeviceManager 全量扫描完成，避免 T=0ms 与 QueryAllRazerDevices 抢同一把 HID 锁并撞击 EP0
                    var devicesSnapshot = activeDevices;
                    var selectedSnapshot = selectedDevice;
                    if ((devicesSnapshot == null || devicesSnapshot.Count == 0) &&
                        (DateTime.UtcNow - workerStartUtc).TotalMilliseconds < 3500)
                    {
                        dpiMonitorWakeEvent.WaitOne(300);
                        continue;
                    }

                    // 0. 前台正在下发或调整 DPI：主动避让静默，绝不与硬件总线抢锁，绝不读取瞬态旧报文导致 UI 闪回
                    long suppressUntil = System.Threading.Interlocked.Read(ref dpiMonitorSuppressUntilTicks);
                    if (DateTime.UtcNow.Ticks < suppressUntil)
                    {
                        dpiMonitorWakeEvent.WaitOne(80);
                        continue;
                    }

                    // 1. 若用户未开启 DPI OSD 提示且主窗口未在前台显示，休眠省电零占用
                    if (!dpiOsdEnabled && !this.Visible)
                    {
                        dpiMonitorWakeEvent.WaitOne(800);
                        continue;
                    }

                    // 2. 收集当前支持极速硬件 DPI 监听的鼠标设备（通过统一 Capabilities 契约与 HardwareCommandBus 调度）
                    List<MouseBatteryInfo> monitorTargets = new List<MouseBatteryInfo>();
                    if (selectedSnapshot != null && selectedSnapshot.Category == DeviceCategory.Mouse)
                    {
                        HardwareDriverRegistry.EnsureCapabilitiesInitialized(selectedSnapshot);
                        if (selectedSnapshot.Capabilities != null && selectedSnapshot.Capabilities.SupportsFastDpiMonitor)
                        {
                            monitorTargets.Add(selectedSnapshot);
                        }
                    }
                    if (devicesSnapshot != null)
                    {
                        for (int i = 0; i < devicesSnapshot.Count; i++)
                        {
                            var d = devicesSnapshot[i];
                            if (d != null && d.Category == DeviceCategory.Mouse && d.IsConnected && !d.IsSleeping)
                            {
                                HardwareDriverRegistry.EnsureCapabilitiesInitialized(d);
                                if (d.Capabilities != null && d.Capabilities.SupportsFastDpiMonitor)
                                {
                                    bool exists = false;
                                    for (int k = 0; k < monitorTargets.Count; k++)
                                    {
                                        if (string.Equals(monitorTargets[k].DeviceId, d.DeviceId, StringComparison.OrdinalIgnoreCase))
                                        {
                                            exists = true;
                                            break;
                                        }
                                    }
                                    if (!exists) monitorTargets.Add(d);
                                }
                            }
                        }
                    }

                    if (monitorTargets.Count == 0 && (selectedSnapshot == null || selectedSnapshot.Category == DeviceCategory.Mouse))
                    {
                        monitorTargets.Add(null);
                    }

                    long lastTicks = System.Threading.Interlocked.Read(ref lastTargetMouseActivityTicks);
                    double idleSec = (DateTime.UtcNow.Ticks - lastTicks) / (double)TimeSpan.TicksPerSecond;
                    if (idleSec < 0) idleSec = 0;

                    bool anySuccess = false;
                    bool anyTargetSleeping = isMouseSleeping;

                    for (int tIdx = 0; tIdx < monitorTargets.Count; tIdx++)
                    {
                        var targetDev = monitorTargets[tIdx];
                        if (targetDev != null && targetDev.IsSleeping)
                        {
                            anyTargetSleeping = true;
                            continue;
                        }

                        bool isRapooTarget = targetDev != null && (string.Equals(targetDev.Brand, "Rapoo", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(targetDev.Brand, "雷柏", StringComparison.OrdinalIgnoreCase));
                        if (isRapooTarget)
                        {
                            if ((DateTime.Now - lastRapooDpiPollTime).TotalMilliseconds < 200)
                                continue;
                            lastRapooDpiPollTime = DateTime.Now;
                        }

                        // CompX 64B 单槽 Feature 通道（CRDRAKO KO-ONE）避免高频 50ms 抢占官方 WebHID 网页驱动信箱，
                        // 仅在 500ms 节拍下短连接读取并立刻释放句柄。
                        bool isCrdrakoTarget = targetDev != null && string.Equals(targetDev.Brand, "CRDRAKO", StringComparison.OrdinalIgnoreCase);
                        if (isCrdrakoTarget)
                        {
                            if ((DateTime.Now - lastCrdrakoDpiPollTime).TotalMilliseconds < 500)
                                continue;
                            lastCrdrakoDpiPollTime = DateTime.Now;
                        }

                        int dpi = 0, dpiY = 0, stage = 0, count = 0;
                        bool queryOk = false;
                        if (targetDev != null && (targetDev.Brand == "Zaopin" || targetDev.Brand == "皂品" || targetDev.Brand == "VGN") && targetDev.Category == DeviceCategory.Mouse)
                        {
                            int zStage = VgnDeviceHelper.FastQueryVgnDpiStage();
                            if (zStage >= 1)
                            {
                                stage = zStage;
                                queryOk = true;
                                if (targetDev.DpiStages != null && targetDev.DpiStages.Length >= zStage)
                                {
                                    dpi = targetDev.DpiStages[zStage - 1];
                                    dpiY = dpi;
                                    count = targetDev.DpiStages.Length;
                                }
                            }
                        }
                        if (targetDev != null)
                        {
                            queryOk = HardwareCommandBus.FastQueryDpi(targetDev, out dpi, out dpiY, out stage, out count);
                        }
                        else
                        {
                            queryOk = RazerDeviceHelper.FastQueryDpi(out dpi, out dpiY, out stage, out count, null);
                        }

                        if (queryOk)
                        {
                            anySuccess = true;
                            int validCount = count > 0 ? count : 5;
                            if (dpi >= 50 && dpi <= 50000 && stage >= 1 && stage <= validCount)
                            {
                                string key = (targetDev != null && !string.IsNullOrEmpty(targetDev.DeviceId)) ? targetDev.DeviceId : ((targetDev != null && !string.IsNullOrEmpty(targetDev.Brand)) ? targetDev.Brand : "default");
                                int prevDpi = -1;
                                int prevStage = -1;
                                lastMonitoredDpis.TryGetValue(key, out prevDpi);
                                lastMonitoredStages.TryGetValue(key, out prevStage);

                                if (prevDpi != -1 && (dpi != prevDpi || stage != prevStage))
                                {
                                    System.Threading.Interlocked.Exchange(ref dpiMonitorBurstUntilTicks, DateTime.UtcNow.Ticks + TimeSpan.FromSeconds(5).Ticks);
                                    int candDpi = -1;
                                    int candStage = -1;
                                    pendingDpiCandidates.TryGetValue(key, out candDpi);
                                    pendingStageCandidates.TryGetValue(key, out candStage);

                                    if (isRapooTarget || (candDpi == dpi && candStage == stage))
                                    {
                                        pendingDpiCandidates.Remove(key);
                                        pendingStageCandidates.Remove(key);

                                        int newDpi = dpi;
                                        int newDpiY = dpiY;
                                        int newStage = stage;
                                        int newCount = count;
                                        string notifyBrand = targetDev != null ? (targetDev.Brand ?? "Mouse") : "Razer";
                                        string notifyDevId = targetDev != null ? targetDev.DeviceId : null;
                                        try
                                        {
                                            this.SafeBeginInvoke(new Action(() => {
                                                OnDpiChanged(notifyBrand, newDpi, newStage, newCount, notifyDevId, newDpiY);
                                            }));
                                        }
                                        catch { }

                                        lastMonitoredDpis[key] = dpi;
                                        lastMonitoredStages[key] = stage;
                                        lastMonitoredDpi = dpi;
                                        lastMonitoredStage = stage;
                                    }
                                    else
                                    {
                                        pendingDpiCandidates[key] = dpi;
                                        pendingStageCandidates[key] = stage;
                                    }
                                }
                                else
                                {
                                    pendingDpiCandidates.Remove(key);
                                    pendingStageCandidates.Remove(key);

                                    lastMonitoredDpis[key] = dpi;
                                    lastMonitoredStages[key] = stage;
                                    lastMonitoredDpi = dpi;
                                    lastMonitoredStage = stage;
                                }
                            }
                        }
                        else
                        {
                            if (targetDev != null && targetDev.IsSleeping) anyTargetSleeping = true;
                        }
                    }

                    // 3. 动态自适应调度判定：
                    // - 活跃态 (0~30s): 50ms (Rapoo为200ms) 极速响应
                    // - 渐退态 (>=30s 且硬件未睡): 1000ms 轻量探询
                    // - 彻底休眠态 (问不到了 / 硬件已入睡): 彻底停发一切 2.4G 报文，进入 2000ms 事件挂起静默
                    bool isDeepSleeping = monitorTargets.Count == 0 || anyTargetSleeping || (!anySuccess && idleSec >= 30.0);
                    string primaryBrand = (selectedDevice != null && !string.IsNullOrEmpty(selectedDevice.Brand)) ? selectedDevice.Brand : "Razer";
                    long burstTicks = System.Threading.Interlocked.Read(ref dpiMonitorBurstUntilTicks);
                    int pollSleep = CalculateAdaptiveDpiPollInterval(idleSec, isDeepSleeping, primaryBrand, isGamingActive, burstTicks);

                    if (isDeepSleeping)
                    {
                        isDpiMonitorSleeping = true;
                        dpiMonitorWakeEvent.WaitOne(pollSleep);
                    }
                    else
                    {
                        isDpiMonitorSleeping = false;
                        dpiMonitorWakeEvent.WaitOne(pollSleep);
                    }
                }
                catch { }
            }
        }

        private void OnDpiChanged(string brand, int newDpi, int newStage, int stageCount, string deviceId = null, int customDpiY = -1)
        {
            int curDpiY = (customDpiY > 0) ? customDpiY : newDpi;

            if (activeDevices != null)
            {
                MouseBatteryInfo matched = null;
                if (!string.IsNullOrEmpty(deviceId))
                {
                    string normTarget = RazerDeviceHelper.NormalizeRazerDeviceId(deviceId);
                    matched = activeDevices.Find(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) ||
                                                      string.Equals(RazerDeviceHelper.NormalizeRazerDeviceId(d.DeviceId), normTarget, StringComparison.OrdinalIgnoreCase));
                }
                if (matched == null)
                {
                    matched = activeDevices.Find(d => d.Brand == brand);
                }
                if (matched != null)
                {
                    matched.Dpi = newDpi;
                    matched.DpiStage = newStage;
                    matched.DpiStageCount = stageCount;
                    if (customDpiY > 0) matched.DpiY = customDpiY; else if (matched.DpiStagesY != null && matched.DpiStagesY.Length >= newStage && newStage >= 1)
                    {
                        matched.DpiY = matched.DpiStagesY[newStage - 1];
                    }
                    else if (brand == "Valkyrie" && ValkyrieDeviceHelper.CachedDpiY > 0)
                    {
                        matched.DpiY = ValkyrieDeviceHelper.CachedDpiY;
                    }
                    else if (brand == "Razer" && RazerDeviceHelper.CachedDpiY > 0)
                    {
                        matched.DpiY = RazerDeviceHelper.CachedDpiY;
                    }
                    else if (brand == "Rapoo" && RapooDeviceHelper.CachedDpiY > 0)
                    {
                        matched.DpiY = RapooDeviceHelper.CachedDpiY;
                    }
                    else
                    {
                        matched.DpiY = newDpi;
                    }
                    curDpiY = matched.DpiY;
                }
            }

            if (customDpiY > 0) curDpiY = customDpiY; else if (curDpiY <= 0)
            {
                if (brand == "Valkyrie" && ValkyrieDeviceHelper.CachedDpiY > 0) curDpiY = ValkyrieDeviceHelper.CachedDpiY;
                else if (brand == "Razer" && RazerDeviceHelper.CachedDpiY > 0) curDpiY = RazerDeviceHelper.CachedDpiY;
                else if (brand == "Rapoo" && RapooDeviceHelper.CachedDpiY > 0) curDpiY = RapooDeviceHelper.CachedDpiY;
                else curDpiY = newDpi;
            }

            // 物理按键切档同步：非游戏状态下，动态追踪鼠标硬件当前真实档位，绝不被旧内存值覆盖
            if (!isGamingActive && newStage > 0)
            {
                desktopDpiStage = newStage;
                SaveConfig();
            }

            if (dpiOsdEnabled && osdForm != null)
            {
                bool isGameOptProtect = osdForm.IsDualOptimizationMode && ((DateTime.Now - lastGameOptOsdTime).TotalMilliseconds < 2500);
                if (!isGameOptProtect)
                {
                    osdForm.ShowDpi(newDpi, curDpiY, newStage, stageCount, brand);
                }
            }

            if (lastInfo != null && (string.IsNullOrEmpty(deviceId) ||
                                     string.Equals(lastInfo.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(RazerDeviceHelper.NormalizeRazerDeviceId(lastInfo.DeviceId), RazerDeviceHelper.NormalizeRazerDeviceId(deviceId), StringComparison.OrdinalIgnoreCase)))
            {
                if (lastInfo.Brand == brand)
                {
                    lastInfo.Dpi = newDpi;
                    lastInfo.DpiY = curDpiY;
                    lastInfo.DpiStage = newStage;
                    lastInfo.DpiStageCount = stageCount;
                }
            }

            if (selectedDevice != null && (string.IsNullOrEmpty(deviceId) ||
                                           string.Equals(selectedDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(RazerDeviceHelper.NormalizeRazerDeviceId(selectedDevice.DeviceId), RazerDeviceHelper.NormalizeRazerDeviceId(deviceId), StringComparison.OrdinalIgnoreCase)))
            {
                if (selectedDevice.Brand == brand)
                {
                    selectedDevice.Dpi = newDpi;
                    selectedDevice.DpiY = curDpiY;
                    selectedDevice.DpiStage = newStage;
                    selectedDevice.DpiStageCount = stageCount;

                    if (brand == "Rapoo")
                    {
                        if (tileRapooDpi != null)
                        {
                            tileRapooDpi.ValueText = newDpi.ToString();
                            tileRapooDpi.Badge = "";
                            tileRapooDpi.Invalidate();
                        }
                    }

                    // Highlight corresponding segment button (for all mice: Razer, Valkyrie, Logitech, Rapoo)
                    if (btnDpiStages != null)
                    {
                        if (isGamingActive && autoGameDpiEnabled)
                        {
                            if (newStage > 0 && newStage <= 5) inGameRuntimeDpiStage = newStage;
                            UpdateGameDpiButtonSelection(newStage);
                            if (desktopDpiStage > 0) HighlightDpiStage(desktopDpiStage);
                        }
                        else
                        {
                            HighlightDpiStage(newStage);
                        }
                        UpdatePollingRateDisplayStates(); for (int i = 0; false && i < btnDpiStages.Length; i++)
                        {
                            bool isCur = (newStage > 0 && i < stageCount)
                                ? (i == (newStage - 1))
                                : (i < dpiStageValues.Length && dpiStageValues[i] == newDpi);
                            btnDpiStages[i].Selected = isCur;
                        }
                    }

                    // Update Tray DPI submenu checks
                    if (dpiMenu != null)
                    {
                        foreach (ToolStripItem item in dpiMenu.DropDownItems)
                        {
                            var mi = item as ToolStripMenuItem;
                            if (mi != null && mi.Tag != null)
                            {
                                mi.Checked = ((int)mi.Tag == newDpi);
                            }
                        }
                    }

                    // Update status text
                    UpdateStatusDisplay();
                }
            }
        }

        internal void SuppressDpiMonitoring(int durationMs)
        {
            long until = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(durationMs).Ticks;
            System.Threading.Interlocked.Exchange(ref dpiMonitorSuppressUntilTicks, until);
        }

        internal void QueueDpiHardwareDispatch(MouseBatteryInfo dev, int dpiX, int dpiY, int stage, string brand, string devId, int prevDpi = -1, int prevDpiY = -1, int prevStage = -1)
        {
            if (dev == null) return;
            lock (dpiDispatchLock)
            {
                pendingDpiTarget = new DpiDispatchTarget
                {
                    Device = dev,
                    TargetDpi = dpiX,
                    TargetDpiY = dpiY,
                    TargetStage = stage,
                    PreviousDpi = prevDpi > 0 ? prevDpi : (dev.Dpi > 0 ? dev.Dpi : 800),
                    PreviousDpiY = prevDpiY > 0 ? prevDpiY : (dev.DpiY > 0 ? dev.DpiY : 800),
                    PreviousStage = prevStage > 0 ? prevStage : (dev.DpiStage > 0 ? dev.DpiStage : 1),
                    Brand = brand != null ? brand : "Mouse",
                    DeviceId = devId
                };

                if (isDpiDispatching)
                {
                    return;
                }

                isDpiDispatching = true;
                new Thread(DpiDispatchWorker) { IsBackground = true }.Start();
            }
        }

        private void DpiDispatchWorker()
        {
            while (true)
            {
                DpiDispatchTarget target;
                lock (dpiDispatchLock)
                {
                    target = pendingDpiTarget;
                    pendingDpiTarget = null;
                    if (target == null)
                    {
                        isDpiDispatching = false;
                        return;
                    }
                }

                if (target.Device != null)
                {
                    try
                    {
                        SuppressDpiMonitoring(1000);

                        if (target.Device.Brand == "Zaopin" || target.Device.Brand == "皂品" || target.Device.Brand == "VGN")
                        {
                            if (target.TargetStage > 0)
                            {
                                VgnDeviceHelper.SetVgnDpiStage(target.TargetStage);
                            }
                            else
                            {
                                int activeStage = target.Device.DpiStage > 0 ? target.Device.DpiStage : 1;
                                VgnDeviceHelper.SetVgnDpiValue(target.TargetDpi, activeStage - 1);
                            }
                        }

                        bool ok = HardwareCommandBus.SetDpi(target.Device, target.TargetDpi, target.TargetDpiY, target.TargetStage);
                        if (ok)
                        {
                            DriverStateStore.SaveDpiState(target.DeviceId, target.TargetDpi, target.TargetDpiY, target.TargetStage, target.Device.PollingRate);
                        }
                        else
                        {
                            // 硬件通信被拒或底层失败：自动优雅回滚至先前的稳定配置，捍卫数据契约
                            try
                            {
                                this.SafeBeginInvoke(new Action(() => {
                                    if (target.Device != null)
                                    {
                                        target.Device.Dpi = target.PreviousDpi;
                                        target.Device.DpiY = target.PreviousDpiY;
                                        target.Device.DpiStage = target.PreviousStage;
                                        if (target.PreviousStage > 0)
                                        {
                                            desktopDpiStage = target.PreviousStage;
                                            HighlightDpiStage(target.PreviousStage);
                                        }
                                        UpdatePollingRateDisplayStates();
                                        UpdateStatusDisplay();
                                    }
                                }));
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
        }

        public void SetDpiFromUI(int dpi)
        {
            SetDpiForDevice(dpi, null);
        }

        public void SetDpiForDevice(int dpi, MouseBatteryInfo explicitDev)
        {
            if (dpi < 50 || dpi > 50000) return;
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null) return;

            int targetStage = -1;
            for (int i = 0; i < dpiStageValues.Length; i++)
            {
                if (dpiStageValues[i] == dpi)
                {
                    targetStage = i + 1;
                    break;
                }
            }

            if (isGamingActive && autoGameDpiEnabled)
            {
                // 处于游戏运行中时：调节日常 DPI 仅更新退出恢复目标，不改变鼠标当前电竞硬件状态
                desktopDpiStage = (targetStage > 0) ? targetStage : 1;
                SaveConfig();
                UpdatePollingRateDisplayStates();
                return;
            }

            desktopDpiStage = (targetStage > 0) ? targetStage : 1;
            SaveConfig();

            int dpiY = dpi;
            if (targetStage > 0 && curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage)
            {
                dpiY = curDev.DpiStagesY[targetStage - 1];
            }
            else if (curDev.DpiY > 0)
            {
                dpiY = curDev.DpiY;
            }

            // 【零延迟乐观 UI 响应】瞬间点亮界面，状态同步
            curDev.Dpi = dpi;
            curDev.DpiY = dpiY;
            if (targetStage > 0) curDev.DpiStage = targetStage;
            HighlightDpiStage(targetStage > 0 ? targetStage : 1);
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            // 避让轮询并同步监管基准
            SuppressDpiMonitoring(1200);
            SyncMonitoredDpiState(dpi, targetStage > 0 ? targetStage : 1, curDev.DeviceId);

            if (dpiOsdEnabled && osdForm != null && (DateTime.Now - lastGameOptOsdTime).TotalMilliseconds >= 2500)
            {
                // 档位数只能来自实际档位表，不得凭空补 5。
                int validCount = (dpiStageValues != null) ? dpiStageValues.Length : 0;
                osdForm.ShowDpi(dpi, dpiY, targetStage > 0 ? targetStage : 1, validCount, curDev.Brand != null ? curDev.Brand : "Mouse");
            }

            // 统一走单任务防抖队列下发
            QueueDpiHardwareDispatch(curDev, dpi, dpiY, targetStage, curDev.Brand != null ? curDev.Brand : "Mouse", curDev.DeviceId);
        }

        // 回报率写入能力解析：Logitech 由 Helper 的持久化能力缓存给出（三态），
        // 其它品牌暂不探测，保持原值（通常为 null = 未知，UI 保持可点）。
        private static bool? ResolvePollingRateWriteCapability(MouseBatteryInfo dev)
        {
            if (dev == null) return null;
            if (dev.Brand == "Logitech" || dev.Brand == "罗技")
            {
                return LogitechDeviceHelper.GetPollingRateWriteCapability(dev.DeviceId);
            }
            return dev.SupportsPollingRateWrite;
        }

        // 当前选中设备是否被固件锁死回报率写入（三态：只有明确 false 才算锁死）
        private bool IsPollingRateWriteBlocked()
        {
            var curDev = selectedDevice ?? GetActiveMouseDevice();
            return curDev != null && curDev.SupportsPollingRateWrite == false;
        }

        public void SetPollingRateFromUI(int hz)
        {
            SetPollingRateForDevice(hz, null);
        }

        public void SetPollingRateForDevice(int hz, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev != null && curDev.SupportsPollingRateWrite == false) return;

            desktopPollingRate = hz;
            SaveConfig();

            if (curDev == null) return;

            new Thread(() => {
                bool ok = false;
                if (curDev != null && (curDev.Brand == "Zaopin" || curDev.Brand == "皂品" || curDev.Brand == "VGN"))
                {
                    ok = VgnDeviceHelper.SetVgnPollingRate(hz);
                }
                if (!isGamingActive || !autoGameRateEnabled)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        ok = HardwareCommandBus.SetPollingRate(curDev, hz);
                        if (ok) break;
                        Thread.Sleep(60);
                    }
                }
                else
                {
                    ok = true;
                }

                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        if ((!isGamingActive || !autoGameRateEnabled) && curDev != null) curDev.PollingRate = hz;
                        if ((!isGamingActive || !autoGameRateEnabled) && lastInfo != null && lastInfo.DeviceId == (curDev != null ? curDev.DeviceId : "")) lastInfo.PollingRate = hz;
                        UpdateDesktopRateButtonSelection(hz);
                        UpdatePollingRateDisplayStates();
                        UpdateStatusDisplay();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGamePollingRateFromUI(int hz)
        {
            gamePollingRate = hz;
            if (isGamingActive && autoGameRateEnabled) inGameRuntimePollingRate = hz;
            UpdateGameRateButtonSelection(hz);
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameRateEnabled)
            {
                ApplyGamePollingRate();
            }
        }

        public void SetGameDpiStageFromUI(int stage)
        {
            // 档位上限取设备实际档位数，绝不写死 5。
            int stageLimit = (dpiStageList != null && dpiStageList.Count > 0) ? dpiStageList.Count : 0;
            if (stageLimit > 0 && (stage < 1 || stage > stageLimit)) stage = 1;
            if (stage < 1) stage = 1;
            gameDpiStage = stage;
            if (isGamingActive && autoGameDpiEnabled) inGameRuntimeDpiStage = stage;
            UpdateGameDpiButtonSelection(stage);
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameDpiEnabled)
            {
                ApplyGameDpiStage();
            }
        }

        private void MarkManualTuningWrite()
        {
            Interlocked.Exchange(ref lastManualTuningWriteTicks, DateTime.UtcNow.Ticks);
        }

        private bool IsManualTuningWriteGraceActive()
        {
            long ticks = Interlocked.Read(ref lastManualTuningWriteTicks);
            return ticks > 0 && (DateTime.UtcNow.Ticks - ticks) < TimeSpan.FromSeconds(2.5).Ticks;
        }

        public void SetCompetitiveModeFromUI(bool enabled)
        {
            SetCompetitiveModeForDevice(enabled, null);
        }

        public void SetCompetitiveModeForDevice(bool enabled, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingCompetitiveMode(curDev)) return;

            bool prevDesktop = desktopCompetitiveMode;
            bool prevDevVal = curDev.CompetitiveMode;
            desktopCompetitiveMode = enabled;

            bool shouldWriteNow = (!isGamingActive || !autoGameCompModeEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.CompetitiveMode = enabled;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastInfo.CompetitiveMode = enabled;
            }
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetCompetitiveMode(curDev, enabled);
                    if (ok) break;
                    Thread.Sleep(40);
                }

                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopCompetitiveMode = enabled;
                            curDev.CompetitiveMode = enabled;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.CompetitiveMode = enabled;
                            }
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopCompetitiveMode = prevDesktop;
                            curDev.CompetitiveMode = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.CompetitiveMode = prevDevVal;
                            }
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameCompetitiveModeFromUI(bool enabled)
        {
            gameCompetitiveMode = enabled;
            if (isGamingActive && autoGameCompModeEnabled) inGameRuntimeCompetitiveMode = enabled;
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameCompModeEnabled)
            {
                ApplyGameCompetitiveMode();
            }
        }

        private void SetAutoGameCompModeEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingCompetitiveMode()) enabled = false;
            autoGameCompModeEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameCompMode != null) chkAutoGameCompMode.Checked = enabled;
                if (autoGameCompToggleItem != null) autoGameCompToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            if (!enabled && isGamingActive)
            {
                RestoreDesktopCompetitiveMode();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                    activeGameProfileKey = "";
                    profileSwitchTickCount = 0;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGameCompetitiveMode();
            }
        }

        public void SetHyperModeFromUI(bool enabled)
        {
            SetHyperModeForDevice(enabled, null);
        }

        public void SetHyperModeForDevice(bool enabled, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingHyperMode(curDev)) return;

            bool prevDesktop = desktopHyperMode;
            bool prevDevVal = curDev.HyperMode;
            desktopHyperMode = enabled;

            bool shouldWriteNow = (!isGamingActive || !autoGameHyperModeEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.HyperMode = enabled;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastInfo.HyperMode = enabled;
            }
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetHyperMode(curDev, enabled);
                    if (ok) break;
                    Thread.Sleep(40);
                }

                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopHyperMode = enabled;
                            curDev.HyperMode = enabled;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.HyperMode = enabled;
                            }
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopHyperMode = prevDesktop;
                            curDev.HyperMode = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.HyperMode = prevDevVal;
                            }
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameHyperModeFromUI(bool enabled)
        {
            gameHyperMode = enabled;
            if (isGamingActive && autoGameHyperModeEnabled) inGameRuntimeHyperMode = enabled;
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameHyperModeEnabled)
            {
                ApplyGameHyperMode();
            }
        }

        private void SetAutoGameHyperModeEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingHyperMode()) enabled = false;
            autoGameHyperModeEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Checked = enabled;
                if (autoGameHyperToggleItem != null) autoGameHyperToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            if (!enabled && isGamingActive)
            {
                RestoreDesktopHyperMode();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                    activeGameProfileKey = "";
                    profileSwitchTickCount = 0;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGameHyperMode();
            }
        }

        public void SetSpeedClickFromUI(bool slot1, bool slot2)
        {
            SetSpeedClickForDevice(slot1, slot2, null);
        }

        public void SetSpeedClickForDevice(bool slot1, bool slot2, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingSpeedClick(curDev)) return;

            bool prevDesktop1 = desktopSpeedClickSlot1;
            bool prevDesktop2 = desktopSpeedClickSlot2;
            bool prevDev1 = curDev.SpeedClickSlot1;
            bool prevDev2 = curDev.SpeedClickSlot2;
            desktopSpeedClickSlot1 = slot1;
            desktopSpeedClickSlot2 = slot2;

            bool shouldWriteNow = (!isGamingActive || !autoGameSpeedClickEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.SpeedClickSlot1 = slot1;
            curDev.SpeedClickSlot2 = slot2;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastInfo.SpeedClickSlot1 = slot1;
                lastInfo.SpeedClickSlot2 = slot2;
            }
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetSpeedClick(curDev, slot1, slot2);
                    if (ok) break;
                    Thread.Sleep(40);
                }

                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopSpeedClickSlot1 = slot1;
                            desktopSpeedClickSlot2 = slot2;
                            curDev.SpeedClickSlot1 = slot1;
                            curDev.SpeedClickSlot2 = slot2;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.SpeedClickSlot1 = slot1;
                                lastInfo.SpeedClickSlot2 = slot2;
                            }
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopSpeedClickSlot1 = prevDesktop1;
                            desktopSpeedClickSlot2 = prevDesktop2;
                            curDev.SpeedClickSlot1 = prevDev1;
                            curDev.SpeedClickSlot2 = prevDev2;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.SpeedClickSlot1 = prevDev1;
                                lastInfo.SpeedClickSlot2 = prevDev2;
                            }
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameSpeedClickFromUI(bool slot1, bool slot2)
        {
            gameSpeedClickSlot1 = slot1;
            gameSpeedClickSlot2 = slot2;
            if (isGamingActive && autoGameSpeedClickEnabled)
            {
                inGameRuntimeSpeedClickSlot1 = slot1;
                inGameRuntimeSpeedClickSlot2 = slot2;
            }
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameSpeedClickEnabled)
            {
                ApplyGameSpeedClick();
            }
        }

        private void SetAutoGameSpeedClickEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingSpeedClick()) enabled = false;
            autoGameSpeedClickEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Checked = enabled;
                if (autoGameSpeedClickToggleItem != null) autoGameSpeedClickToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            if (!enabled && isGamingActive)
            {
                RestoreDesktopSpeedClick();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                    activeGameProfileKey = "";
                    profileSwitchTickCount = 0;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGameSpeedClick();
            }
        }

        private bool IsAnyAutoGameOptFeatureEnabledForSelectedDevice()
        {
            return autoGameRateEnabled || autoGameDpiEnabled ||
                   (IsSelectedDeviceSupportingCompetitiveMode() && autoGameCompModeEnabled) ||
                   (IsSelectedDeviceSupportingHyperMode() && autoGameHyperModeEnabled) ||
                   (IsSelectedDeviceSupportingSpeedClick() && autoGameSpeedClickEnabled) ||
                   (IsSelectedDeviceSupportingDebounceTime() && autoGameDebounceEnabled) ||
                   (IsSelectedDeviceSupportingMotionSync() && autoGameMotionSyncEnabled) ||
                   (IsSelectedDeviceSupportingRippleControl() && autoGameRippleControlEnabled) ||
                   (IsSelectedDeviceSupportingAngleSnap() && autoGameAngleSnapEnabled) ||
                   (IsSelectedDeviceSupportingLod() && autoGameLodEnabled);
        }

        public void SetDebounceTimeFromUI(int debounceMs)
        {
            SetDebounceTimeForDevice(debounceMs, null);
        }

        public void SetDebounceTimeForDevice(int debounceMs, MouseBatteryInfo explicitDev)
        {
            if (debounceMs < 0 || debounceMs > 50) return;
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingDebounceTime(curDev)) return;

            int prevDesktop = desktopDebounceTimeMs;
            int prevDevVal = curDev.DebounceTimeMs;
            desktopDebounceTimeMs = debounceMs;

            bool shouldWriteNow = (!isGamingActive || !autoGameDebounceEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.DebounceTimeMs = debounceMs;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                lastInfo.DebounceTimeMs = debounceMs;
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetDebounceTime(curDev, debounceMs);
                    if (ok) break;
                    Thread.Sleep(40);
                }
                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopDebounceTimeMs = debounceMs;
                            curDev.DebounceTimeMs = debounceMs;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                                lastInfo.DebounceTimeMs = debounceMs;
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopDebounceTimeMs = prevDesktop;
                            curDev.DebounceTimeMs = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                                lastInfo.DebounceTimeMs = prevDevVal;
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameDebounceTimeFromUI(int debounceMs)
        {
            if (debounceMs < 0 || debounceMs > 50) return;
            gameDebounceTimeMs = debounceMs;
            if (isGamingActive && autoGameDebounceEnabled) inGameRuntimeDebounceTimeMs = debounceMs;
            UpdatePollingRateDisplayStates();
            SaveConfig();
            if (isGamingActive && autoGameDebounceEnabled) ApplyGameDebounceTime();
        }

        private void SetAutoGameDebounceEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingDebounceTime()) enabled = false;
            autoGameDebounceEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameDebounce != null) chkAutoGameDebounce.Checked = enabled;
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = IsAutoGameOptExpandedForSelectedDevice();
                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally { isUpdatingUI = false; }
            SaveConfig();
            if (!enabled && isGamingActive)
            {
                RestoreDesktopDebounceTime();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice()) { isGamingActive = false; activeGameProfileKey = ""; profileSwitchTickCount = 0; }
            }
            else if (enabled && isGamingActive) ApplyGameDebounceTime();
        }

        public void SetMotionSyncFromUI(bool enabled) { SetMotionSyncForDevice(enabled, null); }

        public void SetMotionSyncForDevice(bool enabled, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingMotionSync(curDev)) return;

            bool prevDesktop = desktopMotionSync;
            bool prevDevVal = curDev.MotionSync;
            desktopMotionSync = enabled;

            bool shouldWriteNow = (!isGamingActive || !autoGameMotionSyncEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.MotionSync = enabled;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.MotionSync = enabled;
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetMotionSync(curDev, enabled);
                    if (ok) break;
                    Thread.Sleep(40);
                }
                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopMotionSync = enabled;
                            curDev.MotionSync = enabled;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.MotionSync = enabled;
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopMotionSync = prevDesktop;
                            curDev.MotionSync = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.MotionSync = prevDevVal;
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameMotionSyncFromUI(bool enabled)
        {
            gameMotionSync = enabled;
            if (isGamingActive && autoGameMotionSyncEnabled) inGameRuntimeMotionSync = enabled;
            UpdatePollingRateDisplayStates();
            SaveConfig();
            if (isGamingActive && autoGameMotionSyncEnabled) ApplyGameMotionSync();
        }

        private void SetAutoGameMotionSyncEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingMotionSync()) enabled = false;
            autoGameMotionSyncEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.Checked = enabled;
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = IsAutoGameOptExpandedForSelectedDevice();
                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally { isUpdatingUI = false; }
            SaveConfig();
            if (!enabled && isGamingActive)
            {
                RestoreDesktopMotionSync();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice()) { isGamingActive = false; activeGameProfileKey = ""; profileSwitchTickCount = 0; }
            }
            else if (enabled && isGamingActive) ApplyGameMotionSync();
        }

        public void SetRippleControlFromUI(bool enabled) { SetRippleControlForDevice(enabled, null); }

        public void SetRippleControlForDevice(bool enabled, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingRippleControl(curDev)) return;

            bool prevDesktop = desktopRippleControl;
            bool prevDevVal = curDev.RippleControl;
            desktopRippleControl = enabled;

            bool shouldWriteNow = (!isGamingActive || !autoGameRippleControlEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.RippleControl = enabled;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.RippleControl = enabled;
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetRippleControl(curDev, enabled);
                    if (ok) break;
                    Thread.Sleep(40);
                }
                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopRippleControl = enabled;
                            curDev.RippleControl = enabled;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.RippleControl = enabled;
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopRippleControl = prevDesktop;
                            curDev.RippleControl = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.RippleControl = prevDevVal;
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameRippleControlFromUI(bool enabled)
        {
            gameRippleControl = enabled;
            if (isGamingActive && autoGameRippleControlEnabled) inGameRuntimeRippleControl = enabled;
            UpdatePollingRateDisplayStates();
            SaveConfig();
            if (isGamingActive && autoGameRippleControlEnabled) ApplyGameRippleControl();
        }

        private void SetAutoGameRippleControlEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingRippleControl()) enabled = false;
            autoGameRippleControlEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.Checked = enabled;
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = IsAutoGameOptExpandedForSelectedDevice();
                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally { isUpdatingUI = false; }
            SaveConfig();
            if (!enabled && isGamingActive)
            {
                RestoreDesktopRippleControl();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice()) { isGamingActive = false; activeGameProfileKey = ""; profileSwitchTickCount = 0; }
            }
            else if (enabled && isGamingActive) ApplyGameRippleControl();
        }

        public void SetAngleSnapFromUI(bool enabled) { SetAngleSnapForDevice(enabled, null); }

        public void SetAngleSnapForDevice(bool enabled, MouseBatteryInfo explicitDev)
        {
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingAngleSnap(curDev)) return;

            bool prevDesktop = desktopAngleSnap;
            bool prevDevVal = curDev.AngleSnap;
            desktopAngleSnap = enabled;

            bool shouldWriteNow = (!isGamingActive || !autoGameAngleSnapEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.AngleSnap = enabled;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.AngleSnap = enabled;
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetAngleSnap(curDev, enabled);
                    if (ok) break;
                    Thread.Sleep(40);
                }
                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopAngleSnap = enabled;
                            curDev.AngleSnap = enabled;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.AngleSnap = enabled;
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopAngleSnap = prevDesktop;
                            curDev.AngleSnap = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase)) lastInfo.AngleSnap = prevDevVal;
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameAngleSnapFromUI(bool enabled)
        {
            gameAngleSnap = enabled;
            if (isGamingActive && autoGameAngleSnapEnabled) inGameRuntimeAngleSnap = enabled;
            UpdatePollingRateDisplayStates();
            SaveConfig();
            if (isGamingActive && autoGameAngleSnapEnabled) ApplyGameAngleSnap();
        }

        private void SetAutoGameAngleSnapEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingAngleSnap()) enabled = false;
            autoGameAngleSnapEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.Checked = enabled;
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = IsAutoGameOptExpandedForSelectedDevice();
                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally { isUpdatingUI = false; }
            SaveConfig();
            if (!enabled && isGamingActive)
            {
                RestoreDesktopAngleSnap();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice()) { isGamingActive = false; activeGameProfileKey = ""; profileSwitchTickCount = 0; }
            }
            else if (enabled && isGamingActive) ApplyGameAngleSnap();
        }

        public void SetLodFromUI(int lodTenthsMm)
        {
            SetLodForDevice(lodTenthsMm, null);
        }

        public void SetLodForDevice(int lodTenthsMm, MouseBatteryInfo explicitDev)
        {
            if (lodTenthsMm <= 0) return;
            var curDev = explicitDev ?? selectedDevice ?? GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingLod(curDev)) return;

            int prevDesktop = desktopLodTenthsMm;
            int prevDevVal = curDev.LodTenthsMm;
            desktopLodTenthsMm = lodTenthsMm;

            bool shouldWriteNow = (!isGamingActive || !autoGameLodEnabled);
            if (!shouldWriteNow)
            {
                SaveConfig();
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
                return;
            }

            MarkManualTuningWrite();
            curDev.LodTenthsMm = lodTenthsMm;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastInfo.LodTenthsMm = lodTenthsMm;
            }
            UpdatePollingRateDisplayStates();
            UpdateStatusDisplay();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ok = HardwareCommandBus.SetLod(curDev, lodTenthsMm);
                    if (ok) break;
                    Thread.Sleep(40);
                }

                if (ok)
                {
                    MarkManualTuningWrite();
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopLodTenthsMm = lodTenthsMm;
                            curDev.LodTenthsMm = lodTenthsMm;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.LodTenthsMm = lodTenthsMm;
                            }
                            if (lodMenu != null)
                            {
                                foreach (ToolStripItem it in lodMenu.DropDownItems)
                                {
                                    var tmi = it as ToolStripMenuItem;
                                    if (tmi != null && tmi.Tag is int)
                                    {
                                        tmi.Checked = ((int)tmi.Tag == lodTenthsMm);
                                    }
                                }
                            }
                            SaveConfig();
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            desktopLodTenthsMm = prevDesktop;
                            curDev.LodTenthsMm = prevDevVal;
                            if (lastInfo != null && string.Equals(lastInfo.DeviceId, curDev.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                lastInfo.LodTenthsMm = prevDevVal;
                            }
                            if (lodMenu != null)
                            {
                                foreach (ToolStripItem it in lodMenu.DropDownItems)
                                {
                                    var tmi = it as ToolStripMenuItem;
                                    if (tmi != null && tmi.Tag is int)
                                    {
                                        tmi.Checked = ((int)tmi.Tag == prevDevVal);
                                    }
                                }
                            }
                            UpdatePollingRateDisplayStates();
                            UpdateStatusDisplay();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        public void SetGameLodFromUI(int lodTenthsMm)
        {
            if (lodTenthsMm <= 0) return;
            gameLodTenthsMm = lodTenthsMm;
            if (isGamingActive && autoGameLodEnabled) inGameRuntimeLodTenthsMm = lodTenthsMm;
            UpdatePollingRateDisplayStates();
            SaveConfig();

            if (isGamingActive && autoGameLodEnabled)
            {
                ApplyGameLod();
            }
        }

        private void SetAutoGameLodEnabled(bool enabled)
        {
            if (enabled && !IsSelectedDeviceSupportingLod()) enabled = false;
            autoGameLodEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameLod != null) chkAutoGameLod.Checked = enabled;
                if (autoGameLodToggleItem != null) autoGameLodToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            if (!enabled && isGamingActive)
            {
                RestoreDesktopLod();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                    activeGameProfileKey = "";
                    profileSwitchTickCount = 0;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGameLod();
            }
        }

        public void SetAutoGameOptEnabled(bool enabled)
        {
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = enabled;

                if (!enabled)
                {
                    autoGameRateEnabled = false;
                    autoGameDpiEnabled = false;
                    autoGameCompModeEnabled = false;
                    autoGameHyperModeEnabled = false;
                    autoGameSpeedClickEnabled = false;
                    autoGameDebounceEnabled = false;
                    autoGameMotionSyncEnabled = false;
                    autoGameRippleControlEnabled = false;
                    autoGameAngleSnapEnabled = false;
                    autoGameLodEnabled = false;
                    if (chkAutoGameRate != null) chkAutoGameRate.Checked = false;
                    if (chkAutoGameDpi != null) chkAutoGameDpi.Checked = false;
                    if (chkAutoGameCompMode != null) chkAutoGameCompMode.Checked = false;
                    if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Checked = false;
                    if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Checked = false;
                    if (chkAutoGameDebounce != null) chkAutoGameDebounce.Checked = false;
                    if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.Checked = false;
                    if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.Checked = false;
                    if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.Checked = false;
                    if (chkAutoGameLod != null) chkAutoGameLod.Checked = false;
                    if (autoGameRateToggleItem != null) autoGameRateToggleItem.Checked = false;
                    if (autoGameDpiToggleItem != null) autoGameDpiToggleItem.Checked = false;
                    if (autoGameCompToggleItem != null) autoGameCompToggleItem.Checked = false;
                    if (autoGameHyperToggleItem != null) autoGameHyperToggleItem.Checked = false;
                    if (autoGameSpeedClickToggleItem != null) autoGameSpeedClickToggleItem.Checked = false;
                    if (autoGameLodToggleItem != null) autoGameLodToggleItem.Checked = false;
                    if (btnManageGames != null) btnManageGames.Visible = false;
                }
                else
                {
                    // 总开关开启时默认启用回报率与 DPI 联动；若设备支持竞技模式 / Hyper Mode / Speed Click / LOD 则一并开启；
                    // 但设备被锁死回报率写入时，只开 DPI 等支持项，绝不允许把「回报率」重新勾上。
                    bool rateBlocked = IsPollingRateWriteBlocked();
                    bool supportsComp = IsSelectedDeviceSupportingCompetitiveMode();
                    bool supportsHyper = IsSelectedDeviceSupportingHyperMode();
                    bool supportsSpeed = IsSelectedDeviceSupportingSpeedClick();
                    bool supportsLod = IsSelectedDeviceSupportingLod();
                    autoGameRateEnabled = !rateBlocked;
                    autoGameDpiEnabled = true;
                    autoGameCompModeEnabled = supportsComp;
                    autoGameHyperModeEnabled = supportsHyper;
                    autoGameSpeedClickEnabled = supportsSpeed;
                    autoGameLodEnabled = supportsLod;
                    if (chkAutoGameRate != null)
                    {
                        chkAutoGameRate.Checked = autoGameRateEnabled;
                        chkAutoGameRate.Enabled = !rateBlocked;
                    }
                    if (chkAutoGameDpi != null) chkAutoGameDpi.Checked = true;
                    if (chkAutoGameCompMode != null) chkAutoGameCompMode.Checked = autoGameCompModeEnabled;
                    if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Checked = autoGameHyperModeEnabled;
                    if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Checked = autoGameSpeedClickEnabled;
                    if (chkAutoGameLod != null) chkAutoGameLod.Checked = autoGameLodEnabled;
                    if (autoGameRateToggleItem != null)
                    {
                        autoGameRateToggleItem.Checked = autoGameRateEnabled;
                        autoGameRateToggleItem.Enabled = !rateBlocked;
                    }
                    if (autoGameDpiToggleItem != null) autoGameDpiToggleItem.Checked = true;
                    if (autoGameCompToggleItem != null) autoGameCompToggleItem.Checked = autoGameCompModeEnabled;
                    if (autoGameHyperToggleItem != null) autoGameHyperToggleItem.Checked = autoGameHyperModeEnabled;
                    if (autoGameSpeedClickToggleItem != null) autoGameSpeedClickToggleItem.Checked = autoGameSpeedClickEnabled;
                    if (autoGameLodToggleItem != null) autoGameLodToggleItem.Checked = autoGameLodEnabled;
                }

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            if (!enabled && isGamingActive)
            {
                RestoreDesktopPollingRate();
                RestoreDesktopDpiStage();
                RestoreDesktopCompetitiveMode();
                RestoreDesktopHyperMode();
                RestoreDesktopSpeedClick();
                RestoreDesktopDebounceTime();
                RestoreDesktopMotionSync();
                RestoreDesktopRippleControl();
                RestoreDesktopAngleSnap();
                RestoreDesktopLod();
                isGamingActive = false;
                activeGameProfileKey = "";
                profileSwitchTickCount = 0;
            }
            else if (enabled && isGamingActive)
            {
                activeGameProfileKey = BuildGameProfileSwitchKey(GetActiveGameProfile());
                profileSwitchTickCount = 0;
                ApplyGameOptimization(true);
            }
        }

        private void SetAutoGameDpiEnabled(bool enabled)
        {
            autoGameDpiEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameDpi != null) chkAutoGameDpi.Checked = enabled;
                if (autoGameDpiToggleItem != null) autoGameDpiToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            // If toggled off while in game, restore desktop DPI immediately
            if (!enabled && isGamingActive)
            {
                if (desktopDpiStage > 0)
                {
                    RestoreDesktopDpiStage();
                }
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGameDpiStage();
            }
        }

        private void CycleRapooPollingRate()
        {
            var curDev = selectedDevice;
            int curRate = (curDev != null && curDev.PollingRate > 0) ? curDev.PollingRate : 1000;
            int[] rates = new int[] { 125, 250, 500, 1000, 2000, 4000, 8000 };
            int idx = Array.IndexOf(rates, curRate);
            int nextRate = rates[(idx + 1) % rates.Length];
            SetRapooPollingRateManual(nextRate);
        }

        public void SetRapooPollingRateManual(int hz)
        {
            var curDev = selectedDevice ?? GetActiveMouseDevice();
            if (curDev != null)
            {
                if (!HardwareCommandBus.SetPollingRate(curDev, hz)) return;
                curDev.PollingRate = hz;
            }

            if (lastInfo != null)
            {
                lastInfo.PollingRate = hz;
            }

            if (rateMenu != null)
            {
                foreach (ToolStripItem item in rateMenu.DropDownItems)
                {
                    var mi = item as ToolStripMenuItem;
                    if (mi != null && mi.Tag != null && mi.Tag is int)
                    {
                        mi.Checked = ((int)mi.Tag == hz);
                    }
                }
            }
            UpdateStatusDisplay();
        }

        private void ApplyRapooPollingRateFromHardware(int hz)
        {
            if (hz <= 0 || selectedDevice == null || selectedDevice.Category != DeviceCategory.Mouse ||
                (selectedDevice.Brand != "Rapoo" && selectedDevice.Brand != "雷柏")) return;

            selectedDevice.PollingRate = hz;
            if (lastInfo != null && string.Equals(lastInfo.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastInfo.PollingRate = hz;
            }

            if (!(isGamingActive && autoGameRateEnabled))
            {
                desktopPollingRate = hz;
                UpdateDesktopRateButtonSelection(hz);
                UpdatePollingRateDisplayStates();
                UpdateStatusDisplay();
            }
        }

        private void SetAutoGameRateEnabled(bool enabled)
        {
            // 兜底闸门：被锁死的设备无论从哪个入口（托盘菜单 / 总开关 / 代码）都不得开启电竞回报率
            if (enabled && IsPollingRateWriteBlocked()) enabled = false;
            autoGameRateEnabled = enabled;
            isUpdatingUI = true;
            try
            {
                if (chkAutoGameRate != null) chkAutoGameRate.Checked = enabled;
                if (autoGameRateToggleItem != null) autoGameRateToggleItem.Checked = enabled;

                bool anyEnabled = IsAutoGameOptExpandedForSelectedDevice();
                if (chkAutoGameOpt != null) chkAutoGameOpt.Checked = anyEnabled;

                UpdatePerformanceCardHeightForCurrentDevice();
                UpdatePollingRateDisplayStates();
            }
            finally
            {
                isUpdatingUI = false;
            }
            SaveConfig();

            // If toggled off while in game, restore desktop rate immediately
            if (!enabled && isGamingActive)
            {
                RestoreDesktopPollingRate();
                if (!IsAnyAutoGameOptFeatureEnabledForSelectedDevice())
                {
                    isGamingActive = false;
                }
            }
            else if (enabled && isGamingActive)
            {
                ApplyGamePollingRate();
            }
        }

        private bool ContainsGameProcess(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string target = name.ToLower();
            if (!target.EndsWith(".exe")) target += ".exe";
            for (int i = 0; i < monitoredGameProcesses.Count; i++)
            {
                string item = monitoredGameProcesses[i].ToLower();
                if (!item.EndsWith(".exe")) item += ".exe";
                if (item == target) return true;
            }
            return false;
        }

        private bool DetectCurrentGameRunning(out string procTitle)
        {
            procTitle = "";
            bool isGame = false;

            if (gameOptMode == 1) // 模式 1: 进程存活常驻模式 (推荐)
            {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero)
                {
                    uint pid = 0;
                    GetWindowThreadProcessId(fgHwnd, out pid);
                    if (pid != 0)
                    {
                        try
                        {
                            using (var proc = Process.GetProcessById((int)pid))
                            {
                                string pName = proc.ProcessName;
                                if (ContainsGameProcess(pName))
                                {
                                    isGame = true;
                                    procTitle = proc.MainWindowTitle;
                                    if (string.IsNullOrEmpty(procTitle)) procTitle = pName;
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (!isGame && monitoredGameProcesses != null && monitoredGameProcesses.Count > 0)
                {
                    for (int i = 0; i < monitoredGameProcesses.Count; i++)
                    {
                        string g = monitoredGameProcesses[i];
                        if (string.IsNullOrEmpty(g)) continue;
                        string pNameOnly = g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Substring(0, g.Length - 4) : g;
                        try
                        {
                            Process[] matched = Process.GetProcessesByName(pNameOnly);
                            if (matched != null && matched.Length > 0)
                            {
                                bool hasLiveWindow = false;
                                for (int k = 0; k < matched.Length; k++)
                                {
                                    // 仅当进程拥有有效顶层窗体时视为真正运行中，彻底过滤游戏退出后残留的无窗体假死/防作弊僵尸进程
                                    if (matched[k].MainWindowHandle != IntPtr.Zero)
                                    {
                                        hasLiveWindow = true;
                                        procTitle = matched[k].MainWindowTitle;
                                        if (string.IsNullOrEmpty(procTitle)) procTitle = pNameOnly;
                                        break;
                                    }
                                }
                                for (int k = 0; k < matched.Length; k++) matched[k].Dispose();

                                if (hasLiveWindow)
                                {
                                    isGame = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (!isGame && fallbackFullscreenEnabled)
                {
                    string fsTitle;
                    if (GameDetector.IsGameRunning(out fsTitle))
                    {
                        isGame = true;
                        procTitle = fsTitle;
                    }
                }
            }
            else // 模式 0: 仅前台激活模式
            {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero)
                {
                    uint pid = 0;
                    GetWindowThreadProcessId(fgHwnd, out pid);
                    if (pid != 0)
                    {
                        try
                        {
                            using (var proc = Process.GetProcessById((int)pid))
                            {
                                string pName = proc.ProcessName;
                                if (ContainsGameProcess(pName))
                                {
                                    isGame = true;
                                    procTitle = proc.MainWindowTitle;
                                    if (string.IsNullOrEmpty(procTitle)) procTitle = pName;
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (!isGame && fallbackFullscreenEnabled)
                {
                    string fsTitle;
                    if (GameDetector.IsGameRunning(out fsTitle))
                    {
                        isGame = true;
                        procTitle = fsTitle;
                    }
                }
            }

            return isGame;
        }

        public static bool ShouldCalibrateStartupPollingRate(int currentPollingRate, int targetDesktopPollingRate)
        {
            if (targetDesktopPollingRate <= 0) return false;
            return currentPollingRate != targetDesktopPollingRate;
        }

        private void PerformStartupDesktopCalibration(MouseBatteryInfo dev)
        {
            if (dev == null || dev.Category != DeviceCategory.Mouse || !IsDeviceSupportingAutoGameRate(dev)) return;
            bool supportsComp = IsDeviceSupportingCompetitiveMode(dev);
            bool supportsHyper = IsDeviceSupportingHyperMode(dev);
            bool supportsSpeed = IsDeviceSupportingSpeedClick(dev);
            bool supportsDebounce = IsDeviceSupportingDebounceTime(dev);
            bool supportsMs = IsDeviceSupportingMotionSync(dev);
            bool supportsRp = IsDeviceSupportingRippleControl(dev);
            bool supportsAs = IsDeviceSupportingAngleSnap(dev);
            bool supportsLod = IsDeviceSupportingLod(dev);
            if (!autoGameRateEnabled && !autoGameDpiEnabled &&
                !(supportsComp && autoGameCompModeEnabled) &&
                !(supportsHyper && autoGameHyperModeEnabled) &&
                !(supportsSpeed && autoGameSpeedClickEnabled) &&
                !(supportsDebounce && autoGameDebounceEnabled) &&
                !(supportsMs && autoGameMotionSyncEnabled) &&
                !(supportsRp && autoGameRippleControlEnabled) &&
                !(supportsAs && autoGameAngleSnapEnabled) &&
                !(supportsLod && autoGameLodEnabled)) return;

            string devKey = !string.IsNullOrEmpty(dev.DeviceId) ? dev.DeviceId : (dev.Brand ?? "default");
            bool alreadyCalibrated = false;
            calibratedStartupDevices.TryGetValue(devKey, out alreadyCalibrated);

            string gameTitle;
            bool isGame = DetectCurrentGameRunning(out gameTitle);

            if (isGame)
            {
                if (!isGamingActive)
                {
                    isGamingActive = true;
                    activeGameProfileKey = BuildGameProfileSwitchKey(GetActiveGameProfile());
                    profileSwitchTickCount = 0;
                    ApplyGameOptimization(true);
                }
                calibratedStartupDevices[devKey] = true;
            }
            else
            {
                if (isGamingActive)
                {
                    isGamingActive = false;
                    activeGameProfileKey = "";
                    profileSwitchTickCount = 0;
                    ApplyGameOptimization(false);
                    calibratedStartupDevices[devKey] = true;
                }
                else if (!alreadyCalibrated)
                {
                    // 开机自启动或设备初次识别就绪时的安全校准
                    // 1. DPI 安全对齐：
                    // 若无历史记录（desktopDpiStage <= 0），采纳硬件当前物理真实档位并持久化；
                    // 若已有配置且 autoGameDpiEnabled 开启，若硬件残留异常档位（如冷启动默认 1 档或关机残留电竞高档），主动校准恢复
                    if (desktopDpiStage <= 0)
                    {
                        if (dev.DpiStage > 0)
                        {
                            desktopDpiStage = dev.DpiStage;
                            SaveConfig();
                        }
                    }
                    else if (autoGameDpiEnabled && dev.DpiStage > 0 && dev.DpiStage != desktopDpiStage)
                    {
                        int targetStage = desktopDpiStage;
                        int stageCapCal = (dpiStageValues != null) ? dpiStageValues.Length : 0;
                        if (stageCapCal > 0 && (targetStage < 1 || targetStage > stageCapCal)) targetStage = 1;
                        int targetDpi = (dpiStageValues != null && targetStage - 1 >= 0 && targetStage - 1 < dpiStageValues.Length)
                            ? dpiStageValues[targetStage - 1]
                            : ((dev != null && dev.Dpi > 0) ? dev.Dpi : 0);
                        int targetDpiY = (dev.DpiStagesY != null && dev.DpiStagesY.Length >= targetStage) ? dev.DpiStagesY[targetStage - 1] : targetDpi;
                        if (targetDpi > 0)
                        {
                            ThreadPool.QueueUserWorkItem(_ => {
                                for (int attempt = 0; attempt < 3; attempt++)
                                {
                                    if (HardwareCommandBus.SetDpi(dev, targetDpi, targetDpiY, targetStage))
                                    {
                                        dev.DpiStage = targetStage;
                                        dev.Dpi = targetDpi;
                                        dev.DpiY = targetDpiY;
                                        try
                                        {
                                            this.SafeBeginInvoke(new Action(() => {
                                                HighlightDpiStage(targetStage);
                                                UpdatePollingRateDisplayStates();
                                                UpdateStatusDisplay();
                                            }));
                                        }
                                        catch { }
                                        break;
                                    }
                                    Thread.Sleep(80);
                                }
                            });
                        }
                    }

                    // 3. 传感器与微动参数冷启动同步：非游戏态下以硬件真实物理状态为基准（严禁拿本地陈旧默认值反写鼠标板载）
                    if (!IsManualTuningWriteGraceActive())
                    {
                        bool adoptedHw = false;
                        if (supportsComp && desktopCompetitiveMode != dev.CompetitiveMode)
                        {
                            desktopCompetitiveMode = dev.CompetitiveMode;
                            adoptedHw = true;
                        }
                        if (supportsHyper && desktopHyperMode != dev.HyperMode)
                        {
                            desktopHyperMode = dev.HyperMode;
                            adoptedHw = true;
                        }
                        if (supportsSpeed && (desktopSpeedClickSlot1 != dev.SpeedClickSlot1 || desktopSpeedClickSlot2 != dev.SpeedClickSlot2))
                        {
                            desktopSpeedClickSlot1 = dev.SpeedClickSlot1;
                            desktopSpeedClickSlot2 = dev.SpeedClickSlot2;
                            adoptedHw = true;
                        }
                        if (supportsLod && dev.LodTenthsMm > 0 && desktopLodTenthsMm != dev.LodTenthsMm)
                        {
                            desktopLodTenthsMm = dev.LodTenthsMm;
                            adoptedHw = true;
                        }
                        if (IsDeviceSupportingDebounceTime(dev) && dev.DebounceTimeMs >= 0 && desktopDebounceTimeMs != dev.DebounceTimeMs)
                        {
                            desktopDebounceTimeMs = dev.DebounceTimeMs;
                            adoptedHw = true;
                        }
                        if (IsDeviceSupportingMotionSync(dev) && desktopMotionSync != dev.MotionSync)
                        {
                            desktopMotionSync = dev.MotionSync;
                            adoptedHw = true;
                        }
                        if (IsDeviceSupportingRippleControl(dev) && desktopRippleControl != dev.RippleControl)
                        {
                            desktopRippleControl = dev.RippleControl;
                            adoptedHw = true;
                        }
                        if (IsDeviceSupportingAngleSnap(dev) && desktopAngleSnap != dev.AngleSnap)
                        {
                            desktopAngleSnap = dev.AngleSnap;
                            adoptedHw = true;
                        }
                        if (adoptedHw) SaveConfig();
                    }

                    // 2. 回报率安全对齐：
                    // 若 autoGameRateEnabled 开启且硬件当前回报率与 desktopPollingRate 不一致，异步带重试下发 desktopPollingRate；
                    // 若硬件已处于目标回报率则跳过写入，避免启动时无谓重置 8K 鼠标链路。
                    if (autoGameRateEnabled && ShouldCalibrateStartupPollingRate(dev.PollingRate, desktopPollingRate))
                    {
                        int targetHz = desktopPollingRate;
                        ThreadPool.QueueUserWorkItem(_ => {
                            bool rateSuccess = false;
                            for (int attempt = 0; attempt < 3; attempt++)
                            {
                                if (HardwareCommandBus.SetPollingRate(dev, targetHz))
                                {
                                    dev.PollingRate = targetHz;
                                    rateSuccess = true;
                                    try
                                    {
                                        this.SafeBeginInvoke(new Action(() => {
                                            UpdateDesktopRateButtonSelection(targetHz);
                                            UpdatePollingRateDisplayStates();
                                            UpdateStatusDisplay();
                                        }));
                                    }
                                    catch { }
                                    break;
                                }
                                Thread.Sleep(80);
                            }
                            if (rateSuccess)
                            {
                                calibratedStartupDevices[devKey] = true;
                            }
                        });
                    }
                    else
                    {
                        calibratedStartupDevices[devKey] = true;
                    }
                }
            }
        }

        private void RestoreDesktopSettingsSynchronous()
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return;
            try
            {
                var curDev = selectedDevice ?? GetActiveMouseDevice();
                if (curDev == null || curDev.Category != DeviceCategory.Mouse) return;

                // 关机/睡眠安全兜底：
                // 1. 回报率：若开启电竞回报率优化，且处于游戏活跃中或硬件残留高回报率（> desktopPollingRate），同步下发恢复为桌面回报率
                if (autoGameRateEnabled && desktopPollingRate > 0)
                {
                    if (isGamingActive || curDev.PollingRate > desktopPollingRate)
                    {
                        HardwareCommandBus.SetPollingRate(curDev, desktopPollingRate);
                    }
                }

                // 2. DPI 档位：若开启电竞 DPI 优化，且处于游戏活跃中或硬件残留非桌面档位，同步下发恢复为桌面档位
                if (autoGameDpiEnabled && desktopDpiStage > 0)
                {
                    if (isGamingActive || (curDev.DpiStage > 0 && curDev.DpiStage != desktopDpiStage))
                    {
                        int targetStage = desktopDpiStage;
                        // 档位上限取设备实际档位数，绝不写死 5（板载可能只有 1 档，也可能有 6 档）。
                        int stageCap = (dpiStageValues != null) ? dpiStageValues.Length : 0;
                        if (targetStage < 1 || targetStage > stageCap) targetStage = 1;
                        if (targetStage > stageCap) return;
                        // 设备未上报档位表时，退回它自报的当前 DPI，绝不凭空写 1600 DPI。
                        int targetDpi = (dpiStageValues != null && targetStage - 1 < dpiStageValues.Length)
                            ? dpiStageValues[targetStage - 1]
                            : ((curDev != null && curDev.Dpi > 0) ? curDev.Dpi : 0);
                        if (targetDpi <= 0) return;
                        int targetDpiY = (curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage) ? curDev.DpiStagesY[targetStage - 1] : targetDpi;
                        HardwareCommandBus.SetDpi(curDev, targetDpi, targetDpiY, targetStage);
                    }
                }

                // 3. 竞技模式：仅在当前处于游戏联动活跃态时，退出/睡眠前同步恢复为桌面状态（非游戏态绝不覆写硬件）
                if (isGamingActive && IsDeviceSupportingCompetitiveMode(curDev) && autoGameCompModeEnabled)
                {
                    HardwareCommandBus.SetCompetitiveMode(curDev, desktopCompetitiveMode);
                }

                // 3a. Hyper Mode：仅在游戏联动活跃态时恢复
                if (isGamingActive && IsDeviceSupportingHyperMode(curDev) && autoGameHyperModeEnabled)
                {
                    HardwareCommandBus.SetHyperMode(curDev, desktopHyperMode);
                }

                // 3b. Speed Click：仅在游戏联动活跃态时恢复
                if (isGamingActive && IsDeviceSupportingSpeedClick(curDev) && autoGameSpeedClickEnabled)
                {
                    HardwareCommandBus.SetSpeedClick(curDev, desktopSpeedClickSlot1, desktopSpeedClickSlot2);
                }

                // 4. 静默高度 (LOD) 与其余传感器/微动参数：仅在游戏联动活跃态时恢复，严禁非游戏退出误覆写板载
                if (isGamingActive && IsDeviceSupportingLod(curDev) && autoGameLodEnabled && desktopLodTenthsMm > 0)
                {
                    HardwareCommandBus.SetLod(curDev, desktopLodTenthsMm);
                }
                if (isGamingActive && IsDeviceSupportingDebounceTime(curDev) && autoGameDebounceEnabled && desktopDebounceTimeMs >= 0)
                {
                    HardwareCommandBus.SetDebounceTime(curDev, desktopDebounceTimeMs);
                }
                if (isGamingActive && IsDeviceSupportingMotionSync(curDev) && autoGameMotionSyncEnabled)
                {
                    HardwareCommandBus.SetMotionSync(curDev, desktopMotionSync);
                }
                if (isGamingActive && IsDeviceSupportingRippleControl(curDev) && autoGameRippleControlEnabled)
                {
                    HardwareCommandBus.SetRippleControl(curDev, desktopRippleControl);
                }
                if (isGamingActive && IsDeviceSupportingAngleSnap(curDev) && autoGameAngleSnapEnabled)
                {
                    HardwareCommandBus.SetAngleSnap(curDev, desktopAngleSnap);
                }
            }
            catch { }
        }

        internal static string BuildGameProfileSwitchKey(GameProfile profile)
        {
            if (profile == null || !profile.IsCustomConfigured) return "";
            string proc = !string.IsNullOrEmpty(profile.ProcessName) ? profile.ProcessName.ToLowerInvariant() : "";
            string baseKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                proc,
                profile.CustomDpiStage,
                profile.CustomPollingRate,
                profile.CustomCompetitiveMode,
                profile.CustomHyperMode,
                profile.CustomSpeedClickSlot1,
                profile.CustomSpeedClickSlot2,
                profile.CustomLodTenthsMm);
            if (profile.CustomDebounceTimeMs >= 0 || profile.CustomMotionSync != 0 ||
                profile.CustomRippleControl != 0 || profile.CustomAngleSnap != 0)
            {
                return string.Format("{0}|{1}|{2}|{3}|{4}",
                    baseKey,
                    profile.CustomDebounceTimeMs,
                    profile.CustomMotionSync,
                    profile.CustomRippleControl,
                    profile.CustomAngleSnap);
            }
            return baseKey;
        }

        private void StartGameMonitor()
        {
            if (gameMonitorTimer != null) return;
            gameMonitorTimer = new System.Windows.Forms.Timer();
            gameMonitorTimer.Interval = 1000;
            gameMonitorTimer.Tick += (s, e) => {
                if (HardwareCommandBus.IsCommunicationPaused) return;
                var curDev = GetActiveMouseDevice();
                if (curDev == null || !IsDeviceSupportingAutoGameRate(curDev)) return;
                bool compOptActive = IsDeviceSupportingCompetitiveMode(curDev) && autoGameCompModeEnabled;
                bool hyperOptActive = IsDeviceSupportingHyperMode(curDev) && autoGameHyperModeEnabled;
                bool speedOptActive = IsDeviceSupportingSpeedClick(curDev) && autoGameSpeedClickEnabled;
                bool dbOptActive = IsDeviceSupportingDebounceTime(curDev) && autoGameDebounceEnabled;
                bool msOptActive = IsDeviceSupportingMotionSync(curDev) && autoGameMotionSyncEnabled;
                bool rpOptActive = IsDeviceSupportingRippleControl(curDev) && autoGameRippleControlEnabled;
                bool asOptActive = IsDeviceSupportingAngleSnap(curDev) && autoGameAngleSnapEnabled;
                bool lodOptActive = IsDeviceSupportingLod(curDev) && autoGameLodEnabled;
                if (!autoGameRateEnabled && !autoGameDpiEnabled && !compOptActive && !hyperOptActive && !speedOptActive &&
                    !dbOptActive && !msOptActive && !rpOptActive && !asOptActive && !lodOptActive) return;

                string procTitle;
                bool isGame = DetectCurrentGameRunning(out procTitle);
                if (isGame)
                {
                    outOfGameTickCount = 0;
                    inGameTickCount++;
                    if (inGameTickCount >= 2 && !isGamingActive)
                    {
                        isGamingActive = true;
                        activeGameProfileKey = BuildGameProfileSwitchKey(GetActiveGameProfile());
                        profileSwitchTickCount = 0;
                        ApplyGameOptimization(true);
                    }
                    else if (isGamingActive)
                    {
                        // 多游戏 / 多应用间直接切换专属配置时，经 2 秒防抖后无缝热切换硬件参数
                        string nextProfileKey = BuildGameProfileSwitchKey(GetActiveGameProfile());
                        if (!string.Equals(nextProfileKey, activeGameProfileKey, StringComparison.OrdinalIgnoreCase))
                        {
                            profileSwitchTickCount++;
                            if (profileSwitchTickCount >= 2)
                            {
                                activeGameProfileKey = nextProfileKey;
                                profileSwitchTickCount = 0;
                                ApplyGameOptimization(true);
                            }
                        }
                        else
                        {
                            profileSwitchTickCount = 0;
                        }
                    }
                }
                else
                {
                    inGameTickCount = 0;
                    profileSwitchTickCount = 0;
                    outOfGameTickCount++;
                    if (outOfGameTickCount >= 2 && isGamingActive)
                    {
                        isGamingActive = false;
                        activeGameProfileKey = "";
                        ApplyGameOptimization(false);
                    }
                }
            };
            gameMonitorTimer.Start();
        }

        private void SyncMonitoredDpiState(int targetDpi, int targetStage, string deviceId = null)
        {
            lastGameOptOsdTime = DateTime.Now;
            string key = deviceId ?? (selectedDevice != null ? selectedDevice.DeviceId : "default");
            if (string.IsNullOrEmpty(key)) key = "default";
            lastMonitoredDpis[key] = targetDpi;
            lastMonitoredStages[key] = targetStage;
            pendingDpiCandidates.Remove(key);
            pendingStageCandidates.Remove(key);

            lastMonitoredDpi = targetDpi;
            lastMonitoredStage = targetStage;
            lastMonitoredRapooDpi = targetDpi;
            lastMonitoredRapooStage = targetStage;
            lastMonitoredValkyrieDpi = targetDpi;
            lastMonitoredValkyrieStage = targetStage;
            lastMonitoredLogitechDpi = targetDpi;
            lastMonitoredLogitechStage = targetStage;
        }

        private GameProfile GetActiveGameProfile()
        {
            if (monitoredGameProcesses == null || monitoredGameProcesses.Count == 0 || gameProfiles == null || gameProfiles.Count == 0)
                return null;

            // 1. 优先检查当前前台窗口所属进程
            try
            {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero)
                {
                    uint fgPid = 0;
                    GetWindowThreadProcessId(fgHwnd, out fgPid);
                    if (fgPid != 0)
                    {
                        using (var p = Process.GetProcessById((int)fgPid))
                        {
                            string pName = p.ProcessName.ToLowerInvariant();
                            string pExe = pName.EndsWith(".exe") ? pName : (pName + ".exe");
                            GameProfile fgProf;
                            if (gameProfiles.TryGetValue(pExe, out fgProf) && fgProf != null && fgProf.IsCustomConfigured)
                            {
                                return fgProf;
                            }
                        }
                    }
                }
            }
            catch { }

            // 2. 遍历守护列表中的运行中进程，优先返回已配置专属参数 (IsCustomConfigured) 的项
            GameProfile fallbackProf = null;
            for (int i = 0; i < monitoredGameProcesses.Count; i++)
            {
                string g = monitoredGameProcesses[i];
                if (string.IsNullOrEmpty(g)) continue;
                string pNameOnly = g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Substring(0, g.Length - 4) : g;
                try
                {
                    Process[] matched = Process.GetProcessesByName(pNameOnly);
                    if (matched != null && matched.Length > 0)
                    {
                        for (int k = 0; k < matched.Length; k++) matched[k].Dispose();
                        string lowerExe = g.ToLowerInvariant();
                        if (!lowerExe.EndsWith(".exe")) lowerExe += ".exe";
                        GameProfile prof;
                        if (gameProfiles.TryGetValue(lowerExe, out prof) && prof != null)
                        {
                            if (prof.IsCustomConfigured)
                            {
                                return prof;
                            }
                            if (fallbackProf == null)
                            {
                                fallbackProf = prof;
                            }
                        }
                    }
                }
                catch { }
            }
            return fallbackProf;
        }

        private void ApplyGameOptimization(bool isEntering)
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null) return;

            // 五项联动开关必须各自独立生效：
            //   - 未勾选「回报率」时，绝不改写回报率；
            //   - 未勾选「DPI」时，绝不改写 DPI；
            //   - 未勾选「Hyper Mode」或设备不支持时，绝不改写 Hyper Mode；
            //   - 未勾选「Speed Click」或设备不支持时，绝不改写 Speed Click；
            //   - 未勾选「LOD」或设备不支持时，绝不改写静默高度。
            bool applyRate = autoGameRateEnabled;
            bool applyDpi = autoGameDpiEnabled;
            bool applyComp = IsDeviceSupportingCompetitiveMode(curDev) && autoGameCompModeEnabled;
            bool applyHyper = IsDeviceSupportingHyperMode(curDev) && autoGameHyperModeEnabled;
            bool applySpeed = IsDeviceSupportingSpeedClick(curDev) && autoGameSpeedClickEnabled;
            bool applyDebounce = IsDeviceSupportingDebounceTime(curDev) && autoGameDebounceEnabled;
            bool applyMs = IsDeviceSupportingMotionSync(curDev) && autoGameMotionSyncEnabled;
            bool applyRp = IsDeviceSupportingRippleControl(curDev) && autoGameRippleControlEnabled;
            bool applyAs = IsDeviceSupportingAngleSnap(curDev) && autoGameAngleSnapEnabled;
            bool applyLod = IsDeviceSupportingLod(curDev) && autoGameLodEnabled;
            if (!applyRate && !applyDpi && !applyComp && !applyHyper && !applySpeed && !applyDebounce && !applyMs && !applyRp && !applyAs && !applyLod) return;

            string brand = curDev.Brand;
            GameProfile activeProfile = isEntering ? GetActiveGameProfile() : null;
            int targetHz = isEntering ? ((activeProfile != null && activeProfile.CustomPollingRate > 0) ? activeProfile.CustomPollingRate : gamePollingRate) : desktopPollingRate;
            bool targetComp = isEntering
                ? ((activeProfile != null && activeProfile.CustomCompetitiveMode != 0) ? (activeProfile.CustomCompetitiveMode > 0) : gameCompetitiveMode)
                : desktopCompetitiveMode;
            bool targetHyper = isEntering
                ? ((activeProfile != null && activeProfile.CustomHyperMode != 0) ? (activeProfile.CustomHyperMode > 0) : gameHyperMode)
                : desktopHyperMode;
            bool targetSc1 = isEntering
                ? ((activeProfile != null && activeProfile.CustomSpeedClickSlot1 != 0) ? (activeProfile.CustomSpeedClickSlot1 > 0) : gameSpeedClickSlot1)
                : desktopSpeedClickSlot1;
            bool targetSc2 = isEntering
                ? ((activeProfile != null && activeProfile.CustomSpeedClickSlot2 != 0) ? (activeProfile.CustomSpeedClickSlot2 > 0) : gameSpeedClickSlot2)
                : desktopSpeedClickSlot2;
            int targetDb = isEntering
                ? ((activeProfile != null && activeProfile.CustomDebounceTimeMs >= 0) ? activeProfile.CustomDebounceTimeMs : gameDebounceTimeMs)
                : desktopDebounceTimeMs;
            if (applyDebounce && targetDb < 0) applyDebounce = false;
            bool targetMs = isEntering
                ? ((activeProfile != null && activeProfile.CustomMotionSync != 0) ? (activeProfile.CustomMotionSync > 0) : gameMotionSync)
                : desktopMotionSync;
            bool targetRp = isEntering
                ? ((activeProfile != null && activeProfile.CustomRippleControl != 0) ? (activeProfile.CustomRippleControl > 0) : gameRippleControl)
                : desktopRippleControl;
            bool targetAs = isEntering
                ? ((activeProfile != null && activeProfile.CustomAngleSnap != 0) ? (activeProfile.CustomAngleSnap > 0) : gameAngleSnap)
                : desktopAngleSnap;
            int targetLod = isEntering
                ? ((activeProfile != null && activeProfile.CustomLodTenthsMm > 0) ? activeProfile.CustomLodTenthsMm : gameLodTenthsMm)
                : desktopLodTenthsMm;
            if (applyLod && targetLod <= 0) applyLod = false;
            if (!applyRate && !applyDpi && !applyComp && !applyHyper && !applySpeed && !applyDebounce && !applyMs && !applyRp && !applyAs && !applyLod) return;

            int targetStage = 1;
            if (applyDpi)
            {
                // 档位上限取设备实际档位数，绝不写死 5。
                int stageCapGame = (dpiStageValues != null) ? dpiStageValues.Length : 0;
                if (isEntering)
                {
                    if (desktopDpiStage <= 0)
                    {
                        desktopDpiStage = (curDev.DpiStage > 0) ? curDev.DpiStage : 1;
                        SaveConfig();
                    }
                    targetStage = (activeProfile != null && activeProfile.CustomDpiStage >= 1 && (stageCapGame <= 0 || activeProfile.CustomDpiStage <= stageCapGame))
                        ? activeProfile.CustomDpiStage
                        : gameDpiStage;
                }
                else
                {
                    targetStage = (desktopDpiStage > 0) ? desktopDpiStage : 1;
                }

                if (targetStage < 1 || (stageCapGame > 0 && targetStage > stageCapGame)) targetStage = 1;
            }

            // 设备未上报档位表时，退回它自报的当前 DPI，绝不凭空写 800 DPI。
            int targetDpi = 0;
            int targetDpiY = 0;
            if (applyDpi)
            {
                targetDpi = (dpiStageValues != null && targetStage - 1 < dpiStageValues.Length)
                    ? dpiStageValues[targetStage - 1]
                    : ((curDev.Dpi > 0) ? curDev.Dpi : 0);
                if (targetDpi <= 0) return;
                targetDpiY = targetDpi;
                if (curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage)
                {
                    targetDpiY = curDev.DpiStagesY[targetStage - 1];
                }
                SyncMonitoredDpiState(targetDpi, targetStage, curDev.DeviceId);
            }

            new Thread(() => {
                if (applyRate)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetPollingRate(curDev, targetHz)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyDpi)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetDpi(curDev, targetDpi, targetDpiY, targetStage)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyComp)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetCompetitiveMode(curDev, targetComp)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyHyper)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetHyperMode(curDev, targetHyper)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applySpeed)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetSpeedClick(curDev, targetSc1, targetSc2)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyDebounce)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetDebounceTime(curDev, targetDb)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyMs)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetMotionSync(curDev, targetMs)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyRp)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetRippleControl(curDev, targetRp)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyAs)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetAngleSnap(curDev, targetAs)) break;
                        Thread.Sleep(60);
                    }
                }

                if (applyLod)
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (HardwareCommandBus.SetLod(curDev, targetLod)) break;
                        Thread.Sleep(60);
                    }
                }

                this.SafeBeginInvoke(new Action(() => {
                    if (applyRate)
                    {
                        curDev.PollingRate = targetHz;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.PollingRate = targetHz;
                        if (isEntering)
                        {
                            inGameRuntimePollingRate = targetHz;
                            inGameActiveGameTitle = (activeProfile != null) ? (!string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName)) : "";
                            UpdateGameRateButtonSelection(targetHz);
                        }
                        else
                        {
                            inGameRuntimePollingRate = 0;
                            inGameActiveGameTitle = "";
                            UpdateDesktopRateButtonSelection(targetHz);
                        }
                    }
                    if (applyDpi)
                    {
                        curDev.Dpi = targetDpi;
                        curDev.DpiY = targetDpiY;
                        curDev.DpiStage = targetStage;

                        if (isEntering)
                        {
                            inGameRuntimeDpiStage = targetStage;
                            if (!applyRate && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                            if (desktopDpiStage > 0) HighlightDpiStage(desktopDpiStage);
                            UpdateGameDpiButtonSelection(targetStage);
                        }
                        else
                        {
                            inGameRuntimeDpiStage = 0;
                            if (!applyRate) inGameActiveGameTitle = "";
                            if (isGamingActive && autoGameDpiEnabled) { if (desktopDpiStage > 0) HighlightDpiStage(desktopDpiStage); UpdateGameDpiButtonSelection(targetStage); } else { HighlightDpiStage(targetStage); }
                        }
                    }
                    if (applyComp)
                    {
                        curDev.CompetitiveMode = targetComp;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.CompetitiveMode = targetComp;
                        if (isEntering)
                        {
                            inGameRuntimeCompetitiveMode = targetComp;
                            if (!applyRate && !applyDpi && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                        }
                        else
                        {
                            inGameRuntimeCompetitiveMode = null;
                            if (!applyRate && !applyDpi) inGameActiveGameTitle = "";
                        }
                    }
                    if (applyHyper)
                    {
                        curDev.HyperMode = targetHyper;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.HyperMode = targetHyper;
                        if (isEntering)
                        {
                            inGameRuntimeHyperMode = targetHyper;
                            if (!applyRate && !applyDpi && !applyComp && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                        }
                        else
                        {
                            inGameRuntimeHyperMode = null;
                            if (!applyRate && !applyDpi && !applyComp) inGameActiveGameTitle = "";
                        }
                    }
                    if (applySpeed)
                    {
                        curDev.SpeedClickSlot1 = targetSc1;
                        curDev.SpeedClickSlot2 = targetSc2;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId)
                        {
                            lastInfo.SpeedClickSlot1 = targetSc1;
                            lastInfo.SpeedClickSlot2 = targetSc2;
                        }
                        if (isEntering)
                        {
                            inGameRuntimeSpeedClickSlot1 = targetSc1;
                            inGameRuntimeSpeedClickSlot2 = targetSc2;
                            if (!applyRate && !applyDpi && !applyHyper && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                        }
                        else
                        {
                            inGameRuntimeSpeedClickSlot1 = null;
                            inGameRuntimeSpeedClickSlot2 = null;
                            if (!applyRate && !applyDpi && !applyHyper) inGameActiveGameTitle = "";
                        }
                    }
                    if (applyLod)
                    {
                        curDev.LodTenthsMm = targetLod;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.LodTenthsMm = targetLod;
                        if (isEntering)
                        {
                            inGameRuntimeLodTenthsMm = targetLod;
                            if (!applyRate && !applyDpi && !applyHyper && !applySpeed && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                        }
                        else
                        {
                            inGameRuntimeLodTenthsMm = 0;
                            if (!applyRate && !applyDpi && !applyHyper && !applySpeed) inGameActiveGameTitle = "";
                        }
                    }
                    if (applyDebounce)
                    {
                        curDev.DebounceTimeMs = targetDb;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.DebounceTimeMs = targetDb;
                        inGameRuntimeDebounceTimeMs = isEntering ? targetDb : -1;
                    }
                    if (applyMs)
                    {
                        curDev.MotionSync = targetMs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.MotionSync = targetMs;
                        inGameRuntimeMotionSync = isEntering ? (bool?)targetMs : null;
                    }
                    if (applyRp)
                    {
                        curDev.RippleControl = targetRp;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.RippleControl = targetRp;
                        inGameRuntimeRippleControl = isEntering ? (bool?)targetRp : null;
                    }
                    if (applyAs)
                    {
                        curDev.AngleSnap = targetAs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.AngleSnap = targetAs;
                        inGameRuntimeAngleSnap = isEntering ? (bool?)targetAs : null;
                    }
                    if (applyDebounce || applyMs || applyRp || applyAs)
                    {
                        if (isEntering)
                        {
                            if (!applyRate && !applyDpi && !applyComp && !applyHyper && !applySpeed && !applyLod && activeProfile != null)
                            {
                                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProfile.FriendlyTitle) ? activeProfile.FriendlyTitle : (activeProfile.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProfile.ProcessName.Substring(0, activeProfile.ProcessName.Length - 4) : activeProfile.ProcessName);
                            }
                        }
                        else
                        {
                            if (!applyRate && !applyDpi && !applyComp && !applyHyper && !applySpeed && !applyLod) inGameActiveGameTitle = "";
                        }
                    }

                    UpdateStatusDisplay();
                    UpdatePollingRateDisplayStates();

                    if (gameRateNotifyOsd && osdForm != null && (applyDpi || applyRate))
                    {
                        int stCount = (dpiStageValues != null) ? dpiStageValues.Length : 0;
                        osdForm.ShowGameOptimization(isEntering, applyDpi, targetDpi, targetDpiY, targetStage, stCount, applyRate, targetHz, brand);
                    }

                    if (gameRateNotifyToast)
                    {
                        List<string> parts = new List<string>();
                        if (applyRate) parts.Add(string.Format(Localization.T("回报率{0}至 {1} Hz", "Polling Rate {0} to {1} Hz"), isEntering ? Localization.T("切换", "switched") : Localization.T("恢复", "restored"), targetHz));
                        if (applyDpi) parts.Add(string.Format(Localization.T("DPI {0}至第 {1} 档 ({2} DPI)", "DPI {0} to Stage {1} ({2} DPI)"), isEntering ? Localization.T("切换", "switched") : Localization.T("恢复", "restored"), targetStage, targetDpi));
                        if (applyComp) parts.Add(targetComp ? Localization.T("竞技模式开启 (≥20K)", "Competitive Mode ON (≥20K)") : Localization.T("竞技模式关闭", "Competitive Mode OFF"));
                        if (applyHyper) parts.Add(targetHyper ? Localization.T("Hyper Mode 开启", "Hyper Mode ON") : Localization.T("Hyper Mode 关闭", "Hyper Mode OFF"));
                        if (applySpeed) parts.Add(string.Format(Localization.T("Speed Click 左:{0} / 右:{1}", "Speed Click L:{0} / R:{1}"), targetSc1 ? Localization.T("开", "ON") : Localization.T("关", "OFF"), targetSc2 ? Localization.T("开", "ON") : Localization.T("关", "OFF")));
                        if (applyLod) parts.Add(string.Format("LOD {0} {1}", isEntering ? Localization.T("切换至", "->") : Localization.T("恢复至", "restored to"), MouseBatteryInfo.FormatLodTenthsMm(targetLod)));
                        if (applyDebounce) parts.Add(string.Format("Debounce {0} {1}ms", isEntering ? Localization.T("切换至", "->") : Localization.T("恢复至", "restored to"), targetDb));
                        if (applyMs) parts.Add(targetMs ? Localization.T("Motion Sync 开启", "Motion Sync ON") : Localization.T("Motion Sync 关闭", "Motion Sync OFF"));
                        if (applyRp) parts.Add(targetRp ? Localization.T("Ripple Control 开启", "Ripple Control ON") : Localization.T("Ripple Control 关闭", "Ripple Control OFF"));
                        if (applyAs) parts.Add(targetAs ? Localization.T("Angle Snap 开启", "Angle Snap ON") : Localization.T("Angle Snap 关闭", "Angle Snap OFF"));
                        if (parts.Count > 0)
                        {
                            string detail = string.Join(Localization.T("，", ", "), parts.ToArray());
                            if (isEntering)
                            {
                                SafeShowBalloonTip(3000, Localization.T("FerrisPulse · 游戏配置已应用", "FerrisPulse · Game Profile Active"), Localization.T("检测到游戏运行，", "Game detected: ") + detail, ToolTipIcon.Info);
                            }
                            else
                            {
                                SafeShowBalloonTip(3000, Localization.T("FerrisPulse · 常规桌面状态", "FerrisPulse · Desktop Mode"), Localization.T("已切回桌面，", "Returned to desktop: ") + detail, ToolTipIcon.Info);
                            }
                        }
                    }

                    if (gameRateNotifySound)
                    {
                        if (isEntering) PlayAscendingChime();
                        else PlayDescendingChime();
                    }
                }));
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameCompetitiveMode()
        {
            if (!autoGameCompModeEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingCompetitiveMode(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetComp = (activeProf != null && activeProf.CustomCompetitiveMode != 0)
                ? (activeProf.CustomCompetitiveMode > 0)
                : gameCompetitiveMode;
            inGameRuntimeCompetitiveMode = targetComp;
            UpdatePollingRateDisplayStates();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetCompetitiveMode(curDev, targetComp);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.CompetitiveMode = targetComp;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.CompetitiveMode = targetComp;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopCompetitiveMode()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingCompetitiveMode(curDev)) return;
            bool targetComp = desktopCompetitiveMode;
            inGameRuntimeCompetitiveMode = null;

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetCompetitiveMode(curDev, targetComp);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.CompetitiveMode = targetComp;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.CompetitiveMode = targetComp;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameHyperMode()
        {
            if (!autoGameHyperModeEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingHyperMode(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetHyper = (activeProf != null && activeProf.CustomHyperMode != 0)
                ? (activeProf.CustomHyperMode > 0)
                : gameHyperMode;
            inGameRuntimeHyperMode = targetHyper;
            UpdatePollingRateDisplayStates();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetHyperMode(curDev, targetHyper);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.HyperMode = targetHyper;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.HyperMode = targetHyper;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopHyperMode()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingHyperMode(curDev)) return;
            bool targetHyper = desktopHyperMode;
            inGameRuntimeHyperMode = null;

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetHyperMode(curDev, targetHyper);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.HyperMode = targetHyper;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.HyperMode = targetHyper;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameSpeedClick()
        {
            if (!autoGameSpeedClickEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingSpeedClick(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetSc1 = (activeProf != null && activeProf.CustomSpeedClickSlot1 != 0)
                ? (activeProf.CustomSpeedClickSlot1 > 0)
                : gameSpeedClickSlot1;
            bool targetSc2 = (activeProf != null && activeProf.CustomSpeedClickSlot2 != 0)
                ? (activeProf.CustomSpeedClickSlot2 > 0)
                : gameSpeedClickSlot2;
            inGameRuntimeSpeedClickSlot1 = targetSc1;
            inGameRuntimeSpeedClickSlot2 = targetSc2;
            UpdatePollingRateDisplayStates();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetSpeedClick(curDev, targetSc1, targetSc2);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.SpeedClickSlot1 = targetSc1;
                            curDev.SpeedClickSlot2 = targetSc2;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId)
                            {
                                lastInfo.SpeedClickSlot1 = targetSc1;
                                lastInfo.SpeedClickSlot2 = targetSc2;
                            }
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopSpeedClick()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingSpeedClick(curDev)) return;
            bool targetSc1 = desktopSpeedClickSlot1;
            bool targetSc2 = desktopSpeedClickSlot2;
            inGameRuntimeSpeedClickSlot1 = null;
            inGameRuntimeSpeedClickSlot2 = null;

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetSpeedClick(curDev, targetSc1, targetSc2);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.SpeedClickSlot1 = targetSc1;
                            curDev.SpeedClickSlot2 = targetSc2;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId)
                            {
                                lastInfo.SpeedClickSlot1 = targetSc1;
                                lastInfo.SpeedClickSlot2 = targetSc2;
                            }
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameLod()
        {
            if (!autoGameLodEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingLod(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            int targetLod = (activeProf != null && activeProf.CustomLodTenthsMm > 0)
                ? activeProf.CustomLodTenthsMm
                : gameLodTenthsMm;
            if (targetLod <= 0) return;
            inGameRuntimeLodTenthsMm = targetLod;
            UpdatePollingRateDisplayStates();

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetLod(curDev, targetLod);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.LodTenthsMm = targetLod;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.LodTenthsMm = targetLod;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopLod()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingLod(curDev)) return;
            int targetLod = desktopLodTenthsMm;
            inGameRuntimeLodTenthsMm = 0;
            if (targetLod <= 0) return;

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetLod(curDev, targetLod);
                    if (ok) break;
                    Thread.Sleep(80);
                }
                if (ok)
                {
                    try
                    {
                        this.SafeBeginInvoke(new Action(() => {
                            curDev.LodTenthsMm = targetLod;
                            if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.LodTenthsMm = targetLod;
                            UpdateStatusDisplay();
                            UpdatePollingRateDisplayStates();
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameDebounceTime()
        {
            if (!autoGameDebounceEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingDebounceTime(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            int targetDb = (activeProf != null && activeProf.CustomDebounceTimeMs >= 0) ? activeProf.CustomDebounceTimeMs : gameDebounceTimeMs;
            if (targetDb < 0) return;
            inGameRuntimeDebounceTimeMs = targetDb;
            UpdatePollingRateDisplayStates();
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetDebounceTime(curDev, targetDb); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.DebounceTimeMs = targetDb;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.DebounceTimeMs = targetDb;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopDebounceTime()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingDebounceTime(curDev)) return;
            int targetDb = desktopDebounceTimeMs;
            inGameRuntimeDebounceTimeMs = -1;
            if (targetDb < 0) return;
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetDebounceTime(curDev, targetDb); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.DebounceTimeMs = targetDb;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.DebounceTimeMs = targetDb;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameMotionSync()
        {
            if (!autoGameMotionSyncEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingMotionSync(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetMs = (activeProf != null && activeProf.CustomMotionSync != 0) ? (activeProf.CustomMotionSync > 0) : gameMotionSync;
            inGameRuntimeMotionSync = targetMs;
            UpdatePollingRateDisplayStates();
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetMotionSync(curDev, targetMs); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.MotionSync = targetMs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.MotionSync = targetMs;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopMotionSync()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingMotionSync(curDev)) return;
            bool targetMs = desktopMotionSync;
            inGameRuntimeMotionSync = null;
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetMotionSync(curDev, targetMs); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.MotionSync = targetMs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.MotionSync = targetMs;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameRippleControl()
        {
            if (!autoGameRippleControlEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingRippleControl(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetRp = (activeProf != null && activeProf.CustomRippleControl != 0) ? (activeProf.CustomRippleControl > 0) : gameRippleControl;
            inGameRuntimeRippleControl = targetRp;
            UpdatePollingRateDisplayStates();
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetRippleControl(curDev, targetRp); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.RippleControl = targetRp;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.RippleControl = targetRp;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopRippleControl()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingRippleControl(curDev)) return;
            bool targetRp = desktopRippleControl;
            inGameRuntimeRippleControl = null;
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetRippleControl(curDev, targetRp); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.RippleControl = targetRp;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.RippleControl = targetRp;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameAngleSnap()
        {
            if (!autoGameAngleSnapEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingAngleSnap(curDev)) return;
            GameProfile activeProf = GetActiveGameProfile();
            bool targetAs = (activeProf != null && activeProf.CustomAngleSnap != 0) ? (activeProf.CustomAngleSnap > 0) : gameAngleSnap;
            inGameRuntimeAngleSnap = targetAs;
            UpdatePollingRateDisplayStates();
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetAngleSnap(curDev, targetAs); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.AngleSnap = targetAs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.AngleSnap = targetAs;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopAngleSnap()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || !IsDeviceSupportingAngleSnap(curDev)) return;
            bool targetAs = desktopAngleSnap;
            inGameRuntimeAngleSnap = null;
            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++) { ok = HardwareCommandBus.SetAngleSnap(curDev, targetAs); if (ok) break; Thread.Sleep(80); }
                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.AngleSnap = targetAs;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.AngleSnap = targetAs;
                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGamePollingRate()
        {
            // 未勾选「电竞回报率」时绝不改写回报率。
            if (!autoGameRateEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null) return;
            GameProfile activeProf = GetActiveGameProfile();
            int targetHz = (activeProf != null && activeProf.CustomPollingRate > 0) ? activeProf.CustomPollingRate : gamePollingRate;
            inGameRuntimePollingRate = targetHz;
            if (activeProf != null)
            {
                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProf.FriendlyTitle) ? activeProf.FriendlyTitle : (activeProf.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProf.ProcessName.Substring(0, activeProf.ProcessName.Length - 4) : activeProf.ProcessName);
            }
            UpdateGameRateButtonSelection(targetHz);
            string brand = curDev.Brand;

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetPollingRate(curDev, targetHz);
                    if (ok) break;
                    Thread.Sleep(80);
                }

                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.PollingRate = targetHz;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.PollingRate = targetHz;

                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();

                        if (gameRateNotifyOsd && osdForm != null)
                        {
                            if (autoGameDpiEnabled)
                            {
                                int gameDpiVal = (dpiStageValues != null && gameDpiStage - 1 < dpiStageValues.Length)
                                    ? dpiStageValues[gameDpiStage - 1]
                                    : ((curDev != null && curDev.Dpi > 0) ? curDev.Dpi : 0);
                                osdForm.ShowGameOptimization(true, false, 0, 0, 0, 0, true, targetHz, brand);
                            }
                            else
                            {
                                osdForm.ShowGameOptimization(true, false, 0, 0, 0, 0, true, targetHz, brand);
                            }
                        }

                        if (gameRateNotifyToast)
                        {
                            if (autoGameDpiEnabled)
                            {
                                int gameDpiVal = (dpiStageValues != null && gameDpiStage - 1 < dpiStageValues.Length)
                                    ? dpiStageValues[gameDpiStage - 1]
                                    : ((curDev != null && curDev.Dpi > 0) ? curDev.Dpi : 0);
                                SafeShowBalloonTip(3000, "FerrisPulse · 电竞加速已激活",
                                    string.Format("检测到电竞游戏运行，回报率提升至 {0} Hz，DPI 切换至第 {1} 档 ({2} DPI)", targetHz, gameDpiStage, gameDpiVal),
                                    ToolTipIcon.Info);
                            }
                            else
                            {
                                SafeShowBalloonTip(3000, "FerrisPulse · 电竞回报率",
                                    string.Format("检测到电竞游戏运行，已自动将鼠标回报率提升至 {0} Hz", targetHz),
                                    ToolTipIcon.Info);
                            }
                        }

                        if (gameRateNotifySound)
                        {
                            PlayAscendingChime();
                        }
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void RestoreDesktopPollingRate()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null) return;
            int targetHz = desktopPollingRate;
            string brand = curDev.Brand;
            inGameRuntimePollingRate = 0;
            if (!autoGameDpiEnabled || inGameRuntimeDpiStage == 0) inGameActiveGameTitle = "";

            new Thread(() => {
                bool ok = false;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    ok = HardwareCommandBus.SetPollingRate(curDev, targetHz);
                    if (ok) break;
                    Thread.Sleep(80);
                }

                if (ok)
                {
                    this.SafeBeginInvoke(new Action(() => {
                        curDev.PollingRate = targetHz;
                        if (lastInfo != null && lastInfo.DeviceId == curDev.DeviceId) lastInfo.PollingRate = targetHz;

                        UpdateStatusDisplay();
                        UpdatePollingRateDisplayStates();

                        if (gameRateNotifyOsd && osdForm != null)
                        {
                            if (autoGameDpiEnabled && curDev.DpiStage > 0)
                            {
                                osdForm.ShowGameOptimization(false, false, 0, 0, 0, 0, true, targetHz, brand);
                            }
                            else
                            {
                                osdForm.ShowGameOptimization(false, false, 0, 0, 0, 0, true, targetHz, brand);
                            }
                        }

                        if (gameRateNotifyToast)
                        {
                            if (autoGameDpiEnabled && curDev.DpiStage > 0)
                            {
                                SafeShowBalloonTip(3000, "FerrisPulse · 常规桌面",
                                    string.Format("已切回桌面，回报率恢复至 {0} Hz，DPI 恢复至第 {1} 档 ({2} DPI)", targetHz, curDev.DpiStage, curDev.Dpi),
                                    ToolTipIcon.Info);
                            }
                            else
                            {
                                SafeShowBalloonTip(3000, "FerrisPulse · 常规回报率",
                                    string.Format("已切回桌面，鼠标回报率已恢复至 {0} Hz 节能状态", targetHz),
                                    ToolTipIcon.Info);
                            }
                        }

                        if (gameRateNotifySound)
                        {
                            PlayDescendingChime();
                        }
                    }));
                }
            }) { IsBackground = true }.Start();
        }

        private void ApplyGameDpiStage()
        {
            // 未勾选「电竞 DPI」时绝不改写 DPI。
            if (!autoGameDpiEnabled) return;
            var curDev = GetActiveMouseDevice();
            if (curDev == null) return;

            // Remember current desktop stage if not already remembered
            if (desktopDpiStage <= 0)
            {
                desktopDpiStage = (curDev.DpiStage > 0) ? curDev.DpiStage : 1;
                SaveConfig();
            }

            GameProfile activeProf = GetActiveGameProfile();
            // 档位上限取设备实际档位数，绝不写死 5。
            int stageCapApply = (dpiStageValues != null) ? dpiStageValues.Length : 0;
            int targetStage = (activeProf != null && activeProf.CustomDpiStage >= 1 && (stageCapApply <= 0 || activeProf.CustomDpiStage <= stageCapApply)) ? activeProf.CustomDpiStage : gameDpiStage;
            if (targetStage < 1 || targetStage > stageCapApply) targetStage = 1;
            inGameRuntimeDpiStage = targetStage;
            if (activeProf != null)
            {
                inGameActiveGameTitle = !string.IsNullOrEmpty(activeProf.FriendlyTitle) ? activeProf.FriendlyTitle : (activeProf.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? activeProf.ProcessName.Substring(0, activeProf.ProcessName.Length - 4) : activeProf.ProcessName);
            }

            // 设备未上报档位表时，退回它自报的当前 DPI，绝不凭空写 800 DPI。
            int targetDpi = (dpiStageValues != null && targetStage - 1 < dpiStageValues.Length)
                ? dpiStageValues[targetStage - 1]
                : ((curDev != null && curDev.Dpi > 0) ? curDev.Dpi : 0);
            if (targetDpi <= 0) return;
            int targetDpiY = (curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage) ? curDev.DpiStagesY[targetStage - 1] : targetDpi;
            string brand = curDev.Brand;
            SyncMonitoredDpiState(targetDpi, targetStage, curDev.DeviceId);

            // 【零延迟乐观 UI 响应】
            curDev.Dpi = targetDpi;
            curDev.DpiY = targetDpiY;
            curDev.DpiStage = targetStage;
            if (isGamingActive && autoGameDpiEnabled)
            {
                if (desktopDpiStage > 0) HighlightDpiStage(desktopDpiStage);
                UpdateGameDpiButtonSelection(targetStage);
            }
            else
            {
                HighlightDpiStage(targetStage);
            }
            UpdateStatusDisplay();
            UpdatePollingRateDisplayStates();

            if (!autoGameRateEnabled)
            {
                if (gameRateNotifyOsd && osdForm != null)
                {
                    int effTargetDpiY = (curDev != null && curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage) ? curDev.DpiStagesY[targetStage - 1] : targetDpi;
                    if (curDev != null) curDev.DpiY = effTargetDpiY;
                    osdForm.ShowGameOptimization(isGamingActive, true, targetDpi, effTargetDpiY, targetStage, dpiStageValues != null ? dpiStageValues.Length : 0, false, 0, brand);
                }

                if (gameRateNotifyToast)
                {
                    SafeShowBalloonTip(3000, "FerrisPulse · 电竞 DPI",
                        string.Format("检测到电竞游戏运行，已自动将鼠标 DPI 切换至第 {0} 档 ({1} DPI)", targetStage, targetDpi),
                        ToolTipIcon.Info);
                }

                if (gameRateNotifySound)
                {
                    PlayAscendingChime();
                }
            }

            SuppressDpiMonitoring(1200);
            QueueDpiHardwareDispatch(curDev, targetDpi, targetDpiY, targetStage, brand, curDev.DeviceId);
        }

        private void RestoreDesktopDpiStage()
        {
            var curDev = GetActiveMouseDevice();
            if (curDev == null || desktopDpiStage <= 0) return;

            int targetStage = desktopDpiStage;
            inGameRuntimeDpiStage = 0;
            if (!autoGameRateEnabled || inGameRuntimePollingRate == 0) inGameActiveGameTitle = "";
            // 档位上限取设备实际档位数，绝不写死 5。
            int stageCapRestore = (dpiStageValues != null) ? dpiStageValues.Length : 0;
            if (targetStage < 1 || targetStage > stageCapRestore) targetStage = 1;
            if (targetStage > stageCapRestore) return;

            // 设备未上报档位表时，退回它自报的当前 DPI，绝不凭空写 1600 DPI。
            int targetDpi = (dpiStageValues != null && targetStage - 1 < dpiStageValues.Length)
                ? dpiStageValues[targetStage - 1]
                : ((curDev != null && curDev.Dpi > 0) ? curDev.Dpi : 0);
            if (targetDpi <= 0) return;
            int targetDpiY = (curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage) ? curDev.DpiStagesY[targetStage - 1] : targetDpi;
            string brand = curDev.Brand;
            int prevStage = desktopDpiStage;
            SyncMonitoredDpiState(targetDpi, targetStage, curDev.DeviceId);

            // 【零延迟乐观 UI 响应】
            curDev.Dpi = targetDpi;
            curDev.DpiY = targetDpiY;
            curDev.DpiStage = targetStage;
            if (isGamingActive && autoGameDpiEnabled)
            {
                if (desktopDpiStage > 0) HighlightDpiStage(desktopDpiStage);
                UpdateGameDpiButtonSelection(targetStage);
            }
            else
            {
                HighlightDpiStage(targetStage);
            }
            UpdateStatusDisplay();
            UpdatePollingRateDisplayStates();

            if (!autoGameRateEnabled)
            {
                if (gameRateNotifyOsd && osdForm != null)
                {
                    int effTargetDpiY = (curDev != null && curDev.DpiStagesY != null && curDev.DpiStagesY.Length >= targetStage) ? curDev.DpiStagesY[targetStage - 1] : targetDpi;
                    if (curDev != null) curDev.DpiY = effTargetDpiY;
                    osdForm.ShowGameOptimization(isGamingActive, true, targetDpi, effTargetDpiY, targetStage, dpiStageValues != null ? dpiStageValues.Length : 0, false, 0, brand);
                }

                if (gameRateNotifyToast)
                {
                    SafeShowBalloonTip(3000, "FerrisPulse · 常规 DPI",
                        string.Format("已切回桌面，鼠标 DPI 已恢复至第 {0} 档 ({1} DPI) 办公状态", prevStage, targetDpi),
                        ToolTipIcon.Info);
                }

                if (gameRateNotifySound)
                {
                    PlayDescendingChime();
                }
            }

            SuppressDpiMonitoring(1200);
            QueueDpiHardwareDispatch(curDev, targetDpi, targetDpiY, targetStage, brand, curDev.DeviceId);
        }

        private static SoundPlayer ascendingPlayer = null;
        private static SoundPlayer descendingPlayer = null;
        private static readonly object chimeSyncLock = new object();

        private static byte[] GenerateBellChimeWav(double[] freqs, double[] durations)
        {
            try
            {
                int sampleRate = 44100;
                int totalSamples = 0;
                for (int i = 0; i < durations.Length; i++) totalSamples += (int)(sampleRate * durations[i]);
                int silenceSamples = (int)(sampleRate * 0.15); // 150ms 尾部静音缓冲，彻底根除音频驱动提前截断
                totalSamples += silenceSamples;
                int dataChunkSize = totalSamples * 2;

                using (MemoryStream ms = new MemoryStream())
                {
                    using (BinaryWriter bw = new BinaryWriter(ms))
                    {
                        bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                        bw.Write(36 + dataChunkSize);
                        bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                        bw.Write(new char[] { 'f', 'm', 't', ' ' });
                        bw.Write(16);
                        bw.Write((short)1); // PCM
                        bw.Write((short)1); // Mono
                        bw.Write(sampleRate);
                        bw.Write(sampleRate * 2);
                        bw.Write((short)2);
                        bw.Write((short)16);
                        bw.Write(new char[] { 'd', 'a', 't', 'a' });
                        bw.Write(dataChunkSize);

                        for (int n = 0; n < freqs.Length; n++)
                        {
                            double f = freqs[n];
                            int nSamples = (int)(sampleRate * durations[n]);
                            double decayRate = (n == 0) ? 10.0 : 5.0;
                            for (int i = 0; i < nSamples; i++)
                            {
                                double t = (double)i / sampleRate;
                                double env = (t < 0.005) ? (t / 0.005) : Math.Exp(-(t - 0.005) * decayRate);
                                double remTime = durations[n] - t;
                                if (remTime < 0.025)
                                {
                                    env *= (remTime / 0.025);
                                }
                                double s = (Math.Sin(2.0 * Math.PI * f * t) * 0.75 +
                                            Math.Sin(4.0 * Math.PI * f * t) * 0.20 +
                                            Math.Sin(6.0 * Math.PI * f * t) * 0.05) * env;
                                short sample = (short)(s * 9600);
                                bw.Write(sample);
                            }
                        }

                        // 填充 150ms 纯零静音缓冲
                        for (int i = 0; i < silenceSamples; i++)
                        {
                            bw.Write((short)0);
                        }

                        bw.Flush();
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static void PlayAscendingChime()
        {
            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    lock (chimeSyncLock)
                    {
                        if (ascendingPlayer == null)
                        {
                            byte[] wav = GenerateBellChimeWav(new double[] { 784.0, 1046.5 }, new double[] { 0.10, 0.26 });
                            if (wav != null)
                            {
                                var ms = new MemoryStream(wav);
                                ascendingPlayer = new SoundPlayer(ms);
                                ascendingPlayer.Load();
                            }
                        }
                        if (ascendingPlayer != null)
                        {
                            ascendingPlayer.PlaySync();
                        }
                        else
                        {
                            System.Media.SystemSounds.Asterisk.Play();
                        }
                    }
                }
                catch
                {
                    try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                }
            });
        }

        private static void PlayDescendingChime()
        {
            ThreadPool.QueueUserWorkItem(_ => {
                try
                {
                    lock (chimeSyncLock)
                    {
                        if (descendingPlayer == null)
                        {
                            byte[] wav = GenerateBellChimeWav(new double[] { 1046.5, 784.0 }, new double[] { 0.10, 0.26 });
                            if (wav != null)
                            {
                                var ms = new MemoryStream(wav);
                                descendingPlayer = new SoundPlayer(ms);
                                descendingPlayer.Load();
                            }
                        }
                        if (descendingPlayer != null)
                        {
                            descendingPlayer.PlaySync();
                        }
                        else
                        {
                            System.Media.SystemSounds.Asterisk.Play();
                        }
                    }
                }
                catch
                {
                    try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                }
            });
        }

        private void SetAsPrimaryDevice(string deviceId)
        {
            DeviceManager.SetConfiguredPrimaryDeviceId(deviceId);
            var prio = DeviceManager.GetPriorityList();
            var variants = DeviceManager.GetDeviceIdVariants(deviceId);
            for (int i = prio.Count - 1; i >= 0; i--)
            {
                if (string.Equals(prio[i], deviceId, StringComparison.OrdinalIgnoreCase) ||
                    variants.Exists(v => string.Equals(v, prio[i], StringComparison.OrdinalIgnoreCase)))
                {
                    prio.RemoveAt(i);
                }
            }
            prio.Insert(0, deviceId);
            DeviceManager.SavePriorityList(prio);

            if (activeDevices != null)
            {
                foreach (var d in activeDevices)
                {
                    d.IsPrimary = string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
                }
            }
            UpdateDeviceTabsUI();
            if (selectedDevice != null)
            {
                UpdatePrimaryPinButton(selectedDevice);
            }
            var primary = GetPrimaryDevice();
            if (primary != null)
            {
                lastInfo = primary;
                UpdateTrayIcon(primary.BatteryPercent, primary.IsCharging, primary.IsConnected, primary.IsSleeping, primary.TrayAccentColor);
                UpdateStatusDisplay();
            }
            UpdateTrayDeviceMenuItems();
        }

        private MouseBatteryInfo GetPrimaryDevice()
        {
            if (activeDevices == null || activeDevices.Count == 0) return lastInfo;
            var p = activeDevices.Find(d => d.IsPrimary);
            return p ?? activeDevices[0];
        }

        // 查找上次用户主动选中的设备（仅当其仍在线时生效）。
        private MouseBatteryInfo FindRememberedDevice(List<MouseBatteryInfo> devices)
        {
            if (devices == null || string.IsNullOrEmpty(lastSelectedDeviceId)) return null;
            // 无线设备休眠时 IsConnected 为 false，但接收器仍在场，
            // 因此只要接收器存在就应当认为该设备仍属于可选集合。
            var exact = devices.Find(d => d != null && (d.IsConnected || d.IsDonglePresent) &&
                string.Equals(d.DeviceId, lastSelectedDeviceId, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;

            // [跨形态聚焦记忆] 同一台鼠标在 2.4G / 蓝牙下 DeviceId 不同
            // （如 MCHOSE K7 V2 Ultra+：0x1018 ↔ 0x4026）。
            // 仅按字符串比对会让用户切到蓝牙后丢失聚焦，启动时回落到键盘视图。
            // 这里再按「物理设备键」匹配一次，仅在键可识别时生效，绝不模糊匹配。
            // 注意：组键取的是 USB 形态 PID，因此当记忆值本身就是 0x1018 时
            // GetPhysicalDeviceKey 会原样返回（rememberedKey == lastSelectedDeviceId）。
            // 此时仍需继续做键比对，否则「先记住 2.4G、后以蓝牙启动」会直接放弃匹配。
            string rememberedKey = MchoseMouse4DHelper.GetPhysicalDeviceKey(lastSelectedDeviceId);
            if (string.IsNullOrEmpty(rememberedKey))
            {
                return null;
            }

            return devices.Find(d => d != null && (d.IsConnected || d.IsDonglePresent) &&
                string.Equals(MchoseMouse4DHelper.GetPhysicalDeviceKey(d.DeviceId), rememberedKey,
                    StringComparison.OrdinalIgnoreCase));
        }

        // 启动/唤醒主窗口时决定展示哪台设备。优先级：
        // 1. 上次用户主动选中且仍在线的设备；
        // 2. 主设备本身支持性能（DPI/回报率）调节；
        // 3. 存在可调节的连接中鼠标时优先展示该鼠标（否则用户看不到 DPI/回报率控件）；
        // 4. 回退到托盘主设备。
        // 注：本方法只影响主窗口内容区，不影响托盘图标/OSD 展示的主设备。
        private MouseBatteryInfo GetPreferredStartupDevice()
        {
            if (activeDevices == null || activeDevices.Count == 0) return GetPrimaryDevice();

            var remembered = FindRememberedDevice(activeDevices);
            if (remembered != null) return remembered;

            var primary = GetPrimaryDevice();
            if (IsDeviceSupportingAutoGameRate(primary)) return primary;

            // 第一轮：优先真正在线且可调节的鼠标；
            // 第二轮：无线鼠标刚启动时常处于休眠占位状态（IsConnected=false），
            //         但接收器已在场，此时仍应展示该鼠标，否则 DPI/回报率控件整块不渲染。
            for (int i = 0; i < activeDevices.Count; i++)
            {
                var d = activeDevices[i];
                if (d != null && d.IsConnected && IsDeviceSupportingAutoGameRate(d)) return d;
            }

            for (int i = 0; i < activeDevices.Count; i++)
            {
                var d = activeDevices[i];
                if (d != null && d.IsDonglePresent && IsDeviceSupportingAutoGameRate(d)) return d;
            }

            return primary;
        }

        private void PositionHeaderStatusPills()
        {
            int sideW = (int)((sidebarCollapsed ? 60 : 214) * dpiScale);
            int workX = sideW + (int)(24 * dpiScale);
            int pillY = (int)(66 * dpiScale);
            int pillH = (int)(24 * dpiScale);
            if (pillStatus != null)
            {
                pillStatus.Height = pillH;
                pillStatus.Location = new Point(workX, pillY);
            }
            if (badgePrimary != null)
            {
                badgePrimary.Height = pillH;
                int bx = (pillStatus != null) ? (pillStatus.Right + (int)(8 * dpiScale)) : (workX + (int)(98 * dpiScale));
                badgePrimary.Location = new Point(bx, pillY);
            }
        }

        private void UpdatePrimaryPinButton(MouseBatteryInfo dev)
        {
            if (badgePrimary == null) return;
            if (dev == null)
            {
                badgePrimary.Visible = false;
                return;
            }

            badgePrimary.Visible = (activeMainTab == 0) && dev.IsPrimary;
            if (dev.IsPrimary)
            {
                badgePrimary.Height = (int)(24 * dpiScale);
                badgePrimary.SetStatus("● 任务栏常驻", UiTheme.ResolveEffectiveAccent(dev));
            }
            PositionHeaderStatusPills();
        }

        private void UpdateDeviceTabsUI()
        {
            var dev = selectedDevice ?? GetPrimaryDevice();
            if (openMouseSidebar != null)
            {
                openMouseSidebar.SetDevices(activeDevices, dev);
            }
            if (lblBreadcrumb != null)
            {
                if (dev != null)
                {
                    string brand = !string.IsNullOrEmpty(dev.Brand) ? dev.Brand : "外设";
                    lblBreadcrumb.Text = "设备  ›  " + brand;
                }
                else
                {
                    lblBreadcrumb.Text = "设备  ›  等待接入";
                }
            }
            if (focusDeviceSelector == null) return;
            if (dev != null)
            {
                focusDeviceSelector.DeviceIcon = dev.CategoryIcon;
                focusDeviceSelector.Category = dev.Category;
                focusDeviceSelector.DeviceName = dev.DisplayName;
                focusDeviceSelector.AccentColor = UiTheme.ResolveEffectiveAccent(dev);
                string battText = "--%";
                if (dev.IsConnected)
                {
                    bool isWired = dev.Category == DeviceCategory.Keyboard && dev.Transport != null && 
                                   (dev.Transport.IndexOf("有线", StringComparison.OrdinalIgnoreCase) >= 0 || dev.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (isWired)
                    {
                        battText = "⚡ 供电中";
                    }
                    else if (dev.Brand == "NuPhy" && dev.Category == DeviceCategory.Keyboard && (dev.BatteryPercent >= 100 || dev.IsCharging))
                    {
                        battText = "⚡ 充电中";
                    }
                    else if (dev.BatteryPercent >= 0)
                    {
                        battText = dev.BatteryPercent + "%";
                    }
                    else if (dev.Category == DeviceCategory.Keyboard)
                    {
                        battText = "免驱";
                    }
                }
                focusDeviceSelector.BatteryText = battText;
                focusDeviceSelector.StatusText = dev.IsConnected 
                    ? (dev.IsSleeping ? "休眠中" : ((dev.IsCharging || (dev.Brand == "NuPhy" && dev.BatteryPercent >= 100)) ? "充电中" : (dev.Category == DeviceCategory.Keyboard && dev.BatteryPercent < 0 ? "免驱在线" : "已连接"))) 
                    : "已离线";
                focusDeviceSelector.Invalidate();
            }
        }

        public void SelectDevice(string deviceId)
        {
            if (activeDevices != null)
            {
                var target = activeDevices.Find(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    SelectDeviceView(target);
                }
            }
        }

        private void SelectDeviceView(MouseBatteryInfo dev)
        {
            if (dev == null) return;
            selectedDevice = dev;
            // 用户/托盘菜单主动选择后即固定，不再被自动优选覆盖。
            deviceSelectionPinnedByUser = true;
            // [设备聚焦记忆] 用户（或托盘菜单）选中哪台就记住哪台，
            // 下次启动直接回到该设备视图，不再被键盘抢占。
            if (!string.IsNullOrEmpty(dev.DeviceId) &&
                !string.Equals(lastSelectedDeviceId, dev.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                lastSelectedDeviceId = dev.DeviceId;
                SaveConfig();
            }
            UpdateDeviceTabsUI();
            UpdateUI(dev, false);
            UpdatePrimaryPinButton(dev);
        }

        private void StartBootPolling()
        {
            bootPollCount = 0;
            if (bootPollTimer == null)
            {
                bootPollTimer = new System.Windows.Forms.Timer();
                bootPollTimer.Interval = 1200;
                bootPollTimer.Tick += (s, e) =>
                {
                    bootPollCount++;
                    if (lastInfo == null || lastInfo.IsSleeping || !lastInfo.IsConnected || lastInfo.BatteryPercent <= 0)
                    {
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            try
                            {
                                this.SafeBeginInvoke(new Action(() => RefreshBatteryStatus(false)));
                            }
                            catch { }
                        });
                    }
                    if (bootPollCount >= 8 || (lastInfo != null && lastInfo.IsConnected && !lastInfo.IsSleeping && lastInfo.BatteryPercent > 0))
                    {
                        bootPollTimer.Stop();
                    }
                };
            }
            bootPollTimer.Start();
        }

        public bool PauseBackgroundRefresh { get; set; }

        private int refreshBatteryInFlight = 0;
        private int refreshBatteryPending = 0;
        private int refreshBatteryPendingManualTip = 0;

        public void ToggleCommunicationPaused()
        {
            SetCommunicationPaused(!HardwareCommandBus.IsCommunicationPaused, true);
        }

        public void SetCommunicationPaused(bool paused, bool showTip)
        {
            HardwareCommandBus.IsCommunicationPaused = paused;
            if (paused)
            {
                CrdrakoDeviceHelper.ClearCachedEndpoint();
            }

            try { if (dpiMonitorWakeEvent != null) dpiMonitorWakeEvent.Set(); } catch { }

            if (pauseCommMenuItem != null)
            {
                pauseCommMenuItem.Checked = paused;
                pauseCommMenuItem.Text = paused
                    ? "恢复设备通信 (当前已释放给网页驱动)"
                    : "暂停设备通信 (释放给网页驱动)";
            }

            if (paused)
            {
                if (statusMenuItem != null) statusMenuItem.Text = "⏸ 已暂停设备通信 (已释放给网页驱动)";
                if (trayIcon != null) trayIcon.Text = "FerrisPulse · 已暂停通信 (可连接网页驱动)";
                if (lblUpdateTime != null) lblUpdateTime.Text = "已暂停硬件通信 · 可安全连接官方网页驱动";
                if (showTip)
                {
                    SafeShowBalloonTip(3500, "已释放设备通信通道", "FerrisPulse 已暂停全部后台 HID 通信，现在可直接连接 CRDRAKO PANEL 网页驱动；用完后在托盘右键点击「恢复设备通信」即可同步最新设置。", ToolTipIcon.Info);
                }
            }
            else
            {
                if (showTip)
                {
                    SafeShowBalloonTip(2500, "已恢复设备通信", "FerrisPulse 已恢复外设监控，正在重新同步鼠标最新设置。", ToolTipIcon.Info);
                }
                RefreshBatteryStatus(false);
            }
        }

        private void RefreshBatteryStatus(bool showTipIfManual)
        {
            if (PauseBackgroundRefresh || HardwareCommandBus.IsCommunicationPaused)
            {
                if (HardwareCommandBus.IsCommunicationPaused && showTipIfManual)
                {
                    SafeShowBalloonTip(2500, "当前已暂停设备通信", "请先在托盘右键点击「恢复设备通信」后再刷新状态。", ToolTipIcon.Info);
                }
                return;
            }
            if (System.Threading.Interlocked.CompareExchange(ref refreshBatteryInFlight, 1, 0) != 0)
            {
                if (showTipIfManual)
                {
                    System.Threading.Interlocked.Exchange(ref refreshBatteryPendingManualTip, 1);
                }
                System.Threading.Interlocked.Exchange(ref refreshBatteryPending, 1);
                return;
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool currentShowTip = showTipIfManual;
                try
                {
                    while (!PauseBackgroundRefresh && !this.IsDisposed)
                    {
                        try
                        {
                            var devices = DeviceManager.QueryAllDevices();
                            bool tip = currentShowTip;
                            try
                            {
                                this.SafeBeginInvoke(new Action(() =>
                                {
                                    if (PauseBackgroundRefresh) return;
                                    ApplyDeviceStatus(devices, tip);
                                }));
                            }
                            catch { }
                        }
                        catch (Exception ex)
                        {
                            try
                            {
                                this.SafeBeginInvoke(new Action(() =>
                                {
                                    statusMenuItem.Text = "读取失败: " + ex.Message;
                                    trayIcon.Text = "无线鼠标检测异常";
                                    UpdateTrayIcon(-1, false, false);
                                }));
                            }
                            catch { }
                        }

                        if (System.Threading.Interlocked.Exchange(ref refreshBatteryPending, 0) == 1)
                        {
                            currentShowTip = (System.Threading.Interlocked.Exchange(ref refreshBatteryPendingManualTip, 0) == 1);
                            continue;
                        }
                        break;
                    }
                }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref refreshBatteryInFlight, 0);
                }
            });
        }

        private void ApplyDeviceStatus(List<MouseBatteryInfo> devices, bool showTipIfManual)
        {
            activeDevices = devices;

            if (devices != null && devices.Count > 0)
            {
                bool hasPhysicalSiblingTransition = selectedDevice != null && !string.IsNullOrEmpty(selectedDevice.PhysicalUnitId) &&
                    devices.Exists(d => d != null &&
                        string.Equals(d.PhysicalUnitId, selectedDevice.PhysicalUnitId, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(d.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase));
                if (selectedDevice != null && (deviceSelectionPinnedByUser || hasPhysicalSiblingTransition))
                {
                    var match = devices.Find(d => string.Equals(d.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase))
                        ?? devices.Find(d => !string.IsNullOrEmpty(selectedDevice.PhysicalUnitId) &&
                            string.Equals(d.PhysicalUnitId, selectedDevice.PhysicalUnitId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        selectedDevice = match;
                    }
                    else if (deviceSelectionPinnedByUser && !DeviceManager.IsDeviceHidden(selectedDevice.DeviceId))
                    {
                        var knownAll = DeviceManager.GetAllKnownDevicesForPriority(devices);
                        var offlineMatch = knownAll.Find(d => string.Equals(d.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase));
                        selectedDevice = offlineMatch ?? devices.Find(d => d.IsPrimary) ?? devices.Find(d => d.IsConnected) ?? devices[0];
                    }
                    else
                    {
                        selectedDevice = devices.Find(d => d.IsPrimary) ?? devices.Find(d => d.IsConnected) ?? devices[0];
                    }
                }
                else
                {
                    // 启动阶段（用户尚未手动选择）持续重评：
                    // 首次刷新时鼠标可能尚未枚举出来，不能一次性锁死在键盘上。
                    var preferredDev = GetPreferredStartupDevice();
                    if (preferredDev != null)
                    {
                        selectedDevice = preferredDev;
                    }
                    else if (selectedDevice != null)
                    {
                        var keep = devices.Find(d => string.Equals(d.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase));
                        selectedDevice = keep ?? devices.Find(d => d.IsPrimary) ?? devices.Find(d => d.IsConnected) ?? devices[0];
                    }
                    else
                    {
                        selectedDevice = devices.Find(d => d.IsPrimary) ?? devices.Find(d => d.IsConnected) ?? devices[0];
                    }
                }

                var primary = GetPrimaryDevice();
                long recentMouseActTicks = System.Threading.Interlocked.Read(ref lastTargetMouseActivityTicks);
                bool recentlyMovedMouse = recentMouseActTicks > 0 &&
                    (DateTime.UtcNow.Ticks - recentMouseActTicks) < TimeSpan.FromSeconds(2.5).Ticks;
                if (recentlyMovedMouse && !string.IsNullOrEmpty(lastWakeMouseDeviceId))
                {
                    for (int i = 0; i < devices.Count; i++)
                    {
                        var dmDev = devices[i];
                        if (dmDev != null && dmDev.Category == DeviceCategory.Mouse && dmDev.IsSleeping && dmDev.IsDonglePresent &&
                            (string.Equals(dmDev.DeviceId, lastWakeMouseDeviceId, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(RazerDeviceHelper.NormalizeRazerDeviceId(dmDev.DeviceId), RazerDeviceHelper.NormalizeRazerDeviceId(lastWakeMouseDeviceId), StringComparison.OrdinalIgnoreCase)))
                        {
                            // 用户 2.5s 内刚通过 WM_INPUT 移动该鼠标触发即时唤醒：忽略固件尚未刷新的陈旧休眠缓存，防止托盘重新变黄
                            dmDev.IsSleeping = false;
                        }
                    }
                }
                lastInfo = primary;

                UpdateDeviceTabsUI();
                UpdateUI(selectedDevice, showTipIfManual);
                UpdatePrimaryPinButton(selectedDevice);

                UpdateTrayIcon(primary.BatteryPercent, primary.IsCharging, primary.IsConnected, primary.IsSleeping, primary.TrayAccentColor);
                UpdateStatusDisplay();
                UpdateTrayDeviceMenuItems();
                SyncMouseWakeCacheForCandidates();
                isMouseSleeping = HasAnySleepingMouse();
                EnableMouseWakeDetector(ShouldMonitorMouseWakeInput());
                if (selectedDevice != null)
                {
                    PerformStartupDesktopCalibration(selectedDevice);
                }
                var activeMouse = GetActiveMouseDevice();
                if (activeMouse != null && activeMouse != selectedDevice)
                {
                    PerformStartupDesktopCalibration(activeMouse);
                }
            }
            else
            {
                selectedDevice = null;
                lastInfo = null;
                UpdateDeviceTabsUI();
                UpdateUI(null, showTipIfManual);
                UpdateTrayDeviceMenuItems();
            }
        }

        private void UpdateStatusDisplay()
        {
            if (lastInfo == null || !lastInfo.IsConnected) return;

            bool isKeyboardWired = lastInfo.Category == DeviceCategory.Keyboard && lastInfo.Transport != null &&
                                   (lastInfo.Transport.IndexOf("有线", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    lastInfo.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                   lastInfo.Transport.IndexOf("无线", StringComparison.OrdinalIgnoreCase) < 0 &&
                                   lastInfo.Transport.IndexOf("2.4G", StringComparison.OrdinalIgnoreCase) < 0;
            bool isNuphyFullFloat = lastInfo.Brand == "NuPhy" && lastInfo.Category == DeviceCategory.Keyboard &&
                                    lastInfo.BatteryPercent >= 100 && !lastInfo.IsCharging;
            bool chargingLike = lastInfo.IsCharging || isKeyboardWired || isNuphyFullFloat;

            string brandTag = lastInfo.Brand == "Rapoo" ? "雷柏" : (lastInfo.Brand == "VGN" ? "VGN" : (lastInfo.Brand == "Razer" ? "雷蛇" : (lastInfo.Brand == "NuPhy" ? "NuPhy" : (lastInfo.Category == DeviceCategory.Headset ? "耳机" : (lastInfo.Category == DeviceCategory.Gamepad ? "手柄" : (lastInfo.Category == DeviceCategory.Keyboard ? "键盘" : "外设"))))));
            string dpiPart = (lastInfo.Category != DeviceCategory.Keyboard && lastInfo.Dpi > 0) ? (" · " + lastInfo.Dpi + " DPI") : "";
            string ratePart = (lastInfo.Category != DeviceCategory.Keyboard && lastInfo.PollingRate > 0) ? (" · " + lastInfo.PollingRate + "Hz") : "";
            if (lastInfo.Category == DeviceCategory.Mouse && lastInfo.CompetitiveMode) ratePart += " · 竞技";
            string chgPart = lastInfo.IsSleeping ? "休眠待机" : (lastInfo.IsCharging ? "充电中" : "电池供电");
            string chgStr = lastInfo.IsSleeping ? "休眠待机 (移动唤醒)" : (lastInfo.IsCharging ? "正在充电" : "电池供电");
            if (!lastInfo.IsSleeping && lastInfo.IsChargingUnknown)
            {
                chgPart = "充电状态未知";
                chgStr = chgPart;
            }

            if (lastInfo.Brand == "NuPhy" && lastInfo.Category == DeviceCategory.Keyboard && !lastInfo.IsCharging && !lastInfo.IsSleeping)
            {
                if (lastInfo.BatteryPercent >= 100)
                {
                    chgPart = "充电中 · 电量充足";
                    chgStr = "充电中 · 电量充足";
                }
                else
                {
                    chgPart = "无线状态";
                    chgStr = "无线供电";
                }
            }

            string menuStatus;
            string tipText;
            string timeStr = lastInfo.LastUpdated.ToString("HH:mm:ss");

            string devDisplayName = lastInfo.DisplayName;

            bool ganssWired = lastInfo.Brand == "GANSS" && lastInfo.Category == DeviceCategory.Keyboard &&
                              lastInfo.Transport != null && lastInfo.Transport.IndexOf("USB 有线", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isWiredNoBattDevice = lastInfo.BatteryPercent < 0 &&
                                       !lastInfo.IsCharging &&
                                       !lastInfo.IsSleeping &&
                                       !lastInfo.IsDonglePresent &&
                                       lastInfo.Transport != null &&
                                       (lastInfo.Transport.IndexOf("有线", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        lastInfo.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                       lastInfo.Transport.IndexOf("无线", StringComparison.OrdinalIgnoreCase) < 0 &&
                                       lastInfo.Transport.IndexOf("2.4G", StringComparison.OrdinalIgnoreCase) < 0;
            if (ganssWired)
            {
                menuStatus = string.Format("[{0}] {1} (USB 有线 · 供电中)", brandTag, devDisplayName);
                tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1}\n状态: USB 有线 · 供电中\n最后同步: {2}", brandTag, devDisplayName, timeStr);
            }
            else if (lastInfo.Category == DeviceCategory.Keyboard && lastInfo.BatteryPercent < 0)
            {
                menuStatus = string.Format("[{0}] {1} (免驱在线)", brandTag, devDisplayName);
                tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1}\n状态: 免驱在线\n最后同步: {2}", brandTag, devDisplayName, timeStr);
            }
            else if (isWiredNoBattDevice)
            {
                menuStatus = string.Format("[{0}] {1} (USB 供电中)", brandTag, devDisplayName);
                tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1}\n状态: USB 有线 · 供电中{2}{3}\n最后同步: {4}",
                    brandTag, devDisplayName, dpiPart, ratePart, timeStr);
            }
            else if (lastInfo.Brand == "NuPhy" && lastInfo.Category == DeviceCategory.Keyboard && lastInfo.BatteryPercent >= 100 && !lastInfo.IsSleeping)
            {
                menuStatus = string.Format("[{0}] {1} (供电中)", brandTag, devDisplayName);
                tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1}\n状态: 2.4G 供电中\n最后同步: {2}", brandTag, devDisplayName, timeStr);
            }
            else
            {
                if (lastInfo.BatteryPercent < 0)
                {
                    menuStatus = string.Format("[{0}] {1} ({2})", brandTag, devDisplayName, chgPart);
                    tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1}\n状态: {2}{3}{4}\n最后同步: {5}",
                        brandTag, devDisplayName, chgStr, dpiPart, ratePart, timeStr);
                }
                else
                {
                    menuStatus = string.Format("[{0}] {1} ({2}% · {3})", brandTag, devDisplayName, lastInfo.BatteryPercent, chgPart);
                    tipText = string.Format("FerrisPulse · 灵脉\n[{0}] {1} · {2}%\n状态: {3}{4}{5}\n最后同步: {6}",
                        brandTag, devDisplayName, lastInfo.BatteryPercent, chgStr, dpiPart, ratePart, timeStr);
                }
            }
            statusMenuItem.Text = menuStatus;

            if (tipText.Length > 63)
            {
                if (lastInfo.BatteryPercent < 0)
                {
                    string wiredShort = isWiredNoBattDevice ? "USB 供电中" : chgPart;
                    tipText = string.Format("[{0}] {1}\n{2}{3}", brandTag, devDisplayName, wiredShort, dpiPart);
                    if (tipText.Length > 63)
                    {
                        tipText = string.Format("{0}: {1}", devDisplayName, wiredShort);
                        if (tipText.Length > 63) tipText = wiredShort;
                    }
                }
                else
                {
                    tipText = string.Format("[{0}] {1}: {2}%\n{3}{4}", brandTag, devDisplayName, lastInfo.BatteryPercent, chgPart, dpiPart);
                    if (tipText.Length > 63)
                    {
                        tipText = string.Format("电量: {0}% ({1})", lastInfo.BatteryPercent, chgPart);
                    }
                }
            }
            UpdateTrayCombinedSummary(tipText);
        }

        private void HideNuphyControls()
        {
            if (btnNuphyAutoSleep != null) btnNuphyAutoSleep.Visible = false;
            if (btnNuphyWinLock != null) btnNuphyWinLock.Visible = false;
            if (btnNuphyBacklight != null) btnNuphyBacklight.Visible = false;
            if (btnNuphySidelight != null) btnNuphySidelight.Visible = false;
            if (lblNuphyBrightTitle != null) lblNuphyBrightTitle.Visible = false;
            if (sliderNuphyBrightness != null) sliderNuphyBrightness.Visible = false;
            if (lblNuphyBrightVal != null) lblNuphyBrightVal.Visible = false;
        }

        private void HideAllAutoGameControls()
        {
            if (chkAutoGameOpt != null) chkAutoGameOpt.Visible = false;
            if (chkAutoGameRate != null) chkAutoGameRate.Visible = false;
            if (chkAutoGameDpi != null) chkAutoGameDpi.Visible = false;
            if (chkAutoGameCompMode != null) chkAutoGameCompMode.Visible = false;
            if (chkAutoGameHyperMode != null) chkAutoGameHyperMode.Visible = false;
            if (chkAutoGameSpeedClick != null) chkAutoGameSpeedClick.Visible = false;
            if (chkAutoGameLod != null) chkAutoGameLod.Visible = false;
            if (lblCompModeTitle != null) lblCompModeTitle.Visible = false;
            if (btnCompModeOff != null) btnCompModeOff.Visible = false;
            if (btnCompModeOn != null) btnCompModeOn.Visible = false;
            if (btnGameCompOff != null) btnGameCompOff.Visible = false;
            if (btnGameCompOn != null) btnGameCompOn.Visible = false;
            if (lblHyperModeTitle != null) lblHyperModeTitle.Visible = false;
            if (lblHyperModeSub != null) lblHyperModeSub.Visible = false;
            if (chkHyperMode != null) chkHyperMode.Visible = false;
            if (lblSpeedClickTitle != null) lblSpeedClickTitle.Visible = false;
            if (lblSpeedClickSub != null) lblSpeedClickSub.Visible = false;
            if (chkSpeedClickSlot1 != null) chkSpeedClickSlot1.Visible = false;
            if (chkSpeedClickSlot2 != null) chkSpeedClickSlot2.Visible = false;
            if (btnGameHyperOff != null) btnGameHyperOff.Visible = false;
            if (btnGameHyperOn != null) btnGameHyperOn.Visible = false;
            if (chkGameSpeedClickSlot1 != null) chkGameSpeedClickSlot1.Visible = false;
            if (chkGameSpeedClickSlot2 != null) chkGameSpeedClickSlot2.Visible = false;
            if (lblDebounceTitle != null) lblDebounceTitle.Visible = false;
            if (lblDebounceSub != null) lblDebounceSub.Visible = false;
            if (btnDebounceOptions != null) { for (int i = 0; i < btnDebounceOptions.Length; i++) if (btnDebounceOptions[i] != null) btnDebounceOptions[i].Visible = false; }
            if (lblMotionSyncTitle != null) lblMotionSyncTitle.Visible = false;
            if (lblMotionSyncSub != null) lblMotionSyncSub.Visible = false;
            if (chkMotionSync != null) chkMotionSync.Visible = false;
            if (lblRippleControlTitle != null) lblRippleControlTitle.Visible = false;
            if (lblRippleControlSub != null) lblRippleControlSub.Visible = false;
            if (chkRippleControl != null) chkRippleControl.Visible = false;
            if (lblAngleSnapTitle != null) lblAngleSnapTitle.Visible = false;
            if (lblAngleSnapSub != null) lblAngleSnapSub.Visible = false;
            if (chkAngleSnap != null) chkAngleSnap.Visible = false;
            if (chkAutoGameDebounce != null) chkAutoGameDebounce.Visible = false;
            if (btnGameDebounceOptions != null) { for (int i = 0; i < btnGameDebounceOptions.Length; i++) if (btnGameDebounceOptions[i] != null) btnGameDebounceOptions[i].Visible = false; }
            if (chkAutoGameMotionSync != null) chkAutoGameMotionSync.Visible = false;
            if (btnGameMotionSyncOff != null) btnGameMotionSyncOff.Visible = false;
            if (btnGameMotionSyncOn != null) btnGameMotionSyncOn.Visible = false;
            if (chkAutoGameRippleControl != null) chkAutoGameRippleControl.Visible = false;
            if (btnGameRippleOff != null) btnGameRippleOff.Visible = false;
            if (btnGameRippleOn != null) btnGameRippleOn.Visible = false;
            if (chkAutoGameAngleSnap != null) chkAutoGameAngleSnap.Visible = false;
            if (btnGameAngleSnapOff != null) btnGameAngleSnapOff.Visible = false;
            if (btnGameAngleSnapOn != null) btnGameAngleSnapOn.Visible = false;
            if (lblLodTitle != null) lblLodTitle.Visible = false;
            if (btnLodOptions != null)
            {
                for (int i = 0; i < btnLodOptions.Length; i++)
                {
                    if (btnLodOptions[i] != null) btnLodOptions[i].Visible = false;
                }
            }
            if (btnGameLodOptions != null)
            {
                for (int i = 0; i < btnGameLodOptions.Length; i++)
                {
                    if (btnGameLodOptions[i] != null) btnGameLodOptions[i].Visible = false;
                }
            }
            if (btnManageGames != null) btnManageGames.Visible = false;
            if (competitiveModeMenuItem != null) competitiveModeMenuItem.Visible = false;
            if (hyperModeMenuItem != null) hyperModeMenuItem.Visible = false;
            if (autoGameCompToggleItem != null) autoGameCompToggleItem.Visible = false;
            if (autoGameHyperToggleItem != null) autoGameHyperToggleItem.Visible = false;
            if (autoGameSpeedClickToggleItem != null) autoGameSpeedClickToggleItem.Visible = false;
            if (lodMenu != null) lodMenu.Visible = false;
            if (autoGameLodToggleItem != null) autoGameLodToggleItem.Visible = false;
            if (lblLiveRateBadge != null) lblLiveRateBadge.Visible = false;
            if (lblGameRateTitle != null) lblGameRateTitle.Visible = false;
            if (lblGameDpiTitle != null) lblGameDpiTitle.Visible = false;
            if (btnGameRates != null)
            {
                for (int i = 0; i < btnGameRates.Length; i++)
                {
                    if (btnGameRates[i] != null) btnGameRates[i].Visible = false;
                }
            }
            if (btnGameDpiStages != null)
            {
                for (int i = 0; i < btnGameDpiStages.Length; i++)
                {
                    if (btnGameDpiStages[i] != null) btnGameDpiStages[i].Visible = false;
                }
            }
            if (lblNotifyModeTitle != null) lblNotifyModeTitle.Visible = false;
            if (chkNotifyOsd != null) chkNotifyOsd.Visible = false;
            if (chkNotifyToast != null) chkNotifyToast.Visible = false;
            if (chkNotifySound != null) chkNotifySound.Visible = false;
            if (autoGameRateMenu != null) autoGameRateMenu.Visible = false;
        }

        private void ApplyNuphySettingsToUI()
        {
            if (selectedDevice == null || selectedDevice.Brand != "NuPhy")
            {
                HideNuphyControls();
                return;
            }
            var s = NuphyDeviceHelper.CachedHardwareSettings;
            if (s == null) return;

            Color cyan = Color.FromArgb(0, 229, 255);
            Color textDim = Color.FromArgb(145, 155, 175);

            if (btnNuphyAutoSleep != null)
            {
                btnNuphyAutoSleep.Visible = true;
                if (s.SleepEnabled)
                {
                    btnNuphyAutoSleep.Text = "🌙 自动休眠: 开启";
                    btnNuphyAutoSleep.NormalColor = Color.FromArgb(40, 0, 229, 255);
                    btnNuphyAutoSleep.HoverColor = Color.FromArgb(55, 0, 229, 255);
                    btnNuphyAutoSleep.PressedColor = Color.FromArgb(65, 0, 229, 255);
                    btnNuphyAutoSleep.BorderColor = cyan;
                    btnNuphyAutoSleep.ForeColor = cyan;
                }
                else
                {
                    btnNuphyAutoSleep.Text = "🌙 自动休眠: 关闭";
                    btnNuphyAutoSleep.NormalColor = Color.FromArgb(28, 32, 42);
                    btnNuphyAutoSleep.HoverColor = Color.FromArgb(40, 46, 60);
                    btnNuphyAutoSleep.PressedColor = Color.FromArgb(22, 26, 34);
                    btnNuphyAutoSleep.BorderColor = Color.FromArgb(60, 68, 86);
                    btnNuphyAutoSleep.ForeColor = Color.FromArgb(175, 185, 205);
                }
            }

            if (btnNuphyWinLock != null)
            {
                btnNuphyWinLock.Visible = true;
                if (s.WinLock)
                {
                    btnNuphyWinLock.Text = "🔒 Win键锁定: 开启";
                    btnNuphyWinLock.NormalColor = Color.FromArgb(40, 0, 229, 255);
                    btnNuphyWinLock.HoverColor = Color.FromArgb(55, 0, 229, 255);
                    btnNuphyWinLock.PressedColor = Color.FromArgb(65, 0, 229, 255);
                    btnNuphyWinLock.BorderColor = cyan;
                    btnNuphyWinLock.ForeColor = cyan;
                }
                else
                {
                    btnNuphyWinLock.Text = "🔓 Win键锁定: 关闭";
                    btnNuphyWinLock.NormalColor = Color.FromArgb(28, 32, 42);
                    btnNuphyWinLock.HoverColor = Color.FromArgb(40, 46, 60);
                    btnNuphyWinLock.PressedColor = Color.FromArgb(22, 26, 34);
                    btnNuphyWinLock.BorderColor = Color.FromArgb(60, 68, 86);
                    btnNuphyWinLock.ForeColor = Color.FromArgb(175, 185, 205);
                }
            }

            if (btnNuphyBacklight != null)
            {
                btnNuphyBacklight.Visible = true;
                bool on = s.BacklightEnabled && s.BacklightBrightness > 0;
                if (on)
                {
                    btnNuphyBacklight.Text = "💡 键盘背光: 开";
                    btnNuphyBacklight.NormalColor = Color.FromArgb(40, 0, 229, 255);
                    btnNuphyBacklight.HoverColor = Color.FromArgb(55, 0, 229, 255);
                    btnNuphyBacklight.PressedColor = Color.FromArgb(65, 0, 229, 255);
                    btnNuphyBacklight.BorderColor = cyan;
                    btnNuphyBacklight.ForeColor = cyan;
                }
                else
                {
                    btnNuphyBacklight.Text = "💡 键盘背光: 关";
                    btnNuphyBacklight.NormalColor = Color.FromArgb(28, 32, 42);
                    btnNuphyBacklight.HoverColor = Color.FromArgb(40, 46, 60);
                    btnNuphyBacklight.PressedColor = Color.FromArgb(22, 26, 34);
                    btnNuphyBacklight.BorderColor = Color.FromArgb(60, 68, 86);
                    btnNuphyBacklight.ForeColor = Color.FromArgb(175, 185, 205);
                }
            }

            if (btnNuphySidelight != null)
            {
                btnNuphySidelight.Visible = true;
                bool on = s.SidelightEnabled && s.SidelightBrightness > 0;
                if (on)
                {
                    btnNuphySidelight.Text = "✨ 前置灯带: 开";
                    btnNuphySidelight.NormalColor = Color.FromArgb(40, 0, 229, 255);
                    btnNuphySidelight.HoverColor = Color.FromArgb(55, 0, 229, 255);
                    btnNuphySidelight.PressedColor = Color.FromArgb(65, 0, 229, 255);
                    btnNuphySidelight.BorderColor = cyan;
                    btnNuphySidelight.ForeColor = cyan;
                }
                else
                {
                    btnNuphySidelight.Text = "✨ 前置灯带: 关";
                    btnNuphySidelight.NormalColor = Color.FromArgb(28, 32, 42);
                    btnNuphySidelight.HoverColor = Color.FromArgb(40, 46, 60);
                    btnNuphySidelight.PressedColor = Color.FromArgb(22, 26, 34);
                    btnNuphySidelight.BorderColor = Color.FromArgb(60, 68, 86);
                    btnNuphySidelight.ForeColor = Color.FromArgb(175, 185, 205);
                }
            }

            if (lblNuphyBrightTitle != null) lblNuphyBrightTitle.Visible = true;
            int curB = s.BacklightEnabled ? s.BacklightBrightness : 0;
            if (sliderNuphyBrightness != null)
            {
                sliderNuphyBrightness.Visible = true;
                sliderNuphyBrightness.SetValueWithoutEvents(curB);
            }
            if (lblNuphyBrightVal != null)
            {
                lblNuphyBrightVal.Visible = true;
                lblNuphyBrightVal.Text = curB + "%";
            }
        }

        private void QueueNuphyBrightnessThrottled(int val)
        {
            nuphyTargetBrightness = val;
            lock (nuphyBrightnessSyncRoot)
            {
                if (!isNuphyBrightnessWorkerActive)
                {
                    isNuphyBrightnessWorkerActive = true;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            while (true)
                            {
                                int target;
                                lock (nuphyBrightnessSyncRoot)
                                {
                                    target = nuphyTargetBrightness;
                                    nuphyTargetBrightness = -1;
                                }

                                if (target >= 0)
                                {
                                    HardwareCommandBus.ExecuteCustomAction(selectedDevice ?? GetPrimaryDevice(), "backlight_brightness", target);
                                }

                                Thread.Sleep(90); // ~11Hz 黄金平滑节流：物理背光平滑渐变，同时彻底避免 2.4G 射频拥塞与 I/O 卡顿

                                lock (nuphyBrightnessSyncRoot)
                                {
                                    if (nuphyTargetBrightness < 0)
                                    {
                                        isNuphyBrightnessWorkerActive = false;
                                        break;
                                    }
                                }
                            }
                        }
                        catch
                        {
                            lock (nuphyBrightnessSyncRoot)
                            {
                                isNuphyBrightnessWorkerActive = false;
                            }
                        }
                    });
                }
            }
        }

        private bool isSyncingPhysicalState = false;

        private void SyncAllDevicesPhysicalState()
        {
            if (isSyncingPhysicalState) return;
            isSyncingPhysicalState = true;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    NuphyDeviceHelper.NuphyHardwareSettings hwSettings;
                    bool ok = NuphyDeviceHelper.GetHardwareSettings(out hwSettings);
                    if (ok && hwSettings != null)
                    {
                        try
                        {
                            this.SafeBeginInvoke((Action)(() =>
                            {
                                ApplyNuphySettingsToUI();
                            }));
                        }
                        catch { }
                    }
                }
                catch { }
                finally
                {
                    isSyncingPhysicalState = false;
                }
            });
        }

        private void UpdatePerformanceSection(MouseBatteryInfo info, Color brandAccent)
        {
            if (info == null) return;
            bool prevUpdatingUI = isUpdatingUI;
            isUpdatingUI = true;
            try
            {
                selectedDevice = info;
                HardwareDriverRegistry.EnsureCapabilitiesInitialized(info);
                ApplyDeviceSubTabVisibility();

            HideNuphyControls();

            if (tileHeadsetAudio != null) tileHeadsetAudio.Visible = false;
            if (tileRapooDpi != null) tileRapooDpi.Visible = false;
            if (btnDpiManage != null) btnDpiManage.Visible = false;
            if (btnRateManage != null) btnRateManage.Visible = false;
            if (btnGamepadVibrate != null) btnGamepadVibrate.Visible = false;
            if (btnGamepadJoyCpl != null) btnGamepadJoyCpl.Visible = false;
            if (hudThreeLocks != null) hudThreeLocks.Visible = false;
            if (btnUniversalWinLock != null) btnUniversalWinLock.Visible = false;
            if (btnKeyTestSpeed != null) btnKeyTestSpeed.Visible = false;
            if (btnKeyboardSettings != null) btnKeyboardSettings.Visible = false;
            if (btnAtkLighting != null) btnAtkLighting.Visible = false;
            if (btnAudioSetDefault != null) btnAudioSetDefault.Visible = false;
            if (btnVolumeMixer != null) btnVolumeMixer.Visible = false;
            if (btnAudioSettings != null) btnAudioSettings.Visible = false;
            if (btnMouseRateTest != null) btnMouseRateTest.Visible = false;

            bool isGamepad = (info.Category == DeviceCategory.Gamepad);
            bool isHeadset = (info.Category == DeviceCategory.Headset || info.Category == DeviceCategory.Earbuds);
            bool isKeyboard = (info.Category == DeviceCategory.Keyboard);
            bool isDongle = (info.Category == DeviceCategory.Dongle);
            bool isRapoo = (info.Brand == "Rapoo" || info.Brand == "雷柏");

            bool isFdasDevice = (info != null && info.DeviceId != null && FdasRuntimeHelper.IsFdasDevice(info.DeviceId));
            bool isFdasMouse = (info != null && FdasRuntimeHelper.IsFdasMouse(info));
            bool isLogitech = (info.Brand == "Logitech" || info.Brand == "罗技");
            bool isVgn = (info.Brand == "VGN" && !isFdasDevice);
            bool isRazer = (info.Brand == "Razer" || (info.DeviceId != null && info.DeviceId.StartsWith("Razer:1532:")));
            bool isValkyrieMouse = ((info.Brand == "Valkyrie" || info.Brand == "瓦尔基里") && info.Category == DeviceCategory.Mouse);
            bool isLogitechMouse = (isLogitech && info.Category == DeviceCategory.Mouse);
            bool isRapooMouse = (isRapoo && info.Category == DeviceCategory.Mouse);
            bool isZaopinMouse = ((info.Brand == "Zaopin" || info.Brand == "皂品") && info.Category == DeviceCategory.Mouse);
            HardwareDriverRegistry.EnsureCapabilitiesInitialized(info);
            // 鼠标是否进入可交互控制台分支（DPI 档位 / 回报率可读写）。
            // 遵守「UI 层零品牌硬编码」铁律：一律读取能力契约，由各品牌驱动在
            // PopulateCapabilities 中声明，严禁在 UI 层写 Brand == "xxx" 做门禁。
            // 蓝牙 BLE 形态（HID over GATT）没有 0x4D 厂商通道，驱动层已将 DPI/回报率
            // 能力如实置 false，因此该形态会自然落入下方 Generic Mouse 分支
            // （仅保留电量、供电与回报率测速），不需要 UI 层再按品牌名二次判断。
            bool supportsMouseTuning = info.Capabilities != null
                && (info.Capabilities.SupportsDpi || info.Capabilities.SupportsDpiStages || info.Capabilities.SupportsPollingRate);

            int secW = cardPerformance.ClientSize.Width - (int)(32 * dpiScale);
            cardPerformance.DividerYPositions = null;

            HideAllAutoGameControls();

            if (isGamepad)
            {
                AdjustPerformanceCardHeight((int)(168 * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = "游戏手柄硬件与触觉控制台";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(68 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(38 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = "游戏手柄状态";
                    tileRapooDpi.Badge = (info.Transport != null && info.Transport.Contains("蓝牙")) ? "BLE" : "2.4G/USB";
                    if (info.BatteryPercent >= 0)
                    {
                        tileRapooDpi.ValueText = info.BatteryPercent.ToString();
                        tileRapooDpi.UnitText = "%";
                        tileRapooDpi.Footnote = string.Format("连接: {0} | 状态: 在线就绪 | {1}", info.Transport ?? "蓝牙", info.IsCharging ? "充电中" : "电池供电");
                    }
                    else
                    {
                        tileRapooDpi.ValueText = info.IsCharging ? "充电中" : (info.IsConnected ? "在线" : "离线");
                        tileRapooDpi.UnitText = "";
                        tileRapooDpi.Footnote = string.Format("连接: {0} | 状态: {1}{2}", info.Transport ?? "USB", info.IsConnected ? "在线就绪" : "离线", info.IsCharging ? " | 充电中" : "");
                    }
                    tileRapooDpi.Invalidate();
                }

                int btnW = (secW - (int)(8 * dpiScale)) / 2;
                int btnH = (int)(32 * dpiScale);
                int btnY = (int)(116 * dpiScale);

                if (btnGamepadVibrate != null)
                {
                    btnGamepadVibrate.Visible = true;
                    btnGamepadVibrate.SetBounds((int)(16 * dpiScale), btnY, btnW, btnH);
                }
                if (btnGamepadJoyCpl != null)
                {
                    btnGamepadJoyCpl.Visible = true;
                    btnGamepadJoyCpl.SetBounds((int)(16 * dpiScale) + btnW + (int)(8 * dpiScale), btnY, btnW, btnH);
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isHeadset)
            {
                AdjustPerformanceCardHeight((int)(196 * dpiScale));
                if (lblPerfTitle != null)
                {
                    lblPerfTitle.Text = (info.Category == DeviceCategory.Earbuds) ? "入耳式无线耳机 · 音频控制台" : "无线耳机 · 音频控制台";
                }

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                // Show Headset Audio Tile
                if (tileHeadsetAudio != null)
                {
                    tileHeadsetAudio.Visible = true;
                    tileHeadsetAudio.Size = new Size(secW, (int)(64 * dpiScale));
                    tileHeadsetAudio.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                    tileHeadsetAudio.AccentColor = brandAccent;
                    tileHeadsetAudio.Title = (info.Category == DeviceCategory.Earbuds) ? "TWS 入耳式无线耳机" : "无线音频设备";
                    tileHeadsetAudio.StatusText = info.IsConnected ? (info.BatteryPercent >= 0 ? string.Format("已连接 · 剩余电量 {0}%", info.BatteryPercent) : "已连接就绪") : "已离线 / 未连接";
                    tileHeadsetAudio.Footnote = string.Format("连接方式: {0}", info.Transport ?? "蓝牙");
                    UpdatePulseExploreTile(info);
                    tileHeadsetAudio.Invalidate();
                }

                int btnW = (secW - (int)(8 * dpiScale)) / 2;
                int btnH = (int)(32 * dpiScale);
                int row1Y = (int)(110 * dpiScale);
                int row2Y = (int)(150 * dpiScale);

                if (btnAudioSetDefault != null)
                {
                    btnAudioSetDefault.Visible = true;
                    btnAudioSetDefault.SetBounds((int)(16 * dpiScale), row1Y, btnW, btnH);
                }
                if (btnVolumeMixer != null)
                {
                    btnVolumeMixer.Visible = true;
                    btnVolumeMixer.SetBounds((int)(16 * dpiScale) + btnW + (int)(8 * dpiScale), row1Y, btnW, btnH);
                }
                if (btnAudioSettings != null)
                {
                    btnAudioSettings.Visible = true;
                    btnAudioSettings.SetBounds((int)(16 * dpiScale), row2Y, secW, btnH);
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isKeyboard)
            {
                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                bool isNuphyHardware = (info.Brand == "NuPhy");
                if (isNuphyHardware)
                {
                    AdjustPerformanceCardHeight((int)(196 * dpiScale));
                    if (lblPerfTitle != null) lblPerfTitle.Text = "NuPhy 专属硬件控制台";

                    if (btnNuphyAutoSleep != null) btnNuphyAutoSleep.Visible = true;
                    if (btnNuphyWinLock != null) btnNuphyWinLock.Visible = true;
                    if (btnNuphyBacklight != null) btnNuphyBacklight.Visible = true;
                    if (btnNuphySidelight != null) btnNuphySidelight.Visible = true;
                    if (lblNuphyBrightTitle != null) lblNuphyBrightTitle.Visible = true;
                    if (sliderNuphyBrightness != null) sliderNuphyBrightness.Visible = true;
                    if (lblNuphyBrightVal != null) lblNuphyBrightVal.Visible = true;

                    // Row 4: 键盘全键无冲测速 + Windows 键盘设置
                    int btnW = (secW - (int)(8 * dpiScale)) / 2;
                    int btnH = (int)(32 * dpiScale);
                    int r4Y = (int)(150 * dpiScale);

                    if (btnKeyTestSpeed != null)
                    {
                        btnKeyTestSpeed.Visible = true;
                        btnKeyTestSpeed.SetBounds((int)(16 * dpiScale), r4Y, btnW, btnH);
                    }
                    if (btnKeyboardSettings != null)
                    {
                        btnKeyboardSettings.Visible = true;
                        btnKeyboardSettings.SetBounds((int)(16 * dpiScale) + btnW + (int)(8 * dpiScale), r4Y, btnW, btnH);
                    }

                    ApplyNuphySettingsToUI();

                    ThreadPool.QueueUserWorkItem(_ => {
                        NuphyDeviceHelper.NuphyHardwareSettings hwSettings;
                        if (NuphyDeviceHelper.GetHardwareSettings(out hwSettings))
                        {
                            try
                            {
                                this.SafeBeginInvoke((Action)(() => {
                                    ApplyNuphySettingsToUI();
                                }));
                            }
                            catch { }
                        }
                    });
                }
                else
                {
                    AdjustPerformanceCardHeight((int)(228 * dpiScale));
                    if (lblPerfTitle != null) lblPerfTitle.Text = "机械键盘硬件状态与控制台";

                    if (tileRapooDpi != null)
                    {
                        tileRapooDpi.Visible = true;
                        tileRapooDpi.Size = new Size(secW, (int)(62 * dpiScale));
                        tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                        tileRapooDpi.AccentColor = brandAccent;
                        tileRapooDpi.Badge = (info.Transport != null && info.Transport.Contains("蓝牙")) ? "BLE" : ((info.Transport != null && info.Transport.Contains("有线")) ? "USB" : "2.4G");

                        if (info.BatteryPercent >= 0)
                        {
                            tileRapooDpi.Title = "无线机械键盘";
                            tileRapooDpi.ValueText = info.BatteryPercent.ToString();
                            tileRapooDpi.UnitText = "%";
                            bool isKbWired = info.Transport != null && (info.Transport.IndexOf("有线", StringComparison.OrdinalIgnoreCase) >= 0 || info.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0);
                            string chgStatus = info.IsSleeping ? "休眠缓存" : (isKbWired ? "USB 持续供电" : (info.IsCharging ? "正在充电" : "电池供电"));
                            tileRapooDpi.Footnote = string.Format("通道: {0} | 供电: {1}", info.Transport ?? "无线", chgStatus);
                        }
                        else
                        {
                            tileRapooDpi.Title = "机械键盘 · 免驱即插即用";
                            tileRapooDpi.ValueText = info.IsConnected ? "在线" : "离线";
                            tileRapooDpi.UnitText = "";
                            tileRapooDpi.Footnote = string.Format("通道: {0} | 供电: USB 持续供电", info.Transport ?? "USB 直连");
                        }
                        tileRapooDpi.Invalidate();
                    }

                    // Three Locks HUD
                    if (hudThreeLocks != null)
                    {
                        hudThreeLocks.Visible = true;
                        hudThreeLocks.SetBounds((int)(16 * dpiScale), (int)(104 * dpiScale), secW, (int)(28 * dpiScale));
                        hudThreeLocks.CheckStatus();
                    }

                    int btnW = (secW - (int)(8 * dpiScale)) / 2;
                    int btnH = (int)(32 * dpiScale);
                    int row1Y = (int)(140 * dpiScale);
                    int row2Y = (int)(180 * dpiScale);

                    if (btnUniversalWinLock != null)
                    {
                        btnUniversalWinLock.Visible = true;
                        btnUniversalWinLock.SetBounds((int)(16 * dpiScale), row1Y, btnW, btnH);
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
                    }
                    if (btnKeyTestSpeed != null)
                    {
                        btnKeyTestSpeed.Visible = true;
                        btnKeyTestSpeed.SetBounds((int)(16 * dpiScale) + btnW + (int)(8 * dpiScale), row1Y, btnW, btnH);
                    }
                    if (btnKeyboardSettings != null)
                    {
                        btnKeyboardSettings.Visible = true;
                        btnKeyboardSettings.SetBounds((int)(16 * dpiScale), row2Y, secW, btnH);
                    }
                    ConfigureAtkLightingControl(info, secW, btnW, row2Y, btnH);
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isDongle)
            {
                AdjustPerformanceCardHeight((int)(120 * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = "2.4G 接收器 / 拓展坞";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(74 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(38 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = "无线接收器工作状态";
                    tileRapooDpi.Badge = "2.4G";
                    tileRapooDpi.ValueText = info.IsConnected ? "在线" : "未就绪";
                    tileRapooDpi.UnitText = "";
                    tileRapooDpi.Footnote = string.Format("标识: {0} | 供电: USB 持续供电", info.HardwareFingerprint ?? info.DeviceId);
                    tileRapooDpi.Invalidate();
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isRapoo && !isRapooMouse)
            {
                AdjustPerformanceCardHeight((int)(160 * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = "雷柏鼠标状态与性能测速";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                // Show Rapoo Status Tile (Full width, DPI only)
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = "当前实时 DPI 档位";
                    tileRapooDpi.ValueText = (info.Dpi > 0 ? info.Dpi.ToString() : "--");
                    tileRapooDpi.UnitText = info.Dpi > 0 ? "DPI" : "";
                    tileRapooDpi.Badge = (info.Transport != null && info.Transport.Contains("2.4G")) ? "2.4G" : "无线";
                    tileRapooDpi.Footnote = "按机身 DPI 键切档同步";
                    tileRapooDpi.Invalidate();
                }

                if (btnMouseRateTest != null)
                {
                    btnMouseRateTest.Visible = true;
                    btnMouseRateTest.SetBounds((int)(16 * dpiScale), (int)(110 * dpiScale), secW, (int)(34 * dpiScale));
                }

                if (dpiMenu != null)
                {
                    dpiMenu.Visible = true;
                    dpiMenu.Text = "当前 DPI 状态 (&D)";
                    dpiMenu.DropDownItems.Clear();
                    // 绝不伪造 1600：读不到就明确标注未知。
                    var curItem = new ToolStripMenuItem(info.Dpi > 0
                        ? string.Format("当前: {0} DPI", info.Dpi)
                        : "当前 DPI: 未知");
                    curItem.Enabled = false;
                    dpiMenu.DropDownItems.Add(curItem);
                }

                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isVgn && !isFdasMouse)
            {
                AdjustPerformanceCardHeight((int)(160 * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = "VGN 鼠标状态与性能测速";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                // Show VGN Status Tile
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = "无线传输与工作状态";
                    tileRapooDpi.Badge = "2.4G";
                    tileRapooDpi.ValueText = info.IsConnected ? "在线" : "离线";
                    tileRapooDpi.UnitText = "";
                    tileRapooDpi.Footnote = string.Format("通道: {0} | 供电: {1}", info.Transport ?? "2.4G 无线", info.BatteryPercent >= 0 ? (info.BatteryPercent + "%") : "电池供电");
                    tileRapooDpi.Invalidate();
                }

                if (btnMouseRateTest != null)
                {
                    btnMouseRateTest.Visible = true;
                    btnMouseRateTest.SetBounds((int)(16 * dpiScale), (int)(110 * dpiScale), secW, (int)(34 * dpiScale));
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }

            else if (isLogitech && !isLogitechMouse)
            {
                AdjustPerformanceCardHeight((int)(160 * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = "罗技外设状态与性能测速";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                // Show Logitech Status Tile
                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = "Lightspeed 无线与工作状态";
                    tileRapooDpi.Badge = (info.Transport != null && info.Transport.Contains("蓝牙")) ? "BLE" : "Lightspeed";
                    tileRapooDpi.ValueText = info.IsConnected ? (info.BatteryPercent >= 0 ? info.BatteryPercent.ToString() : "在线") : (info.IsDonglePresent ? "待机" : "离线");
                    tileRapooDpi.UnitText = (info.IsConnected && info.BatteryPercent >= 0) ? "%" : "";
                    string logiPower = info.IsCharging ? "正在充电 ⚡" : (info.BatteryPercent >= 0 ? string.Format("电池供电 ({0}%)", info.BatteryPercent) : "电池供电");
                    tileRapooDpi.Footnote = string.Format("通道: {0} | 状态: {1} | 供电: {2}", info.Transport ?? "Lightspeed 无线", info.IsConnected ? "在线就绪" : (info.IsDonglePresent ? "闲置待机" : "已断开"), logiPower);
                    tileRapooDpi.Invalidate();
                }

                if (btnMouseRateTest != null)
                {
                    btnMouseRateTest.Visible = true;
                    btnMouseRateTest.SetBounds((int)(16 * dpiScale), (int)(110 * dpiScale), secW, (int)(34 * dpiScale));
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            else if (isRazer || isValkyrieMouse || isLogitechMouse || isRapooMouse || isZaopinMouse || isFdasMouse || supportsMouseTuning)
            {
                if (lblPerfTitle != null)
                {
                    if (Localization.IsEnglish)
                    {
                        lblPerfTitle.Text = Localization.Get("perf.card_title");
                    }
                    else
                    {
                        // 保持上游原版风格：原版此链为已有品牌保留品牌标题，
                        // 且本来就没有迈从分支——迈从鼠标走 else 的通用标题。
                        if (isValkyrieMouse) lblPerfTitle.Text = "瓦尔基里鼠标性能与档位调节";
                        else if (isLogitechMouse) lblPerfTitle.Text = "罗技鼠标性能与档位调节";
                        else if (isRapooMouse) lblPerfTitle.Text = "雷柏鼠标性能与档位调节";
                        else if (isFdasMouse) lblPerfTitle.Text = (info.Brand ?? "外设") + " 鼠标性能与档位调节";
                        else lblPerfTitle.Text = "鼠标性能与档位调节";
                    }
                }
                if (rateMenu != null) rateMenu.Visible = true;

                if (lblDpiTitle != null) lblDpiTitle.Visible = true;
                if (lblRateTitle != null) lblRateTitle.Visible = true;

                bool supportsAutoGameRate = IsSelectedDeviceSupportingAutoGameRate();
                bool supportsCompMode = IsSelectedDeviceSupportingCompetitiveMode();
                bool supportsHyperMode = IsSelectedDeviceSupportingHyperMode();
                bool supportsSpeedClick = IsSelectedDeviceSupportingSpeedClick();
                bool supportsLod = IsSelectedDeviceSupportingLod();
                bool supportsDebounce = IsSelectedDeviceSupportingDebounceTime();
                bool supportsMotionSync = IsSelectedDeviceSupportingMotionSync();
                bool supportsRippleControl = IsSelectedDeviceSupportingRippleControl();
                bool supportsAngleSnap = IsSelectedDeviceSupportingAngleSnap();

                // 设备固件拒绝写回报率时：回报率联动在运行期强制关闭（不落盘，
                // 换回可写设备后仍按用户原本保存的偏好恢复），并保持不可编辑。
                bool rateWriteBlocked = (info.SupportsPollingRateWrite == false);
                if (rateWriteBlocked && autoGameRateEnabled)
                {
                    autoGameRateEnabled = false;
                }

                bool isOptExpanded = IsAutoGameOptExpandedForSelectedDevice();
                int targetPerfH = (int)(GetHardwarePerfCardBaseHeightForCurrentDevice() * dpiScale);
                AdjustPerformanceCardHeight(targetPerfH);

                bool manualGrace = IsManualTuningWriteGraceActive();
                if (!isGamingActive && manualGrace)
                {
                    // 手动写入后的 2.5s 宽限期内，阻止并发旧轮询快照反覆覆盖刚刚写入的硬件状态
                    if (supportsCompMode) info.CompetitiveMode = desktopCompetitiveMode;
                    if (supportsHyperMode) info.HyperMode = desktopHyperMode;
                    if (supportsSpeedClick) { info.SpeedClickSlot1 = desktopSpeedClickSlot1; info.SpeedClickSlot2 = desktopSpeedClickSlot2; }
                    if (supportsLod && desktopLodTenthsMm > 0) info.LodTenthsMm = desktopLodTenthsMm;
                    if (supportsDebounce && desktopDebounceTimeMs >= 0) info.DebounceTimeMs = desktopDebounceTimeMs;
                    if (supportsMotionSync) info.MotionSync = desktopMotionSync;
                    if (supportsRippleControl) info.RippleControl = desktopRippleControl;
                    if (supportsAngleSnap) info.AngleSnap = desktopAngleSnap;
                }

                bool showExpanded = supportsAutoGameRate && isOptExpanded;
                if (chkAutoGameOpt != null)
                {
                    chkAutoGameOpt.Visible = supportsAutoGameRate;
                    bool prevOptUpdating = isUpdatingUI;
                    isUpdatingUI = true;
                    try
                    {
                        chkAutoGameOpt.Checked = isOptExpanded;
                    }
                    finally
                    {
                        isUpdatingUI = prevOptUpdating;
                    }
                }
                if (autoGameRateToggleItem != null)
                {
                    autoGameRateToggleItem.Enabled = !rateWriteBlocked;
                    autoGameRateToggleItem.ToolTipText = rateWriteBlocked ? Localization.T("该设备不支持修改回报率", "Polling rate write not supported") : "";
                }
                if (chkAutoGameDpi != null)
                {
                    chkAutoGameDpi.Checked = autoGameDpiEnabled;
                }
                if (chkAutoGameCompMode != null)
                {
                    bool prevC = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameCompMode.Checked = autoGameCompModeEnabled; }
                    finally { isUpdatingUI = prevC; }
                }
                if (autoGameCompToggleItem != null)
                {
                    autoGameCompToggleItem.Visible = supportsCompMode;
                    autoGameCompToggleItem.Checked = autoGameCompModeEnabled;
                }
                if (competitiveModeMenuItem != null)
                {
                    competitiveModeMenuItem.Visible = supportsCompMode;
                    competitiveModeMenuItem.Checked = info.CompetitiveMode;
                }
                if (supportsCompMode && !isGamingActive && !manualGrace)
                {
                    desktopCompetitiveMode = info.CompetitiveMode;
                }
                if (chkAutoGameHyperMode != null)
                {
                    bool prevH = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameHyperMode.Checked = autoGameHyperModeEnabled; }
                    finally { isUpdatingUI = prevH; }
                }
                if (autoGameHyperToggleItem != null)
                {
                    autoGameHyperToggleItem.Visible = supportsHyperMode;
                    autoGameHyperToggleItem.Checked = autoGameHyperModeEnabled;
                }
                if (hyperModeMenuItem != null)
                {
                    hyperModeMenuItem.Visible = supportsHyperMode;
                    hyperModeMenuItem.Checked = info.HyperMode;
                }
                if (supportsHyperMode && !isGamingActive && !manualGrace)
                {
                    desktopHyperMode = info.HyperMode;
                }
                if (chkAutoGameSpeedClick != null)
                {
                    bool prevS = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameSpeedClick.Checked = autoGameSpeedClickEnabled; }
                    finally { isUpdatingUI = prevS; }
                }
                if (autoGameSpeedClickToggleItem != null)
                {
                    autoGameSpeedClickToggleItem.Visible = supportsSpeedClick;
                    autoGameSpeedClickToggleItem.Checked = autoGameSpeedClickEnabled;
                }
                if (supportsSpeedClick && !isGamingActive && !manualGrace)
                {
                    desktopSpeedClickSlot1 = info.SpeedClickSlot1;
                    desktopSpeedClickSlot2 = info.SpeedClickSlot2;
                }
                if (chkAutoGameLod != null)
                {
                    bool prevL = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameLod.Checked = autoGameLodEnabled; }
                    finally { isUpdatingUI = prevL; }
                }
                if (autoGameLodToggleItem != null)
                {
                    autoGameLodToggleItem.Visible = supportsLod;
                    autoGameLodToggleItem.Checked = autoGameLodEnabled;
                }
                if (lodMenu != null)
                {
                    lodMenu.Visible = supportsLod;
                }
                if (supportsLod && !isGamingActive && !manualGrace && info.LodTenthsMm > 0)
                {
                    desktopLodTenthsMm = info.LodTenthsMm;
                }
                if (chkAutoGameDebounce != null)
                {
                    bool prevDb = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameDebounce.Checked = autoGameDebounceEnabled; }
                    finally { isUpdatingUI = prevDb; }
                }
                if (supportsDebounce && !isGamingActive && !manualGrace && info.DebounceTimeMs >= 0)
                {
                    desktopDebounceTimeMs = info.DebounceTimeMs;
                }
                if (chkAutoGameMotionSync != null)
                {
                    bool prevMs = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameMotionSync.Checked = autoGameMotionSyncEnabled; }
                    finally { isUpdatingUI = prevMs; }
                }
                if (supportsMotionSync && !isGamingActive && !manualGrace)
                {
                    desktopMotionSync = info.MotionSync;
                }
                if (chkAutoGameRippleControl != null)
                {
                    bool prevRp = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameRippleControl.Checked = autoGameRippleControlEnabled; }
                    finally { isUpdatingUI = prevRp; }
                }
                if (supportsRippleControl && !isGamingActive && !manualGrace)
                {
                    desktopRippleControl = info.RippleControl;
                }
                if (chkAutoGameAngleSnap != null)
                {
                    bool prevAs = isUpdatingUI;
                    isUpdatingUI = true;
                    try { chkAutoGameAngleSnap.Checked = autoGameAngleSnapEnabled; }
                    finally { isUpdatingUI = prevAs; }
                }
                if (supportsAngleSnap && !isGamingActive && !manualGrace)
                {
                    desktopAngleSnap = info.AngleSnap;
                }
                if (chkAutoGameRate != null)
                {
                    bool prevUpdating = isUpdatingUI;
                    isUpdatingUI = true;
                    try
                    {
                        chkAutoGameRate.Checked = autoGameRateEnabled;
                    }
                    finally
                    {
                        isUpdatingUI = prevUpdating;
                    }
                }
                if (chkNotifyOsd != null) chkNotifyOsd.Checked = gameRateNotifyOsd;
                if (chkNotifyToast != null) chkNotifyToast.Checked = gameRateNotifyToast;
                if (chkNotifySound != null) chkNotifySound.Checked = gameRateNotifySound;
                if (autoGameRateMenu != null) autoGameRateMenu.Visible = supportsAutoGameRate;
                if (info.DpiStages != null && info.DpiStages.Length > 0)
                {
                    bool differs = false;
                    if (dpiStageList.Count != info.DpiStages.Length) differs = true;
                    else
                    {
                        for (int k = 0; k < info.DpiStages.Length; k++)
                        {
                            if (dpiStageList[k] != info.DpiStages[k]) { differs = true; break; }
                        }
                    }
                    if (differs)
                    {
                        dpiStageList = new List<int>(info.DpiStages);
                        dpiStageValues = info.DpiStages;
                    }
                }
                else if (info.Dpi > 0)
                {
                    // 设备未上报档位表时，只能呈现它自报的当前值；
                    // 绝不能套用 400/800/1600/3000/6400 这类默认档位。
                    if (dpiStageList.Count != 1 || dpiStageList[0] != info.Dpi)
                    {
                        dpiStageList = new List<int>(new int[] { info.Dpi });
                        dpiStageValues = new int[] { info.Dpi };
                    }
                }
                else
                {
                    // 设备既没有上报档位表、也没有上报当前 DPI：保持空档位，
                    // 绝不能回落到 400/800/1600/3000/6400 这类默认档位。
                    if (dpiStageList.Count != 0)
                    {
                        dpiStageList = new List<int>();
                        dpiStageValues = new int[0];
                    }
                }
                RelayoutDpiButtons();

                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null)
                        {
                            btnDpiStages[i].AccentColor = brandAccent;
                            if (i < dpiStageList.Count)
                            {
                                bool isCur = (info.DpiStage > 0 && info.DpiStageCount > 0)
                                    ? (i == (info.DpiStage - 1))
                                    : (dpiStageList[i] == info.Dpi);
                                btnDpiStages[i].Selected = isCur;
                            }
                        }
                    }
                }
                if (btnDpiManage != null)
                {
                    btnDpiManage.Visible = info.SupportsDpiWrite != false;
                    btnDpiManage.NormalColor = UiTheme.Surface2;
                    btnDpiManage.HoverColor = UiTheme.Surface3;
                    btnDpiManage.PressedColor = UiTheme.Border;
                    btnDpiManage.BorderColor = UiTheme.Border;
                    btnDpiManage.ForeColor = UiTheme.Muted;
                }

                if (btnRateManage != null)
                {
                    btnRateManage.Visible = true;
                    btnRateManage.NormalColor = UiTheme.Surface2;
                    btnRateManage.HoverColor = UiTheme.Surface3;
                    btnRateManage.PressedColor = UiTheme.Border;
                    btnRateManage.BorderColor = UiTheme.Border;
                    btnRateManage.ForeColor = UiTheme.Muted;
                }

                // 设备未上报可用回报率时，只能呈现它自报的当前回报率，
                // 绝不能凭空套用一整套默认回报率。
                int[] baseSupported;
                if (info.SupportedPollingRates != null && info.SupportedPollingRates.Length > 0)
                {
                    baseSupported = info.SupportedPollingRates;
                }
                else if (info.PollingRate > 0)
                {
                    baseSupported = new int[] { info.PollingRate };
                }
                else
                {
                    baseSupported = new int[0];
                }

                int[] defaultActive = GetDefaultActivePollingRates(baseSupported);
                pollingRateValues = LoadCustomPollingRates(info.DeviceId, defaultActive);

                // 注册表里的自定义回报率可能含设备做不到的值，必须按设备实际上报集合过滤。
                if (baseSupported.Length > 0)
                {
                    List<int> filteredRates = new List<int>();
                    for (int fi = 0; fi < pollingRateValues.Length; fi++)
                    {
                        if (Array.IndexOf(baseSupported, pollingRateValues[fi]) >= 0
                            && !filteredRates.Contains(pollingRateValues[fi]))
                        {
                            filteredRates.Add(pollingRateValues[fi]);
                        }
                    }
                    if (filteredRates.Count == 0)
                    {
                        for (int fi = 0; fi < defaultActive.Length; fi++)
                        {
                            if (!filteredRates.Contains(defaultActive[fi])) filteredRates.Add(defaultActive[fi]);
                        }
                    }
                    pollingRateValues = filteredRates.ToArray();
                }
                else
                {
                    pollingRateValues = new int[0];
                }

                if (info.PollingRate > 0 && Array.IndexOf(pollingRateValues, info.PollingRate) == -1)
                {
                    List<int> list = new List<int>(pollingRateValues);
                    list.Add(info.PollingRate);
                    list.Sort();
                    while (list.Count > 5)
                    {
                        int removeIdx = -1;
                        for (int k = 0; k < list.Count; k++)
                        {
                            if (list[k] != info.PollingRate) { removeIdx = k; break; }
                        }
                        if (removeIdx >= 0) list.RemoveAt(removeIdx);
                        else list.RemoveAt(0);
                    }
                    pollingRateValues = list.ToArray();
                }

                if (pollingRateValues != null && pollingRateValues.Length > 5)
                {
                    List<int> clampList = new List<int>(pollingRateValues);
                    clampList.Sort();
                    while (clampList.Count > 5) clampList.RemoveAt(0);
                    pollingRateValues = clampList.ToArray();
                }

                RelayoutRateButtons();

                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null)
                        {
                            btnRates[i].AccentColor = brandAccent;
                            if (i < pollingRateValues.Length)
                            {
                                if (isValkyrieMouse || isLogitechMouse || isRapooMouse || isRazer || isZaopinMouse || isFdasMouse || supportsMouseTuning)
                                {
                                    btnRates[i].Selected = (pollingRateValues[i] == info.PollingRate);
                                }
                            }
                        }
                    }
                }

                RelayoutPerformanceControls();
                SetGameRateControlsVisibility(isOptExpanded);

                if (!info.IsConnected)
                {
                    bool hasAnyDpi = (dpiStageList != null && dpiStageList.Count > 0);
                    bool hasAnyRate = (pollingRateValues != null && pollingRateValues.Length > 0);
                    if (!hasAnyDpi && !hasAnyRate)
                    {
                        HideAllAutoGameControls();
                        if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                        if (btnDpiManage != null) btnDpiManage.Visible = false;
                        if (lblRateTitle != null) lblRateTitle.Visible = false;
                        if (btnRateManage != null) btnRateManage.Visible = false;
                        if (chkAutoGameOpt != null) chkAutoGameOpt.Visible = false;
                        if (btnManageGames != null) btnManageGames.Visible = false;
                        if (lblLiveRateBadge != null) lblLiveRateBadge.Visible = false;

                        AdjustPerformanceCardHeight((int)(120 * dpiScale));
                        if (tileRapooDpi != null)
                        {
                            tileRapooDpi.Visible = true;
                            tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                            tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                            tileRapooDpi.AccentColor = brandAccent;
                            tileRapooDpi.Title = "无线鼠标 · 离线状态";
                            tileRapooDpi.Badge = "OFFLINE";
                            tileRapooDpi.ValueText = "离线";
                            tileRapooDpi.UnitText = "";
                            tileRapooDpi.Footnote = "接入后自动读取板载档位";
                            tileRapooDpi.Invalidate();
                        }
                        if (dpiMenu != null) dpiMenu.Visible = false;
                        if (rateMenu != null) rateMenu.Visible = false;
                        return;
                    }
                    else if (!hasAnyDpi)
                    {
                        if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                        if (btnDpiManage != null) btnDpiManage.Visible = false;
                        if (chkAutoGameDpi != null) chkAutoGameDpi.Visible = false;
                    }
                }

                if (isRapooMouse && info.PollingRate > 0 && (!isGamingActive || !autoGameRateEnabled))
                {
                    desktopPollingRate = info.PollingRate;
                }
                else if (supportsAutoGameRate && !autoGameRateEnabled && info.PollingRate > 0 && desktopPollingRate == 0)
                {
                    desktopPollingRate = info.PollingRate;
                }

                if (supportsAutoGameRate)
                {
                    UpdatePollingRateDisplayStates();
                }

                if (dpiMenu != null && dpiStageValues != null)
                {
                    dpiMenu.Visible = info.SupportsDpiWrite != false || info.DpiStageCount > 0;
                    dpiMenu.Text = "调节 DPI 档位 (&D)";
                    dpiMenu.DropDownItems.Clear();
                    for (int i = 0; i < dpiStageValues.Length; i++)
                    {
                        int valX = dpiStageValues[i];
                        int valY = (info.DpiStagesY != null && info.DpiStagesY.Length > i) ? info.DpiStagesY[i] : valX;
                        string itemText = (info.IsXyIndependent && valX != valY)
                            ? string.Format("档位 {0}: {1} × {2} DPI", i + 1, valX, valY)
                            : string.Format("{0} DPI", valX);
                        var sub = new ToolStripMenuItem(itemText, null, (s, e) => SetDpiFromUI(valX));
                        sub.Tag = valX;
                        sub.Checked = (valX == info.Dpi);
                        dpiMenu.DropDownItems.Add(sub);
                    }
                }

                if (rateMenu != null && pollingRateValues != null)
                {
                    rateMenu.Text = "调节回报率 (&P)";
                    rateMenu.DropDownItems.Clear();
                    int targetActive = (isValkyrieMouse || isFdasMouse || supportsMouseTuning) ? info.PollingRate : (autoGameRateEnabled ? (isGamingActive ? gamePollingRate : desktopPollingRate) : desktopPollingRate);
                    for (int i = 0; i < pollingRateValues.Length; i++)
                    {
                        int val = pollingRateValues[i];
                        var sub = new ToolStripMenuItem(val + " Hz", null, (s, e) => SetPollingRateFromUI(val));
                        sub.Tag = val;
                        sub.Enabled = !rateWriteBlocked;
                        sub.Checked = (val == targetActive);
                        rateMenu.DropDownItems.Add(sub);
                    }
                }
            }
            else // Generic Mouse or Generic Peripheral
            {
                bool isGenMouse = (info.Category == DeviceCategory.Mouse);
                AdjustPerformanceCardHeight((int)((isGenMouse ? 160 : 120) * dpiScale));
                if (lblPerfTitle != null) lblPerfTitle.Text = isGenMouse ? "鼠标工作状态与测速" : "外设连接与状态";

                // Hide Razer interactive controls
                if (lblDpiTitle != null) lblDpiTitle.Visible = false;
                if (btnDpiManage != null) btnDpiManage.Visible = false;
                if (btnDpiStages != null)
                {
                    for (int i = 0; i < btnDpiStages.Length; i++)
                    {
                        if (btnDpiStages[i] != null) btnDpiStages[i].Visible = false;
                    }
                }
                if (lblRateTitle != null) lblRateTitle.Visible = false;
                if (btnRates != null)
                {
                    for (int i = 0; i < btnRates.Length; i++)
                    {
                        if (btnRates[i] != null) btnRates[i].Visible = false;
                    }
                }

                if (tileRapooDpi != null)
                {
                    tileRapooDpi.Visible = true;
                    tileRapooDpi.Size = new Size(secW, (int)(64 * dpiScale));
                    tileRapooDpi.Location = new Point((int)(16 * dpiScale), (int)(36 * dpiScale));
                    tileRapooDpi.AccentColor = brandAccent;
                    tileRapooDpi.Title = isGenMouse ? "鼠标工作状态" : "外设工作状态";
                    tileRapooDpi.Badge = (info.Transport != null && info.Transport.Contains("蓝牙")) ? "BLE" : "2.4G/USB";
                    if (info.BatteryPercent >= 0)
                    {
                        tileRapooDpi.ValueText = info.BatteryPercent.ToString();
                        tileRapooDpi.UnitText = "%";
                        // 供电文案必须跟随实时充电状态，否则会出现「顶部卡片显示充电中、
                        // 状态栏却显示电池供电」的自相矛盾（Acer OMR331 插线时曾如此）。
                        string powerText = info.IsCharging ? "正在充电" : "电池供电";
                        tileRapooDpi.Footnote = string.Format("通道: {0} | 供电: {1}", info.Transport ?? "无线", powerText);
                    }
                    else
                    {
                        tileRapooDpi.ValueText = info.IsConnected ? "在线" : "离线";
                        tileRapooDpi.UnitText = "";
                        tileRapooDpi.Footnote = string.Format("通道: {0} | 供电: USB 持续供电", info.Transport ?? "USB 直连");
                    }
                    tileRapooDpi.Invalidate();
                }

                if (isGenMouse && btnMouseRateTest != null)
                {
                    btnMouseRateTest.Visible = true;
                    btnMouseRateTest.SetBounds((int)(16 * dpiScale), (int)(110 * dpiScale), secW, (int)(34 * dpiScale));
                }

                if (dpiMenu != null) dpiMenu.Visible = false;
                if (rateMenu != null) rateMenu.Visible = false;
            }
            }
            finally
            {
                isUpdatingUI = prevUpdatingUI;
            }
        }

        private void UpdateUI(MouseBatteryInfo info, bool showTipIfManual)
        {
            // 非当前选中设备的更新（例如被抢占的旧定时唤醒回调、异设备被动唤醒通知）不得篡改主卡片与性能面板。
            // 仅当调用方传入的就是当前选中设备（或无选中设备）时才渲染主界面。
            if (info != null && selectedDevice != null &&
                !string.Equals(info.DeviceId, selectedDevice.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (info == null)
            {
                isMouseSleeping = false;
                if (updateTimer != null) updateTimer.Interval = 3000;

                if (badgePrimary != null) badgePrimary.Visible = false;
                HideNuphyControls();
                HideAllAutoGameControls();

                lblDeviceName.Text = "未检测到支持的无线设备";

                DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                lblBatteryBig.Text = "--%";
                lblBatteryBig.ForeColor = UiTheme.Muted;

                pillStatus.SetStatus("未连接", UiTheme.Muted);
                PositionHeaderStatusPills();

                barBattery.StopFlow(0, Color.FromArgb(70, 80, 100));
                lblUpdateTime.Text = "最后同步: " + DateTime.Now.ToString("HH:mm:ss") + " · 未检测到设备";
                UpdateOpenMouseHeroData();
                if (openMouseSidebar != null) openMouseSidebar.SetDevices(activeDevices, null);

                statusMenuItem.Text = "未检测到设备 (未连接)";
                trayIcon.Text = "未检测到设备 (未连接)";
                UpdateTrayIcon(-1, false, false);
                lastLowAlertFired = false;
                if (showTipIfManual)
                {
                    SafeShowBalloonTip(2000, "设备未连接", "未能找到已连接或唤醒的外设设备，请检查开关或蓝牙连接。", ToolTipIcon.Warning);
                }
                return;
            }

            UpdatePrimaryPinButton(info);

            Color brandAccent = UiTheme.ResolveEffectiveAccent(info);
            ApplyAccentThemeColor(brandAccent);
            if (lblBreadcrumb != null)
            {
                lblBreadcrumb.Text = Localization.Get("nav.devices") + "  ›  " + (!string.IsNullOrEmpty(info.Brand) ? info.Brand : Localization.T("外设", "Peripheral"));
            }
            if (openMouseSidebar != null) openMouseSidebar.SetDevices(activeDevices, info);
            ApplyDeviceSubTabVisibility();

            if (!info.IsConnected)
            {
                SyncMouseWakeCacheForCandidates();
                isMouseSleeping = HasAnySleepingMouse();
                // 离线鼠标卡片或主托盘休眠鼠标仍保留原始输入监听：重开机或移动唤醒时可立即恢复状态
                EnableMouseWakeDetector(info.Category == DeviceCategory.Mouse || ShouldMonitorMouseWakeInput());
                lblDeviceName.Text = info.DisplayName;

                string battDisplay = (info.BatteryPercent > 0 ? info.BatteryPercent.ToString() : "--") + "%";
                DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                lblBatteryBig.Text = battDisplay;
                lblBatteryBig.ForeColor = UiTheme.Muted;

                pillStatus.SetStatus("设备已离线", UiTheme.Muted);
                PositionHeaderStatusPills();

                barBattery.StopFlow(info.BatteryPercent > 0 ? info.BatteryPercent : 0, Color.FromArgb(70, 80, 100));

                lblUpdateTime.Text = (info.LastUpdated != DateTime.MinValue)
                    ? ("最后同步: " + info.LastUpdated.ToString("yyyy-MM-dd HH:mm:ss") + " · 离线待命中")
                    : "尚未记录同步时间 · 离线待命中";

                UpdatePerformanceSection(info, brandAccent);
                UpdateOpenMouseHeroData();

                if (info.IsPrimary)
                {
                    UpdateStatusDisplay();
                    UpdateTrayIcon(info.BatteryPercent, false, false, false);
                }
                return;
            }

            if (info.Category == DeviceCategory.Keyboard)
            {
                SyncMouseWakeCacheForCandidates();
                isMouseSleeping = HasAnySleepingMouse();
                EnableMouseWakeDetector(ShouldMonitorMouseWakeInput());
                if (updateTimer != null) updateTimer.Interval = userSelectedInterval;

                lblDeviceName.Text = info.DisplayName;

                bool isPureWired = (info.Transport != null && 
                                   (info.Transport.IndexOf("有线", StringComparison.OrdinalIgnoreCase) >= 0 || info.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                   !info.Transport.Contains("无线") && !info.Transport.Contains("2.4G"))
                                   || (info.DeviceId != null && info.DeviceId.IndexOf("pid_a011", StringComparison.OrdinalIgnoreCase) >= 0);
                bool isBle = info.Transport != null && info.Transport.Contains("蓝牙");

                // 休眠缓存不是当前遥测：保留数值与采样时间，停止充电动画。
                if (info.IsSleeping)
                {
                    DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                    lblBatteryBig.Text = info.BatteryPercent >= 0 ? info.BatteryPercent + "%" : "--";
                    lblBatteryBig.ForeColor = UiTheme.Muted;
                    pillStatus.SetStatus("休眠待机", UiTheme.Warn);
                    PositionHeaderStatusPills();
                    barBattery.StopFlow(Math.Max(0, info.BatteryPercent), brandAccent);
                    lblUpdateTime.Text = info.LastUpdated == DateTime.MinValue ? "尚未读取电量 · 等待键盘响应" :
                        "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 休眠缓存";
                    UpdatePerformanceSection(info, brandAccent);
                    UpdateOpenMouseHeroData();
                    if (info.IsPrimary)
                    {
                        UpdateStatusDisplay();
                        UpdateTrayIcon(info.BatteryPercent, false, true, true, info.TrayAccentColor);
                    }
                    else if (multiTrayEnabled)
                    {
                        RefreshMultiTrayHost();
                    }
                    return;
                }

                bool isGanssWired = isPureWired && info.Brand == "GANSS";
                bool kbCharging = isPureWired || info.IsCharging;

                // 充电位语义由能力契约声明（ChargingFlagMeansUsbPoweredOnly），UI 层不出现品牌硬编码。
                bool usbPoweredOnlyCharging = info.Capabilities != null && info.Capabilities.ChargingFlagMeansUsbPoweredOnly;
                // 纯 USB 有线且拿到可信电量时显示数字（仅非充电状态，充电时 helper 已置 -1）。
                bool wiredWithBattery = isPureWired && info.BatteryPercent >= 0;
                Color readableKbAccent = UiTheme.GetReadableTextAccent(brandAccent);
                if (isGanssWired)
                {
                    lblDeviceName.Text = "GS3108T-PRO";
                    DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Microsoft YaHei UI", 22F, FontStyle.Bold, dpiScale, systemDpiScale);
                    lblBatteryBig.Text = "已连接 · 供电中";
                    lblBatteryBig.ForeColor = readableKbAccent;

                    pillStatus.SetStatus("USB 有线", brandAccent);
                    PositionHeaderStatusPills();

                    barBattery.StartChargingFill(100, brandAccent, Color.FromArgb(200, 255, 230));
                    lblUpdateTime.Text = GanssDeviceHelper.FormatWiredFootnote(GanssDeviceHelper.LastKnownBatteryPercent, info.LastUpdated);
                }
                else if (wiredWithBattery)
                {
                    DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                    lblBatteryBig.Text = info.BatteryPercent + "%";
                    lblBatteryBig.ForeColor = readableKbAccent;

                    string wiredPill = (usbPoweredOnlyCharging && !info.IsCharging) ? "USB 有线" : "USB 有线 · 充电中";
                    pillStatus.SetStatus(wiredPill, brandAccent);
                    PositionHeaderStatusPills();

                    barBattery.StopFlow(info.BatteryPercent, brandAccent);
                    lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · USB 有线连接";
                }
                else if (isPureWired)
                {
                    DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Microsoft YaHei UI", 22F, FontStyle.Bold, dpiScale, systemDpiScale);
                    lblBatteryBig.Text = "已连接 · 供电中";
                    lblBatteryBig.ForeColor = readableKbAccent;

                    pillStatus.SetStatus(usbPoweredOnlyCharging ? "USB 有线充电中" : "USB 供电", brandAccent);
                    PositionHeaderStatusPills();

                    barBattery.StartChargingFill(100, brandAccent, Color.FromArgb(200, 255, 230));
                    lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") +
                        (usbPoweredOnlyCharging ? " · USB 有线充电中" : " · USB 持续供电");
                }
                else if (isBle)
                {
                    DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                    lblBatteryBig.Text = (info.BatteryPercent > 0 ? info.BatteryPercent.ToString() : "--") + "%";
                    lblBatteryBig.ForeColor = readableKbAccent;

                    pillStatus.SetStatus("蓝牙无线", brandAccent);
                    PositionHeaderStatusPills();

                    barBattery.StopFlow(info.BatteryPercent, brandAccent);
                    lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 蓝牙无线连接";
                }
                else
                {
                    int realBatt = info.BatteryPercent;
                    if (realBatt < 0)
                    {
                        DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                        lblBatteryBig.Text = "--";
                        lblBatteryBig.ForeColor = readableKbAccent;

                        bool usbChargingNoBattery = info.IsCharging && info.Transport != null &&
                            info.Transport.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (usbChargingNoBattery)
                        {
                            pillStatus.SetStatus("2.4G · USB 充电中", brandAccent);
                            PositionHeaderStatusPills();

                            barBattery.StartChargingFill(100, brandAccent, Color.FromArgb(200, 255, 230));
                            lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 2.4G 无线 · USB 充电中";
                        }
                        else
                        {
                            pillStatus.SetStatus("2.4G 无线", brandAccent);
                            PositionHeaderStatusPills();

                            barBattery.StopFlow(0, brandAccent);
                            lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 2.4G 接收器在线";
                        }
                    }
                    else
                    {
                        bool isNuphy = (info.Brand == "NuPhy");
                        if (isNuphy && realBatt >= 100)
                        {
                            info.IsCharging = true;
                            kbCharging = true;
                            DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Microsoft YaHei UI", 22F, FontStyle.Bold, dpiScale, systemDpiScale);
                            lblBatteryBig.Text = "已连接 · 充电中";
                            lblBatteryBig.ForeColor = readableKbAccent;

                            pillStatus.SetStatus("充电中 (2.4G)", brandAccent);
                            PositionHeaderStatusPills();

                            barBattery.StartChargingFill(100, brandAccent, Color.FromArgb(200, 255, 230));
                            lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 2.4G 充电中";
                        }
                        else
                        {
                            DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                            lblBatteryBig.Text = realBatt + "%";
                            lblBatteryBig.ForeColor = readableKbAccent;

                            pillStatus.SetStatus(info.IsCharging ? "充电中" : "2.4G 无线", brandAccent);
                            PositionHeaderStatusPills();

                            if (info.IsCharging)
                                barBattery.StartChargingFill(realBatt, brandAccent, Color.FromArgb(200, 255, 230));
                            else
                                barBattery.StopFlow(realBatt, brandAccent);

                            lblUpdateTime.Text = "最后同步: " + info.LastUpdated.ToString("HH:mm:ss") + " · 2.4G 无线连接";
                        }
                    }
                }

                UpdatePerformanceSection(info, brandAccent);
                UpdateOpenMouseHeroData();

                if (info.IsPrimary)
                {
                    UpdateStatusDisplay();
                    UpdateTrayIcon(info.BatteryPercent, kbCharging, true, false, info.TrayAccentColor);
                }
                else if (multiTrayEnabled)
                {
                    RefreshMultiTrayHost();
                }
                return;
            }

            // Connected mouse with zero/unknown battery (only query cache if device is genuinely sleeping)
            if (info.BatteryPercent < 0 && info.Category == DeviceCategory.Mouse && info.IsSleeping)
            {
                int cached = -1;
                if (FdasRuntimeHelper.IsFdasMouse(info))
                {
                    var fdasDef = FdasRuntimeHelper.FindAdapterByDeviceId(info.DeviceId);
                    if (fdasDef != null && fdasDef.LastBattery > 0) cached = fdasDef.LastBattery;
                }
                else if (info.Brand == "Rapoo")
                {
                    cached = RapooDeviceHelper.CachedBatteryPercent;
                }
                else if (info.Brand == "Razer")
                {
                    var st = RazerDeviceHelper.GetDeviceState(info.DeviceId);
                    cached = (st != null && st.BatteryPercent > 0) ? st.BatteryPercent : RazerDeviceHelper.CachedBatteryPercent;
                }
                info.BatteryPercent = cached > 0 ? cached : -1;
            }

            if (info.IsSleeping)
            {
                isMouseSleeping = true;
                if (info.Category == DeviceCategory.Mouse)
                {
                    EnableMouseWakeDetector(true);
                }
                if (updateTimer != null) updateTimer.Interval = userSelectedInterval;

                Color sleepColor = Color.FromArgb(255, 183, 77); // Warm amber
                lblDeviceName.Text = info.DisplayName;

                string battDisplay = (info.BatteryPercent >= 0 ? (info.BatteryPercent.ToString() + "%") : "--");

                DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                lblBatteryBig.Text = battDisplay;
                lblBatteryBig.ForeColor = UiTheme.Muted;

                pillStatus.SetStatus("闲置待机", sleepColor);
                PositionHeaderStatusPills();

                barBattery.StopFlow(info.BatteryPercent, sleepColor);

                string wakeTip = (info.Category == DeviceCategory.Mouse) ? " · 移动鼠标即刻唤醒" : " · 待机中";
                if (info.LastUpdated == DateTime.MinValue)
                {
                    lblUpdateTime.Text = "尚未取得电量" + wakeTip;
                }
                else
                {
                    string timeStr = info.LastUpdated.ToString("HH:mm:ss");
                    lblUpdateTime.Text = "最后同步: " + timeStr + wakeTip;
                }

                // Update Performance Card
                UpdatePerformanceSection(info, brandAccent);
                UpdateOpenMouseHeroData();

                if (info.IsPrimary)
                {
                    UpdateStatusDisplay();
                    UpdateTrayIcon(info.BatteryPercent, false, true, true, info.TrayAccentColor);
                }
                else if (multiTrayEnabled)
                {
                    RefreshMultiTrayHost();
                }

                if (showTipIfManual)
                {
                    string restoreTip = (info.Category == DeviceCategory.Mouse) ? "\n移动鼠标将即刻恢复工作" : "";
                    SafeShowBalloonTip(1500, info.DisplayName, string.Format("电量: {0}% (休眠待机){1}", info.BatteryPercent, restoreTip), ToolTipIcon.Info);
                }
                return;
            }

            // Normal awake state (Mouse / Gamepad / Headset / Generic)
            isMouseSleeping = HasAnySleepingMouse();
            EnableMouseWakeDetector(ShouldMonitorMouseWakeInput());
            if (updateTimer != null) updateTimer.Interval = userSelectedInterval;

            Color accentColor;
            if (!IsEffectiveLowBatteryUiColorEnabled() || info.BatteryPercent < 0 || info.BatteryPercent > 20 || info.IsCharging)
                accentColor = brandAccent;
            else if (info.BatteryPercent > 10)
                accentColor = Color.FromArgb(255, 214, 0);
            else
                accentColor = Color.FromArgb(255, 45, 85);

            bool mouseIsWired = info.Transport != null && 
                                (info.Transport.Equals("USB 有线", StringComparison.OrdinalIgnoreCase) || info.Transport.Equals("USB", StringComparison.OrdinalIgnoreCase)) &&
                                !info.Transport.Contains("无线") && 
                                !info.Transport.Contains("2.4G") && 
                                !info.IsDonglePresent;
            bool mouseIsBle = info.Transport != null && info.Transport.Contains("蓝牙");
            bool isWiredNoBattMouse = (mouseIsWired && info.BatteryPercent < 0 && !info.IsCharging);

            string mouseConnPill;
            if (info.IsCharging)
            {
                mouseConnPill = mouseIsWired ? "⚡ USB 充电中" : "⚡ 2.4G 充电中";
            }
            else if (mouseIsWired)
            {
                mouseConnPill = "🔌 USB 有线";
            }
            else if (mouseIsBle)
            {
                mouseConnPill = "📶 蓝牙无线";
            }
            else
            {
                mouseConnPill = (info.Transport != null && info.Transport.Length > 0) ? info.Transport : "2.4G 无线";
            }

            lblDeviceName.Text = info.DisplayName;

            string normalTimeStr = info.LastUpdated.ToString("HH:mm:ss");
            if (isWiredNoBattMouse)
            {
                DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Microsoft YaHei UI", 22F, FontStyle.Bold, dpiScale, systemDpiScale);
                lblBatteryBig.Text = "已连接 · 供电中";
                lblBatteryBig.ForeColor = UiTheme.GetReadableTextAccent(brandAccent);

                if (info.IsChargingUnknown) mouseConnPill += " · 充电状态未知";
                pillStatus.SetStatus(mouseConnPill, brandAccent);
                PositionHeaderStatusPills();

                barBattery.StopFlow(100, brandAccent);
                lblUpdateTime.Text = "最后同步: " + normalTimeStr + " · USB 有线供电";
            }
            else
            {
                DpiScaleHelper.SetControlBaseFont(lblBatteryBig, "Segoe UI", 28F, FontStyle.Bold, dpiScale, systemDpiScale);
                string awakeBattDisplay;
                if (info.IsCharging && info.BatteryPercent < 0)
                {
                    awakeBattDisplay = "充电中";
                }
                else
                {
                    awakeBattDisplay = (info.BatteryPercent >= 0 ? info.BatteryPercent.ToString() : "--") + "%";
                }

                lblBatteryBig.Text = awakeBattDisplay;
                lblBatteryBig.ForeColor = UiTheme.GetReadableTextAccent(accentColor);

                if (info.IsChargingUnknown) mouseConnPill += " · 充电状态未知";
                pillStatus.SetStatus(mouseConnPill, accentColor);
                PositionHeaderStatusPills();

                if (info.IsCharging)
                {
                    barBattery.StartChargingFill(info.BatteryPercent, accentColor, Color.FromArgb(180, 255, 200));
                }
                else
                {
                    barBattery.StopFlow(info.BatteryPercent, accentColor);
                }

                string chgDetail = info.IsCharging ? " · 正在充电" : "";
                lblUpdateTime.Text = "最后同步: " + normalTimeStr + chgDetail;
            }

            // Update Performance Card & Overview Hero
            UpdatePerformanceSection(info, brandAccent);
            UpdateOpenMouseHeroData();
            if (autoGameDpiEnabled && gameDpiStage > 0)
            {
                UpdateGameDpiButtonSelection(gameDpiStage);
            }

            if (info.IsPrimary)
            {
                UpdateStatusDisplay();
                UpdateTrayIcon(info.BatteryPercent, info.IsCharging, true, false, info.TrayAccentColor);

                if (IsEffectiveLowBatteryNotifyEnabled() && !info.IsCharging && info.BatteryPercent >= 0)
                {
                    if (info.BatteryPercent <= 20)
                    {
                        if (!lastLowAlertFired)
                        {
                            SafeShowBalloonTip(4000, info.DisplayName + " 电量不足", string.Format("当前电量仅剩 {0}%，请及时连接充电器！", info.BatteryPercent), ToolTipIcon.Warning);
                            lastLowAlertFired = true;
                        }
                    }
                    else
                    {
                        lastLowAlertFired = false;
                    }
                }
                else
                {
                    lastLowAlertFired = false;
                }
            }

            if (showTipIfManual)
            {
                string perfTip = (info.Dpi > 0 && info.PollingRate > 0) ? string.Format("\n性能: {0} DPI · {1} Hz", info.Dpi, info.PollingRate) : "";
                string battTip = (info.BatteryPercent >= 0)
                    ? string.Format("电量: {0}% ({1})", info.BatteryPercent, mouseConnPill)
                    : string.Format("状态: 供电中 ({0})", mouseConnPill);
                SafeShowBalloonTip(1500, info.DisplayName, string.Format("{0}{1}\n更新时间: {2}", battTip, perfTip, normalTimeStr), ToolTipIcon.Info);
            }
        }

    }
}
