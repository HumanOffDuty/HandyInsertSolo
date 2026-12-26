using System;
using System.Collections.Generic;
using System.IO;

namespace HandyInsertSolo
{
    // No hook, native input or real settings/log file.
    internal sealed class FakeTests
    {
        private const int ExpectedGraceMs = 800;
        private readonly InsertHold hold;
        private readonly List<Entry> events = new List<Entry>();
        private readonly List<int> gaps = new List<int>();
        // Uppercase edges passed through. Lowercase edges were injected.
        private string delivered = "";
        private string flags = "";
        private ButtonChoice sentButton;
        private ushort sentScan;
        private bool rejectDown, rejectUp;
        private long now;

        private FakeTests()
        {
            hold = new InsertHold(SoloSettings.Default,
                delegate(bool down, ButtonChoice button, Stroke stroke)
                {
                    if (down ? rejectDown : rejectUp) return false;
                    sentButton = button;
                    sentScan = stroke.Scan;
                    delivered += down ? "d" : "u";
                    flags += stroke.Extended ? "E" : "K";
                    return true;
                },
                delegate(Signal kind, long? time, int gap)
                {
                    events.Add(new Entry(hold.Settings.Button, kind, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
                        .AddMilliseconds(now), now, time, gap));
                    if (kind == Signal.Recovered) gaps.Add(gap);
                });
        }

        private void Edge(bool down, long at, bool extended = true, ushort scan = 0x52)
        {
            now = at;
            Route route = hold.Insert(down, at, new Stroke(scan, extended));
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
                    if (gap <= ExpectedGraceMs)
                    {
                        Check(t.delivered == "D" && t.gaps.Count == 1 && t.gaps[0] == gap,
                              "inclusive recovery at " + gap);
                    }
                    else
                    {
                        Check(t.delivered == (timerFirst ? "DuD" : "Dud") && t.gaps.Count == 0, "split at " + gap);
                    }
                    t.Edge(false, 5010);
                    t.Tick(5010 + ExpectedGraceMs + 1);
                    Check(t.delivered == (gap <= ExpectedGraceMs ? "Du" : timerFirst ? "DuDu" : "Dudu"), "final release");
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
            long deadline = 90100 + ExpectedGraceMs;
            t.Tick(deadline - 1);
            t.Tick(deadline);
            Check(t.hold.WaitMs(deadline) == 1 && t.delivered == "UD", "inclusive deadline");
            t.Tick(deadline + 1);
            t.Tick(100000);
            Check(t.delivered == "UDu" && !t.hold.Held && !t.hold.Pending, "duplicate up or timer");
            Check(t.events.Count == 6 && t.events[2].Kind == Signal.ButtonDown, "raw repeats logged");
            Check(t.events[5].Kind == Signal.SentUp, "one synthetic up");
        }

        private static void SeveralGaps()
        {
            FakeTests t = new FakeTests();
            t.Edge(true, 0);
            t.Edge(false, 5);
            t.Edge(true, 42);
            t.Edge(false, 50);
            // The callback arrives late, but the event timestamp is exactly at the deadline.
            long deadline = 50 + ExpectedGraceMs;
            t.now = deadline + 20;
            Check(t.hold.Insert(true, deadline, new Stroke(0x52, true)) == Route.Suppress, "late callback");
            t.Tick(deadline + 50);
            Check(t.delivered == "D" && t.gaps.Count == 2 && t.gaps[0] == 37 && t.gaps[1] == ExpectedGraceMs,
                  "independent gaps with no stale timeout");
            Check(t.events[0].ToString() == "2026-01-01T00:00:00.000Z uptime=0ms INSERT DOWN" &&
                  t.events[1].Kind == Signal.ButtonUp &&
                  t.events[6].ToString() == "2026-01-01T00:00:00.850Z uptime=850ms INSERT RECOVERED gap=800ms",
                  "timestamp and gap log");
        }

