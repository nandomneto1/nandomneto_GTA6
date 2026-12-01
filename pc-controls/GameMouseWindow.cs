using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VictoryInput
{
    internal sealed partial class GameMouseWindow : NativeWindow, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)]
        struct RawHeader { public uint Type, Size; public IntPtr Device, WParam; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct RawMouse
        {
            [FieldOffset(0)] public ushort Flags;
            [FieldOffset(4)] public ushort ButtonFlags;
            [FieldOffset(12)] public int X;
            [FieldOffset(16)] public int Y;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MousePacket { public RawHeader Header; public RawMouse Mouse; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterRawInputDevices([In] RawDevice[] devices, uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        static extern uint GetRawInputData(IntPtr handle, uint command, out MousePacket packet, ref uint size, uint headerSize);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        delegate IntPtr KeyCallback(int code, IntPtr message, IntPtr key);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int kind, KeyCallback callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr key);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        readonly Process game;
        readonly VirtualGamepad pad;
        readonly MouseCamera camera;
        readonly string settingsPath;
        readonly EventWaitHandle stopRequested;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly uint headerSize = (uint)Marshal.SizeOf(typeof(RawHeader));
        static readonly uint packetSize = (uint)Marshal.SizeOf(typeof(MousePacket));
        static readonly uint deviceSize = (uint)Marshal.SizeOf(typeof(RawDevice));
        double lastTick, lastReport, lastWindowCheck, nextSettingsCheck;
        double lastMotionReport = Double.NegativeInfinity;
        bool pendingMotion;
        IntPtr gameWindow;
        bool subscribed, menuPaused;
        long packets, buttonTransitions;
        int peakStick;
        Exception error;

        GameMouseWindow(Process game, VirtualGamepad pad, double sensitivity, string settingsPath, string bindingsPath, EventWaitHandle stopRequested)
        {
            this.game = game;
            this.pad = pad;
            camera = new MouseCamera(sensitivity);
            this.settingsPath = String.IsNullOrEmpty(settingsPath) ? null : settingsPath;
            this.bindingsPath = Path.GetFullPath(bindingsPath);
            this.stopRequested = stopRequested;
        }

        void Start()
        {
            // A message-only Raw Input sink. Discard packets before reading their payload
            // whenever the exact game's top-level window does not own focus.
            CreateHandle(new CreateParams { Parent = new IntPtr(-3), Caption = "VIctory mouse input" });
            var device = new RawDevice { Page = 1, Usage = 2, Flags = 0x100, Target = Handle };
            if (!RegisterRawInputDevices(new[] { device }, 1, deviceSize))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot register the mouse Raw Input sink.");
            subscribed = true;
            game.Refresh();
            gameWindow = game.MainWindowHandle;
            InstallHooks();
            timer.Interval = 8;
            timer.Tick += Tick;
            timer.Start();
        }

        bool Focused()
        {
            var window = GetForegroundWindow();
            if (window == IntPtr.Zero || window != gameWindow) return false;
            uint process;
            GetWindowThreadProcessId(window, out process);
            return process == (uint)game.Id;
        }

        void SetInputActive(bool active)
        {
            if (camera.Active == active) return;
            camera.SetActive(active);
            pendingMotion = false;
            lastMotionReport = Double.NegativeInfinity;
            if (!active) { input.Clear(); pad.Set(new PadReport()); }
            Console.WriteLine("mouse_active={0}", active ? 1 : 0);
        }

        protected override void WndProc(ref Message message)
        {
            try
            {
                if (message.Msg == OpenEditorMessage) OpenEditor();
                if (message.Msg == BindingEdgeMessage)
                {
                    edgeQueued = false;
                    SetInputActive(Focused() && !menuPaused);
                    if (camera.Active) SendReport(clock.Elapsed.TotalSeconds, true);
                }
                if (message.Msg == 0x00FF && error == null) // WM_INPUT
                {
                    SetInputActive(Focused() && !menuPaused);
                    if (camera.Active)
                    {
                        uint size = packetSize;
                        MousePacket packet;
                        uint read = GetRawInputData(message.LParam, 0x10000003, out packet, ref size, headerSize);
                        if (read == packetSize && packet.Header.Type == 0)
                        {
                            // Absolute devices report desktop coordinates. Buttons arrive
                            // through the scoped mouse hook even on those devices.
                            bool relative = (packet.Mouse.Flags & 1) == 0;
                            double now = clock.Elapsed.TotalSeconds;
                            bool reversed = camera.Record(relative ? packet.Mouse.X : 0, relative ? packet.Mouse.Y : 0, 0, now);
                            packets++;
                            if (relative && (packet.Mouse.X != 0 || packet.Mouse.Y != 0))
                            {
                                pendingMotion = true;
                                SendReport(now, false, reversed);
                            }
                        }
                    }
                }
            }
            catch (Exception e) { Stop(e); }
            base.WndProc(ref message);
        }

        void Tick(object sender, EventArgs eventArgs)
        {
            try
            {
                if (stopRequested.WaitOne(0) || game.HasExited) { Stop(null); return; }
                double now = clock.Elapsed.TotalSeconds;
                if (now >= nextSettingsCheck)
                {
                    nextSettingsCheck = now + 1;
                    if (settingsPath != null) ReloadSensitivity();
                    ReloadBindings();
                }
                if (gameWindow == IntPtr.Zero || now - lastWindowCheck > 0.5)
                {
                    game.Refresh();
                    gameWindow = game.MainWindowHandle;
                    lastWindowCheck = now;
                }
                bool focused = Focused();
                SetInputActive(focused && !menuPaused);
                SendReport(now);
                if (now - lastReport >= 5)
                {
                    Console.WriteLine("focus={0} paused={1} packets={2} mouse_button_changes={3} peak_stick={4} LT={5} RT={6}",
                        focused ? 1 : 0, menuPaused ? 1 : 0, packets, buttonTransitions, peakStick, lastState.LeftTrigger, lastState.RightTrigger);
                    lastReport = now;
                    packets = buttonTransitions = 0;
                    peakStick = 0;
                }
            }
            catch (Exception e) { Stop(e); }
        }

        PadReport lastState;
        void SendReport(double now, bool keyOrButtonEdge = false, bool reversed = false)
        {
            // An idle timer tick must never delay the first mouse movement.
            // Measure velocity against actual motion publications, not keyboard
            // ticks. Batch subsequent HID movements at most once every 4 ms.
            double elapsed = now - (pendingMotion ? lastMotionReport : lastTick);
            if (!reversed && elapsed < (pendingMotion ? 0.004 : (keyOrButtonEdge ? 0 : 0.008))) return;
            var report = camera.Sample(now, Math.Min(elapsed, 0.016));
            if (pendingMotion) { lastMotionReport = now; pendingMotion = false; }
            if (camera.Active) report = input.Apply(report, now);
            pad.Set(report);
            lastState = report;
            lastTick = now;
            peakStick = Math.Max(peakStick, Math.Max(Math.Abs((int)report.RightX), Math.Abs((int)report.RightY)));
        }

        void ReloadBindings()
        {
            try
            {
                string text;
                using (var stream = new FileStream(bindingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length > 16384) return;
                    using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                }
                if (text == lastBindings) return;
                lastBindings = text;
                var next = BindingProfile.Parse(text);
                input.Configure(next);
                pad.Set(new PadReport());
                Console.WriteLine("bindings_loaded={0}", BindingProfile.Actions.Length);
            }
            catch (FormatException ex) { Console.Error.WriteLine("bindings_error=" + ex.Message); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void ReloadSensitivity()
        {
            try
            {
                using (var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length > 64) return;
                    using (var reader = new StreamReader(stream))
                    {
                        double value;
                        if (Double.TryParse(reader.ReadToEnd().Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                            && value >= 0.5 && value <= 5 && value != camera.Sensitivity)
                        {
                            camera.SetSensitivity(value);
                            Console.WriteLine("mouse_sensitivity={0}", value.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }
            }
            catch (IOException) { } // Accept the next complete save if an editor is replacing the file.
            catch (UnauthorizedAccessException) { }
        }

        void Stop(Exception cause)
        {
            if (error == null) error = cause;
            timer.Stop();
            Application.ExitThread();
        }

        public void Dispose()
        {
            if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) UnhookWindowsHookEx(keyHook);
            if (editor != null) editor.Dispose();
            timer.Stop();
            timer.Dispose();
            if (subscribed)
                RegisterRawInputDevices(new[] { new RawDevice { Page = 1, Usage = 2, Flags = 1 } }, 1, deviceSize);
            if (Handle != IntPtr.Zero) DestroyHandle();
        }

        internal static void Run(Process game, VirtualGamepad pad, double sensitivity, string settingsPath, string bindingsPath, EventWaitHandle stop)
        {
            using (var window = new GameMouseWindow(game, pad, sensitivity, settingsPath, bindingsPath, stop))
            {
                if (settingsPath != null) window.ReloadSensitivity();
                window.ReloadBindings();
                window.Start();
                Console.WriteLine("ready=1 pid={0} sensitivity={1} F1=pause F8=resume F9=controls", game.Id,
                    window.camera.Sensitivity.ToString(CultureInfo.InvariantCulture));
                Application.Run();
                if (window.error != null) throw new InvalidOperationException("Game mouse stopped.", window.error);
            }
        }
    }

    public static class GameMouse
    {
        public static void Run(int pid, string expectedExecutable, string library, double sensitivity, string settingsPath)
        {
            string folder = String.IsNullOrEmpty(settingsPath)
                ? Directory.GetParent(Path.GetDirectoryName(Path.GetFullPath(library))).FullName
                : Path.GetDirectoryName(Path.GetFullPath(settingsPath));
            Run(pid, expectedExecutable, library, sensitivity, settingsPath, Path.Combine(folder, "bindings.ini"));
        }

        public static void Run(int pid, string expectedExecutable, string library, double sensitivity, string settingsPath, string bindingsPath)
        {
            using (var game = Process.GetProcessById(pid))
            {
                if (!String.Equals(Path.GetFullPath(game.MainModule.FileName), Path.GetFullPath(expectedExecutable),
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The PID is not the game's expected private executable.");
                bool created;
                using (var owner = new Mutex(true, @"Local\VIctoryMouseCamera-" + pid.ToString(), out created))
                {
                    if (!created) throw new InvalidOperationException("This game already has a mouse helper.");
                    try
                    {
                        using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset,
                            @"Local\VIctoryMouseCameraStop-" + pid.ToString()))
                        using (var pad = new VirtualGamepad(library)) GameMouseWindow.Run(game, pad, sensitivity, settingsPath, bindingsPath, stop);
                    }
                    finally { owner.ReleaseMutex(); }
                }
            }
        }
    }
}
