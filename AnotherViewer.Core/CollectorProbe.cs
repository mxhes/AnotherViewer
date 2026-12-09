using System;
using System.Threading;

namespace AnotherViewer.Core
{
    /// <summary>Tells whether the background collector is running.</summary>
    public interface ICollectorProbe
    {
        bool IsRunning();
    }

    /// <summary>The collector holds a named mutex for as long as it runs (see AnotherViewer.Collector); this looks for it.</summary>
    public sealed class MutexCollectorProbe : ICollectorProbe
    {
        public const string CollectorMutexName = @"Local\AnotherViewer.Collector";

        private readonly string _name;

        public MutexCollectorProbe(string name = CollectorMutexName) => _name = name;

        public bool IsRunning()
        {
            try
            {
                if (!Mutex.TryOpenExisting(_name, out var mutex))
                    return false;
                mutex.Dispose();
                return true;
            }
            catch (Exception)
            {
                return false;   // cannot tell (e.g. access denied): do not claim it is running
            }
        }
    }
}
