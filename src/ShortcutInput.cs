using System.Collections.Concurrent;

namespace HandyInsertSolo
{
    internal enum Phase { Starting, Ready, Holding, Grace, Stopped }

    // The form reads snapshots and drains events. Only WindowsInput owns a native hook.
    internal abstract class ShortcutInput
    {
        internal readonly ConcurrentQueue<Entry> Events = new ConcurrentQueue<Entry>();
        internal volatile KeyDetection Detection;
        internal volatile Phase State = Phase.Starting;
        internal volatile string Error = null;

        internal abstract SoloSettings Active { get; }
        internal abstract void Start();
        internal abstract void Configure(SoloSettings next);
        internal abstract void Stop();
    }
}
