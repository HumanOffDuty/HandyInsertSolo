using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace HandyInsertSolo
{
    internal enum Phase { Starting, Ready, Holding, Grace, Stopped }

    // This thread owns both the low-level hook and the deadline. It never writes
    // files, waits for the form, or calls any UI code from the hook.
    internal sealed class WindowsInput : IDisposable
    {
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Thread thread;
        private readonly HookProc callback; // Keep the native callback rooted.
        private readonly InsertHold hold;
        private IntPtr hook;
        private volatile bool stopping;
        private volatile SoloSettings requested;
        internal SoloSettings Active { get { return hold.Settings; } }
        internal volatile KeyDetection Detection;
        internal volatile Phase State = Phase.Starting;
        internal volatile string Error;
        internal readonly ConcurrentQueue<Entry> Events = new ConcurrentQueue<Entry>();

        internal WindowsInput(SoloSettings initial)
        {
            callback = OnKey;
            requested = initial;
            hold = new InsertHold(initial, SendButton, Record);
            thread = new Thread(Run) { Name = "Shortcut input", IsBackground = true };
        }

        internal void Start() { thread.Start(); }

        internal void Configure(SoloSettings next)
        {
            requested = next;
            wake.Set();
        }

        internal void Stop()
        {
            stopping = true;
            wake.Set();
            if (thread.IsAlive) thread.Join();
        }

        public void Dispose()
        {
            Stop();
            wake.Dispose();
        }

        private void Record(Signal kind, long? eventTick, int gapMs)
        {
            Events.Enqueue(new Entry(Active.Button, kind, DateTimeOffset.UtcNow, GetTickCount64(), eventTick, gapMs));
        }

        private void Publish()
        {
            State = hold.Pending ? Phase.Grace : hold.Held ? Phase.Holding : Phase.Ready;
        }

        private void Run()
        {
            try
            {
                if (stopping) return;
                hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0); // WH_KEYBOARD_LL
                if (hook == IntPtr.Zero)
                {
                    Error = "キーの監視を開始できません。Windows エラー " + Marshal.GetLastWin32Error();
                    return;
                }
                Publish();
                IntPtr wakeHandle = wake.SafeWaitHandle.DangerousGetHandle();
                while (!stopping && Error == null)
                {
                    // PeekMessage dispatches sent low-level hook callbacks. Drain them
                    // before evaluating a timeout, using the timestamp of each edge.
                    Message message;
                    while (!stopping && Error == null && PeekMessage(out message, IntPtr.Zero, 0, 0, 1))
                    {
                        if (message.Id == 0x12) return; // WM_QUIT
                        DispatchMessage(ref message);
                    }
                    if (stopping || Error != null) break;
                    long now = GetTickCount64();
                    if (!hold.Advance(now))
                    {
                        Error = Active.Button + " の解除を Windows が拒否しました。";
                        break;
                    }
                    // Never change a held key or move an existing release deadline.
                    if (Active != requested) hold.TryConfigure(requested);
                    Publish();
                    // Wake for settings, shutdown, the next message, or the deadline.
                    // An idle app has no polling timer on this thread.
                    uint result = MsgWaitForMultipleObjects(1, ref wakeHandle, false,
                        unchecked((uint)hold.WaitMs(now)), 0x04FF); // QS_ALLINPUT
                    if (result == uint.MaxValue)
                        Error = "入力待機に失敗しました。Windows エラー " + Marshal.GetLastWin32Error();
                }
            }
            catch (Exception)
            {
                Error = "キーの監視中にエラーが発生しました。";
            }
            finally
            {
                stopping = true;
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                // Never wait out the grace period on shutdown. Retry rejected releases
                // briefly, then show a visible warning instead of claiming success.
                try
                {
                    for (int attempt = 0; attempt < 3 && hold.Held; attempt++)
                    {
                        if (attempt != 0) Thread.Sleep(25);
                        hold.Stop();
                    }
                }
                catch (Exception) { Error = Active.Button + " の解除に失敗しました。"; }
                if (hold.Held) Error = Active.Button + " が押されたままの可能性があります。一度押して離してください。";
                State = Phase.Stopped;
            }
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            try
            {
                if (code == 0 && !stopping && Error == null)
                {
                    ButtonChoice target = Active.Button;
                    int key = Marshal.ReadInt32(data);
                    KeyDetection detection = Detection;
                    if (detection != null && !hold.Held &&
                        detection.Consume(GetForegroundWindow(), Environment.TickCount, key,
                                          message.ToInt32(), Marshal.ReadInt32(data, 8)))
                        return new IntPtr(1);

                    // Outside explicit detection, only the configured key enters the filter.
                    if (key != target.Code) return CallNextHookEx(IntPtr.Zero, code, message, data);
                    bool down;
                    int flags = Marshal.ReadInt32(data, 8);
                    if (InsertFilter.Accept(target, key, message.ToInt32(), flags, out down))
                    {
                        uint stamp = unchecked((uint)Marshal.ReadInt32(data, 12));
                        var stroke = new Stroke((ushort)Marshal.ReadInt32(data, 4), (flags & 1) != 0);
                        Route route = hold.Insert(down, InsertFilter.ExpandTime(stamp, GetTickCount64()),
                                                  stroke);
                        if (route == Route.Failed)
                            Error = target + " を送信できません。アプリの実行権限を確認してください。";
                        Publish();
                        if (route != Route.Pass) return new IntPtr(1);
                    }
                }
            }
            catch (Exception)
            {
                Error = "キーを処理できません。";
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private static bool SendButton(bool down, ButtonChoice button, Stroke stroke)
        {
            Input input = new Input();
            input.Type = 1; // INPUT_KEYBOARD
            input.Data.Keyboard.Vk = (ushort)button.Code;
            input.Data.Keyboard.Scan = stroke.Scan;
            input.Data.Keyboard.Flags = (stroke.Extended ? 1u : 0u) | (down ? 0u : 2u);
            return SendInput(1, ref input, Marshal.SizeOf(typeof(Input))) == 1;
        }

        // INPUT's native union is sized by MOUSEINPUT, even for a keyboard event.
        [StructLayout(LayoutKind.Sequential)]
        private struct Input { internal uint Type; internal Payload Data; }
        [StructLayout(LayoutKind.Explicit)]
        private struct Payload
        {
            [FieldOffset(0)] internal KeyboardInput Keyboard;
            [FieldOffset(0)] internal MouseInput Padding;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            internal ushort Vk, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Message
        {
            internal IntPtr Window;
            internal uint Id;
            internal UIntPtr WParam;
            internal IntPtr LParam;
            internal uint Time;
            internal int X, Y;
            internal uint Private;
        }
        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll")]
        private static extern long GetTickCount64();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PeekMessage(out Message msg, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DispatchMessage(ref Message msg);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint MsgWaitForMultipleObjects(uint count, ref IntPtr handles,
            bool waitAll, uint milliseconds, uint wakeMask);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, ref Input input, int size);
    }
}
