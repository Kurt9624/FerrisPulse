// ============================================================================
// 模块名称: Localization.cs
// 所属区域: Core (国际化双语词典中枢)
// 核心职责:
//   零依赖 C# 5.0 中英文双语管理引擎，支持运行时无重启瞬时切换「中文 / English」，
//   持久化至 HKCU\Software\FerrisPulse\UiLanguage，覆盖侧边栏、概览、性能调节
//   （含 Hyper Mode、Speed Click、Debounce Time、Motion Sync、Ripple Control、Angle Snap）、
//   游戏联动、界面设置及单游戏专属配置弹窗全部词条。
// 依赖关系: Core.ConfigManager, Forms.MainForm (纯 .NET 4.0)
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在新增词条或语言枚举时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值、?.、nameof、out var、=> 属性）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public enum AppLanguage
    {
        ZhCn = 0,
        EnUs = 1
    }

    public static class Localization
    {
        private const string RegKeyPath = @"Software\FerrisPulse";
        private const string RegValueName = "UiLanguage";

        private static AppLanguage currentLanguage = AppLanguage.ZhCn;
        private static readonly Dictionary<string, string> zhMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> enMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static AppLanguage CurrentLanguage
        {
            get { return currentLanguage; }
        }

        public static bool IsEnglish
        {
            get { return currentLanguage == AppLanguage.EnUs; }
        }

        public static event Action LanguageChanged;

        static Localization()
        {
            InitDictionary();
            LoadFromRegistry();
        }

        private static void Add(string key, string zh, string en)
        {
            zhMap[key] = zh;
            enMap[key] = en;
        }

        private static void InitDictionary()
        {
            // Sidebar & Navigation
            Add("nav.devices", "设备", "Devices");
            Add("nav.games", "游戏联动", "Game Link");
            Add("nav.settings", "界面设置", "Settings");
            Add("nav.your_devices", "你的设备", "YOUR DEVICES");
            Add("nav.no_devices", "未检测到设备", "No devices");
            Add("nav.theme_prefix", "主题 · ", "Theme · ");
            Add("nav.priority", "设备排序", "Device Order");
            Add("nav.add_device", "添加设备", "Add Device");
            Add("nav.about", "关于灵脉", "About");

            // Header & Sub-tabs
            Add("hdr.refresh", "立即刷新", "Refresh");
            Add("hdr.tray", "托盘", "Tray");
            Add("tab.overview", "概览", "Overview");
            Add("tab.performance", "性能调节", "Performance");
            Add("hdr.games_title", "游戏联动", "Game Link");
            Add("hdr.games_sub", "进入全屏游戏自动切换配置，切回桌面自动恢复默认档位", "Auto-apply profile in fullscreen games, restore on desktop");
            Add("hdr.settings_title", "界面设置", "Interface Settings");
            Add("hdr.settings_sub", "切换主题色板、语言、界面缩放与后台常规选项", "Switch theme palette, language, UI scale and preferences");

            // Performance Page
            Add("perf.title", "性能调节", "Performance");
            Add("perf.dpi", "DPI 档位", "DPI Stages");
            Add("perf.manage", "管理", "Manage");
            Add("perf.polling", "回报率", "Polling Rate");
            Add("perf.comp", "竞技模式", "Comp Mode");
            Add("perf.comp_off", "关闭", "Off");
            Add("perf.comp_on", "开启 (≥20K)", "On (≥20K)");
            Add("perf.lod", "静默高度", "LOD");
            Add("perf.hyper_title", "Hyper Mode", "Hyper Mode");
            Add("perf.hyper_sub", "启用传感器高速追踪模式，降低微动延迟", "Sensor high-speed tracking for lower latency");
            Add("perf.sc_title", "Speed Click", "Speed Click");
            Add("perf.sc_sub", "按键触发瞬时响应，降低点击延迟", "Instant switch actuation for minimal click latency");
            Add("perf.sc_slot1", "左键 / Slot 1", "L / Slot 1");
            Add("perf.sc_slot2", "右键 / Slot 2", "R / Slot 2");
            Add("perf.debounce_title", "Debounce Time", "Debounce Time");
            Add("perf.debounce_sub", "按键去抖延迟，越低触发越快，官方默认 4ms", "Click debounce delay; lower is faster, stock default 4ms");
            Add("perf.motion_title", "Motion Sync", "Motion Sync");
            Add("perf.motion_sub", "同步传感器采样与 USB 轮询周期，追踪更平滑", "Sync sensor reads to USB polling for smoother tracking");
            Add("perf.ripple_title", "Ripple Control", "Ripple Control");
            Add("perf.ripple_sub", "高 DPI 下抑制微抖与波纹，提升轨迹稳定性", "Suppress high-DPI micro-jitter for steadier tracking");
            Add("perf.angle_title", "Angle Snap", "Angle Snap");
            Add("perf.angle_sub", "水平与垂直移动直线修正，适合绘图与办公", "Straighten horizontal and vertical cursor paths");

            // Game Link Page
            Add("game.card_title", "全屏游戏自动优化", "Auto Game Profile");
            Add("game.card_sub", "进入游戏自动应用以下配置，退出后恢复默认", "Apply these settings in-game and restore on exit");
            Add("game.master_toggle", "全屏游戏自动优化", "Enable Auto Game Profile");
            Add("game.manage_fmt", "游戏管理 ({0}款)", "Manage Games ({0})");
            Add("game.dpi", "DPI", "DPI");
            Add("game.polling", "回报率", "Polling");
            Add("game.comp", "竞技模式", "Comp Mode");
            Add("game.hyper", "Hyper Mode", "Hyper Mode");
            Add("game.sc", "Speed Click", "Speed Click");
            Add("game.debounce", "Debounce Time", "Debounce Time");
            Add("game.motion", "Motion Sync", "Motion Sync");
            Add("game.ripple", "Ripple Control", "Ripple Control");
            Add("game.angle", "Angle Snap", "Angle Snap");
            Add("game.lod", "LOD", "LOD");
            Add("game.notify", "切换提醒", "Notify");
            Add("game.notify_osd", "OSD菜单", "OSD");
            Add("game.notify_toast", "系统通知", "Toast");
            Add("game.notify_chime", "柔和提示音", "Chime");
            Add("common.on", "开启", "On");
            Add("common.off", "关闭", "Off");
            Add("common.default", "默认", "Default");
            Add("common.follow_default", "跟随默认", "Follow Default");

            // Settings Page
            Add("set.theme_title", "主题外观", "Appearance");
            Add("set.lang_title", "界面语言", "Language");
            Add("set.lang_sub", "切换中文 / English 界面文案，立即生效", "Switch UI language between Chinese and English");
            Add("set.scale_title", "界面缩放", "UI Scale");
            Add("set.general_title", "常规与后台选项", "General & Background");
        }

        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string val;
            if (currentLanguage == AppLanguage.EnUs)
            {
                if (enMap.TryGetValue(key, out val)) return val;
                if (zhMap.TryGetValue(key, out val)) return val;
            }
            else
            {
                if (zhMap.TryGetValue(key, out val)) return val;
                if (enMap.TryGetValue(key, out val)) return val;
            }
            return key;
        }

        public static string T(string zh, string en)
        {
            return (currentLanguage == AppLanguage.EnUs) ? (en ?? zh ?? "") : (zh ?? en ?? "");
        }

        public static void LoadFromRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeyPath, false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue(RegValueName);
                        if (val != null)
                        {
                            string s = val.ToString().Trim().ToLowerInvariant();
                            if (s == "en" || s == "en-us" || s == "english")
                            {
                                currentLanguage = AppLanguage.EnUs;
                                return;
                            }
                            if (s == "zh" || s == "zh-cn" || s == "chinese")
                            {
                                currentLanguage = AppLanguage.ZhCn;
                                return;
                            }
                        }
                    }
                }
            }
            catch { }
            currentLanguage = AppLanguage.ZhCn;
        }

        public static void SetLanguage(AppLanguage lang, bool persist)
        {
            bool changed = (currentLanguage != lang);
            currentLanguage = lang;
            if (persist && !MainForm.DisableConfigSaveForTesting)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegKeyPath))
                    {
                        if (key != null)
                        {
                            key.SetValue(RegValueName, lang == AppLanguage.EnUs ? "en" : "zh", RegistryValueKind.String);
                        }
                    }
                }
                catch { }
            }
            if (changed)
            {
                Action handler = LanguageChanged;
                if (handler != null) handler();
            }
        }
    }
}
