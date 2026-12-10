using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Sftp;
using System.Text;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsSftpServerTests {

    private string _TempRoot;
    private string _DirA;
    private AfsSftpServer _Server;
    private uint _NextRequestId = 1;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsSftpTests", Guid.NewGuid().ToString("N"));
      _DirA = Path.Combine(_TempRoot, "A");
      Directory.CreateDirectory(_DirA);
      Directory.CreateDirectory(Path.Combine(_DirA, "Sub"));
      File.WriteAllText(Path.Combine(_DirA, "hello.txt"), "Hello World");

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      registry.Register(new AfsLocalRepositoryProviderFactory(new string[0]));

      AfsInMemoryMountTreeStore store = new AfsInMemoryMountTreeStore();
      store.SaveMountPoints("default", new AfsMountPointDefinition[] {
        CreateMount("/Data/A", _DirA, false),
        CreateMount("/ReadOnly", _DirA, true)
      });

      AfsExplorerSessionManager sessionManager = new AfsExplorerSessionManager(
        store, new AfsFixedProfileContext("default"), registry, null
      );

      AfsExplorerService explorer = new AfsExplorerService(
        sessionManager,
        new AfsExplorerApplicationHost("Test", "Test", true),
        new AfsGenericShellConvenienceProvider()
      );

      _Server = new AfsSftpServer(new AfsSftpFileSystem(explorer));

      AfsSftpPacketWriter init = new AfsSftpPacketWriter();
      init.WriteByte(AfsSftpConstants.SSH_FXP_INIT);
      init.WriteUInt32(3);
      byte[] version = _Server.ProcessPacket(init.ToArray());
      Assert.AreEqual(AfsSftpConstants.SSH_FXP_VERSION, version[0]);

    }

    [TestCleanup]
    public void Cleanup() {

      if (Directory.Exists(_TempRoot)) {
        Directory.Delete(_TempRoot, true);
      }

    }

    private static AfsMountPointDefinition CreateMount(string mountPath, string rootDirectory, bool isReadOnly) {

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.MountPath = mountPath;
      mountPoint.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      mountPoint.IsReadOnly = isReadOnly;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = rootDirectory;

      return mountPoint;
    }

    #region " Client Helpers "

    private AfsSftpPacketReader Send(byte type, Action<AfsSftpPacketWriter> writeBody, out byte responseType) {

      uint requestId = _NextRequestId;
      _NextRequestId++;

      AfsSftpPacketWriter writer = new AfsSftpPacketWriter();
      writer.WriteByte(type);
      writer.WriteUInt32(requestId);
      writeBody.Invoke(writer);

      AfsSftpPacketReader reader = new AfsSftpPacketReader(_Server.ProcessPacket(writer.ToArray()));
      responseType = reader.ReadByte();
      Assert.AreEqual(requestId, reader.ReadUInt32());

      return reader;
    }

    private uint SendForStatus(byte type, Action<AfsSftpPacketWriter> writeBody) {

      byte responseType;
      AfsSftpPacketReader reader = this.Send(type, writeBody, out responseType);
      Assert.AreEqual(AfsSftpConstants.SSH_FXP_STATUS, responseType);

      return reader.ReadUInt32();
    }

    private string Open(string path, uint flags) {

      byte responseType;
      AfsSftpPacketReader reader = this.Send(AfsSftpConstants.SSH_FXP_OPEN, (AfsSftpPacketWriter w) => {
        w.WriteString(path);
        w.WriteUInt32(flags);
        w.WriteAttributes(new AfsSftpAttributes());
      }, out responseType);

      Assert.AreEqual(AfsSftpConstants.SSH_FXP_HANDLE, responseType);

      return reader.ReadString();
    }

    private void Write(string handle, ulong offset, string text) {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_WRITE, (AfsSftpPacketWriter w) => {
        w.WriteString(handle);
        w.WriteUInt64(offset);
        w.WriteBinary(Encoding.UTF8.GetBytes(text));
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);

    }

    private void Close(string handle) {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_CLOSE, (AfsSftpPacketWriter w) => w.WriteString(handle));
      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);

    }

    private string[] ReadDir(string path) {

      byte responseType;
      AfsSftpPacketReader reader = this.Send(AfsSftpConstants.SSH_FXP_OPENDIR, (AfsSftpPacketWriter w) => w.WriteString(path), out responseType);
      Assert.AreEqual(AfsSftpConstants.SSH_FXP_HANDLE, responseType);
      string handle = reader.ReadString();

      reader = this.Send(AfsSftpConstants.SSH_FXP_READDIR, (AfsSftpPacketWriter w) => w.WriteString(handle), out responseType);
      Assert.AreEqual(AfsSftpConstants.SSH_FXP_NAME, responseType);

      uint count = reader.ReadUInt32();
      List<string> names = new List<string>();
      for (uint i = 0; i < count; i++) {
        names.Add(reader.ReadString());
        reader.ReadString();
        reader.ReadAttributes();
      }

      uint eofStatus = this.SendForStatus(AfsSftpConstants.SSH_FXP_READDIR, (AfsSftpPacketWriter w) => w.WriteString(handle));
      Assert.AreEqual(AfsSftpConstants.SSH_FX_EOF, eofStatus);
      this.Close(handle);

      return names.ToArray();
    }

    #endregion

    [TestMethod]
    public void ResolvePath_CollapsesDotDotWithinJail() {

      Assert.AreEqual("/", AfsSftpFileSystem.ResolvePath("/../../.."));
      Assert.AreEqual("/Data", AfsSftpFileSystem.ResolvePath("/Data/A/.."));
      Assert.AreEqual("/etc/passwd", AfsSftpFileSystem.ResolvePath("../../etc/passwd"));
      Assert.AreEqual("/Data/A", AfsSftpFileSystem.ResolvePath("\\Data\\.\\A\\"));

    }

    [TestMethod]
    public void RealPath_DotReturnsRoot() {

      byte responseType;
      AfsSftpPacketReader reader = this.Send(AfsSftpConstants.SSH_FXP_REALPATH, (AfsSftpPacketWriter w) => w.WriteString("."), out responseType);

      Assert.AreEqual(AfsSftpConstants.SSH_FXP_NAME, responseType);
      Assert.AreEqual(1u, reader.ReadUInt32());
      Assert.AreEqual("/", reader.ReadString());

    }

    [TestMethod]
    public void ReadDir_ListsVirtualRootAndMountContent() {

      CollectionAssert.AreEquivalent(new string[] { ".", "..", "Data", "ReadOnly" }, this.ReadDir("/"));
      CollectionAssert.AreEquivalent(new string[] { ".", "..", "Sub", "hello.txt" }, this.ReadDir("/Data/A"));

    }

    [TestMethod]
    public void Stat_File_ReturnsSizeAndRegularFileMode() {

      byte responseType;
      AfsSftpPacketReader reader = this.Send(AfsSftpConstants.SSH_FXP_STAT, (AfsSftpPacketWriter w) => w.WriteString("/Data/A/hello.txt"), out responseType);

      Assert.AreEqual(AfsSftpConstants.SSH_FXP_ATTRS, responseType);
      AfsSftpAttributes attributes = reader.ReadAttributes();
      Assert.AreEqual(11ul, attributes.Size);
      Assert.AreEqual(AfsSftpConstants.S_IFREG, attributes.Permissions & 0xF000);
      Assert.IsTrue(attributes.ModificationTime > 0);

    }

    [TestMethod]
    public void Stat_Missing_ReturnsNoSuchFile() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_STAT, (AfsSftpPacketWriter w) => w.WriteString("/Data/A/missing.txt"));

      Assert.AreEqual(AfsSftpConstants.SSH_FX_NO_SUCH_FILE, status);

    }

    [TestMethod]
    public void Read_WithOffset_ReturnsRangeAndEof() {

      string handle = this.Open("/Data/A/hello.txt", AfsSftpConstants.SSH_FXF_READ);

      byte responseType;
      AfsSftpPacketReader reader = this.Send(AfsSftpConstants.SSH_FXP_READ, (AfsSftpPacketWriter w) => {
        w.WriteString(handle);
        w.WriteUInt64(6);
        w.WriteUInt32(100);
      }, out responseType);

      Assert.AreEqual(AfsSftpConstants.SSH_FXP_DATA, responseType);
      Assert.AreEqual("World", Encoding.UTF8.GetString(reader.ReadBinary()));

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_READ, (AfsSftpPacketWriter w) => {
        w.WriteString(handle);
        w.WriteUInt64(11);
        w.WriteUInt32(100);
      });
      Assert.AreEqual(AfsSftpConstants.SSH_FX_EOF, status);

      this.Close(handle);

    }

    [TestMethod]
    public void Write_OutOfOrderChunks_AreCommittedOnClose() {

      string handle = this.Open("/Data/A/new.txt", AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_CREAT | AfsSftpConstants.SSH_FXF_TRUNC);

      this.Write(handle, 6, "World");
      this.Write(handle, 0, "Hello ");
      this.Close(handle);

      Assert.AreEqual("Hello World", File.ReadAllText(Path.Combine(_DirA, "new.txt")));

    }

    [TestMethod]
    public void Write_EmptyNewFile_IsCreatedOnClose() {

      string handle = this.Open("/Data/A/empty.txt", AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_CREAT | AfsSftpConstants.SSH_FXF_TRUNC);
      this.Close(handle);

      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "empty.txt")));

    }

    [TestMethod]
    public void Write_RandomAccessOnExistingFile_KeepsOtherContent() {

      string handle = this.Open("/Data/A/hello.txt", AfsSftpConstants.SSH_FXF_READ | AfsSftpConstants.SSH_FXF_WRITE);
      this.Write(handle, 0, "J");
      this.Close(handle);

      Assert.AreEqual("Jello World", File.ReadAllText(Path.Combine(_DirA, "hello.txt")));

    }

    [TestMethod]
    public void Open_Exclusive_OnExistingFile_Fails() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_OPEN, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/A/hello.txt");
        w.WriteUInt32(AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_CREAT | AfsSftpConstants.SSH_FXF_EXCL);
        w.WriteAttributes(new AfsSftpAttributes());
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_FAILURE, status);

    }

    [TestMethod]
    public void Write_IntoReadOnlyMount_IsDenied() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_OPEN, (AfsSftpPacketWriter w) => {
        w.WriteString("/ReadOnly/hello.txt");
        w.WriteUInt32(AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_TRUNC);
        w.WriteAttributes(new AfsSftpAttributes());
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_PERMISSION_DENIED, status);

    }

    [TestMethod]
    public void Write_IntoVirtualDirectory_IsDenied() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_OPEN, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/new.txt");
        w.WriteUInt32(AfsSftpConstants.SSH_FXF_WRITE | AfsSftpConstants.SSH_FXF_CREAT);
        w.WriteAttributes(new AfsSftpAttributes());
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_PERMISSION_DENIED, status);

    }

    [TestMethod]
    public void MkDirAndRmDir_Work() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_MKDIR, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/A/NewDir");
        w.WriteAttributes(new AfsSftpAttributes());
      });
      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);
      Assert.IsTrue(Directory.Exists(Path.Combine(_DirA, "NewDir")));

      status = this.SendForStatus(AfsSftpConstants.SSH_FXP_RMDIR, (AfsSftpPacketWriter w) => w.WriteString("/Data/A/NewDir"));
      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);
      Assert.IsFalse(Directory.Exists(Path.Combine(_DirA, "NewDir")));

    }

    [TestMethod]
    public void Rename_ToExistingTarget_FailsWithoutPosixRename() {

      File.WriteAllText(Path.Combine(_DirA, "upload.tmp"), "New Content");

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_RENAME, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/A/upload.tmp");
        w.WriteString("/Data/A/hello.txt");
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_FAILURE, status);
      Assert.AreEqual("Hello World", File.ReadAllText(Path.Combine(_DirA, "hello.txt")));

    }

    [TestMethod]
    public void PosixRename_ReplacesExistingTarget() {

      File.WriteAllText(Path.Combine(_DirA, "upload.tmp"), "New Content");

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_EXTENDED, (AfsSftpPacketWriter w) => {
        w.WriteString(AfsSftpConstants.ExtensionPosixRename);
        w.WriteString("/Data/A/upload.tmp");
        w.WriteString("/Data/A/hello.txt");
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);
      Assert.AreEqual("New Content", File.ReadAllText(Path.Combine(_DirA, "hello.txt")));
      Assert.IsFalse(File.Exists(Path.Combine(_DirA, "upload.tmp")));

    }

    [TestMethod]
    public void Rename_IntoSubDirectory_MovesFile() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_RENAME, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/A/hello.txt");
        w.WriteString("/Data/A/Sub/renamed.txt");
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "Sub", "renamed.txt")));

    }

    [TestMethod]
    public void Remove_MountRoot_IsDenied() {

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_RMDIR, (AfsSftpPacketWriter w) => w.WriteString("/Data/A"));

      Assert.AreEqual(AfsSftpConstants.SSH_FX_PERMISSION_DENIED, status);

    }

    [TestMethod]
    public void SetStat_PermissionsOnly_IsAcceptedSilently() {

      AfsSftpAttributes attributes = new AfsSftpAttributes();
      attributes.Permissions = Convert.ToUInt32("600", 8);

      uint status = this.SendForStatus(AfsSftpConstants.SSH_FXP_SETSTAT, (AfsSftpPacketWriter w) => {
        w.WriteString("/Data/A/hello.txt");
        w.WriteAttributes(attributes);
      });

      Assert.AreEqual(AfsSftpConstants.SSH_FX_OK, status);

    }

    [TestMethod]
    public void StatVfs_ReturnsExtendedReply() {

      byte responseType;
      this.Send(AfsSftpConstants.SSH_FXP_EXTENDED, (AfsSftpPacketWriter w) => {
        w.WriteString(AfsSftpConstants.ExtensionStatVfs);
        w.WriteString("/Data/A");
      }, out responseType);

      Assert.AreEqual(AfsSftpConstants.SSH_FXP_EXTENDED_REPLY, responseType);

    }

    [TestMethod]
    public void Run_OverStream_ProcessesFramedPackets() {

      MemoryStream input = new MemoryStream();

      AfsSftpPacketWriter realPath = new AfsSftpPacketWriter();
      realPath.WriteByte(AfsSftpConstants.SSH_FXP_REALPATH);
      realPath.WriteUInt32(42);
      realPath.WriteString("/Data/../Data/A");
      AfsSftpServer.WritePacket(input, realPath.ToArray());
      input.Position = 0;

      MemoryStream output = new MemoryStream();
      _Server.Run(input, output);
      output.Position = 0;

      AfsSftpPacketReader reader = new AfsSftpPacketReader(AfsSftpServer.ReadPacket(output));
      Assert.AreEqual(AfsSftpConstants.SSH_FXP_NAME, reader.ReadByte());
      Assert.AreEqual(42u, reader.ReadUInt32());
      Assert.AreEqual(1u, reader.ReadUInt32());
      Assert.AreEqual("/Data/A", reader.ReadString());

    }

  }

}
