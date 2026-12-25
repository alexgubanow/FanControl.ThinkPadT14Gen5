using System;
using System.Threading;

namespace ThinkPadT14Gen5
{
    /// <summary>The Access_EC mutex shared by hardware monitoring tools. Lock and release on one thread.</summary>
    sealed class EcLock : IDisposable
    {
        readonly Mutex _mutex = new Mutex(false, @"Global\Access_EC");

        public bool Run(int timeoutMs, Action action)
        {
            bool taken;
            try { taken = _mutex.WaitOne(timeoutMs); }
            catch (AbandonedMutexException) { taken = true; }
            if (!taken) return false;
            try { action(); }
            finally { _mutex.ReleaseMutex(); }
            return true;
        }

        public void Dispose() => _mutex.Dispose();
    }
}
