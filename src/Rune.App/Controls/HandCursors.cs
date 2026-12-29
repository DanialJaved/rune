using System.Runtime.InteropServices;
using Microsoft.UI.Input;

namespace Rune.Controls;

internal static class HandCursors
{
    // Keep at most one pair per bundled resolution for the UI thread.
    private static readonly Dictionary<(bool Closed, int Pixels), InputCursor> Cache = [];

    public static InputCursor Get(bool closed, double scale = 1)
    {
        int pixels = scale switch
        {
            <= 1 => 32, <= 1.25 => 40, <= 1.5 => 48, <= 1.75 => 56,
            <= 2 => 64, <= 2.5 => 80, <= 3 => 96, _ => 128,
        };
        if (!Cache.TryGetValue((closed, pixels), out var cursor))
            Cache[(closed, pixels)] = cursor = Load(closed ? "ClosedHand" : "OpenHand", pixels);
        return cursor;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint module, string fileName, uint type, int width, int height, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFromHCursor(nint factory, nint cursor, out nint result);

    private static InputCursor Load(string name, int pixels)
    {
        try
        {
            const uint imageCursor = 2, fromFile = 0x10;
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".cur");
            var handle = LoadImage(0, path, imageCursor, pixels, pixels, fromFile);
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
