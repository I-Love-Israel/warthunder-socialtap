using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WarThunderSocialTap
{
    /// <summary>
    /// Looks at the War Thunder window from the outside, the way the taskbar does: its title,
    /// whether it is in front, and when the keyboard/mouse was last used. Nothing is sent to the game.
    /// </summary>
    static class GameWindow
    {
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size; public uint Time; }
        delegate bool EnumProc(IntPtr window, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        /// <summary>Makes screen captures use real pixels instead of Windows' scaled-down ones (sharper text).</summary>
        public static void UseRealPixels()
        {
            try { SetProcessDPIAware(); } catch { }
        }

        public static bool IsGameTitle(string title)
        {
            return title != null && title.StartsWith("War Thunder (", StringComparison.Ordinal);
        }

        static string TitleOf(IntPtr window)
        {
            var text = new StringBuilder(300);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }

        /// <summary>The game window in front of everything else, or IntPtr.Zero.</summary>
        public static IntPtr Foreground()
        {
            IntPtr window = GetForegroundWindow();
            return IsGameTitle(TitleOf(window)) ? window : IntPtr.Zero;
        }

        public static bool IsForeground() { return Foreground() != IntPtr.Zero; }

        /// <summary>
        /// What the game says it is doing, from its window title:
        /// "" (hangar/menus), "In battle", "Loading", "Waiting for game", "Test Flight"... Null if the game has no window.
        /// </summary>
        public static string State()
        {
            string found = null;
            try
            {
                EnumWindows(delegate(IntPtr window, IntPtr param)
                {
                    if (!IsWindowVisible(window)) return true;
                    string title = TitleOf(window);
                    if (!IsGameTitle(title)) return true;
                    int dash = title.LastIndexOf(") - ", StringComparison.Ordinal);
                    found = dash >= 0 ? title.Substring(dash + 4).Trim() : "";
                    return false;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        /// <summary>Seconds since the keyboard or mouse was last touched (system-wide).</summary>
        public static double SecondsSinceInput()
        {
            try
            {
                var info = new LastInput();
                info.Size = (uint)Marshal.SizeOf(typeof(LastInput));
                if (!GetLastInputInfo(ref info)) return 0;
                return unchecked((uint)Environment.TickCount - info.Time) / 1000.0;
            }
            catch { return 0; }
        }
    }
}
