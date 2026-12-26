using System;
using System.IO;
using System.Windows.Forms;
using EventWaitHandle = System.Threading.EventWaitHandle;

namespace HandyInsertSolo
{
    internal static class Program
    {
        private const string RestoreEvent = @"Local\HandyInsertSolo.ShowWindow";
        private const string Title = MainForm.Title;

        [STAThread]
        private static void Main()
        {
            bool first;
            // Share the original bridge's mutex to prevent two simultaneous keyboard hooks.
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
