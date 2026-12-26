using System;
using System.Collections.Generic;

namespace HandyInsertSolo
{
    // Compiled with InsertHold.cs ONLY. There is no hook, native input or log file.
    internal sealed class FakeTests
    {
        private readonly InsertHold hold;
        private readonly List<Entry> events = new List<Entry>();
        private readonly List<int> gaps = new List<int>();
        // Uppercase edges passed through. Lowercase edges were injected.
        private string delivered = "";
        private string flags = "";
        private bool rejectDown, rejectUp;
        private long now;

        private FakeTests()
        {
            hold = new InsertHold(
                delegate(bool down, bool extended)
                {
                    if (down ? rejectDown : rejectUp) return false;
                    delivered += down ? "d" : "u";
                    flags += extended ? "E" : "K";
                    return true;
                },
                delegate(Signal kind, long? time, int gap)
                {
                    events.Add(new Entry(kind, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
                        .AddMilliseconds(now), now, time, gap));
                    if (kind == Signal.Recovered) gaps.Add(gap);
                });
        }

        private void Edge(bool down, long at, bool extended = true)
        {
            now = at;
            Route route = hold.Insert(down, at, extended);
            Check(route != Route.Failed, "unexpected rejection");
            if (route == Route.Pass) delivered += down ? "D" : "U";
        }

        private void Tick(long at)
        {
            now = at;
            Check(hold.Advance(at), "unexpected timeout failure");
        }

        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Failed: " + name);
        }

        private static void AllGaps()
        {
            for (int gap = 0; gap <= 1000; gap++)
            {
                foreach (bool timerFirst in new bool[] { true, false })
                {
                    FakeTests t = new FakeTests();
                    t.Edge(true, 5);
                    t.Edge(false, 10);
                    if (timerFirst) t.Tick(10 + gap);
                    t.Edge(true, 10 + gap);
                    t.Tick(5000);
                    Check(t.hold.Held && !t.hold.Pending, "new press held");
                    if (gap <= 200)
                    {
                        Check(t.delivered == "D" && t.gaps.Count == 1 && t.gaps[0] == gap,
                              "inclusive recovery at " + gap);
                    }
                    else
                    {
                        Check(t.delivered == (timerFirst ? "DuD" : "Dud") && t.gaps.Count == 0, "split at " + gap);
                    }
                    t.Edge(false, 5010);
                    t.Tick(5211);
                    Check(t.delivered == (gap <= 200 ? "Du" : timerFirst ? "DuDu" : "Dudu"), "final release");
                }
            }
        }

        private static void Sustained()
        {
            FakeTests t = new FakeTests();
            t.Edge(false, 0);
            Check(t.delivered == "U" && t.hold.WaitMs(0) == -1, "orphan up");
            t.Edge(true, 1);
            t.Edge(true, 410);
            t.Tick(90000);
            Check(t.delivered == "UD" && t.hold.Held, "repeat or long hold");
            t.Edge(false, 90100);
            t.Edge(false, 90200);
            t.Tick(90299);
            t.Tick(90300);
            Check(t.hold.WaitMs(90300) == 1 && t.delivered == "UD", "inclusive deadline");
            t.Tick(90301);
            t.Tick(100000);
            Check(t.delivered == "UDu" && !t.hold.Held && !t.hold.Pending, "duplicate up or timer");
            Check(t.events.Count == 6 && t.events[2].Kind == Signal.InsertDown, "raw repeats logged");
            Check(t.events[5].Kind == Signal.SentUp, "one synthetic up");
        }

        private static void SeveralGaps()
        {
            FakeTests t = new FakeTests();
            t.Edge(true, 0);
            t.Edge(false, 5);
            t.Edge(true, 42);
            t.Edge(false, 50);
            // Simulate a callback that was delivered late but stamped at exactly 200 ms.
            t.now = 270;
            Check(t.hold.Insert(true, 250, true) == Route.Suppress, "late callback");
            t.Tick(300);
            Check(t.delivered == "D" && t.gaps.Count == 2 && t.gaps[0] == 37 && t.gaps[1] == 200,
                  "independent gaps with no stale timeout");
            Check(t.events[0].ToString() == "2026-01-01T00:00:00.000Z uptime=0ms INSERT DOWN" &&
                  t.events[1].Kind == Signal.InsertUp &&
                  t.events[6].ToString() == "2026-01-01T00:00:00.250Z uptime=250ms INSERT RECOVERED gap=200ms",
                  "timestamp and gap log");
        }