        private static void RecordedGaps()
        {
            foreach (int[] gaps in new[] { new[] { 62, 31, 31, 422 }, new[] { 250, 31 } })
            {
                FakeTests t = new FakeTests();
                t.Edge(true, 0);
                long at = 1000;
                foreach (int gap in gaps)
                {
                    t.Edge(false, at);
                    t.Tick(at + gap);
                    t.Edge(true, at + gap);
                    at += gap + 32;
                }
                Check(t.delivered == "D" && t.gaps.Count == gaps.Length, "no split during recorded gaps");
                t.Edge(false, at);
                t.Tick(at + ExpectedGraceMs + 1);
                Check(t.delivered == "Du", "single final release after recorded gaps");
            }
        }

        private static void LateOrder()
        {
            FakeTests t = new FakeTests();
            t.Edge(true, 0, false);
            t.Edge(false, 20, false);
            long restart = 20 + ExpectedGraceMs + 1;
            t.Edge(true, restart, true);
            t.Edge(false, restart + 1, true);
            t.Tick(restart + 1 + ExpectedGraceMs + 1);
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
                t.Tick(50 + ExpectedGraceMs + 1);
                Check(t.delivered == "Du" && !t.hold.Held && !t.hold.Pending, "immediate stop, exactly once");
            }
            FakeTests f = new FakeTests();
            f.Edge(true, 1);
            f.Edge(false, 2);
            f.rejectUp = true;
            Check(!f.hold.Advance(2 + ExpectedGraceMs + 1) && f.hold.Held &&
                  f.events[2].Kind == Signal.UpFailed, "failed up");
            f.rejectUp = false;
            Check(f.hold.Stop() && !f.hold.Held && f.delivered == "Du", "retry release");
            FakeTests r = new FakeTests();
            r.Edge(true, 0);
            r.Edge(false, 1);
            r.rejectDown = true;
            Check(r.hold.Insert(true, 1 + ExpectedGraceMs + 1, new Stroke(0x52, true)) == Route.Failed && !r.hold.Held &&
                  r.events[4].Kind == Signal.DownFailed && r.delivered == "Du", "failed late replay");
        }

        private static void FilterAndWrap()
        {
            bool down;
            HashSet<int> codes = new HashSet<int>();
            foreach (ButtonChoice button in ButtonChoice.All)
            {
                int vk = button.Code;
                Check(codes.Add(vk), "unique button code");
                for (int key = 0; key < 256; key++)
                    Check(InsertFilter.Accept(button, key, 0x100, 0, out down) == (key == vk), "only selected key");
                Check(!InsertFilter.Accept(button, vk, 0x100, 0x10, out down) &&
                      !InsertFilter.Accept(button, vk, 0x101, 0x92, out down) &&
                      !InsertFilter.Accept(button, vk, 0x100, 2, out down) &&
                      !InsertFilter.Accept(button, vk, 0x102, 0, out down), "injected or unrelated message");
                Check(InsertFilter.Accept(button, vk, 0x104, 1, out down) && down &&
                      InsertFilter.Accept(button, vk, 0x105, 0x81, out down) && !down &&
                      InsertFilter.Accept(button, vk, 0x101, 0x80, out down) && !down, "normal and system edges");
            }
            long wrap = 1L << 32;
            FakeTests t = new FakeTests();
            t.Edge(true, wrap - 500);
            t.Edge(false, InsertFilter.ExpandTime(0xFFFFFF9C, wrap + 5));
            t.Edge(true, InsertFilter.ExpandTime(100, wrap + 110));
            Check(t.delivered == "D" && t.gaps[0] == 200, "32-bit timestamp wrap");
        }

