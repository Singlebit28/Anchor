using System.Security.Cryptography;
using System.Text;
using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Startup;

/// <summary>
/// Allows one running copy per data folder, so an installed and a portable Anchor can run side by side
/// but two copies can never write to the same database.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private RegisteredWaitHandle? _wait;

    public bool IsFirst { get; }

    public SingleInstance(string dataFolder)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(dataFolder).ToUpperInvariant())))[..16];
        // Still the names Stickly used, so that Stickly and Anchor can never have the same folder open together.
        _mutex = new Mutex(false, $@"Local\Stickly-{id}");
        try { IsFirst = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsFirst = true; } // the previous copy crashed
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\Stickly-{id}-launch");
    }

    /// <summary>Tells the running copy that the user launched Anchor again, and lets it come to the front.</summary>
    public void SignalFirst() { AllowSetForegroundWindow(-1); _signal.Set(); }

    /// <param name="launched">Called on a background thread.</param>
    public void Listen(Action launched) => _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => launched(), null, Timeout.Infinite, false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _signal.Dispose();
    }
}
