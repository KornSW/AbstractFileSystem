using System.Text;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// The folder icons of the built-in provider types (self-contained SVG data URLs).
  /// </summary>
  public static class AfsBuiltInFolderIcons {

    private const string _OneDriveSvg = (
      "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'>" +
      "<defs><linearGradient id='g' x1='0' y1='0' x2='0' y2='1'>" +
      "<stop offset='0' stop-color='#28A8EA'/><stop offset='1' stop-color='#0364B8'/>" +
      "</linearGradient></defs>" +
      "<path fill='url(#g)' d='M9 26a7 7 0 0 1-1.2-13.9A9 9 0 0 1 25 11.5a7.3 7.3 0 0 1-.5 14.5z'/>" +
      "</svg>"
    );

    private const string _NetworkDriveSvg = (
      "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'>" +
      "<path d='M16 26v3M8 29.5h16' stroke='#5B6773' stroke-width='1.6' fill='none'/>" +
      "<rect x='3' y='17' width='26' height='9' rx='2' fill='#5B6773'/>" +
      "<rect x='5' y='19' width='22' height='5' rx='1' fill='#A3ADB8'/>" +
      "<circle cx='24' cy='21.5' r='1.2' fill='#3FD16B'/>" +
      "<circle cx='16' cy='9' r='7.5' fill='#2F80ED'/>" +
      "<path d='M8.5 9h15M10 5h12M10 13h12M16 1.5c-3.2 2.4-3.2 12.6 0 15M16 1.5c3.2 2.4 3.2 12.6 0 15' " +
      "stroke='#fff' stroke-width='1' fill='none'/>" +
      "</svg>"
    );

    private const string _GitOverlaySvg = (
      "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 18'>" +
      "<rect x='0.5' y='0.5' width='31' height='17' rx='3' fill='#F05133' stroke='#fff' stroke-width='1'/>" +
      "<text x='16' y='13.5' font-family='Segoe UI,Arial,sans-serif' font-size='13' font-weight='700' " +
      "fill='#fff' text-anchor='middle'>git</text>" +
      "</svg>"
    );

    /// <summary>
    /// OneDrive: a cloud, which replaces the folder symbol of the mount root.
    /// </summary>
    public static AfsProviderFolderIcon OneDriveRoot {
      get {
        return CreateFromSvg(_OneDriveSvg, false);
      }
    }

    /// <summary>
    /// FTP / SFTP: a network drive with a globe, which replaces the folder symbol of the mount root.
    /// </summary>
    public static AfsProviderFolderIcon NetworkDriveRoot {
      get {
        return CreateFromSvg(_NetworkDriveSvg, false);
      }
    }

    /// <summary>
    /// Git: a small 'git' lettering as overlay onto the folder symbol (used for the mount root and its sub folders).
    /// </summary>
    public static AfsProviderFolderIcon GitOverlay {
      get {
        return CreateFromSvg(_GitOverlaySvg, true);
      }
    }

    /// <summary>
    /// Creates a folder icon from SVG markup (embedded as base64 data URL).
    /// </summary>
    public static AfsProviderFolderIcon CreateFromSvg(string svgMarkup, bool isOverlay) {

      if (svgMarkup == null) {
        throw new ArgumentNullException(nameof(svgMarkup));
      }

      AfsProviderFolderIcon icon = new AfsProviderFolderIcon();
      icon.ImageUrl = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svgMarkup));
      icon.IsOverlay = isOverlay;

      return icon;
    }

  }

}
