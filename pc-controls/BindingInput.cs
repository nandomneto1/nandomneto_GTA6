using System;

namespace VictoryInput
{
    // Events are delivered on the window's message thread, including focus changes.
    // The two physical Shift (or Ctrl) keys can hold one action independently.
    public sealed class BindingInput
    {
        struct ActionState
        {
            public int held, pending;
            public bool reported;
            double releaseAfter, pressAfter;

            public void Press() { if (held++ == 0) pending = Math.Min(2, pending + 1); }

            public bool Sample(double now, double minimum)
            {
                if (reported)
                {
                    if (now >= releaseAfter && (held == 0 || pending != 0))
                    {
                        reported = false;
                        pressAfter = now + 0.016;
                    }
                }
                else if (pending != 0 && now >= pressAfter)
                {
                    --pending;
                    reported = true;
                    releaseAfter = now + minimum;
                }
                return reported;
            }
        }

        readonly int[] assigned = new int[256];  // action index + 1, or zero
        readonly bool[] stock = new bool[256];
        readonly bool[] held = new bool[256], untilUp = new bool[256];
        readonly ActionState[] states = new ActionState[BindingProfile.Actions.Length];

        internal BindingInput(BindingProfile profile)
        {
            var defaults = BindingProfile.Defaults();
            foreach (GameAction action in Enum.GetValues(typeof(GameAction)))
                stock[defaults.KeyCode(action)] = true;
            Configure(profile);
        }

        internal void Configure(BindingProfile profile)
        {
            Clear();
            Array.Clear(assigned, 0, assigned.Length);
            foreach (GameAction action in Enum.GetValues(typeof(GameAction)))
            {
                int key = profile.KeyCode(action);
                if (key != 0) assigned[key] = (int)action + 1;
            }
        }

        internal void Clear()
        {
            for (int i = 0; i < held.Length; ++i)
            {
                if (held[i]) untilUp[i] = true;
                held[i] = false;
            }
            Array.Clear(states, 0, states.Length);
        }

        static int Modifier(int vk)
        {
            if (vk == 0xA0 || vk == 0xA1) return 16;
            if (vk == 0xA2 || vk == 0xA3) return 17;
            return vk;
        }

        // The renderer recognizes these letter positions independently of the host
        // keyboard layout. An AZERTY or QWERTZ user still binds the printed letter.
        static bool StockScan(int scan)
        {
            switch (scan)
            {
                case 0x10: case 0x11: case 0x12: case 0x15: case 0x17:
                case 0x1E: case 0x1F: case 0x20: case 0x21: case 0x23:
                case 0x24: case 0x25: case 0x26: case 0x2C: case 0x2D:
                case 0x2E: return true;
                default: return false;
            }
        }

        internal bool Event(int vk, int scan, bool down, bool accept)
        {
            if (vk <= 0 || vk >= 256) return false;
            int key = Modifier(vk), slot = assigned[key];
            bool mapped = slot != 0 || stock[key] || StockScan(scan);
            if (!down)
            {
                bool consumed = held[vk] || untilUp[vk];
                if (held[vk] && slot != 0) states[slot - 1].held--;
                held[vk] = untilUp[vk] = false;
                return accept && consumed && key != 16 && key != 17;
            }
            if (!accept || !mapped) return false;
            if (!held[vk] && !untilUp[vk])
            {
                held[vk] = true;
                if (slot != 0) states[slot - 1].Press();
            }
            // Windows must receive both halves of these modifiers for system
            // shortcuts (e.g. Ctrl+Shift+Esc). VIctory's fallback has neither.
            return key != 16 && key != 17;
        }

        bool Digital(GameAction action, double now)
        {
            return states[(int)action].Sample(now, action == GameAction.Map ? 0.100 : 0.032);
        }

        static readonly System.Collections.Generic.Dictionary<GameAction,ushort> masks =
            new System.Collections.Generic.Dictionary<GameAction,ushort> {
                { GameAction.DpadUp, 1 }, { GameAction.DpadDown, 2 },
                { GameAction.DpadLeft, 4 }, { GameAction.DpadRight, 8 },
                { GameAction.Pause, 0x0010 }, { GameAction.Map, 0x0020 },
                { GameAction.Sprint, 0x0040 }, { GameAction.LookBehind, 0x0080 },
                { GameAction.WeaponWheel, 0x0100 }, { GameAction.PreviousTab, 0x0100 },
                { GameAction.ActionRB, 0x0200 }, { GameAction.Jump, 0x1000 },
                { GameAction.Confirm, 0x1000 }, { GameAction.Crouch, 0x2000 },
                { GameAction.Back, 0x2000 }, { GameAction.ActionX, 0x4000 },
                { GameAction.Interact, 0x8000 }, { GameAction.AltInteract, 0x8000 }
            };

        int Axis(GameAction positive, GameAction negative)
        {
            return (states[(int)positive].held > 0 ? 1 : 0) - (states[(int)negative].held > 0 ? 1 : 0);
        }

