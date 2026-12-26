using System;
using System.Globalization;

namespace HandyInsertSolo
{
    // None of the code in this file accesses Windows input, files or the clock.
    internal enum Signal
    {
        InsertDown, InsertUp, Recovered, SentUp, SentDown, UpFailed, DownFailed
    }

    internal enum Route { Pass, Suppress, Failed }

    internal static class InsertFilter
    {
        internal const int VirtualKey = 0x2D;

        internal static bool Accept(int key, int message, int flags, out bool down)
        {
            down = message == 0x100 || message == 0x104; // WM_KEYDOWN, WM_SYSKEYDOWN
            return key == VirtualKey && (flags & (0x10 | 0x02)) == 0 &&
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
        private readonly DateTimeOffset utc;
        private readonly long tick;
        internal readonly int GapMs;

        internal Entry(Signal kind, DateTimeOffset utcNow, long now, long? eventTick, int gapMs)
        {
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
                case Signal.InsertDown: label = "INSERT DOWN"; break;
                case Signal.InsertUp: label = "INSERT UP"; break;
                case Signal.Recovered:
                    label = "INSERT RECOVERED gap=" + GapMs.ToString(CultureInfo.InvariantCulture) + "ms";
                    break;
                case Signal.SentUp: label = "INSERT SYNTHETIC UP"; break;
                case Signal.SentDown: label = "INSERT SYNTHETIC DOWN"; break;
                case Signal.UpFailed: label = "INSERT SYNTHETIC UP failed"; break;
                case Signal.DownFailed: label = "INSERT SYNTHETIC DOWN failed"; break;
                default: throw new ArgumentOutOfRangeException();
            }
            return string.Format(CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd'T'HH:mm:ss.fff'Z'} uptime={1}ms {2}", utc.UtcDateTime, tick, label);
        }
    }

    // One owner thread serializes physical edges, timeout and shutdown.
    internal sealed class InsertHold
    {
        internal const int GraceMs = 200;
        // Arguments are DOWN and extended-key flag. The output key is always Insert.
        private readonly Func<bool, bool, bool> sendInsert;
        private readonly Action<Signal, long?, int> record;
        private long? releasedAt;
        private bool extended;
        internal bool Held { get; private set; }
        internal bool Pending { get { return releasedAt.HasValue; } }

        internal InsertHold(Func<bool, bool, bool> sendInsert, Action<Signal, long?, int> record)
        {
            this.sendInsert = sendInsert;
            this.record = record;
        }

        internal Route Insert(bool down, long time, bool isExtended)
        {
            record(down ? Signal.InsertDown : Signal.InsertUp, time, 0);
            if (!Held)
            {
                // Deliver the original physical DOWN. An orphan UP may belong to a
                // press that pre-dates the hook, so it must also go through.
                if (down)
                {
                    extended = isExtended;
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
            extended = isExtended;
            return SetOutput(true) ? Route.Suppress : Route.Failed;
        }

        // -1 is INFINITE. The first expired integer millisecond is 201, not 200.
        internal int WaitMs(long now)
        {
            if (!Pending) return -1;
            long age = Math.Max(0L, now - releasedAt.Value);
            return age > GraceMs ? 0 : GraceMs + 1 - (int)age;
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
            bool ok = sendInsert(down, extended);
            if (ok) Held = down; // On failed UP we still owe a release.
            record(down ? (ok ? Signal.SentDown : Signal.DownFailed)
                        : (ok ? Signal.SentUp : Signal.UpFailed), null, 0);
            return ok;
        }
    }
}
