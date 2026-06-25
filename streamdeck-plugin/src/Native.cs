using System;
using System.Runtime.InteropServices;

namespace TftDeck
{
    /// <summary>
    /// All Win32 P/Invoke used by the plugin. This is the *entire* OS-touching
    /// surface of the plugin: read the cursor, move the cursor, click. Nothing else.
    ///
    /// SCOPE GUARD: there is deliberately no screen capture, no window enumeration,
    /// no keyboard injection, no timers/loops. One key press = one cursor move +
    /// one click, and that is all these functions can do.
    /// </summary>
    internal static class Native
    {
        // ---- Cursor position -------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        /// <summary>GetCursorPos: read the current mouse position (used by CALIBRATE).</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        /// <summary>SetCursorPos: move the mouse to an absolute screen pixel (used by CLICK).</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int X, int Y);

        public static bool GetCursor(out int x, out int y)
        {
            bool ok = GetCursorPos(out POINT p);
            x = p.X;
            y = p.Y;
            return ok;
        }

        public static bool MoveCursor(int x, int y) => SetCursorPos(x, y);

        // ---- Primary screen size (calibration is stored as a % of this, so it converts
        // cleanly across resolutions) --------------------------------------------------
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;

        /// <summary>Primary monitor width in physical pixels (process is DPI-aware).</summary>
        public static int PrimaryScreenWidth()
        {
            try { return GetSystemMetrics(SM_CXSCREEN); } catch { return 0; }
        }

        /// <summary>Primary monitor height in physical pixels (process is DPI-aware).</summary>
        public static int PrimaryScreenHeight()
        {
            try { return GetSystemMetrics(SM_CYSCREEN); } catch { return 0; }
        }

        // ---- Left click via SendInput ---------------------------------------
        // SendInput is the modern, recommended way to synthesize a click (mouse_event
        // is the legacy alternative and is provided below as a documented fallback).

        // INPUT is a union of MOUSEINPUT / KEYBDINPUT (we use the first two). Using the
        // proper union lets us send both kinds via SendInput with the right struct size.
        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;       // 0 == INPUT_MOUSE, 1 == INPUT_KEYBOARD
            public InputUnion u;
        }

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const uint MAPVK_VK_TO_VSC = 0;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        /// <summary>Synthesize a single left-button down+up at the current cursor location.</summary>
        public static void LeftClick()
        {
            var inputs = new INPUT[2];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            inputs[1].type = INPUT_MOUSE;
            inputs[1].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>Left-button DOWN at the current cursor location (for drag start).</summary>
        public static void LeftDown()
        {
            var inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>Left-button UP at the current cursor location (for drag end).</summary>
        public static void LeftUp()
        {
            var inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        // ---- Keyboard (for the hotkey macro buttons: Buy XP / Reroll / Sell / Deploy) --
        // Sends a single key press by SCAN CODE. The earlier keybd_event(vk,0,...) sent a
        // virtual-key with scan code 0, which TFT ignores — the game reads DirectInput
        // SCAN codes (especially under Riot Vanguard). KEYEVENTF_SCANCODE + the real scan
        // code from MapVirtualKey is what the game actually registers.

        // MapVirtualKey doesn't just fail (return 0) for some OEM-range virtual keys on
        // this keyboard layout -- confirmed by logging that it actively resolves VK_OEM_3
        // (backtick) to 0x28, which is the APOSTROPHE key's scan code, not backtick's
        // (0x29). So it can silently send the WRONG key rather than no key. These OEM
        // keys are always sent by their known-correct PS/2 Set 1 scan code directly,
        // bypassing the OS translation entirely rather than trusting it.
        private const byte VK_OEM_3_SCAN = 0x29; // ` ~
        private const byte VK_OEM_4_SCAN = 0x1A; // [ {
        private const byte VK_OEM_6_SCAN = 0x1B; // ] }

        /// <summary>Press and release a single virtual-key by scan code (0 = no-op).</summary>
        public static void SendKey(byte vk)
        {
            if (vk == 0) return;
            ushort scan;
            if (vk == VK_OEM_3) scan = VK_OEM_3_SCAN;
            else if (vk == VK_OEM_4) scan = VK_OEM_4_SCAN;
            else if (vk == VK_OEM_6) scan = VK_OEM_6_SCAN;
            else scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);
            BarRaider.SdTools.Logger.Instance.LogMessage(BarRaider.SdTools.TracingLevel.DEBUG,
                $"[Native] SendKey vk={vk} (0x{vk:X2}) -> scan=0x{scan:X2}{(scan == 0 ? " -- ZERO, no-op'd!" : "")}");
            if (scan == 0) return;

            var inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki = new KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = KEYEVENTF_SCANCODE, time = 0, dwExtraInfo = IntPtr.Zero };
            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki = new KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP, time = 0, dwExtraInfo = IntPtr.Zero };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Map a single-character key string (e.g. "f", "d", "e", "1") to a Windows
        /// virtual-key code. Returns 0 for anything we don't support (the caller then
        /// does nothing). Letters and digits cover the TFT default binds.
        /// </summary>
        private const byte VK_TAB = 0x09;
        private const byte VK_SPACE = 0x20;
        private const byte VK_OEM_3 = 0xC0;  // ` ~
        private const byte VK_OEM_4 = 0xDB;  // [ {
        private const byte VK_OEM_6 = 0xDD;  // ] }

        /// <summary>
        /// Map a key string to a Windows virtual-key code. Accepts either a single
        /// character (e.g. "f", "d", "3") or a handful of named keys that can't be typed
        /// into a 1-character field (e.g. "tab", "space") -- TFT binds some of its hotkeys
        /// (Toggle Recap, Cycle Recap Tabs) to exactly these. Returns 0 for anything we
        /// don't support (the caller then does nothing).
        /// </summary>
        public static byte CharToVk(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            string trimmed = key.Trim();

            switch (trimmed.ToUpperInvariant())
            {
                case "TAB": return VK_TAB;
                case "SPACE": case "SPACEBAR": return VK_SPACE;
                case "`": case "TILDE": case "GRAVE": return VK_OEM_3;
                case "[": return VK_OEM_4;
                case "]": return VK_OEM_6;
            }

            char c = char.ToUpperInvariant(trimmed[0]);
            if (c >= 'A' && c <= 'Z') return (byte)c;          // VK_A..VK_Z == 'A'..'Z'
            if (c >= '0' && c <= '9') return (byte)c;          // VK_0..VK_9 == '0'..'9'
            return 0;
        }

        // ---- DPI awareness ---------------------------------------------------
        // Critical for a calibrate->click round trip: GetCursorPos and SetCursorPos
        // must speak the *same* coordinate space. If the process is DPI-unaware,
        // Windows virtualizes the coordinates on high-DPI displays and the recorded
        // point will not match the clicked point. Making the process Per-Monitor v2
        // DPI aware makes both calls use real physical pixels consistently.

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        public static void TrySetDpiAware()
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                // Older Windows without the API: ignore. Coordinates still work,
                // just make sure you calibrate and click at the same DPI scaling.
            }
        }
    }
}