        internal PadReport Apply(PadReport camera, double now)
        {
            int x = Axis(GameAction.MoveRight, GameAction.MoveLeft);
            int y = Axis(GameAction.MoveForward, GameAction.MoveBack);
            int radius = x != 0 && y != 0 ? 23170 : 32767;
            camera.LeftX = (short)(x * radius);
            camera.LeftY = (short)(y * radius);
            x = Axis(GameAction.CameraRight, GameAction.CameraLeft);
            y = Axis(GameAction.CameraUp, GameAction.CameraDown);
            radius = x != 0 && y != 0 ? 23170 : 32767;
            if (x != 0) camera.RightX = (short)(x * radius);
            if (y != 0) camera.RightY = (short)(y * radius);
            foreach (var button in masks)
                if (Digital(button.Key, now)) camera.Buttons |= button.Value;
            // Always advance both pulse states, even when the other input is held.
            camera.RightTrigger = (Digital(GameAction.Fire, now) | Digital(GameAction.AltFire, now)) ? (byte)255 : (byte)0;
            camera.LeftTrigger = (Digital(GameAction.Aim, now) | Digital(GameAction.AltAim, now)) ? (byte)255 : (byte)0;
            return camera;
        }

        static void Check(bool pass, string label)
        {
            if (!pass) throw new InvalidOperationException("Binding test failed: " + label);
        }

        static void Reject(string source)
        {
            try { BindingProfile.Parse(source); }
            catch (FormatException) { return; }
            throw new InvalidOperationException("Accepted invalid bindings");
        }

        public static void SelfTest()
        {
            var profile = BindingProfile.Defaults();
            string file = profile.Serialize();
            Check(BindingProfile.Parse(file).Serialize() == file, "round trip");
            Reject(file.Replace("Crouch=Ctrl", "Crouch=Shift"));
            Reject(file.Replace("Jump=Space", "Jump=F9"));
            Reject(file.Replace("Pause=Escape", ""));
            Reject(file + "Map=M");
            var input = new BindingInput(profile);
            var zero = new PadReport();
            Check(input.Event('F', 0, true, true), "consume F");
            Check(!input.Event('B', 0, true, true), "free key");
            Check(input.Apply(zero, 0).Buttons == 0x8000, "interact only");
            input.Event('F',0,false,true);
            Check(input.Apply(zero,0.05).Equals(zero), "release");
            input.Event('W',0,true,true);
            input.Event('D',0,true,true);
            var both = input.Apply(zero,0.1);
            Check(both.LeftX == 23170 && both.LeftY == 23170, "radial diagonal");
            input.Event('S',0,true,true);
            Check(input.Apply(zero,0.11).LeftY == 0, "opposite movement cancels");
            input.Event('I',0,true,true);
            Check(input.Apply(zero,0.12).RightY == 32767, "keyboard camera");
            input.Clear();
            Check(input.Apply(zero,0.13).Equals(zero), "neutral on focus loss");
            Check(!input.Event('D',0,true,false), "background untouched");
            input.Event('W',0,true,true);
            Check(input.Apply(zero,0.14).Equals(zero), "focus repeat quarantined");
            input.Event('W',0,false,false);
            input.Event('W',0,true,true);
            Check(input.Apply(zero,0.15).LeftY == 32767, "fresh press after focus loss");
            profile.Set("Interact", "MouseMiddle");
            profile.Set("Fire", "B");
            input.Configure(profile);
            Check(input.Apply(zero,0.16).Equals(zero), "profile change releases held inputs");
            Check(input.Event('F',0,true,true) && input.Apply(zero,0.17).Buttons == 0, "old fallback blocked");
            Check(input.Event(4,0,true,true) && input.Apply(zero,0.18).Buttons == 0x8000, "mouse to digital");
            input.Event(4,0,false,true);
            input.Event('B',0,true,true); input.Event('B',0,false,true);
            input.Event('B',0,true,true); input.Event('B',0,false,true);
            Check(input.Apply(zero,0.23).RightTrigger == 255, "short input delivered");
            Check(input.Apply(zero,0.28).RightTrigger == 0, "separate release between taps");
            Check(input.Apply(zero,0.29).RightTrigger == 0, "release spans at least one renderer poll");
            Check(input.Apply(zero,0.30).RightTrigger == 255, "second tap delivered");
            Check(input.Apply(zero,0.34).RightTrigger == 0, "second release");
            Check(!input.Event(9,0,true,false), "pass Alt+Tab");
            Check(!input.Event(0xA0,0,true,true), "forward modifier to Windows");
            input.Event(0xA1,0,true,true);
            input.Event(0xA0,0,false,true);
            Check(input.Apply(zero,0.4).Buttons == 0x0040, "right Shift remains down");
            input.Event(0xA1,0,false,true);
            Check(input.Apply(zero,0.45).Equals(zero), "both shifts released");
            foreach (GameAction action in Enum.GetValues(typeof(GameAction)))
            {
                var changed = BindingProfile.Defaults();
                var before = new BindingInput(changed);
                before.Event(changed.KeyCode(action),0,true,true);
                var expected = before.Apply(zero,0);
                Check(!expected.Equals(zero), action + " default reaches a controller output");
                changed.Set(action.ToString(),"MouseX2");
                var after = new BindingInput(changed);
                after.Event(6,0,true,true);
                Check(after.Apply(zero,0).Equals(expected), action + " rebound press");
                after.Event(6,0,false,true);
                Check(after.Apply(zero,0.2).Equals(zero), action + " rebound release");
            }
        }
    }
}
