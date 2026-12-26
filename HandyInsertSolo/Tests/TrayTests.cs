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
        internal int Starts, Stops, Changes;
        internal SoloSettings Active = SoloSettings.Default;
        internal volatile KeyDetection Detection;
        internal WindowsInput(SoloSettings initial) { Active = initial; }
        internal void Configure(SoloSettings next) { Changes++; Active = next; }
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
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ini");
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                using (var signal = new System.Threading.AutoResetEvent(false))
                using (var input = new WindowsInput(SoloSettings.Default))
                using (var writer = new StringWriter())
                using (var form = new MainForm(input, signal, path, null, writer))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-16000, -16000);
                    form.ShowInTaskbar = false;
                    NotifyIcon tray = Field<NotifyIcon>(form, "tray");
                    ContextMenuStrip menu = tray.ContextMenuStrip;
                    ComboBox key = Field<ComboBox>(form, "buttonPicker");
                    NumericUpDown grace = Field<NumericUpDown>(form, "graceEditor");
                    Button save = Field<Button>(form, "save");
                    Button detect = Field<Button>(form, "detect");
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
                                    Check(save.Enabled && grace.Value == 800 && key.SelectedItem == ButtonChoice.Insert &&
                                          tray.Text.Contains("Insert 800 ms"), "default controls");
                                    detect.PerformClick();
                                    Check(input.Detection != null && !save.Enabled && !key.Enabled &&
                                          !grace.Enabled && detect.Text == "キャンセル", "enter detection");
                                    detect.PerformClick();
                                    Check(input.Detection == null && key.SelectedItem == ButtonChoice.Insert, "cancel detection");
                                    detect.PerformClick();
                                    form.Close();
                                    Check(input.Detection == null, "hide cancels detection");
                                    Check(!form.Visible && !form.IsDisposed && input.Stops == 0 && tray.Visible,
                                        "close must hide without stopping");
                                    input.State = Phase.Holding;
                                    input.Events.Enqueue(new Entry(input.Active.Button, Signal.Recovered,
                                        DateTimeOffset.UtcNow, 100, 100, 42));
                                    break;
                                case 1:
                                    if (!tray.Text.Contains("押しています")) return;
                                    Check(writer.ToString().Contains("gap=42ms"), "hidden log drain");
                                    Check(Field<Label>(form, "last").Text == "42 ms", "hidden counter");
                                    Check(tray.Text.Contains("復旧 1回 / 42 ms"), "tray gap summary");
                                    Check(!save.Enabled && !detect.Enabled, "save and detection disabled while holding");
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
                                    menu.Items[3].PerformClick();
                                    Check(form.Visible && form.WindowState == FormWindowState.Normal, "restore minimized");
                                    grace.Value = 1750;
                                    input.State = Phase.Grace;
                                    break;
                                case 4:
                                    if (!tray.Text.Contains("解除待ち")) return;
                                    save.PerformClick();
                                    Check(!save.Enabled && !detect.Enabled && input.Changes == 0 && !File.Exists(path),
                                          "no save or detection during grace");
                                    input.State = Phase.Ready;
                                    break;
                                case 5:
                                    if (!save.Enabled) return;
                                    detect.PerformClick();
                                    Check(input.Detection.Consume(form.Handle, Environment.TickCount, 0x77, 0x100, 0),
                                          "F8 press captured");
                                    break;
                                case 6:
                                    if (!Field<Label>(form, "feedback").Text.Contains("離して")) return;
                                    Check(!save.Enabled && key.SelectedItem == ButtonChoice.Insert, "wait for release");
                                    Check(input.Detection.Consume(form.Handle, Environment.TickCount, 0x77, 0x101, 0x80),
                                          "F8 release captured");
                                    break;
                                case 7:
                                    if (!save.Enabled) return;
                                    Check(key.Text == "F8" && input.Active.Button == ButtonChoice.Insert &&
                                          grace.Value == 1750 && input.Changes == 0 && !File.Exists(path) &&
                                          !writer.ToString().Contains("F8"), "only edit the unsaved selection");
                                    save.PerformClick();
                                    Check(input.Changes == 1 && input.Starts == 1, "save without restart");
                                    break;
                                case 8:
                                    if (!save.Enabled) return;
                                    string warning;
                                    var loaded = SoloSettings.Load(path, out warning);
                                    Check(warning == null && loaded.Button.Name == "F8" && loaded.GraceMs == 1750,
                                          "saved fields");
                                    Check(Field<Label>(form, "activeButton").Text == "F8" &&
                                          Field<Label>(form, "activeGrace").Text.Contains("1750 ms") &&
                                          tray.Text.Contains("F8 1750 ms"), "updated labels and tray");
                                    Check(Field<Label>(form, "feedback").Text.Contains("保存しました"), "save feedback");
                                    using (FileStream locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                                    {
                                        grace.Value = 900;
                                        save.PerformClick();
                                        Check(input.Changes == 1 && input.Active.GraceMs == 1750 &&
                                              Field<Label>(form, "feedback").Text.Contains("保存できません"),
                                              "failed save leaves monitoring unchanged");
                                    }
                                    Check(SoloSettings.Load(path, out warning).GraceMs == 1750, "file survives failed save");
                                    form.Close();
                                    menu.Items[4].PerformClick();
                                    break;
                            }
                            step++;
                        };
                        try
                        {
                            test.Start();
                            Application.Run(form);
                            Check(step == 9 && input.Stops == 1 && !tray.Visible, "exit from hidden tray");
                        }
                        finally { form.Finish(); }
                    }
                }
                Console.WriteLine("PASS  close/minimize to tray, hidden updates, menu/launcher restore and explicit exit");
                Console.WriteLine("PASS  settings controls, save protection, live update, persistence and failed save");
                Console.WriteLine("PASS  detection UI, cancel, hide, preview, release and explicit save");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
            finally { File.Delete(path); }
        }
    }
}
