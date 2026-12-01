// ============================================================================
// 模块名称: GameProfile.cs
// 所属区域: Models (领域模型层)
// 核心职责:
//   电竞独立游戏专属硬件性能配置策略模型：
//   1. 记录指定游戏 EXE 的专属 DPI 档位（1~5 档，0 表示跟随主界面默认电竞 DPI）
//   2. 记录指定游戏 EXE 的专属回报率（125..8000 Hz，0 表示跟随主界面默认电竞回报率）
//   3. 记录可选的本地 EXE 绝对路径，协助离线状态下的高清图标精准提取
//   4. 记录游戏友好运行时名称 (FriendlyTitle，如 PUBG)，确保退出游戏后依然稳定展示
//   5. 提供高效紧凑的注册表字符串序列化 (ToConfigString/Parse) 与集合批量持久化
// 依赖关系: 无外部依赖，仅使用 System 与 System.Text
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改本文件逻辑、属性或序列化格式时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值，必须使用 string.Format 或 + 拼接）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text;

namespace RazerBatteryTray
{
    public class GameProfile
    {
        public string ProcessName { get; set; }
        public int CustomDpiStage { get; set; }
        public int CustomPollingRate { get; set; }
        // 专属竞技模式覆盖（旧配置兼容保留）：0 = 跟随默认，1 = 强制开启，-1 = 强制关闭
        public int CustomCompetitiveMode { get; set; }
        // 专属 Hyper Mode 覆盖：0 = 跟随默认，1 = 强制开启，-1 = 强制关闭
        public int CustomHyperMode { get; set; }
        // 专属 Speed Click 覆盖（左键 Slot 1 / 右键 Slot 2）：0 = 跟随默认，1 = 强制开启，-1 = 强制关闭
        public int CustomSpeedClickSlot1 { get; set; }
        public int CustomSpeedClickSlot2 { get; set; }
        // 专属按键去抖延迟覆盖 (ms)：-1 = 跟随默认，0/1/2/4/8 = 指定毫秒档位
        public int CustomDebounceTimeMs { get; set; }
        // 专属传感器调校开关覆盖：0 = 跟随默认，1 = 强制开启，-1 = 强制关闭
        public int CustomMotionSync { get; set; }
        public int CustomRippleControl { get; set; }
        public int CustomAngleSnap { get; set; }
        // 专属静默高度 (LOD) 覆盖，单位 0.1mm：0 = 跟随默认，7=0.7mm, 10=1mm, 20=2mm
        public int CustomLodTenthsMm { get; set; }
        public string ExePath { get; set; }
        public string FriendlyTitle { get; set; }

        public GameProfile()
        {
            this.ProcessName = "";
            this.CustomDpiStage = 0;
            this.CustomPollingRate = 0;
            this.CustomCompetitiveMode = 0;
            this.CustomHyperMode = 0;
            this.CustomSpeedClickSlot1 = 0;
            this.CustomSpeedClickSlot2 = 0;
            this.CustomDebounceTimeMs = -1;
            this.CustomMotionSync = 0;
            this.CustomRippleControl = 0;
            this.CustomAngleSnap = 0;
            this.CustomLodTenthsMm = 0;
            this.ExePath = "";
            this.FriendlyTitle = "";
        }

        public GameProfile(string processName) : this(processName, 0, 0, "", "")
        {
        }

        public GameProfile(string processName, int dpiStage, int pollingRate, string exePath)
            : this(processName, dpiStage, pollingRate, exePath, "")
        {
        }

        public GameProfile(string processName, int dpiStage, int pollingRate, string exePath, string friendlyTitle)
        {
            this.ProcessName = processName != null ? processName : "";
            this.CustomDpiStage = dpiStage;
            this.CustomPollingRate = pollingRate;
            this.CustomCompetitiveMode = 0;
            this.CustomHyperMode = 0;
            this.CustomSpeedClickSlot1 = 0;
            this.CustomSpeedClickSlot2 = 0;
            this.CustomDebounceTimeMs = -1;
            this.CustomMotionSync = 0;
            this.CustomRippleControl = 0;
            this.CustomAngleSnap = 0;
            this.CustomLodTenthsMm = 0;
            this.ExePath = exePath != null ? exePath : "";
            this.FriendlyTitle = friendlyTitle != null ? friendlyTitle : "";
        }

        public bool IsCustomConfigured
        {
            get
            {
                return CustomDpiStage > 0 || CustomPollingRate > 0 || CustomCompetitiveMode != 0 ||
                       CustomHyperMode != 0 || CustomSpeedClickSlot1 != 0 || CustomSpeedClickSlot2 != 0 ||
                       CustomDebounceTimeMs >= 0 || CustomMotionSync != 0 || CustomRippleControl != 0 ||
                       CustomAngleSnap != 0 || CustomLodTenthsMm > 0;
            }
        }

