using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace System.IO.Abstraction.Explorer.Windows {

  /// <summary>
  /// OPTIONAL native access to the icons of the Windows shell (via P/Invoke),
  /// which delivers exactly the icons of the Windows Explorer incl. the overlays of
  /// shell extensions (for example the sync state of OneDrive).
  /// Every method is failsafe: if the native shell is not available (non-Windows OS,
  /// missing exports, COM errors, ...) the methods are returning false/null and the
  /// caller has to use its own (managed) fallback.
  /// </summary>
  internal static class AfsWindowsNativeShellIcons {

    private const uint _SHGFI_ICON = 0x000000100;
    private const uint _SHGFI_SYSICONINDEX = 0x000004000;
    private const uint _SHGFI_OVERLAYINDEX = 0x000000040;

    private const int _SHIL_LARGE = 0x0;
    private const int _SHIL_SMALL = 0x1;
    private const int _SHIL_EXTRALARGE = 0x2;
    private const int _SHIL_JUMBO = 0x4;

    private const int _ILD_TRANSPARENT = 0x00000001;

    private const int _JumboSize = 256;
    private const int _ExtraLargeSize = 48;

    private static Guid _IID_IImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");

    // will be switched off for the rest of the process lifetime, if the native API turns out to be unavailable
    private static bool _IsAvailable = OperatingSystem.IsWindows();

    #region " Interop "

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo {
      public IntPtr hIcon;
      public int iIcon;
      public uint dwAttributes;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
      public string szDisplayName;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
      public string szTypeName;
    }

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList {

      [PreserveSig]
      int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);

      [PreserveSig]
      int ReplaceIcon(int i, IntPtr hicon, ref int pi);

      [PreserveSig]
      int SetOverlayImage(int iImage, int iOverlay);

      [PreserveSig]
      int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);

      [PreserveSig]
      int AddMasked(IntPtr hbmImage, int crMask, ref int pi);

      [PreserveSig]
      int Draw(IntPtr pimldp);

      [PreserveSig]
      int Remove(int i);

      [PreserveSig]
      int GetIcon(int i, int flags, ref IntPtr picon);

    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IImageList ppv);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    #endregion

    /// <summary>
    /// Indicates, whether the native shell icons are (still) usable within this process.
    /// </summary>
    public static bool IsAvailable {
      get {
        return _IsAvailable;
      }
    }

    /// <summary>
    /// Determines the index within the system image list and the overlay index (0 = no overlay)
    /// of a local file or directory - exactly like the Windows Explorer does.
    /// </summary>
    public static bool TryGetSystemIconIndex(string localPath, out int iconIndex, out int overlayIndex) {

      iconIndex = -1;
      overlayIndex = 0;

      if (!_IsAvailable || string.IsNullOrEmpty(localPath)) {
        return false;
      }

      ShFileInfo info = new ShFileInfo();
      uint flags = _SHGFI_SYSICONINDEX | _SHGFI_ICON | _SHGFI_OVERLAYINDEX;

      try {

        IntPtr result = SHGetFileInfo(localPath, 0, ref info, (uint)Marshal.SizeOf(typeof(ShFileInfo)), flags);

        // the icon handle is only required to get the overlay index
        if (info.hIcon != IntPtr.Zero) {
          DestroyIcon(info.hIcon);
        }

        if (result == IntPtr.Zero) {
          return false;
        }

      }
      catch (DllNotFoundException) {
        _IsAvailable = false;
        return false;
      }
      catch (EntryPointNotFoundException) {
        _IsAvailable = false;
        return false;
      }

      // the overlay index is located within the upper 8 bits
      iconIndex = info.iIcon & 0x00FFFFFF;
      overlayIndex = (info.iIcon >> 24) & 0xFF;

      return (iconIndex >= 0);
    }

    /// <summary>
    /// Renders an entry of the system image list (incl. its overlay) in the best matching native size.
    /// Returns null, if this is not possible.
    /// </summary>
    public static Bitmap TryGetSystemIcon(int iconIndex, int overlayIndex, int sizePx) {

      if (!_IsAvailable || iconIndex < 0) {
        return null;
      }

      int imageListId = SelectImageList(sizePx);

      IImageList imageList = null;
      IntPtr hIcon = IntPtr.Zero;

      try {

        Guid iid = _IID_IImageList;
        int hr = SHGetImageList(imageListId, ref iid, out imageList);
        if (hr != 0 || imageList == null) {
          return null;
        }

        int drawFlags = _ILD_TRANSPARENT | ((overlayIndex & 0xF) << 8);
        hr = imageList.GetIcon(iconIndex, drawFlags, ref hIcon);
        if (hr != 0 || hIcon == IntPtr.Zero) {
          return null;
        }

        Bitmap bitmap;
        using (Icon icon = Icon.FromHandle(hIcon)) {
          bitmap = icon.ToBitmap();
        }

        if (imageListId == _SHIL_JUMBO) {
          bitmap = CropUndersizedJumboIcon(bitmap);
        }

        return bitmap;
      }
      catch (DllNotFoundException) {
        _IsAvailable = false;
        return null;
      }
      catch (EntryPointNotFoundException) {
        _IsAvailable = false;
        return null;
      }
      catch (COMException) {
        return null;
      }
      catch (InvalidCastException) {
        // no COM support for the interface within the current environment
        _IsAvailable = false;
        return null;
      }
      finally {

        if (hIcon != IntPtr.Zero) {
          DestroyIcon(hIcon);
        }

        if (imageList != null) {
          Marshal.ReleaseComObject(imageList);
        }

      }

    }

    private static int SelectImageList(int sizePx) {

      if (sizePx <= 16) {
        return _SHIL_SMALL;
      }

      if (sizePx <= 32) {
        return _SHIL_LARGE;
      }

      if (sizePx <= _ExtraLargeSize) {
        return _SHIL_EXTRALARGE;
      }

      return _SHIL_JUMBO;
    }

    /// <summary>
    /// Icons without a 256px variant are delivered by the jumbo image list as 48px image
    /// within the upper left corner of a 256px canvas -> crop them to 48px (they will be scaled later).
    /// </summary>
    private static Bitmap CropUndersizedJumboIcon(Bitmap bitmap) {

      if (bitmap.Width != _JumboSize || bitmap.Height != _JumboSize) {
        return bitmap;
      }

      for (int y = 0; y < bitmap.Height; y++) {
        for (int x = 0; x < bitmap.Width; x++) {

          bool outsideOfCorner = (x >= _ExtraLargeSize || y >= _ExtraLargeSize);
          if (outsideOfCorner && bitmap.GetPixel(x, y).A > 0) {
            return bitmap;
          }

        }
      }

      Bitmap cropped = bitmap.Clone(new Rectangle(0, 0, _ExtraLargeSize, _ExtraLargeSize), PixelFormat.Format32bppArgb);
      bitmap.Dispose();

      return cropped;
    }

  }

}
