
namespace System.IO.Abstraction.Explorer.Sftp {

  /// <summary>
  /// The SFTP v3 ATTRS structure. Setting a property also sets the corresponding presence flag.
  /// </summary>
  public class AfsSftpAttributes {

    private uint _Flags = 0;
    private ulong _Size = 0;
    private uint _Uid = 0;
    private uint _Gid = 0;
    private uint _Permissions = 0;
    private uint _AccessTime = 0;
    private uint _ModificationTime = 0;

    /// <summary>
    /// The SSH_FILEXFER_ATTR_* flags, which indicate the present values.
    /// </summary>
    public uint Flags {
      get {
        return _Flags;
      }
    }

    public bool HasSize {
      get {
        return (_Flags & AfsSftpConstants.SSH_FILEXFER_ATTR_SIZE) != 0;
      }
    }

    public bool HasUidGid {
      get {
        return (_Flags & AfsSftpConstants.SSH_FILEXFER_ATTR_UIDGID) != 0;
      }
    }

    public bool HasPermissions {
      get {
        return (_Flags & AfsSftpConstants.SSH_FILEXFER_ATTR_PERMISSIONS) != 0;
      }
    }

    public bool HasTimes {
      get {
        return (_Flags & AfsSftpConstants.SSH_FILEXFER_ATTR_ACMODTIME) != 0;
      }
    }

    public ulong Size {
      get {
        return _Size;
      }
      set {
        _Size = value;
        _Flags = _Flags | AfsSftpConstants.SSH_FILEXFER_ATTR_SIZE;
      }
    }

    public uint Uid {
      get {
        return _Uid;
      }
    }

    public uint Gid {
      get {
        return _Gid;
      }
    }

    public uint Permissions {
      get {
        return _Permissions;
      }
      set {
        _Permissions = value;
        _Flags = _Flags | AfsSftpConstants.SSH_FILEXFER_ATTR_PERMISSIONS;
      }
    }

    /// <summary>
    /// Unix time (seconds, UTC) of the last access.
    /// </summary>
    public uint AccessTime {
      get {
        return _AccessTime;
      }
    }

    /// <summary>
    /// Unix time (seconds, UTC) of the last modification.
    /// </summary>
    public uint ModificationTime {
      get {
        return _ModificationTime;
      }
    }

    /// <summary>
    /// Sets the owner ids (both values are always transferred together).
    /// </summary>
    public void SetUidGid(uint uid, uint gid) {

      _Uid = uid;
      _Gid = gid;
      _Flags = _Flags | AfsSftpConstants.SSH_FILEXFER_ATTR_UIDGID;

    }

    /// <summary>
    /// Sets the access and modification time (both values are always transferred together).
    /// </summary>
    public void SetTimes(uint accessTime, uint modificationTime) {

      _AccessTime = accessTime;
      _ModificationTime = modificationTime;
      _Flags = _Flags | AfsSftpConstants.SSH_FILEXFER_ATTR_ACMODTIME;

    }

  }

}
