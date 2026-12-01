
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes a provider type, which can be used to mount repositories.
  /// </summary>
  public class AfsProviderTypeDescriptor {

    private string _ProviderType = string.Empty;
    private string _DisplayName = string.Empty;
    private string _Description = string.Empty;
    private string[] _SettingNames = new string[0];

    public string ProviderType {
      get {
        return _ProviderType;
      }
      set {
        _ProviderType = value;
      }
    }

    public string DisplayName {
      get {
        return _DisplayName;
      }
      set {
        _DisplayName = value;
      }
    }

    public string Description {
      get {
        return _Description;
      }
      set {
        _Description = value;
      }
    }

    /// <summary>
    /// The names of the settings which are evaluated by this provider type.
    /// </summary>
    public string[] SettingNames {
      get {
        return _SettingNames;
      }
      set {
        _SettingNames = value;
      }
    }

  }

}