        private static void Reconfigure()
        {
            ButtonChoice f8 = Array.Find(ButtonChoice.All, b => b.Name == "F8");
            Check(f8.Code == 0x77 && ButtonChoice.Insert.Code == 0x2D, "key codes");
            foreach (int delay in new[] { 0, 1, 200, 800, 906, 1734, 4063, SoloSettings.MaxGraceMs })
            {
                var next = new SoloSettings(f8, delay);
                FakeTests t = new FakeTests();
                t.Edge(true, 0);
                Check(!t.hold.TryConfigure(next), "blocked while held");
                t.Edge(false, 100);
                Check(!t.hold.TryConfigure(next), "blocked while pending");
                t.Tick(900);
                Check(t.hold.Held && t.hold.Settings == SoloSettings.Default, "old deadline intact");
                t.Tick(901);
                Check(t.sentButton == ButtonChoice.Insert && t.sentScan == 0x52, "release original key");
                Check(t.hold.TryConfigure(next), "idle change");
                t.Edge(true, 1000, false, 0x42);
                t.Edge(false, 1050);
                t.Tick(1050 + delay);
                t.Edge(true, 1050 + delay);
                t.Edge(false, 1060 + delay);
                t.Tick(1060 + 2 * delay);
                Check(t.hold.WaitMs(t.now) == 1 && t.gaps[0] == delay, "new inclusive boundary");
                t.Tick(t.now + 1);
                Check(t.sentButton == f8 && t.sentScan == 0x42 && t.flags == "EK" && t.delivered == "DuDu",
                      "release selected key with original scan code");
                Check(t.events[2].ToString().Contains("INSERT SYNTHETIC UP") &&
                      t.events[3].ToString().Contains("F8 DOWN") &&
                      t.events[8].ToString().Contains("F8 SYNTHETIC UP"), "event retains selected key");
            }
        }

