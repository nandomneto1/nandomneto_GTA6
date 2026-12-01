using System;
using System.Runtime.InteropServices;

namespace VictoryInput
{
    // The ViGEm XUSB_REPORT (XInput ordering and packing).
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PadReport : IEquatable<PadReport>
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;

        public bool Equals(PadReport other)
        {
            return Buttons == other.Buttons && LeftTrigger == other.LeftTrigger &&
                RightTrigger == other.RightTrigger && LeftX == other.LeftX && LeftY == other.LeftY &&
                RightX == other.RightX && RightY == other.RightY;
        }
    }

    public sealed class MouseCamera
    {
        // An isolated turn must span at least one guest read at 11 FPS.
        // Anchor the minimum to the start of a burst, so sustained sweeps
        // still stop 18 ms after their last count.
        const double MinimumBurst = 0.092;
        const double BurstGap = 0.032;
        const double PacketHold = 0.018;
        const double FullTurnCountsPerSecond = 1400;
        const double DeadZone = 0.25;
        public const double DefaultSensitivity = 2.4;
        public double Sensitivity { get; private set; }
        long deltaX, deltaY;
        double lastMotion, releaseAt;
        short lastX, lastY;
        bool motionPending;
        bool left, right;
        public bool Active { get; private set; }

        public MouseCamera(double sensitivity)
        {
            SetSensitivity(sensitivity);
        }

        public void SetSensitivity(double sensitivity)
        {
            if (!(sensitivity >= 0.5 && sensitivity <= 5.0))
                throw new ArgumentOutOfRangeException("sensitivity");
            Sensitivity = sensitivity;
        }

        public void SetActive(bool active)
        {
            if (Active == active) return;
            Active = active;
            deltaX = deltaY = 0;
            lastX = lastY = 0;
            motionPending = false;
            lastMotion = releaseAt = Double.NegativeInfinity;
            left = right = false;
        }

        public bool Record(int dx, int dy, ushort flags, double now)
        {
            if (!Active) return false;
            bool reverse = false;
            if (dx != 0 || dy != 0) {
                double priorX = motionPending ? deltaX : lastX;
                double priorY = motionPending ? deltaY : -lastY;
                reverse = now < releaseAt && dx * priorX + dy * priorY < 0;
                if (reverse || now >= releaseAt || now - lastMotion >= BurstGap) {
                    releaseAt = now + MinimumBurst;
                    deltaX = deltaY = 0;
                }
                if (Math.Sign(dx) == -Math.Sign(deltaX) && dx != 0) deltaX = 0;
                if (Math.Sign(dy) == -Math.Sign(deltaY) && dy != 0) deltaY = 0;
                deltaX += dx;
                deltaY += dy;
                lastMotion = now;
                releaseAt = Math.Max(releaseAt, now + PacketHold);
                motionPending = true;
            }
            if ((flags & 1) != 0) left = true;    // RI_MOUSE_LEFT_BUTTON_DOWN
            if ((flags & 2) != 0) left = false;
            if ((flags & 4) != 0) right = true;   // RI_MOUSE_RIGHT_BUTTON_DOWN
            if ((flags & 8) != 0) right = false;
            return reverse;
        }

        public PadReport Sample(double now, double elapsed)
        {
            var report = new PadReport();
            if (!Active) return report;
            report.LeftTrigger = right ? (byte)255 : (byte)0;
            report.RightTrigger = left ? (byte)255 : (byte)0;
            if (now >= releaseAt)
            {
                lastX = lastY = 0;
                motionPending = false;
                deltaX = deltaY = 0;
                return report;
            }
            if (!motionPending) {
                report.RightX = lastX;
                report.RightY = lastY;
                return report;
            }
            motionPending = false;
            // Bound the denominator on the first event after idle, and on two
            // adjacent message-loop callbacks. One count must stay controllable.
            double interval = Math.Max(0.004, Math.Min(elapsed, 0.016));
            double velocityX = deltaX / interval;
            double velocityY = -deltaY / interval; // XInput up is positive.
            deltaX = deltaY = 0;
            double speed = Math.Sqrt(velocityX * velocityX + velocityY * velocityY);
            if (speed == 0) { lastX = lastY = 0; return report; }
            double normal = Math.Min(1, speed * Sensitivity / FullTurnCountsPerSecond);
            double tilt = DeadZone + (1 - DeadZone) * Math.Pow(normal, 0.60);
            report.RightX = lastX = (short)Math.Round(32767 * tilt * velocityX / speed);
            report.RightY = lastY = (short)Math.Round(32767 * tilt * velocityY / speed);
            return report;
        }

        public static void SelfTest()
        {
            var camera = new MouseCamera(1);
            var neutral = new PadReport();
            camera.Record(50, 20, 1, 0.01);
            Check(camera.Sample(0.02, 0.01).Equals(neutral), "background input ignored");
            camera.SetActive(true);
            camera.Record(16, -10, 5, 0.02);
            var first = camera.Sample(0.025, 0.016);
            Check(first.RightX > 0 && first.RightY > 0, "right and up");
            Check(first.LeftTrigger == 255 && first.RightTrigger == 255, "two trigger presses");
            Check(first.LeftX == 0 && first.LeftY == 0 && first.Buttons == 0, "native keyboard left intact");
            Check(camera.Sample(0.03, 0.005).RightTrigger == 255, "held left button");
            camera.Record(0, 0, 2, 0.03);
            var held = camera.Sample(0.15, 0.12);
            Check(held.RightX == 0 && held.RightY == 0, "motion stops");
            Check(held.LeftTrigger == 255 && held.RightTrigger == 0, "right remains held");
            camera.Record(0, 0, 8, 0.16);
            Check(camera.Sample(0.17, 0.02).Equals(neutral), "release");
            camera.Record(-15000, 15000, 1, 0.17);
            var diagonal = camera.Sample(0.18, 0.01);
            double radius = Math.Sqrt((double)diagonal.RightX * diagonal.RightX + (double)diagonal.RightY * diagonal.RightY);
            Check(diagonal.RightX < 0 && diagonal.RightY < 0 && radius <= 32768, "diagonal saturation");
            camera.SetActive(false);
            Check(camera.Sample(0.19, 0.01).Equals(neutral), "focus loss neutralizes immediately");
            camera.SetActive(true);
            Check(camera.Sample(0.20, 0.01).Equals(neutral), "focus restoration has no stale state");
            var tuned = new MouseCamera(DefaultSensitivity);
            tuned.SetActive(true);
            tuned.Record(2, 0, 0, 0.01);
            short precise = tuned.Sample(0.016, 0.016).RightX;
            Check(precise > 17000 && precise < 20000, "two counts at 800 DPI give a controlled first sample");
            tuned.SetActive(false);
            tuned.SetActive(true);
            tuned.Record(12, 0, 0, 0.02);
            short medium = tuned.Sample(0.025, 0.016).RightX;
            Check(medium > 31000, "a brisk 800 DPI movement turns immediately");
            Check(tuned.Record(-2, 0, 0, 0.031), "reversal requests immediate publication");
            Check(tuned.Sample(0.041, 0.016).RightX < 0, "a two-count correction reverses on its first report");
            Check(tuned.Sample(0.121, 0.009).RightX < 0, "short turn spans a slow guest poll");
            Check(tuned.Sample(0.124, 0.009).Equals(neutral), "bounded release after a short turn");
            for (int i = 0; i <= 20; ++i) {
                double now = 0.2 + i * 0.008;
                tuned.Record(3, 0, 0, now);
                Check(tuned.Sample(now, 0.008).RightX > 0, "continuous sweep follows counts");
            }
            Check(tuned.Sample(0.379, 0.008).Equals(neutral), "long sweep ends on the short packet hold");
            tuned.Record(2, 0, 0, 0.4);
            tuned.Sample(0.4, 0.016);
            tuned.Record(2, 0, 0, 0.401);
            Check(tuned.Record(-2, 0, 0, 0.402), "opposite queued counts bypass coalescing");
            Check(tuned.Sample(0.402, 0.002).RightX < 0, "opposite queued counts cannot cancel new direction");
            tuned.SetActive(false);
            Check(tuned.Sample(0.405, 0.003).Equals(neutral), "focus loss cancels a pending burst");
            tuned.SetActive(true);
            tuned.SetSensitivity(0.5);
            tuned.Record(12, 0, 0, 0.51);
            Check(tuned.Sample(0.52, 0.016).RightX < medium, "live sensitivity applies to the next sample");
            Check(Marshal.SizeOf(typeof(PadReport)) == 12, "ViGEm report ABI");
        }

        static void Check(bool pass, string name)
        {
            if (!pass) throw new InvalidOperationException("Mouse camera test failed: " + name);
        }
    }
}
