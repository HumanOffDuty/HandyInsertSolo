using System;

namespace HandyInsertSolo
{
    internal enum DetectionState { Waiting, Pressed, Selected, Cancelled, Unsupported }

    // One foreground-only request. Only the input thread publishes a result.
    // The UI drops the request on cancel, focus loss or timeout.
    internal sealed class KeyDetection
    {
        internal const int TimeoutMs = 10000;
        private readonly IntPtr owner;
        private readonly int started;
        private int pressedCode;
        internal ButtonChoice Choice { get; private set; }
        internal volatile DetectionState State;

        internal KeyDetection(IntPtr owner, int now)
        {
            this.owner = owner;
            started = now;
        }

        internal bool Expired(int now)
        {
            return State == DetectionState.Waiting && unchecked((uint)(now - started)) >= TimeoutMs;
        }

        internal bool Consume(IntPtr foreground, int now, int key, int message, int flags)
        {
            bool down;
            if (foreground != owner || Expired(now) || !InsertFilter.PhysicalEdge(message, flags, out down))
                return false;
            if (State == DetectionState.Waiting)
            {
                if (!down) return false;
                Choice = ButtonChoice.FromCode(key);
                if (Choice == null && key != 0x1B) // Escape cancels on release.
                {
                    State = DetectionState.Unsupported;
                    return false;
                }
                pressedCode = key;
                State = DetectionState.Pressed;
                return true;
            }

            // Swallow only the matching repeats and release. They must never
            // start a recording, enter the grace period or reach the event log.
            if (State != DetectionState.Pressed || key != pressedCode) return false;
            if (!down)
                State = Choice == null ? DetectionState.Cancelled : DetectionState.Selected;
            return true;
        }
    }
}