        private static void SettingsFile()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ini");
            string warning;
            try
            {
                Check(SoloSettings.Load(path, out warning) == SoloSettings.Default && warning == null,
                      "first run");
                foreach (ButtonChoice button in ButtonChoice.All)
                {
                    var settings = new SoloSettings(button, 1734);
                    settings.Save(path);
                    var loaded = SoloSettings.Load(path, out warning);
                    Check(warning == null && loaded.Button == button && loaded.GraceMs == 1734, "settings round trip");
                }
                foreach (string invalid in new[] { "", "Button=F8", "Button=Ctrl+X\nGraceMs=1",
                    "Button=Insert\nGraceMs=-1", "Button=F1\nGraceMs=10001", "Button=F8\nGraceMs=abc" })
                {
                    File.WriteAllText(path, invalid);
                    Check(SoloSettings.Load(path, out warning) == SoloSettings.Default && warning != null,
                          "invalid settings");
                    Check(File.ReadAllText(path) == invalid, "invalid file preserved");
                }
            }
            finally { File.Delete(path); }
        }

        private static void DetectKey()
        {
            IntPtr form = new IntPtr(8);
            foreach (ButtonChoice key in ButtonChoice.All)
            {
                var request = new KeyDetection(form, 10);
                Check(!request.Consume(IntPtr.Zero, 11, key.Code, 0x100, 0), "requires foreground");
                Check(!request.Consume(form, 12, key.Code, 0x101, 0x80), "ignore orphan release");
                Check(!request.Consume(form, 13, key.Code, 0x100, 0x10) &&
                      !request.Consume(form, 14, key.Code, 0x104, 0x02), "ignore simulated input");
                Check(request.State == DetectionState.Waiting && request.Choice == null, "no false choice");
                Check(request.Consume(form, 15, key.Code, 0x100, 0) &&
                      request.Consume(form, 16, key.Code, 0x100, 0), "capture down and repeats");
                Check(!request.Consume(form, 17, 0x1B, 0x101, 0x80), "ignore another release");
                Check(request.State == DetectionState.Pressed && request.Choice == key, "show detected key");
                int release = 18 + KeyDetection.TimeoutMs;
                Check(!request.Expired(release) && request.Consume(form, release, key.Code, 0x101, 0x80) &&
                      request.State == DetectionState.Selected && request.Choice == key, "consume matching release");
                Check(!request.Consume(form, release + 1, key.Code, 0x100, 0), "one choice only");
            }
            var cancel = new KeyDetection(form, 0);
            Check(cancel.Consume(form, 1, 0x1B, 0x100, 0) && cancel.Consume(form, 2, 0x1B, 0x101, 0x80) &&
                  cancel.State == DetectionState.Cancelled && cancel.Choice == null, "Escape");
            var unsupported = new KeyDetection(form, 0);
            Check(!unsupported.Consume(form, 1, 0xA0, 0x100, 0) &&
                  unsupported.State == DetectionState.Unsupported && unsupported.Choice == null, "unsupported");
            int start = int.MaxValue - 50;
            var expired = new KeyDetection(form, start);
            int end = unchecked(start + KeyDetection.TimeoutMs);
            Check(!expired.Expired(end - 1) && expired.Expired(end) &&
                  !expired.Consume(form, end, 0x77, 0x100, 0), "timeout across tick wrap");
        }

        private static void PauseKey()
        {
            // P/B alone is VK_PAUSE. Ctrl+Break (VK_CANCEL) is a different shortcut.
            var form = new IntPtr(8);
            var request = new KeyDetection(form, 0);
            Check(request.Consume(form, 1, 0x13, 0x100, 0) &&
                  request.Consume(form, 8001, 0x13, 0x101, 0x80) &&
                  request.State == DetectionState.Selected && request.Choice.Name == "Pause",
                  "detect P/B as Pause");
            bool down;
            Check(!InsertFilter.Accept(request.Choice, 0x03, 0x100, 1, out down), "leave Ctrl+Break alone");

            var t = new FakeTests();
            Check(t.hold.TryConfigure(new SoloSettings(request.Choice, 800)), "select Pause");
            t.Edge(true, 0, false, 0x45);
            t.Edge(false, 8000, false, 0x45);
            t.Edge(true, 8422, false, 0x45);
            t.Edge(false, 9000, false, 0x45);
            t.Tick(9800);
            Check(t.delivered == "D" && t.gaps.Count == 1 && t.gaps[0] == 422, "recover Pause gap");
            t.Tick(9801);
            Check(t.delivered == "Du" && t.sentButton.Code == 0x13 && t.sentScan == 0x45 &&
                  t.flags == "K" && t.events[t.events.Count - 1].ToString().Contains("PAUSE SYNTHETIC UP"),
                  "release the original Pause key once");
        }

        private static int Main()
        {
            try
            {
                AllGaps();
                Console.WriteLine("PASS  2,002 gap cases (0..1,000 ms, timer before or after press)");
                Sustained();
                Console.WriteLine("PASS  sustained release, 800/801 ms boundary, repeats and orphan up");
                SeveralGaps();
                Console.WriteLine("PASS  consecutive gaps, delayed timestamp, event log format");
                RecordedGaps();
                Console.WriteLine("PASS  recorded gap sequences including 422 ms and 250 ms");
                LateOrder();
                Console.WriteLine("PASS  ordered late release and restart, extended and keypad Insert");
                Cleanup();
                Console.WriteLine("PASS  stop during hold/grace, idempotence and failed output");
                FilterAndWrap();
                Console.WriteLine("PASS  {0} button filters, injection flags, system messages and timestamp wrap", ButtonChoice.All.Length);
                Reconfigure();
                Console.WriteLine("PASS  idle-only changes, original scan codes, 0..10000 ms, per-button log");
                SettingsFile();
                Console.WriteLine("PASS  settings defaults, round trip, replacement and invalid files");
                DetectKey();
                Console.WriteLine("PASS  foreground detection, repeats, release, Escape, unsupported keys and timeout");
                PauseKey();
                Console.WriteLine("PASS  P/B detection as Pause, Ctrl+Break isolation, recovery and release");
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
