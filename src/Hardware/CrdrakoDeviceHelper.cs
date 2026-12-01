// ============================================================================
// 模块名称: CrdrakoDeviceHelper.cs
// 所属区域: Hardware (硬件驱动层)
// 核心职责:
//   CRDRAKO KO-ONE 三模/双模 8K 无线电竞鼠标私有 HID 协议驱动（CompX 64B Feature 新协议族）。
//   依据官方网页驱动 (https://panel.crdrako.com/ Config/env-models.json 与前端 JS) 实证实现：
//   1. 精确设备指纹: VID 0x373E，USB 有线 PID 0x006A (WiredDeviceID=0x00)，
//      2.4G 8K 接收器 PID 0x006B (无线 DeviceID=0x02，接收器配对查询 DeviceID=0x01)
//   2. 64 字节 Feature Report (Report ID 0x00，Win32 下为 65 字节；自动兼容 64/65B 回包对齐)，
//      支持状态字节 0xA0 轮询等待与 0xA1/0x02 完成确认
//   3. 1% 真实物理电量与充电状态 (0x83)、固件在线判定 (0x81)、配对小鼠 PID 校验 (0x8B)
//   4. 完整板载 DPI 读写 (50~30,000 DPI，50 步进，最多 5 档，支持 X/Y 轴独立 0x8D/0x0D)、
//      125~8000 Hz 全档位回报率读写 (IsNewProtocol=1 带 ProfileID 字节)、实时 DPI 切档监听
//   5. 有线/2.4G 双形态统一归并至规范 DeviceId (CRDRAKO:373E:006B) 与 PhysicalUnitId，
//      并在休眠/离线时通过 DriverStateStore 保留真实板载快照，绝不虚标电量或覆盖档位
// 依赖关系: HidTransport.cs, HardwareDriverRegistry.cs, HardwareCommandBus.cs,
//           DriverStateStore.cs, MouseBatteryInfo.cs
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 修改协议偏移、回报率编码或隔离边界时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（禁止 $"..." 插值、?.、nameof、out var、=> 属性）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Threading;

namespace RazerBatteryTray
{
    public static class CrdrakoDeviceHelper
    {
        private static readonly object hidLock = new object();

        public const int VendorId = 0x373E;
        public const int WiredProductId = 0x006A;
        public const int WirelessProductId = 0x006B;

        public const string DriverIdValue = "BuiltIn:CrdrakoMouse";
        public const string BrandName = "CRDRAKO";
        public const string ModelName = "CRDRAKO KO-ONE";
        public const string CanonicalDeviceId = "CRDRAKO:373E:006B";
        public const string PhysicalUnitKey = "CRDRAKO:373E:KO-ONE";

        public const int MinDpi = 50;
        public const int MaxDpi = 30000;
        public const int DpiStep = 50;
        public const int MaxStageCount = 5;

        public const byte WiredDeviceId = 0x00;
        public const byte DongleQueryDeviceId = 0x01;
        public const byte WirelessDeviceId = 0x02;

        private const int PayloadLength = 64;
        private const int ReportLengthWithId = 65;

        private const byte StatusPending = 0xA0;
        private const byte StatusOk = 0xA1;
        private const byte StatusRejected = 0xA2;
        private const byte StatusOkAlt = 0x02;

        private const byte GroupSystem = 0x00;
        private const byte GroupPerformance = 0x01;

        private const byte CmdGetFirmwareVersion = 0x81;
        private const byte CmdGetBattery = 0x83;
        private const byte CmdGetProfileId = 0x85;
        private const byte CmdSetProfileId = 0x05;
        private const byte CmdSetDebounceTime = 0x08;
        private const byte CmdGetDebounceTime = 0x88;
        private const byte CmdGetPairedPid = 0x8B;
        private const byte CmdSetSpeedClick = 0x1A;
        private const byte CmdGetSpeedClick = 0x9A;

        private const byte CmdSetPollingRate = 0x00;
        private const byte CmdGetPollingRate = 0x80;
        private const byte CmdSetDpiStages = 0x01;
        private const byte CmdGetDpiStages = 0x81;
        private const byte CmdSetActiveDpiStage = 0x02;
        private const byte CmdGetActiveDpiStage = 0x82;
        private const byte CmdSetAngleSnap = 0x04;
        private const byte CmdGetAngleSnap = 0x84;
        private const byte CmdSetLod = 0x08;
        private const byte CmdGetLod = 0x88;
        private const byte CmdSetMotionSync = 0x09;
        private const byte CmdGetMotionSync = 0x89;
        private const byte CmdSetRippleControl = 0x0A;
        private const byte CmdGetRippleControl = 0x8A;
        private const byte CmdSetHyperMode = 0x0B;
        private const byte CmdGetHyperMode = 0x8B;
        private const byte CmdSetDpiXyOnOff = 0x0D;
        private const byte CmdGetDpiXyOnOff = 0x8D;
        private const byte CmdSetCompetitiveMode = 0x13;
        private const byte CmdGetCompetitiveMode = 0x93;

        private const int CommonDelayMs = 20;
        private const int BusyPollIntervalMs = 15;
        private const int MaxBusyPolls = 18;
        private const int MaxSendRetries = 3;
        private const int PostWriteSettleMs = 55;
        private const int VerifyPollGapMs = 30;
        private const int MaxVerifyPolls = 2;

        private static byte cachedProfileId = 1;
        private static int[] cachedDpiStagesX = null;
        private static int[] cachedDpiStagesY = null;
        private static int cachedActiveStage = 0;
        private static int cachedDpiX = 0;
        private static int cachedDpiY = 0;
        private static bool cachedIsXyIndependent = false;
        private static int cachedPollingRate = 0;
        private static bool cachedCompetitiveMode = false;
        private static bool cachedHyperMode = false;
        private static bool cachedSpeedClickSlot1 = false;
        private static bool cachedSpeedClickSlot2 = false;
        private static bool cachedMotionSync = false;
        private static bool cachedRippleControl = false;
        private static bool cachedAngleSnap = false;
        private static int cachedDebounceTimeMs = 4;
        private static int cachedLodTenthsMm = 0;
        private static HidDeviceDescriptor cachedControlEndpoint = null;

        public static bool CachedCompetitiveMode
        {
            get { return cachedCompetitiveMode; }
        }

        public static bool CachedHyperMode
        {
            get { return cachedHyperMode; }
        }

        public static bool CachedSpeedClickSlot1
        {
            get { return cachedSpeedClickSlot1; }
        }

        public static bool CachedSpeedClickSlot2
        {
            get { return cachedSpeedClickSlot2; }
        }

        public static int EncodeSpeedClickMask(bool slot1, bool slot2)
        {
            return (slot1 ? 1 : 0) | (slot2 ? 2 : 0);
        }

        public static void DecodeSpeedClickMask(int mask, out bool slot1, out bool slot2)
        {
            slot1 = (mask & 1) != 0;
            slot2 = (mask & 2) != 0;
        }

        public static int CachedLodTenthsMm
        {
            get { return cachedLodTenthsMm; }
        }

        public static int[] GetSupportedLodTenthsMm()
        {
            return new int[] { 7, 10, 20 };
        }

        /// <summary>
        /// LOD 静默高度编码（实证自 panel.crdrako.com setLOD）：
        /// &gt;=1mm 直接传整数毫米 (1mm=0x01, 2mm=0x02)，&lt;1mm 传 (tenths | 0x80) (0.7mm=0x87)。
        /// </summary>
        public static byte EncodeLod(int lodTenthsMm)
        {
            if (lodTenthsMm <= 0 || lodTenthsMm > 30) return 0x00;
            if (lodTenthsMm >= 10)
            {
                if ((lodTenthsMm % 10) != 0) return 0x00;
                return (byte)(lodTenthsMm / 10);
            }
            return (byte)(lodTenthsMm | 0x80);
        }

        /// <summary>
        /// LOD 静默高度解码（实证自 panel.crdrako.com getLOD）：
        /// &lt;128 表示整数毫米 (1->10, 2->20)；&gt;=128 表示 (code - 128) 十分之一毫米 (0x87->7 即 0.7mm)。
        /// </summary>
        public static int DecodeLod(byte code)
        {
            if (code == 0) return 0;
            if ((code & 0x80) != 0)
            {
                int tenths = code & 0x7F;
                return (tenths >= 1 && tenths <= 9) ? tenths : 0;
            }
            return (code >= 1 && code <= 3) ? (code * 10) : 0;
        }

        public static void ClearCachedEndpoint()
        {
            lock (hidLock)
            {
                cachedControlEndpoint = null;
            }
        }

        public static int[] GetSupportedPollingRates()
        {
            return new int[] { 125, 250, 500, 1000, 2000, 4000, 8000 };
        }

