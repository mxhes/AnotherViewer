using System;
using System.Threading;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>
    /// Runs an action once, <paramref name="delay"/> after the last <see cref="Trigger"/>. The action is
    /// posted to the synchronization context captured at construction (the UI thread in the app).
    /// </summary>
    public sealed class Debouncer : IDisposable
    {
        private readonly Timer _timer;
        private readonly TimeSpan _delay;

        public Debouncer(TimeSpan delay, Action action)
        {
            var context = SynchronizationContext.Current;
            _delay = delay;
            _timer = new Timer(_ =>
            {
                if (context != null) context.Post(_ => action(), null);
                else action();
            });
        }

        // a watcher event already in flight can arrive after Dispose at shutdown; a throw there would end the process
        public void Trigger()
        {
            try { _timer.Change(_delay, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }
        }

        public void Cancel()
        {
            try { _timer.Change(Timeout.Infinite, Timeout.Infinite); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose() => _timer.Dispose();
    }
}
