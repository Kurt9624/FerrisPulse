// ============================================================================
// 模块名称: UiTheme.cs
// 所属区域: UI/Theme (OpenMouse Control 三色主题引擎: Mono / OLED / Light)
// 核心职责:
//   复刻 OpenMouse Control (control.openmouse.app) 的三大精选主题色板（Mono / OLED / Light），
//   管理主题模式持久化 (HKCU\Software\FerrisPulse\UiThemeMode)、凹槽/键帽/微光层级令牌、
//   高对比度自适应强调色计算（支持默认跟随主题色与单设备自定义主题色联动）及主题切换事件。
// 依赖关系: Models.MouseBatteryInfo, Core.DeviceManager (纯 .NET 4.0)
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. [契约同步更新]: 任何 AI Agent 在修改色板、持久化键名或对比度算法时，【必须】同步更新上方说明。
// 2. [C# 5 兼容铁律]: 严禁使用 C# 6+ 语法（❌ 严禁 $"..." 插值，必须使用 string.Format 或 + 拼接）。
// 3. [编码格式锁定]: 本文件必须严格保存为【UTF-8 with BOM】编码。
// ============================================================================

using System;
using System.Drawing;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public enum UiThemeKind
    {
        Mono = 0,
        Oled = 1,
        Light = 2
    }

    public static class UiTheme
    {
        private const string RegKeyPath = @"Software\FerrisPulse";
        private const string RegValueName = "UiThemeMode";

        private static UiThemeKind currentTheme = UiThemeKind.Mono;

        public static UiThemeKind CurrentTheme
        {
            get { return currentTheme; }
        }

        public static bool IsLightMode
        {
            get { return currentTheme == UiThemeKind.Light; }
        }

        public static bool IsOledMode
        {
            get { return currentTheme == UiThemeKind.Oled; }
        }

        public static bool IsMonoMode
        {
            get { return currentTheme == UiThemeKind.Mono; }
        }

        public static event Action ThemeChanged;

        static UiTheme()
        {
            LoadFromRegistry();
        }

        public static string GetThemeDisplayName(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return "OLED";
            if (kind == UiThemeKind.Light) return "Light";
            return "Mono";
        }

        public static string GetThemeSlug(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return "oled";
            if (kind == UiThemeKind.Light) return "light";
            return "mono";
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
                            if (s == "light") currentTheme = UiThemeKind.Light;
                            else if (s == "oled") currentTheme = UiThemeKind.Oled;
                            else currentTheme = UiThemeKind.Mono;
                        }
                    }
                }
            }
            catch { }
        }

        public static void SetTheme(UiThemeKind kind, bool persist = true)
        {
            bool changed = (currentTheme != kind);
            currentTheme = kind;
            if (persist)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegKeyPath))
                    {
                        if (key != null)
                        {
                            key.SetValue(RegValueName, GetThemeSlug(kind), RegistryValueKind.String);
                        }
                    }
                }
                catch { }
            }
            if (changed && ThemeChanged != null)
            {
                try { ThemeChanged(); } catch { }
            }
        }

        public static void SetLightMode(bool light, bool persist = true)
        {
            SetTheme(light ? UiThemeKind.Light : UiThemeKind.Mono, persist);
        }

        public static UiThemeKind GetNextTheme(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Mono) return UiThemeKind.Oled;
            if (kind == UiThemeKind.Oled) return UiThemeKind.Light;
            return UiThemeKind.Mono;
        }

        // ---------------- Per-Theme Palette Helpers (for miniature theme tiles) ----------------
        public static Color GetSidebarBg(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(0, 0, 0);          // #000000
            if (kind == UiThemeKind.Light) return Color.FromArgb(251, 251, 249);   // #FBFBF9
            return Color.FromArgb(9, 9, 10);                                        // #09090A
        }

        public static Color GetBg(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(0, 0, 0);          // #000000
            if (kind == UiThemeKind.Light) return Color.FromArgb(242, 242, 239);   // #F2F2EF
            return Color.FromArgb(13, 13, 14);                                      // #0D0D0E
        }

        public static Color GetSurface(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(9, 9, 9);          // #090909
            if (kind == UiThemeKind.Light) return Color.FromArgb(255, 255, 255);   // #FFFFFF
            return Color.FromArgb(22, 22, 23);                                      // #161617
        }

        public static Color GetSurface2(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(20, 20, 20);       // #141414
            if (kind == UiThemeKind.Light) return Color.FromArgb(246, 246, 243);   // #F6F6F3
            return Color.FromArgb(31, 31, 33);                                      // #1F1F21
        }

        public static Color GetSurface3(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(29, 29, 29);       // #1D1D1D
            if (kind == UiThemeKind.Light) return Color.FromArgb(236, 236, 232);   // #ECECE8
            return Color.FromArgb(40, 40, 43);                                      // #28282B
        }

        public static Color GetWell(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(5, 5, 5);          // #050505
            if (kind == UiThemeKind.Light) return Color.FromArgb(231, 231, 226);   // #E7E7E2
            return Color.FromArgb(10, 10, 11);                                      // #0A0A0B
        }

        public static Color GetKey(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(26, 26, 26);       // #1A1A1A
            if (kind == UiThemeKind.Light) return Color.FromArgb(255, 255, 255);   // #FFFFFF
            return Color.FromArgb(37, 37, 40);                                      // #252528
        }

        public static Color GetBorder(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(28, 28, 28);       // #1C1C1C
            if (kind == UiThemeKind.Light) return Color.FromArgb(224, 224, 218);   // #E0E0DA
            return Color.FromArgb(35, 35, 38);                                      // #232326
        }

        public static Color GetBorderStrong(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(46, 46, 46);       // #2E2E2E
            if (kind == UiThemeKind.Light) return Color.FromArgb(204, 204, 196);   // #CCCCC4
            return Color.FromArgb(52, 52, 56);                                      // #343438
        }

        public static Color GetText(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(242, 242, 242);    // #F2F2F2
            if (kind == UiThemeKind.Light) return Color.FromArgb(23, 24, 26);      // #17181A
            return Color.FromArgb(241, 241, 243);                                   // #F1F1F3
        }

        public static Color GetMuted(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(184, 184, 184);    // #B8B8B8
            if (kind == UiThemeKind.Light) return Color.FromArgb(69, 72, 78);      // #45484E
            return Color.FromArgb(171, 171, 177);                                   // #ABABB1
        }

        public static Color GetFaint(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(140, 140, 140);    // #8C8C8C
            if (kind == UiThemeKind.Light) return Color.FromArgb(105, 109, 116);   // #696D74
            return Color.FromArgb(128, 128, 135);                                   // #808087
        }

        public static Color GetPrimary(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(238, 238, 238);    // #EEEEEE
            if (kind == UiThemeKind.Light) return Color.FromArgb(196, 88, 31);     // #C4581F
            return Color.FromArgb(241, 241, 243);                                   // #F1F1F3
        }

        public static Color GetOnPrimary(UiThemeKind kind)
        {
            if (kind == UiThemeKind.Oled) return Color.FromArgb(0, 0, 0);          // #000000
            if (kind == UiThemeKind.Light) return Color.FromArgb(255, 255, 255);   // #FFFFFF
            return Color.FromArgb(9, 9, 11);                                        // #09090B
        }

        // ---------------- Active Theme Surface Properties ----------------
        public static Color SidebarBg { get { return GetSidebarBg(currentTheme); } }
        public static Color Bg { get { return GetBg(currentTheme); } }
        public static Color Surface { get { return GetSurface(currentTheme); } }
        public static Color Surface2 { get { return GetSurface2(currentTheme); } }
        public static Color Surface3 { get { return GetSurface3(currentTheme); } }
        public static Color Well { get { return GetWell(currentTheme); } }
        public static Color Key { get { return GetKey(currentTheme); } }
        public static Color Border { get { return GetBorder(currentTheme); } }
        public static Color BorderStrong { get { return GetBorderStrong(currentTheme); } }

        // ---------------- Active Theme Top Sheen (Disabled on pure OLED) ----------------
        public static Color TopSheen
        {
            get
            {
                if (currentTheme == UiThemeKind.Oled) return Color.Transparent;
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(255, 255, 255);
                return Color.FromArgb(24, 255, 255, 255);
            }
        }

        // ---------------- Active Theme Typography ----------------
        public static Color Text { get { return GetText(currentTheme); } }
        public static Color Muted { get { return GetMuted(currentTheme); } }
        public static Color Faint { get { return GetFaint(currentTheme); } }

        // ---------------- Active Theme Primary Accent ----------------
        public static Color Primary { get { return GetPrimary(currentTheme); } }

        public static Color PrimaryHover
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(176, 76, 24);
                if (currentTheme == UiThemeKind.Oled) return Color.FromArgb(255, 255, 255);
                return Color.FromArgb(224, 224, 228);
            }
        }

        public static Color OnPrimary { get { return GetOnPrimary(currentTheme); } }

        // ---------------- Active Theme Semantic Status ----------------
        public static Color Ok
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(22, 128, 60);  // #16803C
                if (currentTheme == UiThemeKind.Oled) return Color.FromArgb(93, 222, 137);  // #5DDE89
                return Color.FromArgb(143, 216, 168);                                        // #8FD8A8
            }
        }

        public static Color OkBg
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(236, 250, 241);
                return Color.FromArgb(24, Ok.R, Ok.G, Ok.B);
            }
        }

        public static Color OkBorder
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(182, 232, 198);
                return Color.FromArgb(72, Ok.R, Ok.G, Ok.B);
            }
        }

        public static Color Warn
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(138, 90, 0);   // #8A5A00
                if (currentTheme == UiThemeKind.Oled) return Color.FromArgb(242, 184, 75);  // #F2B84B
                return Color.FromArgb(233, 196, 106);                                        // #E9C46A
            }
        }

        public static Color Err
        {
            get
            {
                if (currentTheme == UiThemeKind.Light) return Color.FromArgb(196, 43, 51);  // #C42B33
                if (currentTheme == UiThemeKind.Oled) return Color.FromArgb(255, 107, 107); // #FF6B6B
                return Color.FromArgb(255, 122, 122);                                        // #FF7A7A
            }
        }

        /// <summary>
        /// OpenMouse 强调色解析策略：
        /// 1. 若用户为当前设备手动设置了自定义主题色（如 #AEE9FF），优先同步该自定义色；
        /// 2. 否则严格遵循当前 Mono / OLED / Light 主题原生强调色。
        /// </summary>
        public static Color ResolveEffectiveAccent(MouseBatteryInfo dev)
        {
            if (dev != null && !string.IsNullOrEmpty(dev.CustomThemeColorHex))
            {
                Color userTheme;
                if (DeviceCapabilities.TryParseHexColor(dev.CustomThemeColorHex, out userTheme))
                {
                    return userTheme;
                }
            }
            return Primary;
        }

        public static bool HasCustomDeviceAccent(MouseBatteryInfo dev)
        {
            if (dev == null || string.IsNullOrEmpty(dev.CustomThemeColorHex)) return false;
            Color userTheme;
            return DeviceCapabilities.TryParseHexColor(dev.CustomThemeColorHex, out userTheme);
        }

        public static bool IsBrightColor(Color c)
        {
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 145.0;
        }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }

        /// <summary>
        /// 保证强调色在浅色卡片上也有清晰文字可读性；深色/OLED 模式下原样保留。
        /// </summary>
        public static Color GetReadableTextAccent(Color accent)
        {
            if (!IsLightMode) return accent;
            double lum = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B;
            if (lum > 145.0)
            {
                return Blend(accent, Color.FromArgb(23, 24, 26), 0.50f);
            }
            return accent;
        }
    }
}
