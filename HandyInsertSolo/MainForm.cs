using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using EventWaitHandle = System.Threading.EventWaitHandle;

namespace HandyInsertSolo
{
    internal sealed class MainForm : Form
    {
        private const string Title = "Handy Insert Solo";
        private const string LogName = "Insert-Solo.log";
        private const string RestoreEvent = @"Local\HandyInsertSolo.ShowWindow";
        private static readonly Color Ink = Color.FromArgb(24, 40, 61);
        private static readonly Color Muted = Color.FromArgb(79, 95, 114);
        private static readonly Color Blue = Color.FromArgb(29, 79, 165);
        private readonly WindowsInput input;
        private readonly EventWaitHandle restore;
        private readonly Timer refresh = new Timer { Interval = 60 };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem trayStatus = new ToolStripMenuItem { Enabled = false };
        private readonly Panel card;
        private readonly Label status, detail, count, last, logLabel, closeHint;
        private readonly Button stop;
        private TextWriter log;
        private int recovered;
        private bool logFailed, finished, exiting, started, restoring;
        private Phase displayed;

        internal MainForm(WindowsInput input, EventWaitHandle restore, TextWriter log = null)
        {
            this.input = input;
            this.restore = restore;
            this.log = log;
            Text = Title;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(464, 352);

            Caption(this, "Insert", 22, 12, 93, 46, 21, Ink, true);
            Label badge = Caption(this, "単独モード", 122, 22, 90, 28, 10, Blue, true);
            badge.BackColor = Color.FromArgb(230, 240, 255);
            badge.TextAlign = ContentAlignment.MiddleCenter;
            Caption(this, "解除までの猶予  " + InsertHold.GraceMs + " ms", 244, 19, 196, 34, 10, Muted, false)
                .TextAlign = ContentAlignment.MiddleRight;
            card = new Panel { Bounds = new Rectangle(24, 68, 416, 99),
                               BackColor = Color.FromArgb(242, 246, 250) };
            Controls.Add(card);
            status = Caption(card, "起動中", 14, 10, 390, 36, 15, Ink, true);
            detail = Caption(card, "ログを開いています。", 15, 44, 386, 46, 10, Ink, false);
            Caption(this, "復旧回数", 23, 179, 202, 24, 10, Muted, false);
            Caption(this, "直近の途切れ", 243, 179, 196, 24, 10, Muted, false);
            count = Caption(this, "0", 22, 201, 203, 36, 16, Ink, true);
            last = Caption(this, "\u2014", 242, 201, 197, 36, 16, Ink, true);
            Controls.Add(new Panel { Bounds = new Rectangle(24, 248, 416, 1),
                                     BackColor = Color.FromArgb(219, 227, 235) });
            closeHint = Caption(this, "「×」でタスクトレイに格納", 23, 264, 269, 26, 10, Ink, false);
            logLabel = Caption(this, "ログ   " + LogName, 23, 290, 269, 26, 9, Muted, false);
            stop = new Button {
                Text = "アプリを終了", Bounds = new Rectangle(302, 270, 138, 46),
                Font = new Font("Yu Gothic UI", 10, FontStyle.Bold), FlatStyle = FlatStyle.Flat,
                BackColor = Blue, ForeColor = Color.White, UseVisualStyleBackColor = false
            };
            stop.FlatAppearance.BorderSize = 0;
            stop.Click += delegate { RequestExit(); };
            Controls.Add(stop);
            trayStatus.Text = Title + "  /  起動中";
            menu.Items.Add(trayStatus);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("ウィンドウを表示", null, delegate { RestoreWindow(); });
            menu.Items.Add("終了", null, delegate { RequestExit(); });
            tray.ContextMenuStrip = menu;
            tray.Icon = Icon;
            tray.Text = trayStatus.Text;
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) RestoreWindow();
            };
            refresh.Tick += delegate { RefreshState(); };
        }

        private void RestoreWindow()
        {
            if (exiting || restoring) return;
            // The native window can still be iconic while hidden. Show it before
            // normalizing, without treating the intermediate resize as a new hide.
            restoring = true;
            try
            {
                if (!Visible) Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
            }
            finally { restoring = false; }
        }

        private void RequestExit()
        {
            exiting = true;
            Close();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (started && !finished && !exiting && !restoring && WindowState == FormWindowState.Minimized)
                Hide();
        }

        private static Label Caption(Control parent, string text, int x, int y, int w, int h,
                                     float points, Color color, bool bold)
        {
            Label label = new Label {
                Text = text, Bounds = new Rectangle(x, y, w, h), TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Yu Gothic UI", points, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color, UseMnemonic = false
            };
            parent.Controls.Add(label);
            return label;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (started || finished) return;
            started = true;
            tray.Visible = true;
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LogName);
            try
            {
                if (log == null)
                    log = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write,
                        FileShare.Read), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                logFailed = true;
                RefreshState();
                return;
            }
            input.Start();
            refresh.Start();
        }

        private void Drain()
        {
            if (logFailed || log == null || input.Events.IsEmpty) return;
            try
            {
                Entry entry;
                while (input.Events.TryDequeue(out entry))
                {
                    log.WriteLine(entry.ToString());
                    if (entry.Kind == Signal.Recovered)
                    {
                        count.Text = (++recovered).ToString();
                        last.Text = entry.GapMs + " ms";
                        UpdateTray();
                    }
                }
                log.Flush();
            }
            catch (Exception) { logFailed = true; }
        }

        private void RefreshState()
        {
            if (restore.WaitOne(0)) RestoreWindow();
            Drain();
            Phase state = logFailed ? Phase.Stopped : input.State;
            if (state == displayed) return;
            displayed = state;
            switch (state)
            {
                case Phase.Ready:
                    ShowStatus("待機中", "Handy のショートカットを Insert に設定して使います。",
                        Color.FromArgb(230, 247, 240), Color.FromArgb(10, 102, 73));
                    break;
                case Phase.Holding:
                    ShowStatus("Insert を押しています", "キーを離すと、解除までの猶予時間が始まります。",
                        Color.FromArgb(230, 240, 255), Blue);
                    break;
                case Phase.Grace:
                    ShowStatus("解除待ち", InsertHold.GraceMs + " ms 以内に押し直すと、押した状態が続きます。",
                        Color.FromArgb(255, 244, 220), Color.FromArgb(137, 79, 4));
                    break;
                case Phase.Stopped:
                    Finish();
                    ShowStatus("停止中", Warning() ?? "Insert の監視を終了しました。",
                        Color.FromArgb(255, 235, 235), Color.FromArgb(162, 35, 43));
                    if (logFailed) logLabel.Text = "ログ書き込み不可   " + LogName;
                    closeHint.Text = "閉じてから再起動してください";
                    stop.Text = "閉じる";
                    RestoreWindow();
                    break;
            }
        }

        private void ShowStatus(string heading, string description, Color background, Color color)
        {
            card.BackColor = background;
            status.ForeColor = color;
            status.Text = heading;
            detail.Text = description;
            Text = Title + "  -  " + heading;
            UpdateTray();
        }

        private void UpdateTray()
        {
            if (finished) return;
            string summary = Title + " / " + status.Text;
            if (recovered > 0) summary += "  復旧 " + count.Text + "回 / " + last.Text;
            trayStatus.Text = summary;
            tray.Text = summary;
        }

        private string Warning()
        {
            return input.Error ?? (logFailed ? "ログに書き込めません。フォルダーの権限と空き容量を確認してください。" : null);
        }

        internal void Finish()
        {
            if (finished) return;
            finished = true;
            refresh.Stop();
            input.Stop(); // Join after unhook and Insert up, before the last log flush.
            Drain();
            try { if (log != null) log.Dispose(); }
            catch (Exception) { logFailed = true; }
            refresh.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Hide only on an ordinary close. Windows logoff/shutdown must run cleanup.
            if (e.CloseReason == CloseReason.UserClosing && !exiting && !finished)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            bool alreadyStopped = finished;
            Finish();
            if (!alreadyStopped && e.CloseReason == CloseReason.UserClosing && Warning() != null)
                MessageBox.Show(Warning(), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            base.OnFormClosing(e);
        }

        [STAThread]
        private static void Main()
        {
            bool first;
            // Share the original bridge's mutex so that both cannot hook Insert.
            using (var instance = new System.Threading.Mutex(true, @"Local\HandyInsert.InsertToF8", out first))
            {
                if (!first)
                {
                    try
                    {
                        using (var signal = EventWaitHandle.OpenExisting(RestoreEvent)) signal.Set();
                    }
                    catch (System.Threading.WaitHandleCannotBeOpenedException)
                    {
                        MessageBox.Show("先に起動した Handy Insert を終了してください。F8 版とは同時に使えません。", Title);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        MessageBox.Show("起動中のアプリをタスクトレイから開いてください。", Title);
                    }
                    return;
                }
                try
                {
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var signal = new EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, RestoreEvent))
                    using (var input = new WindowsInput())
                    using (var form = new MainForm(input, signal))
                    {
                        try { Application.Run(form); }
                        finally { form.Finish(); }
                    }
                }
                catch (Exception)
                {
                    MessageBox.Show("予期しないエラーで停止しました。必要に応じて Insert を一度押して離してください。",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { instance.ReleaseMutex(); }
            }
        }
    }
}
