using System.Runtime.InteropServices;
using Microsoft.UI.Input;

namespace Rune.Controls;

internal static class HandCursors
{
    private static readonly Lazy<InputCursor> Open = new(() => Load("OpenHand"));
    private static readonly Lazy<InputCursor> Closed = new(() => Load("ClosedHand"));

    public static InputCursor Get(bool closed) => (closed ? Closed : Open).Value;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadCursorFromFile(string fileName);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFromHCursor(nint factory, nint cursor, out nint result);

    private static InputCursor Load(string name)
    {
        try
        {
            // Keep the two native handles alive for the lifetime of the app.
            var handle = LoadCursorFromFile(Path.Combine(AppContext.BaseDirectory, "Assets", name + ".cur"));
            if (handle != 0)
            {
                // IInputCursorStaticsInterop extends IInspectable with CreateFromHCursor.
                using var factory = WinRT.ActivationFactory.Get("Microsoft.UI.Input.InputCursor",
                    new Guid("ac6f5065-90c4-46ce-beb7-05e138e54117"));
                var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory.ThisPtr), 6 * IntPtr.Size);
                var create = Marshal.GetDelegateForFunctionPointer<CreateFromHCursor>(method);
                Marshal.ThrowExceptionForHR(create(factory.ThisPtr, handle, out var result));
                try { return WinRT.MarshalInspectable<InputCursor>.FromAbi(result); }
                finally { Marshal.Release(result); }
            }
        }
        catch (Exception ex) { Rune.Services.ErrorLog.Default.Write("Hand cursor", ex); }
        return InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }
}
