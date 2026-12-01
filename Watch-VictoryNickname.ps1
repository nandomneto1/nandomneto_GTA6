[CmdletBinding()]
param(
    [Parameter(Mandatory)][Diagnostics.Process]$GameProcess,
    [ValidateNotNullOrEmpty()][string]$Nickname = 'nandomneto'
)

$ErrorActionPreference = 'Stop'
if ($GameProcess.HasExited) { return }

if (-not ('VictoryProfile.WindowCaption' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace VictoryProfile {
    public static class WindowCaption {
        // Out-of-context accessibility events are delivered on this thread's Win32 message queue.
        private delegate void WinEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
        private delegate bool EnumWindow(IntPtr hwnd, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct Message {
            public IntPtr hwnd;
            public uint message;
            public UIntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x, y;
            public uint privateData;
        }

        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint which);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder buffer, int count);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint message, UIntPtr wParam, string text, uint flags, uint timeoutMs, out UIntPtr result);
        [DllImport("user32.dll", SetLastError=true)] private static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr[] handles, uint timeout, uint wakeMask, uint flags);
        [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message msg, IntPtr hwnd, uint first, uint last, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message msg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message msg);

        private const string Stock = "VIctory";
        private const string Counters = " | VIctory ";

        private static bool Match(IntPtr hwnd, uint pid, string nickname) {
            uint owner;
            GetWindowThreadProcessId(hwnd, out owner);
            if (owner != pid || GetAncestor(hwnd, 2) != hwnd || !IsWindowVisible(hwnd)) return false;

            // The renderer snapshots the base title once and appends a fresh counter suffix every second.
            // If its first snapshot wins the startup race, later name-change events preserve each new suffix.
            var buffer = new StringBuilder(1024);
            int count = GetWindowTextW(hwnd, buffer, buffer.Capacity);
            if (count == 0 || count == buffer.Capacity - 1) return false;
            string title = buffer.ToString();
            if (title == nickname) return true;
            string nextTitle;
            if (title == Stock || title == "Americas") {
                nextTitle = nickname;
            } else if (title.StartsWith("Americas" + Counters, StringComparison.Ordinal)) {
                nextTitle = nickname + " | " + title.Substring("Americas".Length + Counters.Length);
            } else if (title.StartsWith(Stock + Counters, StringComparison.Ordinal)) {
                nextTitle = nickname + " | " + title.Substring(Stock.Length + Counters.Length);
            } else if (title.StartsWith(nickname + Counters, StringComparison.Ordinal)) {
                nextTitle = nickname + " | " + title.Substring(nickname.Length + Counters.Length);
            } else {
                return title.StartsWith(nickname + " | ", StringComparison.Ordinal);
            }

            UIntPtr result;
            // WM_SETTEXT is marshalled by Windows. A stalled window may defer this attempt until the next check.
            return SendMessageTimeoutW(hwnd, 0x000C, UIntPtr.Zero, nextTitle,
                                       0x23, 100, out result) != IntPtr.Zero && result != UIntPtr.Zero;
        }

        public static void Watch(Process process, string nickname) {
            IntPtr[] handles = { process.Handle };
            uint pid = (uint)process.Id;
            IntPtr known = IntPtr.Zero;
            WinEvent changed = delegate(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time) {
                if (obj == 0 && child == 0 && hwnd != IntPtr.Zero && Match(hwnd, pid, nickname)) known = hwnd;
            };
            const uint show = 0x8002, name = 0x800C;
            IntPtr showHook = SetWinEventHook(show, show, IntPtr.Zero, changed, pid, 0, 0);
            IntPtr nameHook = SetWinEventHook(name, name, IntPtr.Zero, changed, pid, 0, 0);
            EnumWindow locate = delegate(IntPtr hwnd, IntPtr ignored) {
                if (!Match(hwnd, pid, nickname)) return true;
                known = hwnd;
                return false;
            };
            try {
                EnumWindows(locate, IntPtr.Zero);
                for (;;) {
                    uint interval = nameHook == IntPtr.Zero ? 200u : known == IntPtr.Zero ? 500u : 5000u;
                    uint wait = MsgWaitForMultipleObjectsEx(1, handles, interval, 0x04FF, 4);
                    if (wait == 0) return; // The exact process supplied by the launcher has exited.
                    if (wait == 0xFFFFFFFF) throw new Win32Exception(Marshal.GetLastWin32Error());
                    if (wait == 258) {
                        if (known == IntPtr.Zero || !Match(known, pid, nickname)) {
                            known = IntPtr.Zero;
                            EnumWindows(locate, IntPtr.Zero);
                        }
                    } else {
                        Message msg;
                        while (PeekMessageW(out msg, IntPtr.Zero, 0, 0, 1)) {
                            TranslateMessage(ref msg);
                            DispatchMessageW(ref msg);
                        }
                    }
                }
            } finally {
                if (nameHook != IntPtr.Zero) UnhookWinEvent(nameHook);
                if (showHook != IntPtr.Zero) UnhookWinEvent(showHook);
                GC.KeepAlive(changed);
            }
        }
    }
}
'@
}

[VictoryProfile.WindowCaption]::Watch($GameProcess, $Nickname)
