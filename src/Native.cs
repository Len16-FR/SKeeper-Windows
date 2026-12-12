using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SKeeper
{
    internal static class Native
    {
        public const int WM_HOTKEY = 0x0312;

        // Modificateurs de RegisterHotKey (Alt = 1, Ctrl = 2, Shift = 4, Win = 8 : mêmes valeurs que Settings).
        // MOD_NOREPEAT : maintenir la touche enfoncée ne déclenche qu'une seule capture.
        public const uint MOD_NOREPEAT = 0x4000;
        public const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        public static void EnablePerMonitorDpi()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)) == IntPtr.Zero)
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public Rectangle ToRectangle()
            {
                return Rectangle.FromLTRB(Left, Top, Right, Bottom);
            }
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint Msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out IntPtr lpdwResult);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int DWMWA_CLOAKED = 14;

        private const uint WM_NCHITTEST = 0x0084;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const int HTCAPTION = 2;
        private const int HTMINBUTTON = 8;
        private const int HTMAXBUTTON = 9;
        private const int HTCLOSE = 20;
        private const int HTSYSMENU = 3;

        private const int LVM_SETICONSPACING = 0x1035;

        // Fixe la taille d'une cellule (icône + libellé) d'un ListView en mode icônes.
        public static void SetListViewIconSpacing(IntPtr listViewHandle, int cx, int cy)
        {
            try
            {
                SendMessage(listViewHandle, LVM_SETICONSPACING, IntPtr.Zero, new IntPtr((cy << 16) | (cx & 0xFFFF)));
            }
            catch { }
        }

        public static Rectangle GetAccurateWindowBounds(IntPtr hWnd)
        {
            RECT r;
            if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) == 0)
            {
                Rectangle dwmRect = r.ToRectangle();
                if (dwmRect.Width > 0 && dwmRect.Height > 0) return dwmRect;
            }
            if (GetWindowRect(hWnd, out r))
            {
                return r.ToRectangle();
            }
            return Rectangle.Empty;
        }

        public static bool IsWindowCloaked(IntPtr hWnd)
        {
            int cloaked = 0;
            if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0)
            {
                return cloaked != 0;
            }
            return false;
        }

        // Une fenêtre de premier niveau et les zones (contrôles enfants) qu'elle contient.
        public sealed class WindowInfo
        {
            public IntPtr Handle;
            public Rectangle Bounds;
            public readonly List<Rectangle> Children = new List<Rectangle>();
        }

        // Vrai si le point est sur la barre de titre ou les boutons système de la fenêtre.
        // Le message est envoyé directement à la fenêtre (et non via WindowFromPoint,
        // qui renverrait l'overlay de capture puisqu'il recouvre tout l'écran).
        public static bool IsCaptionHit(IntPtr hWnd, Point pt)
        {
            try
            {
                IntPtr lParam = new IntPtr(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
                IntPtr hittestResult;
                IntPtr ok = SendMessageTimeout(
                    hWnd,
                    WM_NCHITTEST,
                    IntPtr.Zero,
                    lParam,
                    SMTO_ABORTIFHUNG,
                    50,
                    out hittestResult);

                if (ok == IntPtr.Zero) return false;

                int ht = unchecked((int)hittestResult.ToInt64());
                return ht == HTCAPTION || ht == HTSYSMENU || ht == HTMINBUTTON ||
                       ht == HTMAXBUTTON || ht == HTCLOSE;
            }
            catch
            {
                return false;
            }
        }

        // Fenêtres visibles de premier niveau, classées du premier plan vers l'arrière-plan
        // (ordre Z réel d'EnumWindows), chacune avec ses zones internes si demandé.
        public static List<WindowInfo> CollectWindows(bool includeChildren)
        {
            var windows = new List<WindowInfo>();

            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                if (IsWindowCloaked(hWnd)) return true;

                int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
                if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;

                // Fenêtres "transparentes aux clics" (overlays de jeu, etc.) : ignorées
                if ((exStyle & WS_EX_TRANSPARENT) != 0 && (exStyle & WS_EX_LAYERED) != 0) return true;

                Rectangle winRect = GetAccurateWindowBounds(hWnd);
                if (winRect.Width < 30 || winRect.Height < 30) return true;

                var info = new WindowInfo { Handle = hWnd, Bounds = winRect };
                if (includeChildren) CollectChildren(info);
                windows.Add(info);
                return true;
            }, IntPtr.Zero);

            return windows;
        }

        private static void CollectChildren(WindowInfo info)
        {
            Rectangle winRect = info.Bounds;
            var seen = new HashSet<Rectangle>();

            EnumChildWindows(info.Handle, (child, cp) =>
            {
                if (!IsWindowVisible(child)) return true;

                RECT cr;
                if (!GetWindowRect(child, out cr)) return true;

                Rectangle childRect = Rectangle.Intersect(winRect, cr.ToRectangle());
                if (childRect.Width < 20 || childRect.Height < 20) return true;

                // Un enfant qui couvre toute la fenêtre n'apporte rien par rapport à la fenêtre elle-même
                if (childRect.Width >= winRect.Width && childRect.Height >= winRect.Height) return true;

                if (seen.Add(childRect)) info.Children.Add(childRect);
                return true;
            }, IntPtr.Zero);
        }
    }
}

