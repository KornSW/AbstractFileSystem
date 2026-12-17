
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// A provider specific folder icon (see 'AfsProviderTypeDescriptor.RootFolderIcon' / 'SubFolderIcon').
  /// </summary>
  public class AfsProviderFolderIcon {

    private string _ImageUrl = string.Empty;
    private bool _IsOverlay = false;

    /// <summary>
    /// The image to display - preferably a self-contained data URL (like 'data:image/svg+xml;base64,...'),
    /// because the UI can be hosted without network access (WebView2).
    /// </summary>
    public string ImageUrl {
      get {
        return _ImageUrl;
      }
      set {
        _ImageUrl = value;
      }
    }

    /// <summary>
    /// True: the image is drawn as a small overlay onto the original folder symbol (bottom right).
    /// False: the image replaces the folder symbol completely.
    /// </summary>
    public bool IsOverlay {
      get {
        return _IsOverlay;
      }
      set {
        _IsOverlay = value;
      }
    }

  }

}
