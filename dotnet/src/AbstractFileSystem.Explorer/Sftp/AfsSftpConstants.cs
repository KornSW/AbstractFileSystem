
namespace System.IO.Abstraction.Explorer.Sftp {

  /// <summary>
  /// Wire constants of the SFTP protocol version 3 (draft-ietf-secsh-filexfer-02) incl. the OpenSSH extensions.
  /// </summary>
  public static class AfsSftpConstants {

    public const uint ProtocolVersion = 3;

    #region " Packet Types "

    public const byte SSH_FXP_INIT = 1;
    public const byte SSH_FXP_VERSION = 2;
    public const byte SSH_FXP_OPEN = 3;
    public const byte SSH_FXP_CLOSE = 4;
    public const byte SSH_FXP_READ = 5;
    public const byte SSH_FXP_WRITE = 6;
    public const byte SSH_FXP_LSTAT = 7;
    public const byte SSH_FXP_FSTAT = 8;
    public const byte SSH_FXP_SETSTAT = 9;
    public const byte SSH_FXP_FSETSTAT = 10;
    public const byte SSH_FXP_OPENDIR = 11;
    public const byte SSH_FXP_READDIR = 12;
    public const byte SSH_FXP_REMOVE = 13;
    public const byte SSH_FXP_MKDIR = 14;
    public const byte SSH_FXP_RMDIR = 15;
    public const byte SSH_FXP_REALPATH = 16;
    public const byte SSH_FXP_STAT = 17;
    public const byte SSH_FXP_RENAME = 18;
    public const byte SSH_FXP_READLINK = 19;
    public const byte SSH_FXP_SYMLINK = 20;
    public const byte SSH_FXP_STATUS = 101;
    public const byte SSH_FXP_HANDLE = 102;
    public const byte SSH_FXP_DATA = 103;
    public const byte SSH_FXP_NAME = 104;
    public const byte SSH_FXP_ATTRS = 105;
    public const byte SSH_FXP_EXTENDED = 200;
    public const byte SSH_FXP_EXTENDED_REPLY = 201;

    #endregion

    #region " Status Codes "

    public const uint SSH_FX_OK = 0;
    public const uint SSH_FX_EOF = 1;
    public const uint SSH_FX_NO_SUCH_FILE = 2;
    public const uint SSH_FX_PERMISSION_DENIED = 3;
    public const uint SSH_FX_FAILURE = 4;
    public const uint SSH_FX_BAD_MESSAGE = 5;
    public const uint SSH_FX_OP_UNSUPPORTED = 8;

    #endregion

    #region " Open Flags "

    public const uint SSH_FXF_READ = 0x00000001;
    public const uint SSH_FXF_WRITE = 0x00000002;
    public const uint SSH_FXF_APPEND = 0x00000004;
    public const uint SSH_FXF_CREAT = 0x00000008;
    public const uint SSH_FXF_TRUNC = 0x00000010;
    public const uint SSH_FXF_EXCL = 0x00000020;

    #endregion

    #region " Attribute Flags "

    public const uint SSH_FILEXFER_ATTR_SIZE = 0x00000001;
    public const uint SSH_FILEXFER_ATTR_UIDGID = 0x00000002;
    public const uint SSH_FILEXFER_ATTR_PERMISSIONS = 0x00000004;
    public const uint SSH_FILEXFER_ATTR_ACMODTIME = 0x00000008;
    public const uint SSH_FILEXFER_ATTR_EXTENDED = 0x80000000;

    #endregion

    #region " POSIX Mode Bits "

    public const uint S_IFDIR = 0x4000;
    public const uint S_IFREG = 0x8000;

    #endregion

    #region " Extensions "

    public const string ExtensionPosixRename = "posix-rename@openssh.com";
    public const string ExtensionStatVfs = "statvfs@openssh.com";
    public const string ExtensionFStatVfs = "fstatvfs@openssh.com";
    public const string ExtensionFsync = "fsync@openssh.com";
    public const string ExtensionLimits = "limits@openssh.com";

    #endregion

  }

}
