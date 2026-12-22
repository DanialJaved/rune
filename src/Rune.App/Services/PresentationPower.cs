using System.Runtime.InteropServices;

namespace Rune.Services;

// Called only on the window's UI thread. The continuous request is thread-local
// and ends when the presentation exits or the process terminates.
internal sealed class PresentationPower : IDisposable
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 1;
    private const uint DisplayRequired = 2;
    private uint _previous;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    internal void Start()
    {
        if (_previous != 0) return;
        _previous = SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired);
        if (_previous == 0) ErrorLog.Default.Write("Presentation", "Windows declined the keep-awake request.");
    }

    public void Dispose()
    {
        if (_previous == 0) return;
        SetThreadExecutionState(Continuous | _previous);
        _previous = 0;
    }
}
