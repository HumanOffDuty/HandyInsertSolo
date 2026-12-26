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
        private readonly Label activeButton, activeGrace, feedback;
        private readonly Button stop, save, detect;
        private readonly LinkLabel reset;
        private readonly ComboBox buttonPicker;
        private readonly NumericUpDown graceEditor;
        private readonly string settingsPath;
        private SoloSettings displayedSettings, applying;
        private TextWriter log;
        private int recovered;
        private bool logFailed, finished, exiting, started, restoring;
        private Phase displayed;

        internal MainForm(WindowsInput input, EventWaitHandle restore, string settingsPath,
                          string warning, TextWriter log = null)
        {
            this.input = input;
            this.restore = restore;
            this.settingsPath = settingsPath;
            this.log = log;
            Text = Title;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(464, 520);

            activeButton = Caption(this, input.Active.Button.Name, 21, 10, 216, 48, 20, Ink, true);
            activeGrace = Caption(this, "", 240, 18, 200, 34, 11, Muted, false);
            activeGrace.TextAlign = ContentAlignment.MiddleRight;
            card = new Panel { Bounds = new Rectangle(24, 68, 416, 99),
                               BackColor = Color.FromArgb(242, 246, 250) };
            Controls.Add(card);
            status = Caption(card, "起動中", 14, 10, 390, 36, 15, Ink, true);
            detail = Caption(card, "ログを開いています。", 15, 44, 386, 46, 10, Ink, false);
            Caption(this, "起動後の復旧回数", 23, 179, 202, 24, 10, Muted, false);
            Caption(this, "直近の途切れ", 243, 179, 196, 24, 10, Muted, false);
            count = Caption(this, "0", 22, 201, 203, 36, 16, Ink, true);
            last = Caption(this, "\u2014", 242, 201, 197, 36, 16, Ink, true);
            Controls.Add(new Panel { Bounds = new Rectangle(24, 248, 416, 1),
                                     BackColor = Color.FromArgb(219, 227, 235) });
            Caption(this, "設定", 21, 259, 150, 30, 13, Ink, true);
            reset = new LinkLabel {
                Text = "初期値に戻す", Bounds = new Rectangle(304, 260, 136, 28),
                TextAlign = ContentAlignment.MiddleRight, Font = new Font("Yu Gothic UI", 10),
                LinkColor = Blue, LinkBehavior = LinkBehavior.HoverUnderline
            };
            Controls.Add(reset);
            Caption(this, "対象キー", 22, 295, 160, 23, 10, Muted, false);
            Caption(this, "解除猶予（ms）", 305, 295, 135, 23, 10, Muted, false);
            buttonPicker = new ComboBox {
                AccessibleName = "対象キー", DropDownStyle = ComboBoxStyle.DropDownList,
                Bounds = new Rectangle(24, 323, 145, 32), Font = new Font("Yu Gothic UI", 12),
                MaxDropDownItems = 12
            };
            buttonPicker.Items.AddRange(ButtonChoice.All);
            Controls.Add(buttonPicker);
            detect = new Button {
                Text = "キーを検出", Bounds = new Rectangle(178, 320, 112, 35), Enabled = false,
                Font = new Font("Yu Gothic UI", 10, FontStyle.Bold), FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(230, 240, 255), ForeColor = Blue, UseVisualStyleBackColor = false
            };
            detect.FlatAppearance.BorderSize = 0;
            detect.Click += delegate { ToggleDetection(); };
            Controls.Add(detect);
            graceEditor = new NumericUpDown {
                AccessibleName = "解除猶予（ミリ秒）", Maximum = SoloSettings.MaxGraceMs, Increment = 50,
                Bounds = new Rectangle(307, 323, 133, 32), Font = new Font("Yu Gothic UI", 12)
            };
            Controls.Add(graceEditor);
            save = new Button {
                Text = "設定を保存", Bounds = new Rectangle(307, 374, 133, 38), Enabled = false,
                Font = new Font("Yu Gothic UI", 10, FontStyle.Bold), FlatStyle = FlatStyle.Flat,
                BackColor = Blue, ForeColor = Color.White, UseVisualStyleBackColor = false
            };
            save.FlatAppearance.BorderSize = 0;
            save.EnabledChanged += delegate {
                save.BackColor = save.Enabled ? Blue : Color.FromArgb(235, 239, 244);
            };
            save.BackColor = Color.FromArgb(235, 239, 244);
            Controls.Add(save);
            feedback = Caption(this, "", 22, 358, 281, 68, 10, Muted, false);
            FillSettings(input.Active);
            Feedback(warning ?? SettingsHint, warning != null);
            buttonPicker.SelectedIndexChanged += delegate { Feedback(SettingsHint, false); };
            graceEditor.ValueChanged += delegate { Feedback(SettingsHint, false); };
            reset.LinkClicked += delegate { FillSettings(SoloSettings.Default); };
            save.Click += delegate { SaveSettings(); };
            Controls.Add(new Panel { Bounds = new Rectangle(24, 430, 416, 1),
                                     BackColor = Color.FromArgb(219, 227, 235) });
            closeHint = Caption(this, "「×」でタスクトレイに格納", 23, 445, 269, 26, 10, Ink, false);
            logLabel = Caption(this, "ログ   " + LogName, 23, 470, 269, 26, 9, Muted, false);
            stop = new Button {
                Text = "アプリを終了", Bounds = new Rectangle(302, 451, 138, 40),
                Font = new Font("Yu Gothic UI", 10), FlatStyle = FlatStyle.Flat,
                BackColor = Color.White, ForeColor = Ink, UseVisualStyleBackColor = false
            };
            stop.FlatAppearance.BorderColor = Color.FromArgb(196, 207, 220);
            stop.Click += delegate { RequestExit(); };
            Controls.Add(stop);
            trayStatus.Text = Title + "  /  起動中";
            menu.Items.Add(trayStatus);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("ウィンドウを表示", null, delegate { RestoreWindow(); });
            menu.Items.Add("設定を開く", null, delegate { RestoreWindow(); detect.Focus(); });
            menu.Items.Add("終了", null, delegate { RequestExit(); });
            tray.ContextMenuStrip = menu;
            tray.Icon = Icon;
            tray.Text = trayStatus.Text;
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) RestoreWindow();
            };
            refresh.Tick += delegate { RefreshState(); };
            Deactivate += delegate { CancelDetection(); };
            VisibleChanged += delegate { if (!Visible) CancelDetection(); };
        }

        private const string SettingsHint = "Handy 側も同じキーに設定します。\n猶予は 0～10,000 ms です。";

        private void ToggleDetection()
        {
            if (input.Detection != null) { CancelDetection(); return; }
            if (finished || applying != null || input.State != Phase.Ready) return;
            input.Detection = new KeyDetection(Handle, Environment.TickCount);
            save.Enabled = buttonPicker.Enabled = graceEditor.Enabled = reset.Enabled = false;
            detect.Text = "キャンセル";
            ShowStatus("使いたいキーを押してください", "キーを1つ押して離すと、設定欄に入ります。",
                       Color.FromArgb(230, 240, 255), Blue);
            Feedback("Esc でキャンセルできます。\n10 秒間入力がないと終了します。", false);
        }

        private void CancelDetection()
        {
            if (input.Detection != null) EndDetection("キーの検出をキャンセルしました。", false);
        }

        private void EndDetection(string message, bool error)
        {
            input.Detection = null;
            buttonPicker.Enabled = graceEditor.Enabled = reset.Enabled = true;
            detect.Text = "キーを検出";
            displayedSettings = null; // Redraw the active shortcut on the next refresh.
            Feedback(message, error);
        }

        private void PollDetection(Phase phase)
        {
            KeyDetection request = input.Detection;
            if (request == null) return;
            if (phase != Phase.Ready) { CancelDetection(); return; }
            switch (request.State)
            {
                case DetectionState.Selected:
                    buttonPicker.SelectedItem = request.Choice;
                    EndDetection(request.Choice + " を検出しました。\n「設定を保存」で反映します。", false);
                    break;
                case DetectionState.Unsupported:
                    EndDetection("このキーには対応していません。\n別のキーを選んでください。", true);
                    break;
                case DetectionState.Cancelled:
                    CancelDetection();
                    break;
                default:
                    if (request.Expired(Environment.TickCount))
                        EndDetection("時間切れです。もう一度検出してください。", false);
                    else if (request.State == DetectionState.Pressed && request.Choice != null)
                        Feedback(request.Choice + " を検出しました。\nキーを離してください。", false);
                    break;
            }
        }

        private void FillSettings(SoloSettings settings)
        {
            buttonPicker.SelectedItem = settings.Button;
            graceEditor.Value = settings.GraceMs;
        }

        private void Feedback(string message, bool error)
        {
            feedback.ForeColor = error ? Color.FromArgb(162, 35, 43) : Muted;
            feedback.Text = message;
        }

        private void SaveSettings()
        {
            if (finished || applying != null || input.Detection != null || input.State != Phase.Ready) return;
            var next = new SoloSettings((ButtonChoice)buttonPicker.SelectedItem, (int)graceEditor.Value);
            try { next.Save(settingsPath); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                Feedback("設定を保存できません。保存先の書き込み権限と空き容量を確認してください。", true);
                return;
            }
            applying = next;
            save.Enabled = detect.Enabled = false;
            Feedback("保存しました。キーの解除後に反映します。", false);
            input.Configure(next);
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
            PollDetection(state);
            if (input.Detection != null) return;
            SoloSettings current = input.Active;
            if (state == displayed && displayedSettings == current) return;
            displayed = state;
            displayedSettings = current;
            activeButton.Text = current.Button.Name;
            activeGrace.Text = "解除猶予  " + current.GraceMs + " ms";
            if (applying == current)
            {
                applying = null;
                Feedback("設定を保存しました。\nHandy 側も " + current.Button + " に設定してください。", false);
            }
            save.Enabled = detect.Enabled = state == Phase.Ready && applying == null;
            switch (state)
            {
                case Phase.Ready:
                    ShowStatus("待機中", "Handy のショートカットを " + current.Button + " に設定して使います。",
                        Color.FromArgb(230, 247, 240), Color.FromArgb(10, 102, 73));
                    break;
                case Phase.Holding:
                    ShowStatus(current.Button + " を押しています", "キーを離すと、解除までの猶予時間が始まります。",
                        Color.FromArgb(230, 240, 255), Blue);
                    break;
                case Phase.Grace:
                    ShowStatus("解除待ち", current.GraceMs + " ms 以内に押し直すと、押した状態が続きます。",
                        Color.FromArgb(255, 244, 220), Color.FromArgb(137, 79, 4));
                    break;
                case Phase.Stopped:
                    Finish();
                    ShowStatus("停止中", Warning() ?? "キーの監視を終了しました。",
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
            string phase = displayed == Phase.Holding ? "押しています" : status.Text;
            string summary = input.Active.Button + " " + input.Active.GraceMs + " ms / " + phase;
            if (recovered > 0) summary += "\n復旧 " + count.Text + "回 / " + last.Text;
            trayStatus.Text = summary.Replace("\n", "  ");
            string tip = Title + "\n" + summary;
            tray.Text = tip.Length <= 63 ? tip : summary;
        }

        private string Warning()
        {
            return input.Error ?? (logFailed ? "ログに書き込めません。フォルダーの権限と空き容量を確認してください。" : null);
        }

        internal void Finish()
        {
            if (finished) return;
            finished = true;
            input.Detection = null;
            refresh.Stop();
            input.Stop(); // Join after unhook and release, before the last log flush.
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
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, SoloSettings.FileName);
                    string warning;
                    SoloSettings settings = SoloSettings.Load(path, out warning);
                    using (var signal = new EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, RestoreEvent))
                    using (var input = new WindowsInput(settings))
                    using (var form = new MainForm(input, signal, path, warning))
                    {
                        try { Application.Run(form); }
                        finally { form.Finish(); }
                    }
                }
                catch (Exception)
                {
                    MessageBox.Show("予期しないエラーで停止しました。必要に応じて対象キーを一度押して離してください。",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { instance.ReleaseMutex(); }
            }
        }
    }
}
