using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace System.IO.Abstraction.Explorer.Sftp {

  /// <summary>
  /// State of an open SFTP handle (file or directory).
  /// </summary>
  internal class AfsSftpHandle {

    private string _Path;
    private bool _IsDirectory;
    private bool _DirectoryListed = false;
    private bool _CanWrite = false;
    private bool _IsDirty = false;
    private bool _AppendMode = false;
    private Stream _Spool = null;
    private string _SpoolFile = null;

    public AfsSftpHandle(string path, bool isDirectory) {
      _Path = path;
      _IsDirectory = isDirectory;
    }

    public string Path {
      get {
        return _Path;
      }
    }

    public bool IsDirectory {
      get {
        return _IsDirectory;
      }
    }

    public bool DirectoryListed {
      get {
        return _DirectoryListed;
      }
      set {
        _DirectoryListed = value;
      }
    }

    public bool CanWrite {
      get {
        return _CanWrite;
      }
      set {
        _CanWrite = value;
      }
    }

    /// <summary>
    /// True, if the spool contains changes, which are not yet committed into the repository.
    /// </summary>
    public bool IsDirty {
      get {
        return _IsDirty;
      }
      set {
        _IsDirty = value;
      }
    }

    public bool AppendMode {
      get {
        return _AppendMode;
      }
      set {
        _AppendMode = value;
      }
    }

    /// <summary>
    /// Local temp file, which buffers random access writes (committed on close/fsync).
    /// </summary>
    public Stream Spool {
      get {
        return _Spool;
      }
    }

    /// <summary>
    /// Creates the spool file (optionally pre-filled with the current content).
    /// </summary>
    public void CreateSpool(Action<Stream> initialFill) {

      _SpoolFile = IO.Path.Combine(IO.Path.GetTempPath(), "afs-sftp-" + Guid.NewGuid().ToString("N") + ".tmp");
      _Spool = new FileStream(_SpoolFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);

      if (initialFill != null) {
        initialFill.Invoke(_Spool);
      }

    }

    public void DisposeSpool() {

      if (_Spool != null) {
        _Spool.Dispose();
        _Spool = null;
      }

    }

  }

  /// <summary>
  /// The SFTP v3 subsystem server: processes the SFTP packets of one SSH session channel and maps them onto
  /// an AfsSftpFileSystem. It is transport independent (any duplex stream can be used, for example the
  /// 'sftp' subsystem channel of an SSH server library or a plain pipe within tests).
  /// Random access writes are buffered in a temp file per handle and committed on CLOSE or 'fsync@openssh.com'.
  /// </summary>
  public class AfsSftpServer {

    /// <summary>
    /// Maximum packet size, which is accepted (OpenSSH uses 256 KiB).
    /// </summary>
    public const int MaxPacketLength = 256 * 1024;

    /// <summary>
    /// Maximum payload of a READ response.
    /// </summary>
    public const int MaxReadLength = 64 * 1024;

    /// <summary>
    /// Maximum number of open handles per session (protects the server against handle exhaustion).
    /// </summary>
    public const int MaxOpenHandles = 256;

    private AfsSftpFileSystem _FileSystem;
    private Dictionary<string, AfsSftpHandle> _Handles = new Dictionary<string, AfsSftpHandle>(StringComparer.Ordinal);
    private long _NextHandleId = 1;
    private bool _Initialized = false;

    public AfsSftpServer(AfsSftpFileSystem fileSystem) {

      if (fileSystem == null) {
        throw new ArgumentNullException(nameof(fileSystem));
      }

      _FileSystem = fileSystem;

    }

    /// <summary>
    /// Number of currently open handles.
    /// </summary>
    public int OpenHandleCount {
      get {
        return _Handles.Count;
      }
    }

    #region " Session Loop "

    /// <summary>
    /// Processes packets until the input stream ends. Open handles are closed (and committed) at the end.
    /// </summary>
    public void Run(Stream input, Stream output) {

      try {

        while (true) {

          byte[] packet = ReadPacket(input);
          if (packet == null) {
            break;
          }

          byte[] response = this.ProcessPacket(packet);
          if (response != null) {
            WritePacket(output, response);
          }

        }

      }
      finally {
        this.CloseAllHandles();
      }

    }

    /// <summary>
    /// Reads one length-prefixed packet (returns null at the end of the stream).
    /// </summary>
    public static byte[] ReadPacket(Stream input) {

      byte[] lengthBytes = new byte[4];
      if (!ReadExactly(input, lengthBytes, 4, true)) {
        return null;
      }

      uint length = ((uint)lengthBytes[0] << 24) | ((uint)lengthBytes[1] << 16) | ((uint)lengthBytes[2] << 8) | lengthBytes[3];
      if (length == 0 || length > MaxPacketLength) {
        throw new InvalidDataException("Invalid SFTP packet length " + length.ToString(CultureInfo.InvariantCulture) + ".");
      }

      byte[] packet = new byte[length];
      ReadExactly(input, packet, (int)length, false);

      return packet;
    }

    /// <summary>
    /// Writes one packet incl. its length prefix.
    /// </summary>
    public static void WritePacket(Stream output, byte[] payload) {

      byte[] lengthBytes = new byte[] {
        (byte)(payload.Length >> 24), (byte)(payload.Length >> 16), (byte)(payload.Length >> 8), (byte)payload.Length
      };

      output.Write(lengthBytes, 0, 4);
      output.Write(payload, 0, payload.Length);
      output.Flush();

    }

    private static bool ReadExactly(Stream input, byte[] buffer, int count, bool allowEndOfStream) {

      int totalRead = 0;

      while (totalRead < count) {

        int read = input.Read(buffer, totalRead, count - totalRead);
        if (read <= 0) {

          if (allowEndOfStream && totalRead == 0) {
            return false;
          }

          throw new EndOfStreamException("The SFTP stream ended within a packet.");
        }

        totalRead += read;

      }

      return true;
    }

    #endregion

    #region " Dispatch "

    /// <summary>
    /// Processes a single packet (without length prefix) and returns the response payload.
    /// </summary>
    public byte[] ProcessPacket(byte[] packet) {

      AfsSftpPacketReader reader = new AfsSftpPacketReader(packet);
      byte type = reader.ReadByte();

      if (type == AfsSftpConstants.SSH_FXP_INIT) {
        return this.HandleInit(reader);
      }

      uint requestId = 0;

      try {

        requestId = reader.ReadUInt32();

        if (!_Initialized) {
          return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "The session is not initialized.");
        }

        switch (type) {
          case AfsSftpConstants.SSH_FXP_OPEN:
            return this.HandleOpen(requestId, reader);
          case AfsSftpConstants.SSH_FXP_CLOSE:
            return this.HandleClose(requestId, reader);
          case AfsSftpConstants.SSH_FXP_READ:
            return this.HandleRead(requestId, reader);
          case AfsSftpConstants.SSH_FXP_WRITE:
            return this.HandleWrite(requestId, reader);
          case AfsSftpConstants.SSH_FXP_STAT:
          case AfsSftpConstants.SSH_FXP_LSTAT:
            return this.HandleStat(requestId, reader);
          case AfsSftpConstants.SSH_FXP_FSTAT:
            return this.HandleFStat(requestId, reader);
          case AfsSftpConstants.SSH_FXP_SETSTAT:
            return this.HandleSetStat(requestId, reader);
          case AfsSftpConstants.SSH_FXP_FSETSTAT:
            return this.HandleFSetStat(requestId, reader);
          case AfsSftpConstants.SSH_FXP_OPENDIR:
            return this.HandleOpenDir(requestId, reader);
          case AfsSftpConstants.SSH_FXP_READDIR:
            return this.HandleReadDir(requestId, reader);
          case AfsSftpConstants.SSH_FXP_REMOVE:
            _FileSystem.RemoveFile(reader.ReadString());
            return BuildOk(requestId);
          case AfsSftpConstants.SSH_FXP_MKDIR:
            _FileSystem.CreateDirectory(reader.ReadString());
            return BuildOk(requestId);
          case AfsSftpConstants.SSH_FXP_RMDIR:
            _FileSystem.RemoveDirectory(reader.ReadString());
            return BuildOk(requestId);
          case AfsSftpConstants.SSH_FXP_REALPATH:
            return this.HandleRealPath(requestId, reader);
          case AfsSftpConstants.SSH_FXP_RENAME:
            return this.HandleRename(requestId, reader, false);
          case AfsSftpConstants.SSH_FXP_EXTENDED:
            return this.HandleExtended(requestId, reader);
          default:
            return BuildStatus(requestId, AfsSftpConstants.SSH_FX_OP_UNSUPPORTED, "Operation not supported.");
        }

      }
      catch (Exception ex) {
        return BuildStatus(requestId, MapExceptionToStatus(ex), ex.Message);
      }

    }

    /// <summary>
    /// Maps exceptions to SFTP status codes.
    /// </summary>
    public static uint MapExceptionToStatus(Exception ex) {

      if (ex is FileNotFoundException || ex is DirectoryNotFoundException) {
        return AfsSftpConstants.SSH_FX_NO_SUCH_FILE;
      }
      if (ex is UnauthorizedAccessException) {
        return AfsSftpConstants.SSH_FX_PERMISSION_DENIED;
      }
      if (ex is InvalidDataException) {
        return AfsSftpConstants.SSH_FX_BAD_MESSAGE;
      }
      if (ex is NotSupportedException) {
        return AfsSftpConstants.SSH_FX_OP_UNSUPPORTED;
      }

      return AfsSftpConstants.SSH_FX_FAILURE;
    }

    #endregion

    #region " Handlers "

    private byte[] HandleInit(AfsSftpPacketReader reader) {

      reader.ReadUInt32();
      _Initialized = true;

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_VERSION);
      writer.WriteUInt32(AfsSftpConstants.ProtocolVersion);

      writer.WriteString(AfsSftpConstants.ExtensionPosixRename);
      writer.WriteString("1");
      writer.WriteString(AfsSftpConstants.ExtensionStatVfs);
      writer.WriteString("2");
      writer.WriteString(AfsSftpConstants.ExtensionFStatVfs);
      writer.WriteString("2");
      writer.WriteString(AfsSftpConstants.ExtensionFsync);
      writer.WriteString("1");
      writer.WriteString(AfsSftpConstants.ExtensionLimits);
      writer.WriteString("1");

      return writer.ToArray();
    }

    private byte[] HandleOpen(uint requestId, AfsSftpPacketReader reader) {

      string path = AfsSftpFileSystem.ResolvePath(reader.ReadString());
      uint flags = reader.ReadUInt32();
      reader.ReadAttributes();

      bool wantsRead = (flags & AfsSftpConstants.SSH_FXF_READ) != 0;
      bool wantsWrite = (flags & (AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_APPEND)) != 0;
      bool create = (flags & AfsSftpConstants.SSH_FXF_CREAT) != 0;
      bool truncate = (flags & AfsSftpConstants.SSH_FXF_TRUNC) != 0;
      bool exclusive = (flags & AfsSftpConstants.SSH_FXF_EXCL) != 0;

      AfsExplorerEntry existing = _FileSystem.TryGetEntry(path);

      if (existing != null && existing.IsDirectory) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "The path is a directory.");
      }

      if (existing == null) {

        if (!wantsWrite || !create) {
          return BuildStatus(requestId, AfsSftpConstants.SSH_FX_NO_SUCH_FILE, "The file does not exist.");
        }

        AfsExplorerEntry parent = _FileSystem.GetEntry(AfsPathUtil.GetParent(path));
        _FileSystem.EnsureWritableDirectory(parent);
        AfsPathUtil.ValidateName(AfsPathUtil.GetName(path));

      }
      else {

        if (create && exclusive) {
          return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "The file already exists.");
        }
        if (wantsWrite && existing.IsReadOnly) {
          return BuildStatus(requestId, AfsSftpConstants.SSH_FX_PERMISSION_DENIED, "The file is read-only.");
        }

      }

      if (!wantsRead && !wantsWrite) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "Neither read nor write access was requested.");
      }

      if (_Handles.Count >= MaxOpenHandles) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "Too many open handles.");
      }

      AfsSftpHandle handle = new AfsSftpHandle(path, false);

      if (wantsWrite) {

        handle.CanWrite = true;
        handle.AppendMode = (flags & AfsSftpConstants.SSH_FXF_APPEND) != 0;

        if (existing != null && !truncate) {
          // random access / append on an existing file -> start with the current content
          handle.CreateSpool((Stream spool) => _FileSystem.ReadContentToStream(path, spool));
        }
        else {
          handle.CreateSpool(null);
        }

        // new or truncated files have to exist after CLOSE even if no data is written
        if (existing == null || truncate) {
          handle.IsDirty = true;
        }

      }

      return BuildHandle(requestId, this.RegisterHandle(handle));
    }

    private byte[] HandleClose(uint requestId, AfsSftpPacketReader reader) {

      string handleId = reader.ReadString();
      AfsSftpHandle handle = this.GetHandle(handleId);
      _Handles.Remove(handleId);

      try {
        this.Commit(handle);
      }
      finally {
        handle.DisposeSpool();
      }

      return BuildOk(requestId);
    }

    private byte[] HandleRead(uint requestId, AfsSftpPacketReader reader) {

      AfsSftpHandle handle = this.GetHandle(reader.ReadString());
      ulong offset = reader.ReadUInt64();
      uint length = reader.ReadUInt32();

      if (handle.IsDirectory) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "The handle is a directory handle.");
      }

      int count = (int)Math.Min(length, (uint)MaxReadLength);
      byte[] data;

      if (handle.Spool != null) {

        if ((long)offset >= handle.Spool.Length) {
          data = new byte[0];
        }
        else {
          handle.Spool.Position = (long)offset;
          byte[] buffer = new byte[count];
          int read = handle.Spool.Read(buffer, 0, count);
          data = new byte[read];
          Buffer.BlockCopy(buffer, 0, data, 0, read);
        }

      }
      else {
        data = _FileSystem.ReadContent(handle.Path, (long)offset, count);
      }

      if (data.Length == 0) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_EOF, "End of file.");
      }

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_DATA);
      writer.WriteUInt32(requestId);
      writer.WriteBinary(data);

      return writer.ToArray();
    }

    private byte[] HandleWrite(uint requestId, AfsSftpPacketReader reader) {

      AfsSftpHandle handle = this.GetHandle(reader.ReadString());
      ulong offset = reader.ReadUInt64();
      byte[] data = reader.ReadBinary();

      if (handle.IsDirectory || !handle.CanWrite || handle.Spool == null) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_PERMISSION_DENIED, "The handle is not opened for writing.");
      }

      if (handle.AppendMode) {
        handle.Spool.Position = handle.Spool.Length;
      }
      else {

        // writing behind the end -> the gap is filled with zeros (sparse semantics)
        if ((long)offset > handle.Spool.Length) {
          handle.Spool.SetLength((long)offset);
        }
        handle.Spool.Position = (long)offset;

      }

      handle.Spool.Write(data, 0, data.Length);
      handle.IsDirty = true;

      return BuildOk(requestId);
    }

    private byte[] HandleStat(uint requestId, AfsSftpPacketReader reader) {

      AfsExplorerEntry entry = _FileSystem.GetEntry(reader.ReadString());

      return BuildAttrs(requestId, AfsSftpFileSystem.BuildAttributes(entry));
    }

    private byte[] HandleFStat(uint requestId, AfsSftpPacketReader reader) {

      AfsSftpHandle handle = this.GetHandle(reader.ReadString());

      AfsExplorerEntry entry = _FileSystem.TryGetEntry(handle.Path);
      AfsSftpAttributes attributes;

      if (entry != null) {
        attributes = AfsSftpFileSystem.BuildAttributes(entry);
      }
      else {
        // the file is not yet committed (new file within an open write handle)
        AfsExplorerEntry pending = new AfsExplorerEntry();
        pending.Path = handle.Path;
        pending.Name = AfsPathUtil.GetName(handle.Path);
        pending.TimeOfLastWrite = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        attributes = AfsSftpFileSystem.BuildAttributes(pending);
      }

      if (handle.Spool != null) {
        attributes.Size = (ulong)handle.Spool.Length;
      }

      return BuildAttrs(requestId, attributes);
    }

    private byte[] HandleSetStat(uint requestId, AfsSftpPacketReader reader) {

      string path = reader.ReadString();
      AfsSftpAttributes attributes = reader.ReadAttributes();

      AfsExplorerEntry entry = _FileSystem.GetEntry(path);
      this.ApplyAttributes(entry, null, attributes);

      return BuildOk(requestId);
    }

    private byte[] HandleFSetStat(uint requestId, AfsSftpPacketReader reader) {

      AfsSftpHandle handle = this.GetHandle(reader.ReadString());
      AfsSftpAttributes attributes = reader.ReadAttributes();

      AfsExplorerEntry entry = _FileSystem.TryGetEntry(handle.Path);
      this.ApplyAttributes(entry, handle, attributes);

      return BuildOk(requestId);
    }

    /// <summary>
    /// Applies SETSTAT values: size (truncate) is supported, times are applied best effort,
    /// permissions/owner are silently accepted (the virtual tree has no POSIX permissions) - sync tools like
    /// SyncBackPro and WebDrive would abort the whole transfer otherwise.
    /// </summary>
    private void ApplyAttributes(AfsExplorerEntry entry, AfsSftpHandle handle, AfsSftpAttributes attributes) {

      if (attributes.HasSize) {

        if (entry != null && entry.IsDirectory) {
          throw new IOException("The size of a directory cannot be changed.");
        }

        if (handle != null && handle.Spool != null) {
          handle.Spool.SetLength((long)attributes.Size);
          handle.IsDirty = true;
        }
        else if (entry != null && (ulong)entry.SizeBytes != attributes.Size) {
          this.TruncateFile(entry, (long)attributes.Size);
        }

      }

      if (attributes.HasTimes && entry != null && !entry.IsDirectory) {

        // pending writes have to be committed before, otherwise the commit overwrites the timestamp
        if (handle != null) {
          this.Commit(handle);
        }

        _FileSystem.TrySetModificationTime(entry.Path, attributes.ModificationTime);

      }

    }

    private void TruncateFile(AfsExplorerEntry entry, long newSize) {

      if (entry.IsReadOnly) {
        throw new UnauthorizedAccessException("The file is read-only.");
      }

      using (MemoryStream buffer = new MemoryStream()) {

        _FileSystem.ReadContentToStream(entry.Path, buffer);
        buffer.SetLength(newSize);
        buffer.Position = 0;
        _FileSystem.WriteContent(entry.Path, buffer);

      }

    }

    private byte[] HandleOpenDir(uint requestId, AfsSftpPacketReader reader) {

      string path = AfsSftpFileSystem.ResolvePath(reader.ReadString());
      AfsExplorerEntry entry = _FileSystem.GetEntry(path);

      if (!entry.IsDirectory) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_NO_SUCH_FILE, "The path is not a directory.");
      }
      if (_Handles.Count >= MaxOpenHandles) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "Too many open handles.");
      }

      return BuildHandle(requestId, this.RegisterHandle(new AfsSftpHandle(path, true)));
    }

    private byte[] HandleReadDir(uint requestId, AfsSftpPacketReader reader) {

      AfsSftpHandle handle = this.GetHandle(reader.ReadString());

      if (!handle.IsDirectory) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_FAILURE, "The handle is not a directory handle.");
      }
      if (handle.DirectoryListed) {
        return BuildStatus(requestId, AfsSftpConstants.SSH_FX_EOF, "End of directory.");
      }

      handle.DirectoryListed = true;

      List<AfsExplorerEntry> entries = new List<AfsExplorerEntry>();

      AfsExplorerEntry self = _FileSystem.GetEntry(handle.Path);
      entries.Add(CloneWithName(self, "."));

      AfsExplorerEntry parent = _FileSystem.GetEntry(AfsPathUtil.GetParent(handle.Path));
      entries.Add(CloneWithName(parent, ".."));

      entries.AddRange(_FileSystem.ListDirectory(handle.Path));

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_NAME);
      writer.WriteUInt32(requestId);
      writer.WriteUInt32((uint)entries.Count);

      foreach (AfsExplorerEntry entry in entries) {

        AfsSftpAttributes attributes = AfsSftpFileSystem.BuildAttributes(entry);
        writer.WriteString(entry.Name);
        writer.WriteString(AfsSftpFileSystem.BuildLongName(entry, attributes));
        writer.WriteAttributes(attributes);

      }

      return writer.ToArray();
    }

    private byte[] HandleRealPath(uint requestId, AfsSftpPacketReader reader) {

      string path = AfsSftpFileSystem.ResolvePath(reader.ReadString());

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_NAME);
      writer.WriteUInt32(requestId);
      writer.WriteUInt32(1);
      writer.WriteString(path);
      writer.WriteString(path);
      writer.WriteAttributes(new AfsSftpAttributes());

      return writer.ToArray();
    }

    private byte[] HandleRename(uint requestId, AfsSftpPacketReader reader, bool overwrite) {

      string sourcePath = reader.ReadString();
      string targetPath = reader.ReadString();

      _FileSystem.Rename(sourcePath, targetPath, overwrite);

      return BuildOk(requestId);
    }

    private byte[] HandleExtended(uint requestId, AfsSftpPacketReader reader) {

      string extensionName = reader.ReadString();

      if (extensionName == AfsSftpConstants.ExtensionPosixRename) {
        return this.HandleRename(requestId, reader, true);
      }

      if (extensionName == AfsSftpConstants.ExtensionStatVfs) {
        _FileSystem.GetEntry(reader.ReadString());
        return BuildStatVfs(requestId);
      }

      if (extensionName == AfsSftpConstants.ExtensionFStatVfs) {
        this.GetHandle(reader.ReadString());
        return BuildStatVfs(requestId);
      }

      if (extensionName == AfsSftpConstants.ExtensionFsync) {
        AfsSftpHandle handle = this.GetHandle(reader.ReadString());
        this.Commit(handle);
        return BuildOk(requestId);
      }

      if (extensionName == AfsSftpConstants.ExtensionLimits) {

        AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
        writer.WriteByte(AfsSftpConstants.SSH_FXP_EXTENDED_REPLY);
        writer.WriteUInt32(requestId);
        writer.WriteUInt64(MaxPacketLength);
        writer.WriteUInt64(MaxReadLength);
        writer.WriteUInt64(MaxPacketLength - 1024);
        writer.WriteUInt64(MaxOpenHandles);

        return writer.ToArray();
      }

      return BuildStatus(requestId, AfsSftpConstants.SSH_FX_OP_UNSUPPORTED, "Extension '" + extensionName + "' is not supported.");
    }

    #endregion

    #region " Handle Management "

    private string RegisterHandle(AfsSftpHandle handle) {

      string handleId = _NextHandleId.ToString(CultureInfo.InvariantCulture);
      _NextHandleId++;
      _Handles[handleId] = handle;

      return handleId;
    }

    private AfsSftpHandle GetHandle(string handleId) {

      AfsSftpHandle handle;
      if (!_Handles.TryGetValue(handleId, out handle)) {
        throw new InvalidDataException("Invalid handle.");
      }

      return handle;
    }

    /// <summary>
    /// Writes the spooled content of a dirty handle into the repository.
    /// </summary>
    private void Commit(AfsSftpHandle handle) {

      if (!handle.IsDirty || handle.Spool == null) {
        return;
      }

      handle.Spool.Position = 0;
      _FileSystem.WriteContent(handle.Path, handle.Spool);
      handle.IsDirty = false;

    }

    /// <summary>
    /// Closes (and commits) all handles - used when the session ends.
    /// Commit errors are ignored here, because there is no client anymore to report them to.
    /// </summary>
    private void CloseAllHandles() {

      foreach (AfsSftpHandle handle in _Handles.Values.ToArray()) {

        try {
          this.Commit(handle);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) {
          // the session is gone - nothing to report to
        }
        finally {
          handle.DisposeSpool();
        }

      }

      _Handles.Clear();

    }

    #endregion

    #region " Response Builders "

    private static AfsExplorerEntry CloneWithName(AfsExplorerEntry source, string name) {

      AfsExplorerEntry clone = new AfsExplorerEntry();
      clone.Path = source.Path;
      clone.Name = name;
      clone.IsDirectory = true;
      clone.IsVirtual = source.IsVirtual;
      clone.IsMountPoint = source.IsMountPoint;
      clone.IsReadOnly = source.IsReadOnly;
      clone.TimeOfLastWrite = source.TimeOfLastWrite;
      clone.ProviderType = source.ProviderType;

      return clone;
    }

    private static byte[] BuildOk(uint requestId) {
      return BuildStatus(requestId, AfsSftpConstants.SSH_FX_OK, "OK");
    }

    private static byte[] BuildStatus(uint requestId, uint statusCode, string message) {

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_STATUS);
      writer.WriteUInt32(requestId);
      writer.WriteUInt32(statusCode);
      writer.WriteString(message);
      writer.WriteString("en");

      return writer.ToArray();
    }

    private static byte[] BuildHandle(uint requestId, string handleId) {

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_HANDLE);
      writer.WriteUInt32(requestId);
      writer.WriteString(handleId);

      return writer.ToArray();
    }

    private static byte[] BuildAttrs(uint requestId, AfsSftpAttributes attributes) {

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_ATTRS);
      writer.WriteUInt32(requestId);
      writer.WriteAttributes(attributes);

      return writer.ToArray();
    }

    /// <summary>
    /// The virtual tree has no real capacity - a large, stable value is reported, so that clients like
    /// WebDrive (which map the drive size from statvfs) do not block uploads.
    /// </summary>
    private static byte[] BuildStatVfs(uint requestId) {

      const ulong blockSize = 4096;
      const ulong totalBlocks = (1UL << 40) / blockSize;

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(AfsSftpConstants.SSH_FXP_EXTENDED_REPLY);
      writer.WriteUInt32(requestId);
      writer.WriteUInt64(blockSize);
      writer.WriteUInt64(blockSize);
      writer.WriteUInt64(totalBlocks);
      writer.WriteUInt64(totalBlocks);
      writer.WriteUInt64(totalBlocks);
      writer.WriteUInt64(1000000);
      writer.WriteUInt64(1000000);
      writer.WriteUInt64(1000000);
      writer.WriteUInt64(0);
      writer.WriteUInt64(0);
      writer.WriteUInt64(255);

      return writer.ToArray();
    }

    #endregion

  }

}