        public static bool IsSupportedVidPid(int vid, int pid)
        {
            return vid == VendorId && (pid == WiredProductId || pid == WirelessProductId);
        }

        public static bool IsSupportedPath(string devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return false;
            if (devicePath.IndexOf("vid_373e", StringComparison.OrdinalIgnoreCase) < 0) return false;
            return devicePath.IndexOf("pid_006a", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   devicePath.IndexOf("pid_006b", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static byte GetDeviceIdByte(bool isWired)
        {
            return isWired ? WiredDeviceId : WirelessDeviceId;
        }

        /// <summary>
        /// CRDRAKO KO-ONE (IsNewProtocol = 1) 回报率编码表，实证自 panel.crdrako.com 前端 St()。
        /// 注意 2K/4K/8K 分别为 0x20/0x40/0x80，与 VGN 17B 协议不同。
        /// </summary>
        public static byte EncodePollingRate(int rateHz)
        {
            switch (rateHz)
            {
                case 125: return 0x08;
                case 250: return 0x04;
                case 500: return 0x02;
                case 1000: return 0x01;
                case 2000: return 0x20;
                case 4000: return 0x40;
                case 8000: return 0x80;
                default: return 0x00;
            }
        }

        /// <summary>
        /// 解码固件返回的回报率编码。实证固件在 1000Hz 下可能回 0x10，按官方 getPollingRate 归一化为 1000Hz。
        /// </summary>
        public static int DecodePollingRate(byte code)
        {
            if (code == 0x10) code = 0x01;
            switch (code)
            {
                case 0x08: return 125;
                case 0x04: return 250;
                case 0x02: return 500;
                case 0x01: return 1000;
                case 0x20: return 2000;
                case 0x40: return 4000;
                case 0x80: return 8000;
                default: return 0;
            }
        }

        public static int ClampAndAlignDpi(int dpi)
        {
            if (dpi < MinDpi) return MinDpi;
            if (dpi > MaxDpi) return MaxDpi;
            int aligned = ((dpi + (DpiStep / 2)) / DpiStep) * DpiStep;
            if (aligned < MinDpi) aligned = MinDpi;
            if (aligned > MaxDpi) aligned = MaxDpi;
            return aligned;
        }

        // ====================================================================
        // 纯函数帧构建器（64B 载荷，不含前导 Report ID 0x00）
        // ====================================================================

        public static byte[] BuildGetFirmwareVersionPayload(bool isWired)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x10;
            p[4] = GroupSystem;
            p[5] = CmdGetFirmwareVersion;
            return p;
        }

        public static byte[] BuildGetDonglePairedPidPayload()
        {
            byte[] p = new byte[PayloadLength];
            p[2] = DongleQueryDeviceId;
            p[3] = 0x06;
            p[4] = GroupSystem;
            p[5] = CmdGetPairedPid;
            p[6] = 0x02;
            return p;
        }

        public static byte[] BuildGetBatteryPayload(bool isWired)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupSystem;
            p[5] = CmdGetBattery;
            return p;
        }

        public static byte[] BuildGetProfileIdPayload(bool isWired)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x01;
            p[4] = GroupSystem;
            p[5] = CmdGetProfileId;
            return p;
        }

        public static byte[] BuildSetProfileIdPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x01;
            p[4] = GroupSystem;
            p[5] = CmdSetProfileId;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildGetPollingRatePayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetPollingRate;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetPollingRatePayload(bool isWired, byte profileId, int rateHz)
        {
            byte code = EncodePollingRate(rateHz);
            if (code == 0) return null;
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetPollingRate;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = code;
            return p;
        }

        public static byte[] BuildGetDpiStagesPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x0A;
            p[4] = GroupPerformance;
            p[5] = CmdGetDpiStages;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = 0x06;
            return p;
        }

        public static byte[] BuildSetDpiStagesPayload(bool isWired, byte profileId, int[] stagesX, int[] stagesY)
        {
            if (stagesX == null || stagesX.Length == 0) return null;
            int count = stagesX.Length > MaxStageCount ? MaxStageCount : stagesX.Length;

            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x1A; // 26
            p[4] = GroupPerformance;
            p[5] = CmdSetDpiStages;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = (byte)count;

            for (int i = 0; i < count; i++)
            {
                int dx = ClampAndAlignDpi(stagesX[i]);
                int dy = (stagesY != null && i < stagesY.Length && stagesY[i] > 0)
                    ? ClampAndAlignDpi(stagesY[i])
                    : dx;
                int offset = 8 + i * 4;
                p[offset] = (byte)((dx >> 8) & 0xFF);
                p[offset + 1] = (byte)(dx & 0xFF);
                p[offset + 2] = (byte)((dy >> 8) & 0xFF);
                p[offset + 3] = (byte)(dy & 0xFF);
            }
            return p;
        }

        public static byte[] BuildGetActiveDpiStagePayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetActiveDpiStage;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetActiveDpiStagePayload(bool isWired, byte profileId, int stage)
        {
            if (stage < 1 || stage > MaxStageCount) return null;
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetActiveDpiStage;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = (byte)stage;
            return p;
        }

        public static byte[] BuildGetDpiXyOnOffPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetDpiXyOnOff;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetDpiXyOnOffPayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetDpiXyOnOff;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        /// <summary>
        /// 竞技模式读取（官方 panel.crdrako.com getFixedFPSState / getOverClockCompt，≥20000FPS 静态帧率扫描，兼容 2K/4K/8K）。
        /// </summary>
        public static byte[] BuildGetCompetitiveModePayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetCompetitiveMode;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        /// <summary>
        /// 竞技模式写入（官方 panel.crdrako.com setFixedFPSState / setOverClockCompt）。
        /// </summary>
        public static byte[] BuildSetCompetitiveModePayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetCompetitiveMode;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        public static byte[] BuildGetLodPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetLod;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetLodPayload(bool isWired, byte profileId, int lodTenthsMm)
        {
            byte code = EncodeLod(lodTenthsMm);
            if (code == 0) return null;

            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetLod;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = code;
            return p;
        }

