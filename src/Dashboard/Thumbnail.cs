using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LocalWallpaper.Dashboard;

/// <summary>Small previews from the same place File Explorer gets them, so photos and videos both work.</summary>
internal static class Thumbnail
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(System.Drawing.Size size, uint flags, out nint bitmap); }

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint handle);

    public static BitmapSource? Load(string path)
    {
        const uint biggerIsFine = 0x1, noFileIcons = 0x8;
        Guid iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(Path.GetFullPath(path), 0, ref iid, out var item) < 0) return null;
        nint bitmap = 0;
        try
        {
            if (item.GetImage(new System.Drawing.Size(768, 768), biggerIsFine | noFileIcons, out bitmap) < 0) return null;
            var picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            picture.Freeze(); // so the window's thread may use it
            return picture;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            Marshal.ReleaseComObject(item);
        }
    }
}
