using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace VictoryInput
{
    internal sealed partial class GameMouseWindow
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        const int OpenEditorMessage = 0x8001;
        const int BindingEdgeMessage = 0x8002;
        KeyCallback keyFilter, mouseFilter;
        IntPtr keyHook, mouseHook;
        readonly BindingInput input = new BindingInput(BindingProfile.Defaults());
        readonly string bindingsPath;
        string lastBindings;
        Process editor;
        bool editorKeyDown, edgeQueued;
        static readonly IntPtr Consume = new IntPtr(1);

        void InstallHooks()
        {
            keyFilter = FilterGameplayKey;
            mouseFilter = FilterGameplayMouse;
            keyHook = SetWindowsHookExW(13, keyFilter, GetModuleHandle(null), 0);
            if (keyHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Keyboard bindings");
            mouseHook = SetWindowsHookExW(14, mouseFilter, GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Mouse bindings");
        }

        static bool SystemShortcut(int vk)
        {
            return GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0
                || (vk == 0x1B && GetAsyncKeyState(0x11) < 0);
        }

        void QueueBindingReport()
        {
            if (!edgeQueued) edgeQueued = PostMessage(Handle, BindingEdgeMessage, IntPtr.Zero, IntPtr.Zero);
        }

        IntPtr FilterGameplayKey(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int msg = message.ToInt32();
                bool down = msg == 0x100 || msg == 0x104;
                if (down || msg == 0x101 || msg == 0x105)
                {
                    int vk = Marshal.ReadInt32(data);
                    bool focused = Focused();
                    bool plain = focused && !SystemShortcut(vk) && (Marshal.ReadInt32(data, 8) & 0x20) == 0;
                    if (vk == 0x78)
                    {
                        bool consumed = editorKeyDown;
                        if (down && plain && !editorKeyDown)
                        {
                            editorKeyDown = true;
                            PostMessage(Handle, OpenEditorMessage, IntPtr.Zero, IntPtr.Zero);
                        }
                        if (!down) editorKeyDown = false;
                        if (plain && (down || consumed)) return Consume;
                    }
                    // F1 and F8 themselves still go to the renderer.
                    if (plain && down && vk == 0x70) menuPaused = true;
                    if (plain && down && vk == 0x77) menuPaused = false;
                    bool accepted = plain && !menuPaused;
                    bool consumedKey = input.Event(vk, Marshal.ReadInt32(data, 4), down, accepted);
                    if (accepted && (consumedKey || (vk >= 0xA0 && vk <= 0xA3))) QueueBindingReport();
                    if (consumedKey) return Consume;
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        IntPtr FilterGameplayMouse(int code, IntPtr message, IntPtr data)
        {
            int vk = 0;
            bool down = false;
            if (code >= 0)
            {
                switch (message.ToInt32())
                {
                    case 0x201: vk = 1; down = true; break;
                    case 0x202: vk = 1; break;
                    case 0x204: vk = 2; down = true; break;
                    case 0x205: vk = 2; break;
                    case 0x207: vk = 4; down = true; break;
                    case 0x208: vk = 4; break;
                    case 0x20B: case 0x20C:
                        vk = ((Marshal.ReadInt32(data, 8) >> 16) == 1) ? 5 : 6;
                        down = message.ToInt32() == 0x20B;
                        break;
                }
                if (vk != 0)
                {
                    bool accept = !menuPaused && Focused() && !SystemShortcut(vk);
                    if (accept) buttonTransitions++;
                    if (input.Event(vk, 0, down, accept)) { QueueBindingReport(); return Consume; }
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        void OpenEditor()
        {
            try
            {
                if (editor != null && !editor.HasExited)
                {
                    editor.Refresh();
                    if (editor.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindowAsync(editor.MainWindowHandle, 9);
                        SetForegroundWindow(editor.MainWindowHandle);
                    }
                    return;
                }
                if (editor != null) { editor.Dispose(); editor = null; }
                string folder = Path.GetDirectoryName(bindingsPath);
                editor = Process.Start(new ProcessStartInfo {
                    FileName = Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                    Arguments = "\"" + bindingsPath + "\"",
                    WorkingDirectory = folder, UseShellExecute = false
                });
                if (editor != null) AllowSetForegroundWindow(editor.Id);
            }
            catch (Exception ex) { Console.Error.WriteLine("controls_editor_error=" + ex.Message); }
        }
    }
}
