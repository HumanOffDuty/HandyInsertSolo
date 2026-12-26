using System;
using System.Globalization;

namespace HandyInsertSolo
{
    // None of the code in this file accesses Windows input, files or the clock.
    internal enum Signal
    {
        ButtonDown, ButtonUp, Recovered, SentUp, SentDown, UpFailed, DownFailed
    }

    internal enum Route { Pass, Suppress, Failed }

    internal static class InsertFilter
    {
        internal static bool Accept(ButtonChoice target, int key, int message, int flags, out bool down)
        {
            return PhysicalEdge(message, flags, out down) && key == target.Code;
        }

        internal static bool PhysicalEdge(int message, int flags, out bool down)
        {
            down = message == 0x100 || message == 0x104; // WM_KEYDOWN, WM_SYSKEYDOWN
            return (flags & (0x10 | 0x02)) == 0 &&
                   (down || message == 0x101 || message == 0x105);
        }

        // KBDLLHOOKSTRUCT.time has only the low 32 bits of system uptime.
        internal static long ExpandTime(uint stamp, long now)
        {
            return now + unchecked((int)(stamp - (uint)now));
        }
    }

    internal struct Entry
    {
        internal readonly Signal Kind;
        private readonly ButtonChoice button;
        private readonly DateTimeOffset utc;
        private readonly long tick;
        internal readonly int GapMs;

        internal Entry(ButtonChoice button, Signal kind, DateTimeOffset utcNow, long now, long? eventTick, int gapMs)
        {
            this.button = button;
            Kind = kind;
            tick = eventTick ?? now;
            utc = utcNow.AddMilliseconds(tick - now);
            GapMs = gapMs;
        }

        public override string ToString()
        {
            // Closed vocabulary. No window titles, key names from Windows or exception text.
            string label;
            switch (Kind)
            {
                case Signal.ButtonDown: label = "DOWN"; break;
                case Signal.ButtonUp: label = "UP"; break;
                case Signal.Recovered:
                    label = "RECOVERED gap=" + GapMs.ToString(CultureInfo.InvariantCulture) + "ms";
                    break;
                case Signal.SentUp: label = "SYNTHETIC UP"; break;
                case Signal.SentDown: label = "SYNTHETIC DOWN"; break;
                case Signal.UpFailed: label = "SYNTHETIC UP failed"; break;
                case Signal.DownFailed: label = "SYNTHETIC DOWN failed"; break;
                default: throw new ArgumentOutOfRangeException();
            }
            return string.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd'T'HH:mm:ss.fff'Z'} uptime={1}ms {2} {3}", utc.UtcDateTime, tick,
                button.Name.ToUpperInvariant(), label);
        }
    }

    internal struct Stroke
    {
        internal readonly ushort Scan;
        internal readonly bool Extended;

        internal Stroke(ushort scan, bool extended)
        {
            Scan = scan;
            Extended = extended;
        }
    }

    // One owner thread serializes physical edges, timeout and shutdown.
    internal sealed class InsertHold
    {
        private readonly Func<bool, ButtonChoice, Stroke, bool> send;
        private readonly Action<Signal, long?, int> record;
        private long? releasedAt;
        private Stroke stroke;
        private volatile SoloSettings settings;
        internal SoloSettings Settings { get { return settings; } }
        internal bool Held { get; private set; }
        internal bool Pending { get { return releasedAt.HasValue; } }

        internal InsertHold(SoloSettings initial, Func<bool, ButtonChoice, Stroke, bool> send,
                            Action<Signal, long?, int> record)
        {
            settings = initial;
            this.send = send;
            this.record = record;
        }

        // The input thread applies both fields only after the previous UP has been sent.
        internal bool TryConfigure(SoloSettings next)
        {
            if (Held) return false;
            settings = next;
            return true;
        }

        internal Route Insert(bool down, long time, Stroke physical)
        {
            record(down ? Signal.ButtonDown : Signal.ButtonUp, time, 0);
            if (!Held)
            {
                // Deliver the original physical DOWN. An orphan UP may belong to a
                // press that pre-dates the hook, so it must also go through.
                if (down)
                {
                    stroke = physical;
                    Held = true;
                }
                return Route.Pass;
            }
            if (!down)
            {
                if (!Pending) releasedAt = time;
                return Route.Suppress;
            }
            if (!Pending) return Route.Suppress; // Auto-repeat while held.
            if (WaitMs(time) != 0)
            {
                int gap = (int)Math.Max(0L, time - releasedAt.Value);
                releasedAt = null;
                record(Signal.Recovered, time, gap);
                return Route.Suppress;
            }

            // The next physical DOWN overtook the timer. Passing that DOWN here
            // could deliver it before the queued UP. Suppress it and queue both
            // edges in order, using each press's original extended flag.
            if (!Stop()) return Route.Failed;
            stroke = physical;
            return SetOutput(true) ? Route.Suppress : Route.Failed;
        }

        // -1 is INFINITE. The grace period includes the exact deadline.
        internal int WaitMs(long now)
        {
            if (!Pending) return -1;
            long age = Math.Max(0L, now - releasedAt.Value);
            int grace = settings.GraceMs;
            return age > grace ? 0 : grace + 1 - (int)age;
        }

        internal bool Advance(long now)
        {
            return WaitMs(now) != 0 || Stop();
        }

        internal bool Stop()
        {
            releasedAt = null;
            return !Held || SetOutput(false);
        }

        private bool SetOutput(bool down)
        {
            bool ok = send(down, settings.Button, stroke);
            if (ok) Held = down; // On failed UP we still owe a release.
            record(down ? (ok ? Signal.SentDown : Signal.DownFailed)
                        : (ok ? Signal.SentUp : Signal.UpFailed), null, 0);
            return ok;
        }
    }
}
