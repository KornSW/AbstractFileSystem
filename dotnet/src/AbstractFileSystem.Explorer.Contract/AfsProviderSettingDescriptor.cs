
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Optional details about a setting of a provider type (see 'AfsProviderTypeDescriptor.Settings').
  /// </summary>
  public class AfsProviderSettingDescriptor {

    private string _Name = string.Empty;
    private string _Description = string.Empty;
    private string _Placeholder = string.Empty;
    private AfsProviderSettingOption[] _Options = new AfsProviderSettingOption[0];

    /// <summary>
    /// The name of the setting (one of 'AfsProviderTypeDescriptor.SettingNames').
    /// </summary>
    public string Name {
      get {
        return _Name;
      }
      set {
        _Name = value;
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

    public string Placeholder {
      get {
        return _Placeholder;
      }
      set {
        _Placeholder = value;
      }
    }

    /// <summary>
    /// If not empty, the value has to be choosen from these options (the UI shows a combobox).
    /// </summary>
    public AfsProviderSettingOption[] Options {
      get {
        return _Options;
      }
      set {
        _Options = value;
      }
    }

  }

  /// <summary>
  /// A selectable value of a provider setting.
  /// </summary>
  public class AfsProviderSettingOption {

    private string _Value = string.Empty;
    private string _Label = string.Empty;

    public string Value {
      get {
        return _Value;
      }
      set {
        _Value = value;
      }
    }

    /// <summary>
    /// The text which is shown to the user (instead of the technical value).
    /// </summary>
    public string Label {
      get {
        return _Label;
      }
      set {
        _Label = value;
      }
    }

  }

}