        /// <summary>
        /// Hyper Mode 读取（原厂固件独立开关：GroupPerformance=0x01, Cmd=0x8B，按 Profile 存储）。
        /// </summary>
        public static byte[] BuildGetHyperModePayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetHyperMode;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        /// <summary>
        /// Hyper Mode 写入（原厂固件独立开关：GroupPerformance=0x01, Cmd=0x0B，按 Profile 存储）。
        /// </summary>
        public static byte[] BuildSetHyperModePayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetHyperMode;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        /// <summary>
        /// Speed Click 读取（原厂固件双按键独立开关：GroupSystem=0x00, Cmd=0x9A，Slot 1=左键, Slot 2=右键）。
        /// </summary>
        public static byte[] BuildGetSpeedClickPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x03;
            p[4] = GroupSystem;
            p[5] = CmdGetSpeedClick;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        /// <summary>
        /// Speed Click 写入（原厂固件双按键独立开关：GroupSystem=0x00, Cmd=0x1A，p[7]=Slot1 左键, p[8]=Slot2 右键）。
        /// </summary>
        public static byte[] BuildSetSpeedClickPayload(bool isWired, byte profileId, bool slot1, bool slot2)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x03;
            p[4] = GroupSystem;
            p[5] = CmdSetSpeedClick;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = slot1 ? (byte)1 : (byte)0;
            p[8] = slot2 ? (byte)1 : (byte)0;
            return p;
        }

        public static int[] GetSupportedDebounceTimesMs()
        {
            return new int[] { 0, 1, 2, 4, 8 };
        }

        public static bool IsValidDebounceTimeMs(int ms)
        {
            return ms == 0 || ms == 1 || ms == 2 || ms == 4 || ms == 8;
        }

        public static byte[] BuildGetMotionSyncPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetMotionSync;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetMotionSyncPayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetMotionSync;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        public static byte[] BuildGetRippleControlPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetRippleControl;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetRippleControlPayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetRippleControl;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        public static byte[] BuildGetAngleSnapPayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdGetAngleSnap;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        public static byte[] BuildSetAngleSnapPayload(bool isWired, byte profileId, bool enabled)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupPerformance;
            p[5] = CmdSetAngleSnap;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = enabled ? (byte)1 : (byte)0;
            return p;
        }

        /// <summary>
        /// 按键去抖延迟读取（GroupSystem=0x00, Cmd=0x88，与 GroupPerformance=0x01 的 LOD 严格隔离）。
        /// </summary>
        public static byte[] BuildGetDebounceTimePayload(bool isWired, byte profileId)
        {
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupSystem;
            p[5] = CmdGetDebounceTime;
            p[6] = profileId > 0 ? profileId : (byte)1;
            return p;
        }

        /// <summary>
        /// 按键去抖延迟写入（GroupSystem=0x00, Cmd=0x08，p[7]=ms: 0/1/2/4/8）。
        /// </summary>
        public static byte[] BuildSetDebounceTimePayload(bool isWired, byte profileId, int debounceMs)
        {
            if (debounceMs < 0 || debounceMs > 50) return null;
            byte[] p = new byte[PayloadLength];
            p[2] = GetDeviceIdByte(isWired);
            p[3] = 0x02;
            p[4] = GroupSystem;
            p[5] = CmdSetDebounceTime;
            p[6] = profileId > 0 ? profileId : (byte)1;
            p[7] = (byte)debounceMs;
            return p;
        }

        // ====================================================================
        // 纯函数响应解析器（自动剥离 Win32 前导 Report ID 0x00）
        // ====================================================================

        public static byte[] NormalizeFeatureResponse(byte[] raw)
        {
            if (raw == null || raw.Length < PayloadLength) return null;
            byte[] data = new byte[PayloadLength];
            if (raw.Length >= ReportLengthWithId && raw[0] == 0x00)
            {
                Array.Copy(raw, 1, data, 0, PayloadLength);
            }
            else
            {
                Array.Copy(raw, 0, data, 0, PayloadLength);
            }
            return data;
        }

        private static bool IsSuccessStatus(byte status)
        {
            return status == StatusOk || status == StatusOkAlt;
        }

        public static bool MatchesExpectedGroupAndCmd(byte[] raw, byte expectedGroup, byte expectedCmd)
        {
            byte[] norm = NormalizeFeatureResponse(raw);
            if (norm == null || norm.Length < 6) return false;
            return IsSuccessStatus(norm[0]) && norm[4] == expectedGroup && norm[5] == expectedCmd;
        }

        public static bool TryParseFirmwareVersionResponse(byte[] raw, out string version, out bool isOnline)
        {
            version = "0.0.0.0";
            isOnline = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 10) return false;
            if (d[5] != CmdGetFirmwareVersion) return false;

            int v0 = d[6];
            int v1 = d[7];
            int v2 = d[8];
            int v3 = d[9];
            version = string.Format("{0}.{1}.{2}.{3}", v0, v1, v2, v3);
            isOnline = !(v0 == 0 && v1 == 0 && v2 == 0 && v3 == 0);
            return true;
        }

        public static bool TryParseDonglePairedPidResponse(byte[] raw, out int pairedPid)
        {
            pairedPid = 0;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 12) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetPairedPid) return false;

            pairedPid = (d[10] << 8) | d[11];
            return pairedPid > 0;
        }

        public static bool TryParseBatteryResponse(byte[] raw, out int batteryPercent, out bool isCharging)
        {
            batteryPercent = -1;
            isCharging = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (d[0] != StatusOk || d[3] != 0x02 || d[5] != CmdGetBattery) return false;

            int chg = d[6];
            int pct = d[7];
            if ((chg != 0 && chg != 1) || pct <= 0 || pct > 100) return false;

            isCharging = (chg == 1);
            batteryPercent = pct;
            return true;
        }

        public static bool TryParseProfileIdResponse(byte[] raw, out byte profileId)
        {
            profileId = 1;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 7) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetProfileId) return false;
            if (d[6] < 1 || d[6] > 8) return false;
            profileId = d[6];
            return true;
        }

        public static bool TryParsePollingRateResponse(byte[] raw, out int rateHz)
        {
            rateHz = 0;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetPollingRate) return false;

            int hz = DecodePollingRate(d[7]);
            if (hz <= 0) return false;
            rateHz = hz;
            return true;
        }

        public static bool TryParseActiveDpiStageResponse(byte[] raw, out int stage)
        {
            stage = 0;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetActiveDpiStage) return false;
            if (d[7] < 1 || d[7] > 6) return false;
            stage = d[7];
            return true;
        }

        public static bool TryParseDpiXyOnOffResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetDpiXyOnOff) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseCompetitiveModeResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetCompetitiveMode) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseLodResponse(byte[] raw, out int lodTenthsMm)
        {
            lodTenthsMm = 0;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupPerformance || d[5] != CmdGetLod) return false;
            int decoded = DecodeLod(d[7]);
            if (decoded <= 0) return false;
            lodTenthsMm = decoded;
            return true;
        }

        public static bool TryParseHyperModeResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupPerformance || d[5] != CmdGetHyperMode) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseSpeedClickResponse(byte[] raw, out bool slot1, out bool slot2)
        {
            slot1 = false;
            slot2 = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 9) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupSystem || d[5] != CmdGetSpeedClick) return false;
            slot1 = (d[7] != 0);
            slot2 = (d[8] != 0);
            return true;
        }

        public static bool TryParseMotionSyncResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupPerformance || d[5] != CmdGetMotionSync) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseRippleControlResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupPerformance || d[5] != CmdGetRippleControl) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseAngleSnapResponse(byte[] raw, out bool enabled)
        {
            enabled = false;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupPerformance || d[5] != CmdGetAngleSnap) return false;
            enabled = (d[7] == 1);
            return true;
        }

        public static bool TryParseDebounceTimeResponse(byte[] raw, out int debounceMs)
        {
            debounceMs = 4;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 8) return false;
            if (!IsSuccessStatus(d[0]) || d[4] != GroupSystem || d[5] != CmdGetDebounceTime) return false;
            int v = d[7];
            if (v > 50) return false;
            debounceMs = v;
            return true;
        }

        public static bool TryParseDpiStagesResponse(byte[] raw, out int[] stagesX, out int[] stagesY)
        {
            stagesX = null;
            stagesY = null;
            byte[] d = NormalizeFeatureResponse(raw);
            if (d == null || d.Length < 12) return false;
            if (!IsSuccessStatus(d[0]) || d[5] != CmdGetDpiStages) return false;

            int count = d[7];
            if (count < 1 || count > 6) return false;
            if (8 + count * 4 > d.Length) return false;

            int[] xs = new int[count];
            int[] ys = new int[count];
            for (int i = 0; i < count; i++)
            {
                int off = 8 + i * 4;
                int dx = (d[off] << 8) | d[off + 1];
                int dy = (d[off + 2] << 8) | d[off + 3];
                if (dx < MinDpi || dx > MaxDpi) return false;
                if (dy < MinDpi || dy > MaxDpi) dy = dx;
                xs[i] = dx;
                ys[i] = dy;
            }

            stagesX = xs;
            stagesY = ys;
            return true;
        }

        // ====================================================================
        // 端点枚举与底层 64B/65B Feature 事务通信
        // ====================================================================

        public static bool IsControlEndpoint(HidDeviceDescriptor desc)
        {
            if (desc == null) return false;
            if (!IsSupportedVidPid(desc.VendorId, desc.ProductId)) return false;
            if (desc.FeatureReportLength != ReportLengthWithId && desc.FeatureReportLength != PayloadLength) return false;
            if (desc.UsagePage == 0x0001 && (desc.Usage == 0x0002 || desc.Usage == 0x0006)) return false;
            return true;
        }

        public static List<HidDeviceDescriptor> EnumerateControlEndpoints()
        {
            List<HidDeviceDescriptor> list = new List<HidDeviceDescriptor>();
            List<HidDeviceDescriptor> all = HidTransport.Enumerate(VendorId, 0);
            if (all == null || all.Count == 0) return list;

            for (int i = 0; i < all.Count; i++)
            {
                HidDeviceDescriptor d = all[i];
                if (!IsControlEndpoint(d)) continue;
                if (HardwareDriverRegistry.IsExternallyOwnedPath(d.DevicePath)) continue;
                list.Add(d);
            }

            // 有线直连 (0x006A) 优先于 2.4G 接收器 (0x006B)；同 PID 下优先厂商私有 UsagePage (>= 0xFF00)
            list.Sort(delegate(HidDeviceDescriptor a, HidDeviceDescriptor b)
            {
                int pa = (a.ProductId == WiredProductId) ? 0 : 1;
                int pb = (b.ProductId == WiredProductId) ? 0 : 1;
                if (pa != pb) return pa.CompareTo(pb);

                int ua = (a.UsagePage >= 0xFF00) ? 0 : 1;
                int ub = (b.UsagePage >= 0xFF00) ? 0 : 1;
                if (ua != ub) return ua.CompareTo(ub);

                return string.Compare(a.DevicePath, b.DevicePath, StringComparison.OrdinalIgnoreCase);
            });

            return list;
        }

        private static IntPtr OpenFeatureChannel(string devicePath, out bool openedWithRw)
        {
            openedWithRw = false;
            IntPtr h = HidTransport.OpenFeature(devicePath);
            if (HidTransport.IsValidHandle(h)) return h;

            h = HidTransport.Open(devicePath);
            if (HidTransport.IsValidHandle(h))
            {
                openedWithRw = true;
                return h;
            }
            return new IntPtr(-1);
        }

        private static bool SendFeaturePayload(IntPtr handle, byte[] payload64, int featureLength)
        {
            if (!HidTransport.IsValidHandle(handle) || payload64 == null || payload64.Length < PayloadLength) return false;

            if (featureLength == PayloadLength)
            {
                byte[] tx64 = new byte[PayloadLength];
                Array.Copy(payload64, 0, tx64, 0, PayloadLength);
                if (HidTransport.SetFeature(handle, tx64)) return true;
            }

            byte[] tx65 = new byte[ReportLengthWithId];
            tx65[0] = 0x00;
            Array.Copy(payload64, 0, tx65, 1, PayloadLength);
            if (HidTransport.SetFeature(handle, tx65)) return true;

            if (featureLength != PayloadLength)
            {
                byte[] fallback64 = new byte[PayloadLength];
                Array.Copy(payload64, 0, fallback64, 0, PayloadLength);
                return HidTransport.SetFeature(handle, fallback64);
            }
            return false;
        }

        private static byte[] ReadFeatureRaw(IntPtr handle, int featureLength)
        {
            if (!HidTransport.IsValidHandle(handle)) return null;

            int primaryLen = (featureLength == PayloadLength) ? PayloadLength : ReportLengthWithId;
            byte[] rx = new byte[primaryLen];
            rx[0] = 0x00;
            if (HidTransport.GetFeature(handle, rx)) return rx;

            int altLen = (primaryLen == ReportLengthWithId) ? PayloadLength : ReportLengthWithId;
            byte[] rxAlt = new byte[altLen];
            rxAlt[0] = 0x00;
            if (HidTransport.GetFeature(handle, rxAlt)) return rxAlt;

            return null;
        }

        private static byte[] ExecuteFeatureTransaction(IntPtr handle, int featureLength, byte[] payload64, bool checkCmdEcho)
        {
            if (!HidTransport.IsValidHandle(handle) || payload64 == null || payload64.Length < PayloadLength) return null;
            if (HardwareCommandBus.IsCommunicationPaused) return null;
            byte expectedGroup = payload64[4];
            byte expectedCmd = payload64[5];

            for (int sendAttempt = 0; sendAttempt < MaxSendRetries; sendAttempt++)
            {
                if (HardwareCommandBus.IsCommunicationPaused) return null;
                if (!SendFeaturePayload(handle, payload64, featureLength))
                {
                    Thread.Sleep(CommonDelayMs);
                    continue;
                }

                Thread.Sleep(CommonDelayMs);

                for (int poll = 0; poll < MaxBusyPolls; poll++)
                {
                    if (HardwareCommandBus.IsCommunicationPaused) return null;
                    byte[] raw = ReadFeatureRaw(handle, featureLength);
                    byte[] norm = NormalizeFeatureResponse(raw);
                    if (norm == null)
                    {
                        Thread.Sleep(BusyPollIntervalMs);
                        continue;
                    }

                    byte status = norm[0];
                    if (IsSuccessStatus(status))
                    {
                        if (!checkCmdEcho || (norm[4] == expectedGroup && norm[5] == expectedCmd))
                        {
                            return raw;
                        }
                    }

                    if (status == StatusRejected && norm[4] == expectedGroup && norm[5] == expectedCmd)
                    {
                        // 固件显式拒绝该参数/指令 (0xA2)，立即中止无效重试
                        return null;
                    }

                    if (status > StatusOk)
                    {
                        // 固件回报其它错误态，跳出内层轮询并重发命令
                        break;
                    }

                    // status < 0xA1（常见为 0xA0 等待帧或零缓冲），继续短轮询等待固件就绪
                    Thread.Sleep(BusyPollIntervalMs);
                }
            }

            return null;
        }

        /// <summary>
        /// 有界写后回读校验（适配 54H 原厂固件异步落盘调度）：
        /// 1. 写命令采用 checkCmdEcho=false（兼容官方 retrySetGet，仅校验 0xA1/0x02）；
        /// 2. 写失败立即返回 false（设备离线/休眠绝不盲目忙等）；
        /// 3. 写 ACK 后静待 55ms 供 MCU 更新 RAM profile 并触发 schedule_config_persist_and_sync()，
        ///    随后最多 2 次回读校验（间隔 30ms），若仍为旧值则最多补发 1 次写+校验。
        /// </summary>
        private static bool ExecuteWriteAndVerify(
            HidDeviceDescriptor ep,
            byte[] writePayload,
            byte[] verifyReadPayload,
            Func<byte[], bool> verifyMatch)
        {
            if (ep == null || writePayload == null || verifyReadPayload == null || verifyMatch == null) return false;

            for (int writePass = 0; writePass < 2; writePass++)
            {
                if (HardwareCommandBus.IsCommunicationPaused) return false;
                byte[] ackRaw;
                if (!TryExecuteOnEndpoint(ep, writePayload, false, out ackRaw))
                {
                    return false;
                }

                Thread.Sleep(PostWriteSettleMs);

                bool gotAnyReadback = false;
                for (int poll = 0; poll < MaxVerifyPolls; poll++)
                {
                    if (HardwareCommandBus.IsCommunicationPaused) return false;
                    byte[] verifyRaw;
                    if (TryExecuteOnEndpoint(ep, verifyReadPayload, true, out verifyRaw))
                    {
                        gotAnyReadback = true;
                        if (verifyMatch(verifyRaw))
                        {
                            return true;
                        }
                    }
                    if (poll + 1 < MaxVerifyPolls)
                    {
                        Thread.Sleep(VerifyPollGapMs);
                    }
                }

                // 若连续回读均无响应（设备离线或瞬间休眠），直接快速失败避免阻塞
                if (!gotAnyReadback) return false;
            }

            return false;
        }

        private static bool TryExecuteOnEndpoint(HidDeviceDescriptor ep, byte[] payload64, bool checkCmdEcho, out byte[] responseRaw)
        {
            responseRaw = null;
            if (HardwareCommandBus.IsCommunicationPaused) return false;
            if (ep == null || string.IsNullOrEmpty(ep.DevicePath)) return false;

            // 短连接模式：仅在单次 Feature 事务收发瞬间以 FILE_SHARE_READ|FILE_SHARE_WRITE 打开，
            // 事务完成后立即 CloseHandle 释放句柄，避免与官方 WebHID 网页驱动竞争。
            bool openedWithRw;
            IntPtr handle = OpenFeatureChannel(ep.DevicePath, out openedWithRw);
            if (!HidTransport.IsValidHandle(handle)) return false;

            try
            {
                responseRaw = ExecuteFeatureTransaction(handle, ep.FeatureReportLength, payload64, checkCmdEcho);
                if (responseRaw != null) return true;
            }
            finally
            {
                HidTransport.Close(handle);
            }

            if (HardwareCommandBus.IsCommunicationPaused) return false;

            // 若 0 权限句柄无法下发 Feature，则回退共享读写权限再试一次，完成后立即释放
            if (!openedWithRw)
            {
                IntPtr rwHandle = HidTransport.Open(ep.DevicePath);
                if (HidTransport.IsValidHandle(rwHandle))
                {
                    try
                    {
                        responseRaw = ExecuteFeatureTransaction(rwHandle, ep.FeatureReportLength, payload64, checkCmdEcho);
                        return responseRaw != null;
                    }
                    finally
                    {
                        HidTransport.Close(rwHandle);
                    }
                }
            }

            return false;
        }

        private static byte EnsureProfileIdShortLived(HidDeviceDescriptor ep, bool isWired, bool forceRefresh)
        {
            if (!forceRefresh && cachedProfileId >= 1 && cachedProfileId <= 8)
            {
                return cachedProfileId;
            }
            byte[] raw;
            if (TryExecuteOnEndpoint(ep, BuildGetProfileIdPayload(isWired), true, out raw))
            {
                byte prof;
                if (TryParseProfileIdResponse(raw, out prof))
                {
                    cachedProfileId = prof;
                    return prof;
                }
            }
            return cachedProfileId > 0 ? cachedProfileId : (byte)1;
        }

        // ====================================================================
        // 主查询与控制入口（全链路短连接，收发结束立即释放 HID 句柄）
        // ====================================================================

        public static MouseBatteryInfo QueryDevice()
        {
            if (HardwareCommandBus.IsCommunicationPaused) return null;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0)
                {
                    cachedControlEndpoint = null;
                    return null;
                }

                HidDeviceDescriptor bestEndpoint = endpoints[0];
                bool bestIsWired = (bestEndpoint.ProductId == WiredProductId);
                bool online = false;
                int battery = -1;
                bool charging = false;
                int pollingRate = 0;
                int activeStage = 0;
                int[] stagesX = null;
                int[] stagesY = null;
                bool isXy = cachedIsXyIndependent;
                bool compMode = cachedCompetitiveMode;
                bool compModeKnown = false;
                bool hyperMode = cachedHyperMode;
                bool hyperModeKnown = false;
                bool speedClickSlot1 = cachedSpeedClickSlot1;
                bool speedClickSlot2 = cachedSpeedClickSlot2;
                bool speedClickKnown = false;
                bool motionSync = cachedMotionSync;
                bool motionSyncKnown = false;
                bool rippleControl = cachedRippleControl;
                bool rippleControlKnown = false;
                bool angleSnap = cachedAngleSnap;
                bool angleSnapKnown = false;
                int debounceTimeMs = cachedDebounceTimeMs;
                bool debounceKnown = false;
                int lodTenthsMm = cachedLodTenthsMm;
                bool lodKnown = false;
                string fwVersion = "";

                for (int i = 0; i < endpoints.Count; i++)
                {
                    if (HardwareCommandBus.IsCommunicationPaused) return null;
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);

                    byte[] fwRaw;
                    TryExecuteOnEndpoint(ep, BuildGetFirmwareVersionPayload(isWired), true, out fwRaw);

                    string parsedFw;
                    bool fwOnline;
                    if (TryParseFirmwareVersionResponse(fwRaw, out parsedFw, out fwOnline))
                    {
                        fwVersion = parsedFw;
                    }
                    else
                    {
                        fwOnline = false;
                    }

                    // 若当前枚举到的是 2.4G 接收器，校验配对鼠标 PID 归属 KO-ONE 家族
                    if (!isWired)
                    {
                        byte[] pidRaw;
                        if (TryExecuteOnEndpoint(ep, BuildGetDonglePairedPidPayload(), true, out pidRaw))
                        {
                            int pairedPid;
                            if (TryParseDonglePairedPidResponse(pidRaw, out pairedPid) && pairedPid != WiredProductId)
                            {
                                HardwareDiagnosticService.RecordDriverTrace(
                                    DriverIdValue,
                                    string.Format("{0:X4}:{1:X4}", ep.VendorId, ep.ProductId),
                                    string.Format("PairedPidMismatch=0x{0:X4}", pairedPid));
                            }
                        }
                    }

                    byte[] batRaw;
                    TryExecuteOnEndpoint(ep, BuildGetBatteryPayload(isWired), true, out batRaw);
                    int parsedBatt;
                    bool parsedChg;
                    bool batOk = TryParseBatteryResponse(batRaw, out parsedBatt, out parsedChg);

                    if (batOk || fwOnline)
                    {
                        bestEndpoint = ep;
                        bestIsWired = isWired;
                        cachedControlEndpoint = ep;
                        online = true;
                        if (batOk)
                        {
                            battery = parsedBatt;
                            charging = parsedChg;
                        }

                        byte profId = EnsureProfileIdShortLived(ep, isWired, true);

                        byte[] rateRaw;
                        int parsedRate;
                        if (TryExecuteOnEndpoint(ep, BuildGetPollingRatePayload(isWired, profId), true, out rateRaw) &&
                            TryParsePollingRateResponse(rateRaw, out parsedRate))
                        {
                            pollingRate = parsedRate;
                        }

                        byte[] stageRaw;
                        int parsedStage;
                        if (TryExecuteOnEndpoint(ep, BuildGetActiveDpiStagePayload(isWired, profId), true, out stageRaw) &&
                            TryParseActiveDpiStageResponse(stageRaw, out parsedStage))
                        {
                            activeStage = parsedStage;
                        }

                        byte[] stagesRaw;
                        int[] rxStagesX;
                        int[] rxStagesY;
                        if (TryExecuteOnEndpoint(ep, BuildGetDpiStagesPayload(isWired, profId), true, out stagesRaw) &&
                            TryParseDpiStagesResponse(stagesRaw, out rxStagesX, out rxStagesY))
                        {
                            stagesX = rxStagesX;
                            stagesY = rxStagesY;
                        }

                        byte[] xyRaw;
                        bool parsedXy;
                        if (TryExecuteOnEndpoint(ep, BuildGetDpiXyOnOffPayload(isWired, profId), true, out xyRaw) &&
                            TryParseDpiXyOnOffResponse(xyRaw, out parsedXy))
                        {
                            isXy = parsedXy;
                        }

                        byte[] compRaw;
                        bool parsedComp;
                        if (TryExecuteOnEndpoint(ep, BuildGetCompetitiveModePayload(isWired, profId), true, out compRaw) &&
                            TryParseCompetitiveModeResponse(compRaw, out parsedComp))
                        {
                            compMode = parsedComp;
                            compModeKnown = true;
                        }

                        byte[] lodRaw;
                        int parsedLod;
                        if (TryExecuteOnEndpoint(ep, BuildGetLodPayload(isWired, profId), true, out lodRaw) &&
                            TryParseLodResponse(lodRaw, out parsedLod))
                        {
                            lodTenthsMm = parsedLod;
                            lodKnown = true;
                        }

                        byte[] hyperRaw;
                        bool parsedHyper;
                        if (TryExecuteOnEndpoint(ep, BuildGetHyperModePayload(isWired, profId), true, out hyperRaw) &&
                            TryParseHyperModeResponse(hyperRaw, out parsedHyper))
                        {
                            hyperMode = parsedHyper;
                            hyperModeKnown = true;
                        }

                        byte[] speedRaw;
                        bool parsedSc1, parsedSc2;
                        if (TryExecuteOnEndpoint(ep, BuildGetSpeedClickPayload(isWired, profId), true, out speedRaw) &&
                            TryParseSpeedClickResponse(speedRaw, out parsedSc1, out parsedSc2))
                        {
                            speedClickSlot1 = parsedSc1;
                            speedClickSlot2 = parsedSc2;
                            speedClickKnown = true;
                        }

                        byte[] msRaw;
                        bool parsedMs;
                        if (TryExecuteOnEndpoint(ep, BuildGetMotionSyncPayload(isWired, profId), true, out msRaw) &&
                            TryParseMotionSyncResponse(msRaw, out parsedMs))
                        {
                            motionSync = parsedMs;
                            motionSyncKnown = true;
                        }

                        byte[] rpRaw;
                        bool parsedRp;
                        if (TryExecuteOnEndpoint(ep, BuildGetRippleControlPayload(isWired, profId), true, out rpRaw) &&
                            TryParseRippleControlResponse(rpRaw, out parsedRp))
                        {
                            rippleControl = parsedRp;
                            rippleControlKnown = true;
                        }

                        byte[] asRaw;
                        bool parsedAs;
                        if (TryExecuteOnEndpoint(ep, BuildGetAngleSnapPayload(isWired, profId), true, out asRaw) &&
                            TryParseAngleSnapResponse(asRaw, out parsedAs))
                        {
                            angleSnap = parsedAs;
                            angleSnapKnown = true;
                        }

                        byte[] dbRaw;
                        int parsedDb;
                        if (TryExecuteOnEndpoint(ep, BuildGetDebounceTimePayload(isWired, profId), true, out dbRaw) &&
                            TryParseDebounceTimeResponse(dbRaw, out parsedDb))
                        {
                            debounceTimeMs = parsedDb;
                            debounceKnown = true;
                        }

                        break;
                    }
                }

                // 持久化与休眠快照整合：绝不将休眠态当作 0% 或覆盖真实板载档位
                int savedBatt;
                bool savedChg;
                string savedName;
                DateTime savedUpdated;
                bool hasBattCache = DriverStateStore.TryLoadBatteryState(CanonicalDeviceId, out savedBatt, out savedChg, out savedName, out savedUpdated);

                int savedDpiX, savedDpiY, savedStage, savedRate;
                bool hasDpiCache = DriverStateStore.TryLoadDpiState(CanonicalDeviceId, out savedDpiX, out savedDpiY, out savedStage, out savedRate);
                int savedCompVal;
                bool hasCompCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionCompetitiveMode, out savedCompVal);
                int savedHyperVal;
                bool hasHyperCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionHyperMode, out savedHyperVal);
                int savedSpeedMask;
                bool hasSpeedCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionSpeedClick, out savedSpeedMask);
                int savedMsVal;
                bool hasMsCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionMotionSync, out savedMsVal);
                int savedRpVal;
                bool hasRpCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionRippleControl, out savedRpVal);
                int savedAsVal;
                bool hasAsCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionAngleSnap, out savedAsVal);
                int savedDbVal;
                bool hasDbCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionDebounceTime, out savedDbVal);
                int savedLodVal;
                bool hasLodCache = DriverStateStore.TryLoadCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionLod, out savedLodVal);

                if (online)
                {
                    if (battery > 0)
                    {
                        DriverStateStore.SaveBatteryState(CanonicalDeviceId, battery, charging, ModelName);
                    }
                    else if (hasBattCache && savedBatt > 0)
                    {
                        battery = savedBatt;
                        charging = bestIsWired ? true : savedChg;
                    }

                    if (stagesX != null && stagesX.Length > 0)
                    {
                        cachedDpiStagesX = stagesX;
                        cachedDpiStagesY = stagesY;
                    }
                    if (activeStage > 0) cachedActiveStage = activeStage;
                    if (pollingRate > 0) cachedPollingRate = pollingRate;
                    cachedIsXyIndependent = isXy;
                    if (compModeKnown)
                    {
                        cachedCompetitiveMode = compMode;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionCompetitiveMode, compMode ? 1 : 0);
                    }
                    else if (hasCompCache)
                    {
                        compMode = (savedCompVal != 0);
                        cachedCompetitiveMode = compMode;
                    }
                    if (hyperModeKnown)
                    {
                        cachedHyperMode = hyperMode;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionHyperMode, hyperMode ? 1 : 0);
                    }
                    else if (hasHyperCache)
                    {
                        hyperMode = (savedHyperVal != 0);
                        cachedHyperMode = hyperMode;
                    }
                    if (speedClickKnown)
                    {
                        cachedSpeedClickSlot1 = speedClickSlot1;
                        cachedSpeedClickSlot2 = speedClickSlot2;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionSpeedClick, EncodeSpeedClickMask(speedClickSlot1, speedClickSlot2));
                    }
                    else if (hasSpeedCache)
                    {
                        DecodeSpeedClickMask(savedSpeedMask, out speedClickSlot1, out speedClickSlot2);
                        cachedSpeedClickSlot1 = speedClickSlot1;
                        cachedSpeedClickSlot2 = speedClickSlot2;
                    }
                    if (motionSyncKnown)
                    {
                        cachedMotionSync = motionSync;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionMotionSync, motionSync ? 1 : 0);
                    }
                    else if (hasMsCache)
                    {
                        motionSync = (savedMsVal != 0);
                        cachedMotionSync = motionSync;
                    }
                    if (rippleControlKnown)
                    {
                        cachedRippleControl = rippleControl;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionRippleControl, rippleControl ? 1 : 0);
                    }
                    else if (hasRpCache)
                    {
                        rippleControl = (savedRpVal != 0);
                        cachedRippleControl = rippleControl;
                    }
                    if (angleSnapKnown)
                    {
                        cachedAngleSnap = angleSnap;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionAngleSnap, angleSnap ? 1 : 0);
                    }
                    else if (hasAsCache)
                    {
                        angleSnap = (savedAsVal != 0);
                        cachedAngleSnap = angleSnap;
                    }
                    if (debounceKnown && debounceTimeMs >= 0)
                    {
                        cachedDebounceTimeMs = debounceTimeMs;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionDebounceTime, debounceTimeMs);
                    }
                    else if (hasDbCache && savedDbVal >= 0)
                    {
                        debounceTimeMs = savedDbVal;
                        cachedDebounceTimeMs = debounceTimeMs;
                    }
                    else if (debounceTimeMs < 0)
                    {
                        debounceTimeMs = 4;
                    }
                    if (lodKnown && lodTenthsMm > 0)
                    {
                        cachedLodTenthsMm = lodTenthsMm;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionLod, lodTenthsMm);
                    }
                    else if (hasLodCache && savedLodVal > 0)
                    {
                        lodTenthsMm = savedLodVal;
                        cachedLodTenthsMm = lodTenthsMm;
                    }
                    else if (lodTenthsMm <= 0)
                    {
                        lodTenthsMm = 10;
                    }

                    int curStage = (activeStage > 0) ? activeStage : (cachedActiveStage > 0 ? cachedActiveStage : (hasDpiCache && savedStage > 0 ? savedStage : 1));
                    int[] effStagesX = (stagesX != null && stagesX.Length > 0) ? stagesX : cachedDpiStagesX;
                    int[] effStagesY = (stagesY != null && stagesY.Length > 0) ? stagesY : cachedDpiStagesY;

                    int curDpiX = 0;
                    int curDpiY = 0;
                    if (effStagesX != null && curStage >= 1 && curStage <= effStagesX.Length)
                    {
                        curDpiX = effStagesX[curStage - 1];
                        curDpiY = (effStagesY != null && curStage <= effStagesY.Length) ? effStagesY[curStage - 1] : curDpiX;
                    }
                    else if (hasDpiCache && savedDpiX > 0)
                    {
                        curDpiX = savedDpiX;
                        curDpiY = savedDpiY > 0 ? savedDpiY : savedDpiX;
                    }

                    int effRate = (pollingRate > 0) ? pollingRate : (cachedPollingRate > 0 ? cachedPollingRate : (hasDpiCache && savedRate > 0 ? savedRate : 1000));
                    if (curDpiX > 0)
                    {
                        cachedDpiX = curDpiX;
                        cachedDpiY = curDpiY;
                        DriverStateStore.SaveDpiState(CanonicalDeviceId, curDpiX, curDpiY, curStage, effRate);
                    }

                    MouseBatteryInfo info = BuildMouseInfo(
                        bestEndpoint,
                        bestIsWired,
                        true,
                        false,
                        battery,
                        charging,
                        DateTime.Now,
                        curDpiX,
                        curDpiY,
                        curStage,
                        effStagesX,
                        effStagesY,
                        isXy,
                        effRate,
                        compMode,
                        hyperMode,
                        speedClickSlot1,
                        speedClickSlot2,
                        motionSync,
                        rippleControl,
                        angleSnap,
                        debounceTimeMs,
                        lodTenthsMm,
                        fwVersion);
                    return info;
                }
                else
                {
                    // 2.4G 接收器在场但鼠标处于深度休眠状态：与 Razer/Rapoo 对齐，IsConnected = true + IsSleeping = true，
                    // 主界面呈现「💤 闲置待机 · 移动鼠标即刻唤醒」并保留历史真实电量与板载档位缓存。
                    int offBatt = (hasBattCache && savedBatt > 0) ? savedBatt : -1;
                    DateTime offTime = (hasBattCache && savedUpdated != DateTime.MinValue) ? savedUpdated : DateTime.Now;
                    int offStage = cachedActiveStage > 0 ? cachedActiveStage : (hasDpiCache && savedStage > 0 ? savedStage : 0);
                    int offDpiX = cachedDpiX > 0 ? cachedDpiX : (hasDpiCache && savedDpiX > 0 ? savedDpiX : 0);
                    int offDpiY = cachedDpiY > 0 ? cachedDpiY : (hasDpiCache && savedDpiY > 0 ? savedDpiY : offDpiX);
                    int offRate = cachedPollingRate > 0 ? cachedPollingRate : (hasDpiCache && savedRate > 0 ? savedRate : 0);
                    bool offComp = hasCompCache ? (savedCompVal != 0) : cachedCompetitiveMode;
                    bool offHyper = hasHyperCache ? (savedHyperVal != 0) : cachedHyperMode;
                    bool offSc1 = cachedSpeedClickSlot1;
                    bool offSc2 = cachedSpeedClickSlot2;
                    if (hasSpeedCache)
                    {
                        DecodeSpeedClickMask(savedSpeedMask, out offSc1, out offSc2);
                    }
                    bool offMs = hasMsCache ? (savedMsVal != 0) : cachedMotionSync;
                    bool offRp = hasRpCache ? (savedRpVal != 0) : cachedRippleControl;
                    bool offAs = hasAsCache ? (savedAsVal != 0) : cachedAngleSnap;
                    int offDb = (hasDbCache && savedDbVal >= 0) ? savedDbVal : cachedDebounceTimeMs;
                    int offLod = (hasLodCache && savedLodVal > 0) ? savedLodVal : cachedLodTenthsMm;
                    bool dongleSleep = !bestIsWired;

                    MouseBatteryInfo sleepingInfo = BuildMouseInfo(
                        bestEndpoint,
                        bestIsWired,
                        dongleSleep,
                        dongleSleep,
                        offBatt,
                        false,
                        offTime,
                        offDpiX,
                        offDpiY,
                        offStage,
                        cachedDpiStagesX,
                        cachedDpiStagesY,
                        cachedIsXyIndependent,
                        offRate,
                        offComp,
                        offHyper,
                        offSc1,
                        offSc2,
                        offMs,
                        offRp,
                        offAs,
                        offDb,
                        offLod,
                        fwVersion);
                    return sleepingInfo;
                }
            }
        }

        private static MouseBatteryInfo BuildMouseInfo(
            HidDeviceDescriptor ep,
            bool isWired,
            bool isConnected,
            bool isSleeping,
            int batteryPercent,
            bool isCharging,
            DateTime lastUpdated,
            int dpiX,
            int dpiY,
            int dpiStage,
            int[] stagesX,
            int[] stagesY,
            bool isXy,
            int pollingRate,
            bool competitiveMode,
            bool hyperMode,
            bool speedClickSlot1,
            bool speedClickSlot2,
            bool motionSync,
            bool rippleControl,
            bool angleSnap,
            int debounceTimeMs,
            int lodTenthsMm,
            string fwVersion)
        {
            int activePid = ep != null ? ep.ProductId : WirelessProductId;
            MouseBatteryInfo info = new MouseBatteryInfo();
            info.DeviceId = CanonicalDeviceId;
            info.DriverId = DriverIdValue;
            info.Brand = BrandName;
            info.DeviceName = ModelName;
            info.Category = DeviceCategory.Mouse;
            info.HardwareFingerprint = string.Format("HID:{0:X4}:{1:X4}", VendorId, activePid);
            info.PhysicalUnitId = PhysicalUnitKey;
            info.HardwareId = ep != null ? ep.DevicePath : "";
            info.Transport = isWired ? "USB 有线" : "2.4G 无线";
            info.IsConnected = isConnected;
            info.IsSleeping = isSleeping;
            info.IsDonglePresent = !isWired;
            info.BatteryPercent = batteryPercent;
            info.ExactBatteryPercent = batteryPercent >= 0 ? batteryPercent : 0;
            info.IsCharging = isCharging;
            info.LastUpdated = lastUpdated;

            info.Dpi = dpiX;
            info.DpiY = dpiY > 0 ? dpiY : dpiX;
            info.DpiStage = dpiStage;
            if (stagesX != null && stagesX.Length > 0)
            {
                info.DpiStages = (int[])stagesX.Clone();
                info.DpiStagesY = (stagesY != null && stagesY.Length == stagesX.Length) ? (int[])stagesY.Clone() : (int[])stagesX.Clone();
                info.DpiStageCount = stagesX.Length;
            }
            info.IsXyIndependent = isXy;
            if (dpiX > 0 && dpiY > 0)
            {
                info.XyRatio = (double)dpiY / (double)dpiX;
            }

            info.PollingRate = pollingRate;
            info.MaxPollingRate = 8000;
            info.SupportedPollingRates = GetSupportedPollingRates();
            info.CompetitiveMode = competitiveMode;
            info.HyperMode = hyperMode;
            info.SpeedClickSlot1 = speedClickSlot1;
            info.SpeedClickSlot2 = speedClickSlot2;
            info.MotionSync = motionSync;
            info.RippleControl = rippleControl;
            info.AngleSnap = angleSnap;
            info.DebounceTimeMs = debounceTimeMs >= 0 ? debounceTimeMs : 4;
            info.SupportedDebounceTimesMs = GetSupportedDebounceTimesMs();
            info.LodTenthsMm = lodTenthsMm;
            info.SupportedLodTenthsMm = GetSupportedLodTenthsMm();
            info.SupportsDpiWrite = true;
            info.SupportsPollingRateWrite = true;

            if (!string.IsNullOrEmpty(fwVersion) && fwVersion != "0.0.0.0")
            {
                info.CustomTooltip = string.Format("CRDRAKO KO-ONE ({0})\r\n固件版本: v{1}", info.Transport, fwVersion);
            }
            return info;
        }

        public static bool FastQueryDpi(out int dpiX, out int dpiY, out int stage, out int count)
        {
            dpiX = 0;
            dpiY = 0;
            stage = 0;
            count = 0;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = new List<HidDeviceDescriptor>();
                if (cachedControlEndpoint != null)
                {
                    endpoints.Add(cachedControlEndpoint);
                }
                else
                {
                    List<HidDeviceDescriptor> enumerated = EnumerateControlEndpoints();
                    if (enumerated != null) endpoints.AddRange(enumerated);
                }

                if (endpoints.Count == 0) return false;

                bool triedFreshEnum = (cachedControlEndpoint == null);
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < endpoints.Count; i++)
                    {
                        if (HardwareCommandBus.IsCommunicationPaused) return false;
                        HidDeviceDescriptor ep = endpoints[i];
                        bool isWired = (ep.ProductId == WiredProductId);
                        byte profId = cachedProfileId > 0 ? cachedProfileId : (byte)1;

                        byte[] stageRaw;
                        if (!TryExecuteOnEndpoint(ep, BuildGetActiveDpiStagePayload(isWired, profId), true, out stageRaw))
                        {
                            continue;
                        }

                        int activeStage;
                        if (!TryParseActiveDpiStageResponse(stageRaw, out activeStage)) continue;

                        cachedControlEndpoint = ep;

                        if (cachedDpiStagesX == null || cachedDpiStagesX.Length < activeStage)
                        {
                            byte[] stagesRaw;
                            if (TryExecuteOnEndpoint(ep, BuildGetDpiStagesPayload(isWired, profId), true, out stagesRaw))
                            {
                                int[] rxX;
                                int[] rxY;
                                if (TryParseDpiStagesResponse(stagesRaw, out rxX, out rxY))
                                {
                                    cachedDpiStagesX = rxX;
                                    cachedDpiStagesY = rxY;
                                }
                            }
                        }

                        if (cachedDpiStagesX != null && activeStage >= 1 && activeStage <= cachedDpiStagesX.Length)
                        {
                            stage = activeStage;
                            count = cachedDpiStagesX.Length;
                            dpiX = cachedDpiStagesX[activeStage - 1];
                            dpiY = (cachedDpiStagesY != null && activeStage <= cachedDpiStagesY.Length)
                                ? cachedDpiStagesY[activeStage - 1]
                                : dpiX;
                            cachedActiveStage = stage;
                            cachedDpiX = dpiX;
                            cachedDpiY = dpiY;
                            return true;
                        }
                    }

                    if (triedFreshEnum) break;
                    triedFreshEnum = true;
                    cachedControlEndpoint = null;
                    endpoints = EnumerateControlEndpoints() ?? new List<HidDeviceDescriptor>();
                    if (endpoints.Count == 0) break;
                }
                return false;
            }
        }

        public static bool SetDpiStage(int targetStage)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            if (targetStage < 1 || targetStage > MaxStageCount) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    if (TryExecuteOnEndpoint(ep, BuildSetActiveDpiStagePayload(isWired, profId, targetStage), true, out rx))
                    {
                        cachedControlEndpoint = ep;
                        cachedActiveStage = targetStage;
                        if (cachedDpiStagesX != null && targetStage <= cachedDpiStagesX.Length)
                        {
                            cachedDpiX = cachedDpiStagesX[targetStage - 1];
                            cachedDpiY = (cachedDpiStagesY != null && targetStage <= cachedDpiStagesY.Length)
                                ? cachedDpiStagesY[targetStage - 1]
                                : cachedDpiX;
                        }
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetDpiValue(int dpiX, int dpiY, int stageIndex)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            int alignedX = ClampAndAlignDpi(dpiX);
            int alignedY = ClampAndAlignDpi(dpiY > 0 ? dpiY : dpiX);

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);

                    byte[] stagesRaw;
                    int[] xs = null;
                    int[] ys = null;
                    if (!TryExecuteOnEndpoint(ep, BuildGetDpiStagesPayload(isWired, profId), true, out stagesRaw) ||
                        !TryParseDpiStagesResponse(stagesRaw, out xs, out ys))
                    {
                        if (cachedDpiStagesX != null && cachedDpiStagesX.Length > 0)
                        {
                            xs = (int[])cachedDpiStagesX.Clone();
                            ys = (cachedDpiStagesY != null && cachedDpiStagesY.Length == xs.Length)
                                ? (int[])cachedDpiStagesY.Clone()
                                : (int[])xs.Clone();
                        }
                        else
                        {
                            continue;
                        }
                    }

                    int target = stageIndex;
                    if (target < 1 || target > xs.Length)
                    {
                        byte[] actRaw;
                        int hwAct;
                        target = (TryExecuteOnEndpoint(ep, BuildGetActiveDpiStagePayload(isWired, profId), true, out actRaw) &&
                                  TryParseActiveDpiStageResponse(actRaw, out hwAct)) ? hwAct : 1;
                        if (target < 1 || target > xs.Length) target = 1;
                    }

                    xs[target - 1] = alignedX;
                    ys[target - 1] = alignedY;

                    bool needXy = (alignedX != alignedY);
                    for (int k = 0; k < xs.Length; k++)
                    {
                        if (xs[k] != ys[k]) { needXy = true; break; }
                    }

                    byte[] dummyRaw;
                    TryExecuteOnEndpoint(ep, BuildSetDpiXyOnOffPayload(isWired, profId, needXy), true, out dummyRaw);
                    byte[] writeRaw;
                    if (TryExecuteOnEndpoint(ep, BuildSetDpiStagesPayload(isWired, profId, xs, ys), true, out writeRaw))
                    {
                        cachedControlEndpoint = ep;
                        cachedDpiStagesX = xs;
                        cachedDpiStagesY = ys;
                        cachedActiveStage = target;
                        cachedDpiX = alignedX;
                        cachedDpiY = alignedY;
                        cachedIsXyIndependent = needXy;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool UpdateHardwareStages(int activeStage, int[] stagesX, int[] stagesY)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            if (stagesX == null || stagesX.Length == 0) return false;

            int count = stagesX.Length > MaxStageCount ? MaxStageCount : stagesX.Length;
            int[] cleanX = new int[count];
            int[] cleanY = new int[count];
            bool hasDiffXy = false;
            for (int i = 0; i < count; i++)
            {
                cleanX[i] = ClampAndAlignDpi(stagesX[i]);
                cleanY[i] = (stagesY != null && i < stagesY.Length && stagesY[i] > 0)
                    ? ClampAndAlignDpi(stagesY[i])
                    : cleanX[i];
                if (cleanX[i] != cleanY[i]) hasDiffXy = true;
            }

            int safeActive = activeStage;
            if (safeActive < 1) safeActive = 1;
            if (safeActive > count) safeActive = count;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);

                    byte[] dummyRaw;
                    TryExecuteOnEndpoint(ep, BuildSetDpiXyOnOffPayload(isWired, profId, hasDiffXy), true, out dummyRaw);
                    TryExecuteOnEndpoint(ep, BuildSetActiveDpiStagePayload(isWired, profId, safeActive), true, out dummyRaw);
                    byte[] writeRaw;
                    if (TryExecuteOnEndpoint(ep, BuildSetDpiStagesPayload(isWired, profId, cleanX, cleanY), true, out writeRaw))
                    {
                        cachedControlEndpoint = ep;
                        cachedDpiStagesX = cleanX;
                        cachedDpiStagesY = cleanY;
                        cachedActiveStage = safeActive;
                        cachedDpiX = cleanX[safeActive - 1];
                        cachedDpiY = cleanY[safeActive - 1];
                        cachedIsXyIndependent = hasDiffXy;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetPollingRate(int rateHz)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            if (EncodePollingRate(rateHz) == 0) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    if (TryExecuteOnEndpoint(ep, BuildSetPollingRatePayload(isWired, profId, rateHz), true, out rx))
                    {
                        cachedControlEndpoint = ep;
                        cachedPollingRate = rateHz;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryCompetitiveMode(out bool enabled)
        {
            enabled = cachedCompetitiveMode;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetCompetitiveModePayload(isWired, profId), true, out rx) &&
                        TryParseCompetitiveModeResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedCompetitiveMode = parsed;
                        enabled = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetCompetitiveMode(bool enabled)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetCompetitiveModePayload(isWired, profId, enabled);
                    byte[] rxQuery = BuildGetCompetitiveModePayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool v;
                        return TryParseCompetitiveModeResponse(raw, out v) && v == enabled;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedCompetitiveMode = enabled;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionCompetitiveMode, enabled ? 1 : 0);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryLod(out int lodTenthsMm)
        {
            lodTenthsMm = cachedLodTenthsMm;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    int parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetLodPayload(isWired, profId), true, out rx) &&
                        TryParseLodResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedLodTenthsMm = parsed;
                        lodTenthsMm = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetLod(int lodTenthsMm)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            if (EncodeLod(lodTenthsMm) == 0) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetLodPayload(isWired, profId, lodTenthsMm);
                    byte[] rxQuery = BuildGetLodPayload(isWired, profId);
                    if (tx != null && ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        int v;
                        return TryParseLodResponse(raw, out v) && v == lodTenthsMm;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedLodTenthsMm = lodTenthsMm;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionLod, lodTenthsMm);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryHyperMode(out bool enabled)
        {
            enabled = cachedHyperMode;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetHyperModePayload(isWired, profId), true, out rx) &&
                        TryParseHyperModeResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedHyperMode = parsed;
                        enabled = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetHyperMode(bool enabled)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetHyperModePayload(isWired, profId, enabled);
                    byte[] rxQuery = BuildGetHyperModePayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool v;
                        return TryParseHyperModeResponse(raw, out v) && v == enabled;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedHyperMode = enabled;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionHyperMode, enabled ? 1 : 0);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQuerySpeedClick(out bool slot1, out bool slot2)
        {
            slot1 = cachedSpeedClickSlot1;
            slot2 = cachedSpeedClickSlot2;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool p1, p2;
                    if (TryExecuteOnEndpoint(ep, BuildGetSpeedClickPayload(isWired, profId), true, out rx) &&
                        TryParseSpeedClickResponse(rx, out p1, out p2))
                    {
                        cachedControlEndpoint = ep;
                        cachedSpeedClickSlot1 = p1;
                        cachedSpeedClickSlot2 = p2;
                        slot1 = p1;
                        slot2 = p2;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetSpeedClick(bool slot1, bool slot2)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetSpeedClickPayload(isWired, profId, slot1, slot2);
                    byte[] rxQuery = BuildGetSpeedClickPayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool p1, p2;
                        return TryParseSpeedClickResponse(raw, out p1, out p2) && p1 == slot1 && p2 == slot2;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedSpeedClickSlot1 = slot1;
                        cachedSpeedClickSlot2 = slot2;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionSpeedClick, EncodeSpeedClickMask(slot1, slot2));
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryMotionSync(out bool enabled)
        {
            enabled = cachedMotionSync;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetMotionSyncPayload(isWired, profId), true, out rx) &&
                        TryParseMotionSyncResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedMotionSync = parsed;
                        enabled = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetMotionSync(bool enabled)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetMotionSyncPayload(isWired, profId, enabled);
                    byte[] rxQuery = BuildGetMotionSyncPayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool v;
                        return TryParseMotionSyncResponse(raw, out v) && v == enabled;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedMotionSync = enabled;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionMotionSync, enabled ? 1 : 0);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryRippleControl(out bool enabled)
        {
            enabled = cachedRippleControl;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetRippleControlPayload(isWired, profId), true, out rx) &&
                        TryParseRippleControlResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedRippleControl = parsed;
                        enabled = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetRippleControl(bool enabled)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetRippleControlPayload(isWired, profId, enabled);
                    byte[] rxQuery = BuildGetRippleControlPayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool v;
                        return TryParseRippleControlResponse(raw, out v) && v == enabled;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedRippleControl = enabled;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionRippleControl, enabled ? 1 : 0);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryAngleSnap(out bool enabled)
        {
            enabled = cachedAngleSnap;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    bool parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetAngleSnapPayload(isWired, profId), true, out rx) &&
                        TryParseAngleSnapResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedAngleSnap = parsed;
                        enabled = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetAngleSnap(bool enabled)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetAngleSnapPayload(isWired, profId, enabled);
                    byte[] rxQuery = BuildGetAngleSnapPayload(isWired, profId);
                    if (ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        bool v;
                        return TryParseAngleSnapResponse(raw, out v) && v == enabled;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedAngleSnap = enabled;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionAngleSnap, enabled ? 1 : 0);
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool TryQueryDebounceTime(out int debounceMs)
        {
            debounceMs = cachedDebounceTimeMs;
            if (HardwareCommandBus.IsCommunicationPaused) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, false);
                    byte[] rx;
                    int parsed;
                    if (TryExecuteOnEndpoint(ep, BuildGetDebounceTimePayload(isWired, profId), true, out rx) &&
                        TryParseDebounceTimeResponse(rx, out parsed))
                    {
                        cachedControlEndpoint = ep;
                        cachedDebounceTimeMs = parsed;
                        debounceMs = parsed;
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool SetDebounceTime(int debounceMs)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || HardwareCommandBus.IsCommunicationPaused) return false;
            if (debounceMs < 0 || debounceMs > 50) return false;

            lock (hidLock)
            {
                List<HidDeviceDescriptor> endpoints = EnumerateControlEndpoints();
                if (endpoints == null || endpoints.Count == 0) return false;

                for (int i = 0; i < endpoints.Count; i++)
                {
                    HidDeviceDescriptor ep = endpoints[i];
                    bool isWired = (ep.ProductId == WiredProductId);
                    byte profId = EnsureProfileIdShortLived(ep, isWired, true);
                    byte[] tx = BuildSetDebounceTimePayload(isWired, profId, debounceMs);
                    byte[] rxQuery = BuildGetDebounceTimePayload(isWired, profId);
                    if (tx != null && ExecuteWriteAndVerify(ep, tx, rxQuery, delegate(byte[] raw) {
                        int v;
                        return TryParseDebounceTimeResponse(raw, out v) && v == debounceMs;
                    }))
                    {
                        cachedControlEndpoint = ep;
                        cachedDebounceTimeMs = debounceMs;
                        DriverStateStore.SaveCustomActionValue(CanonicalDeviceId, HardwareCommandBus.ActionDebounceTime, debounceMs);
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
