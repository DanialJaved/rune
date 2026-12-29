using System.Runtime.InteropServices;

namespace Rune.Tests;

public class HandCursorTests
{
    [Theory]
    [InlineData("OpenHand")]
    [InlineData("ClosedHand")]
    public void CursorHasNativeFramesWithCentredHotspots(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".cur");
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        Assert.Equal(0, reader.ReadUInt16());
        Assert.Equal(2, reader.ReadUInt16());
        int[] sizes = [32, 40, 48, 56, 64, 80, 96, 128];
        Assert.Equal(sizes.Length, reader.ReadUInt16());
        foreach (var size in sizes)
        {
            Assert.Equal(size, reader.ReadByte());
            Assert.Equal(size, reader.ReadByte());
            Assert.Equal(0, reader.ReadUInt16());
            Assert.Equal(size / 2, reader.ReadUInt16());
            Assert.Equal(size / 2, reader.ReadUInt16());
            var length = reader.ReadUInt32();
            var offset = reader.ReadUInt32();
            Assert.InRange((long)offset + length, 1, file.Length);
            if (!OperatingSystem.IsWindows()) continue;
            var cursor = LoadImage(0, path, 2, size, size, 0x10);
            Assert.NotEqual(0, cursor);
            try
            {
                Assert.True(GetIconInfo(cursor, out var info));
                try
                {
                    Assert.Equal(size / 2, info.HotX);
                    Assert.Equal(size / 2, info.HotY);
                }
                finally
                {
                    DeleteObject(info.Mask);
                    DeleteObject(info.Colour);
                }
            }
            finally { DestroyCursor(cursor); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int Icon, HotX, HotY;
        public nint Mask, Colour;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint module, string path, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint cursor, out IconInfo info);
    [DllImport("user32.dll")]
    private static extern bool DestroyCursor(nint cursor);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