        private static void LateOrder()
        {
            FakeTests t = new FakeTests();
            t.Edge(true, 0, false);
            t.Edge(false, 20, false);
            t.Edge(true, 221, true);
            t.Edge(false, 222, true);
            t.Tick(470);
            Check(t.delivered == "Dudu" && t.flags == "KEE", "keypad release before extended replay");
            Check(t.events[3].Kind == Signal.SentUp && t.events[4].Kind == Signal.SentDown, "UP then DOWN");
        }

        private static void Cleanup()
        {
            foreach (bool pending in new bool[] { true, false })
            {
                FakeTests t = new FakeTests();
                Check(t.hold.Stop() && t.delivered == "", "idle stop");
                t.Edge(true, 0);
                if (pending) t.Edge(false, 50);
                Check(t.hold.Stop() && t.hold.Stop(), "stop");
                t.Tick(500);
                Check(t.delivered == "Du" && !t.hold.Held && !t.hold.Pending, "immediate stop, exactly once");
            }
            FakeTests f = new FakeTests();
            f.Edge(true, 1);
            f.Edge(false, 2);
            f.rejectUp = true;
            Check(!f.hold.Advance(203) && f.hold.Held &&
                  f.events[2].Kind == Signal.UpFailed, "failed up");
            f.rejectUp = false;
            Check(f.hold.Stop() && !f.hold.Held && f.delivered == "Du", "retry release");
            FakeTests r = new FakeTests();
            r.Edge(true, 0);
            r.Edge(false, 1);
            r.rejectDown = true;
            Check(r.hold.Insert(true, 202, true) == Route.Failed && !r.hold.Held &&
                  r.events[4].Kind == Signal.DownFailed && r.delivered == "Du", "failed late replay");
        }

        private static void FilterAndWrap()
        {
            bool down;
            for (int key = 0; key < 256; key++)
                Check(InsertFilter.Accept(key, 0x100, 0, out down) == (key == 0x2D), "only Insert");
            Check(!InsertFilter.Accept(0x2D, 0x100, 0x10, out down) &&
                  !InsertFilter.Accept(0x2D, 0x101, 0x92, out down) &&
                  !InsertFilter.Accept(0x2D, 0x100, 2, out down) &&
                  !InsertFilter.Accept(0x2D, 0x102, 0, out down), "injected or unrelated message");
            Check(InsertFilter.Accept(0x2D, 0x104, 1, out down) && down &&
                  InsertFilter.Accept(0x2D, 0x105, 0x81, out down) && !down &&
                  InsertFilter.Accept(0x2D, 0x101, 0x80, out down) && !down, "normal and system edges");
            long wrap = 1L << 32;
            FakeTests t = new FakeTests();
            t.Edge(true, wrap - 500);
            t.Edge(false, InsertFilter.ExpandTime(0xFFFFFF9C, wrap + 5));
            t.Edge(true, InsertFilter.ExpandTime(100, wrap + 110));
            Check(t.delivered == "D" && t.gaps[0] == 200, "32-bit timestamp wrap");
        }

        private static int Main()
        {
            try
            {
                AllGaps();
                Console.WriteLine("PASS  2,002 gap cases (0..1,000 ms, timer before or after press)");
                Sustained();
                Console.WriteLine("PASS  sustained release, 200/201 ms boundary, repeats and orphan up");
                SeveralGaps();
                Console.WriteLine("PASS  consecutive gaps, delayed timestamp, event log format");
                LateOrder();
                Console.WriteLine("PASS  ordered late release and restart, extended and keypad Insert");
                Cleanup();
                Console.WriteLine("PASS  stop during hold/grace, idempotence and failed output");
                FilterAndWrap();
                Console.WriteLine("PASS  Insert filter, injection flags, system messages and timestamp wrap");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