        public string ToConfigString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(ProcessName != null ? ProcessName.ToLowerInvariant() : "");
            sb.Append(":dpi=").Append(CustomDpiStage);
            sb.Append(",rate=").Append(CustomPollingRate);
            if (CustomCompetitiveMode != 0)
            {
                sb.Append(",comp=").Append(CustomCompetitiveMode > 0 ? 1 : -1);
            }
            if (CustomHyperMode != 0)
            {
                sb.Append(",hyper=").Append(CustomHyperMode > 0 ? 1 : -1);
            }
            if (CustomSpeedClickSlot1 != 0)
            {
                sb.Append(",sc1=").Append(CustomSpeedClickSlot1 > 0 ? 1 : -1);
            }
            if (CustomSpeedClickSlot2 != 0)
            {
                sb.Append(",sc2=").Append(CustomSpeedClickSlot2 > 0 ? 1 : -1);
            }
            if (CustomDebounceTimeMs >= 0)
            {
                sb.Append(",db=").Append(CustomDebounceTimeMs);
            }
            if (CustomMotionSync != 0)
            {
                sb.Append(",ms=").Append(CustomMotionSync > 0 ? 1 : -1);
            }
            if (CustomRippleControl != 0)
            {
                sb.Append(",rp=").Append(CustomRippleControl > 0 ? 1 : -1);
            }
            if (CustomAngleSnap != 0)
            {
                sb.Append(",as=").Append(CustomAngleSnap > 0 ? 1 : -1);
            }
            if (CustomLodTenthsMm > 0)
            {
                sb.Append(",lod=").Append(CustomLodTenthsMm);
            }
            if (!string.IsNullOrEmpty(ExePath))
            {
                try
                {
                    byte[] pathBytes = Encoding.UTF8.GetBytes(ExePath);
                    sb.Append(",path=").Append(Convert.ToBase64String(pathBytes));
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(FriendlyTitle))
            {
                try
                {
                    byte[] titleBytes = Encoding.UTF8.GetBytes(FriendlyTitle);
                    sb.Append(",title=").Append(Convert.ToBase64String(titleBytes));
                }
                catch { }
            }
            return sb.ToString();
        }

        public static GameProfile Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            int colonIdx = raw.IndexOf(':');
            if (colonIdx <= 0) return null;

            string pName = raw.Substring(0, colonIdx).Trim().ToLowerInvariant();
            string rest = raw.Substring(colonIdx + 1);
            int dpi = 0;
            int rate = 0;
            int comp = 0;
            int hyper = 0;
            int sc1 = 0;
            int sc2 = 0;
            int db = -1;
            int ms = 0;
            int rp = 0;
            int angSnap = 0;
            int lod = 0;
            string path = "";
            string title = "";

            string[] tokens = rest.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                if (tok.StartsWith("dpi=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(4), out v)) dpi = v;
                }
                else if (tok.StartsWith("rate=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(5), out v)) rate = v;
                }
                else if (tok.StartsWith("comp=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(5), out v))
                    {
                        comp = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("hyper=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(6), out v))
                    {
                        hyper = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("sc1=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(4), out v))
                    {
                        sc1 = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("sc2=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(4), out v))
                    {
                        sc2 = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("db=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(3), out v) && v >= 0 && v <= 50)
                    {
                        db = v;
                    }
                }
                else if (tok.StartsWith("ms=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(3), out v))
                    {
                        ms = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("rp=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(3), out v))
                    {
                        rp = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("as=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(3), out v))
                    {
                        angSnap = v > 0 ? 1 : (v < 0 ? -1 : 0);
                    }
                }
                else if (tok.StartsWith("lod=", StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(tok.Substring(4), out v) && v > 0 && v <= 30)
                    {
                        lod = v;
                    }
                }
                else if (tok.StartsWith("path=", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        byte[] pb = Convert.FromBase64String(tok.Substring(5));
                        path = Encoding.UTF8.GetString(pb);
                    }
                    catch { }
                }
                else if (tok.StartsWith("title=", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        byte[] tb = Convert.FromBase64String(tok.Substring(6));
                        title = Encoding.UTF8.GetString(tb);
                    }
                    catch { }
                }
            }

            GameProfile prof = new GameProfile(pName, dpi, rate, path, title);
            prof.CustomCompetitiveMode = comp;
            prof.CustomHyperMode = hyper;
            prof.CustomSpeedClickSlot1 = sc1;
            prof.CustomSpeedClickSlot2 = sc2;
            prof.CustomDebounceTimeMs = db;
            prof.CustomMotionSync = ms;
            prof.CustomRippleControl = rp;
            prof.CustomAngleSnap = angSnap;
            prof.CustomLodTenthsMm = lod;
            return prof;
        }

        public static string SerializeProfiles(Dictionary<string, GameProfile> profiles)
        {
            if (profiles == null || profiles.Count == 0) return "";
            List<string> list = new List<string>();
            foreach (var kvp in profiles)
            {
                if (kvp.Value != null && !string.IsNullOrEmpty(kvp.Key))
                {
                    list.Add(kvp.Value.ToConfigString());
                }
            }
            return string.Join(";", list.ToArray());
        }

        public static Dictionary<string, GameProfile> DeserializeProfiles(string raw)
        {
            var dict = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(raw)) return dict;

            string[] items = raw.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < items.Length; i++)
            {
                var p = Parse(items[i]);
                if (p != null && !string.IsNullOrEmpty(p.ProcessName))
                {
                    dict[p.ProcessName] = p;
                }
            }
            return dict;
        }
    }
}
