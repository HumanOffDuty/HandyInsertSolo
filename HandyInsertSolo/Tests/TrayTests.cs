using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace HandyInsertSolo
{
    // Compiled INSTEAD of WindowsInput.cs. No hook or native keyboard API.
    internal enum Phase { Starting, Ready, Holding, Grace, Stopped }
    internal sealed class WindowsInput : IDisposable
    {
        internal int Starts, Stops;
        internal Phase State;
        internal string Error { get { return null; } }
        internal readonly ConcurrentQueue<Entry> Events = new ConcurrentQueue<Entry>();
        internal void Start() { Starts++; State = Phase.Ready; }
        internal void Stop() { Stops++; State = Phase.Stopped; }
        public void Dispose() {}
    }

    internal static class TrayTests
    {
        private static T Field<T>(MainForm form, string name)
        {
            return (T)typeof(MainForm).GetField(name,
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        [STAThread]
        private static int Main()
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                using (var signal = new System.Threading.AutoResetEvent(false))
                using (var input = new WindowsInput())
                using (var writer = new StringWriter())
                using (var form = new MainForm(input, signal, writer))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-16000, -16000);
                    form.ShowInTaskbar = false;
                    NotifyIcon tray = Field<NotifyIcon>(form, "tray");
                    ContextMenuStrip menu = tray.ContextMenuStrip;
                    int step = 0;
                    int ticks = 0;
                    using (var test = new Timer { Interval = 40 })
                    {
                        test.Tick += delegate
                        {
                            Check(++ticks < 100, "Timed out during tray test " + step);
                            switch (step)
                            {
                                case 0:
                                    if (input.Starts != 1 || !tray.Text.Contains("待機中")) return;
                                    Check(tray.Visible && form.Visible, "startup visibility");
                                    form.Close();
                                    Check(!form.Visible && !form.IsDisposed && input.Stops == 0 && tray.Visible,
                                        "close must hide without stopping");
                                    input.State = Phase.Holding;
                                    input.Events.Enqueue(new Entry(Signal.Recovered,
                                        DateTimeOffset.UtcNow, 100, 100, 42));
                                    break;
                                case 1:
                                    if (!tray.Text.Contains("押しています")) return;
                                    Check(writer.ToString().Contains("gap=42ms"), "hidden log drain");
                                    Check(Field<Label>(form, "last").Text == "42 ms", "hidden counter");
                                    Check(tray.Text.Contains("復旧 1回 / 42 ms"), "tray gap summary");
                                    menu.Items[2].PerformClick();
                                    Check(form.Visible && input.Starts == 1, "menu restore");
                                    form.Close();
                                    signal.Set();
                                    break;
                                case 2:
                                    if (!form.Visible) return;
                                    Check(input.Starts == 1 && input.Stops == 0, "launcher signal restore");
                                    form.WindowState = FormWindowState.Minimized;
                                    break;
                                case 3:
                                    Check(!form.Visible && tray.Visible && input.Stops == 0, "minimize to tray");
                                    menu.Items[2].PerformClick();
                                    Check(form.Visible && form.WindowState == FormWindowState.Normal, "restore minimized");
                                    form.Close();
                                    menu.Items[3].PerformClick();
                                    break;
                            }
                            step++;
                        };
                        try
                        {
                            test.Start();
                            Application.Run(form);
                            Check(step == 4 && input.Stops == 1 && !tray.Visible, "exit from hidden tray");
                        }
                        finally { form.Finish(); }
                    }
                }
                Console.WriteLine("PASS  close/minimize to tray, hidden updates, menu/launcher restore and explicit exit");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
