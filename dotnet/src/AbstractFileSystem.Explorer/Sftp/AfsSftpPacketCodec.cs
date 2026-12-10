using System.Text;

namespace System.IO.Abstraction.Explorer.Sftp {

  /// <summary>
  /// Reads the SSH wire data types (big endian uint32/uint64, length-prefixed strings) from a packet payload.
  /// </summary>
  public class AfsSftpPacketReader {

    private byte[] _Buffer;
    private int _Position;
    private int _End;

    public AfsSftpPacketReader(byte[] buffer) : this(buffer, 0, buffer.Length) {
    }

    public AfsSftpPacketReader(byte[] buffer, int offset, int count) {

      if (buffer == null) {
        throw new ArgumentNullException(nameof(buffer));
      }

      _Buffer = buffer;
      _Position = offset;
      _End = offset + count;

    }

    public int Remaining {
      get {
        return _End - _Position;
      }
    }

    /// <summary>
    /// Reads a single byte.
    /// </summary>
    public byte ReadByte() {

      this.EnsureAvailable(1);
      byte value = _Buffer[_Position];
      _Position++;

      return value;
    }

    /// <summary>
    /// Reads a big endian uint32.
    /// </summary>
    public uint ReadUInt32() {

      this.EnsureAvailable(4);
      uint value = (
        ((uint)_Buffer[_Position] << 24) |
        ((uint)_Buffer[_Position + 1] << 16) |
        ((uint)_Buffer[_Position + 2] << 8) |
        (uint)_Buffer[_Position + 3]
      );
      _Position += 4;

      return value;
    }

    /// <summary>
    /// Reads a big endian uint64.
    /// </summary>
    public ulong ReadUInt64() {

      ulong high = this.ReadUInt32();
      ulong low = this.ReadUInt32();

      return (high << 32) | low;
    }

    /// <summary>
    /// Reads a length-prefixed binary string.
    /// </summary>
    public byte[] ReadBinary() {

      uint length = this.ReadUInt32();
      if (length > (uint)this.Remaining) {
        throw new InvalidDataException("The SFTP packet is truncated.");
      }

      byte[] value = new byte[length];
      Buffer.BlockCopy(_Buffer, _Position, value, 0, (int)length);
      _Position += (int)length;

      return value;
    }

    /// <summary>
    /// Reads a length-prefixed UTF-8 string.
    /// </summary>
    public string ReadString() {

      byte[] value = this.ReadBinary();

      return Encoding.UTF8.GetString(value);
    }

    /// <summary>
    /// Reads an SFTP v3 ATTRS structure.
    /// </summary>
    public AfsSftpAttributes ReadAttributes() {

      AfsSftpAttributes attributes = new AfsSftpAttributes();
      uint flags = this.ReadUInt32();

      if ((flags & AfsSftpConstants.SSH_FILEXFER_ATTR_SIZE) != 0) {
        attributes.Size = this.ReadUInt64();
      }

      if ((flags & AfsSftpConstants.SSH_FILEXFER_ATTR_UIDGID) != 0) {
        uint uid = this.ReadUInt32();
        uint gid = this.ReadUInt32();
        attributes.SetUidGid(uid, gid);
      }

      if ((flags & AfsSftpConstants.SSH_FILEXFER_ATTR_PERMISSIONS) != 0) {
        attributes.Permissions = this.ReadUInt32();
      }

      if ((flags & AfsSftpConstants.SSH_FILEXFER_ATTR_ACMODTIME) != 0) {
        uint accessTime = this.ReadUInt32();
        uint modificationTime = this.ReadUInt32();
        attributes.SetTimes(accessTime, modificationTime);
      }

      if ((flags & AfsSftpConstants.SSH_FILEXFER_ATTR_EXTENDED) != 0) {

        uint extendedCount = this.ReadUInt32();
        for (uint i = 0; i < extendedCount; i++) {
          this.ReadString();
          this.ReadString();
        }

      }

      return attributes;
    }

    private void EnsureAvailable(int count) {

      if (_Position + count > _End) {
        throw new InvalidDataException("The SFTP packet is truncated.");
      }

    }

  }

  /// <summary>
  /// Writes the SSH wire data types (big endian uint32/uint64, length-prefixed strings) into a packet payload.
  /// </summary>
  public class AfsSftpPacketWriter {

    private MemoryStream _Stream = new MemoryStream();

    /// <summary>
    /// Writes a single byte.
    /// </summary>
    public void WriteByte(byte value) {
      _Stream.WriteByte(value);
    }

    /// <summary>
    /// Writes a big endian uint32.
    /// </summary>
    public void WriteUInt32(uint value) {

      _Stream.WriteByte((byte)(value >> 24));
      _Stream.WriteByte((byte)(value >> 16));
      _Stream.WriteByte((byte)(value >> 8));
      _Stream.WriteByte((byte)value);

    }

    /// <summary>
    /// Writes a big endian uint64.
    /// </summary>
    public void WriteUInt64(ulong value) {

      this.WriteUInt32((uint)(value >> 32));
      this.WriteUInt32((uint)value);

    }

    /// <summary>
    /// Writes a length-prefixed binary string.
    /// </summary>
    public void WriteBinary(byte[] value, int offset, int count) {

      this.WriteUInt32((uint)count);
      _Stream.Write(value, offset, count);

    }

    /// <summary>
    /// Writes a length-prefixed binary string.
    /// </summary>
    public void WriteBinary(byte[] value) {
      this.WriteBinary(value, 0, value.Length);
    }

    /// <summary>
    /// Writes a length-prefixed UTF-8 string.
    /// </summary>
    public void WriteString(string value) {

      if (value == null) {
        value = string.Empty;
      }

      this.WriteBinary(Encoding.UTF8.GetBytes(value));

    }

    /// <summary>
    /// Writes an SFTP v3 ATTRS structure.
    /// </summary>
    public void WriteAttributes(AfsSftpAttributes attributes) {

      // extended attributes are never sent by this server
      uint flags = attributes.Flags & ~AfsSftpConstants.SSH_FILEXFER_ATTR_EXTENDED;
      this.WriteUInt32(flags);

      if (attributes.HasSize) {
        this.WriteUInt64(attributes.Size);
      }

      if (attributes.HasUidGid) {
        this.WriteUInt32(attributes.Uid);
        this.WriteUInt32(attributes.Gid);
      }

      if (attributes.HasPermissions) {
        this.WriteUInt32(attributes.Permissions);
      }

      if (attributes.HasTimes) {
        this.WriteUInt32(attributes.AccessTime);
        this.WriteUInt32(attributes.ModificationTime);
      }

    }

    /// <summary>
    /// Returns the written payload (without the outer length prefix).
    /// </summary>
    public byte[] ToArray() {
      return _Stream.ToArray();
    }

  }

}
