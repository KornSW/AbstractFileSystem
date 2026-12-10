using System.Collections.Generic;
using System.Globalization;
using System.IO.Abstraction.Explorer.Sftp;
using System.Linq;
using System.Text;

namespace System.IO.Abstraction.Explorer.Ssh {

  /// <summary>
  /// A strictly parsed 'scp -t/-f' command (the only 'exec' commands, which are accepted by the SSH service).
  /// It is NEVER executed by an OS shell - it is mapped onto the virtual tree by AfsScpServer.
  /// </summary>
  public class AfsScpCommand {

    private bool _IsSink = false;
    private bool _IsRecursive = false;
    private bool _PreserveTimes = false;
    private bool _TargetShouldBeDirectory = false;
    private string _Path = string.Empty;

    /// <summary>
    /// True for 'scp -t' (the client uploads), false for 'scp -f' (the client downloads).
    /// </summary>
    public bool IsSink {
      get {
        return _IsSink;
      }
    }

    public bool IsRecursive {
      get {
        return _IsRecursive;
      }
    }

    public bool PreserveTimes {
      get {
        return _PreserveTimes;
      }
    }

    public bool TargetShouldBeDirectory {
      get {
        return _TargetShouldBeDirectory;
      }
    }

    /// <summary>
    /// The (virtual) path argument.
    /// </summary>
    public string Path {
      get {
        return _Path;
      }
    }

    /// <summary>
    /// Parses an exec command. Returns null, if it is not a valid scp server command
    /// (only the flags -t, -f, -r, -p, -d, -v, -q and exactly one path are accepted).
    /// </summary>
    public static AfsScpCommand TryParse(string commandLine) {

      if (string.IsNullOrWhiteSpace(commandLine) || commandLine.Length > 4096) {
        return null;
      }

      string[] tokens = Tokenize(commandLine);
      if (tokens == null || tokens.Length < 2 || tokens[0] != "scp") {
        return null;
      }

      AfsScpCommand command = new AfsScpCommand();
      bool hasMode = false;
      bool endOfOptions = false;
      List<string> paths = new List<string>();

      for (int i = 1; i < tokens.Length; i++) {

        string token = tokens[i];

        if (!endOfOptions && token == "--") {
          endOfOptions = true;
          continue;
        }

        if (!endOfOptions && token.Length > 1 && token[0] == '-') {

          foreach (char flag in token.Substring(1)) {

            if (flag == 't' || flag == 'f') {
              if (hasMode) {
                return null;
              }
              hasMode = true;
              command._IsSink = (flag == 't');
            }
            else if (flag == 'r') {
              command._IsRecursive = true;
            }
            else if (flag == 'p') {
              command._PreserveTimes = true;
            }
            else if (flag == 'd') {
              command._TargetShouldBeDirectory = true;
            }
            else if (flag == 'v' || flag == 'q') {
              // verbose/quiet have no effect
            }
            else {
              return null;
            }

          }

          continue;
        }

        paths.Add(token);

      }

      if (!hasMode || paths.Count != 1) {
        return null;
      }

      command._Path = paths[0];

      return command;
    }

    /// <summary>
    /// Splits a command line like a POSIX shell (whitespace, single quotes, double quotes, backslash escapes),
    /// but without any expansion. Returns null for unbalanced quotes or shell operators.
    /// </summary>
    public static string[] Tokenize(string commandLine) {

      List<string> tokens = new List<string>();
      StringBuilder current = new StringBuilder();
      bool hasToken = false;
      int i = 0;

      while (i < commandLine.Length) {

        char c = commandLine[i];

        if (c == ' ' || c == '\t') {

          if (hasToken) {
            tokens.Add(current.ToString());
            current.Clear();
            hasToken = false;
          }

          i++;
          continue;
        }

        // no pipes, redirections, command chaining, substitutions or line breaks
        if (c == ';' || c == '|' || c == '&' || c == '<' || c == '>' || c == '`' || c == '$' || c == '\n' || c == '\r') {
          return null;
        }

        if (c == '\'') {

          int end = commandLine.IndexOf('\'', i + 1);
          if (end < 0) {
            return null;
          }

          current.Append(commandLine, i + 1, end - i - 1);
          hasToken = true;
          i = end + 1;
          continue;
        }

        if (c == '"') {

          i++;
          bool closed = false;

          while (i < commandLine.Length) {

            char q = commandLine[i];

            if (q == '"') {
              closed = true;
              i++;
              break;
            }

            if (q == '$' || q == '`') {
              return null;
            }

            if (q == '\\' && i + 1 < commandLine.Length) {
              current.Append(commandLine[i + 1]);
              i += 2;
              continue;
            }

            current.Append(q);
            i++;

          }

          if (!closed) {
            return null;
          }

          hasToken = true;
          continue;
        }

        if (c == '\\') {

          if (i + 1 >= commandLine.Length) {
            return null;
          }

          current.Append(commandLine[i + 1]);
          hasToken = true;
          i += 2;
          continue;
        }

        current.Append(c);
        hasToken = true;
        i++;

      }

      if (hasToken) {
        tokens.Add(current.ToString());
      }

      return tokens.ToArray();
    }

  }

  /// <summary>
  /// Implements the (legacy) SCP protocol on top of an AfsSftpFileSystem (used by 'scp -O', WinSCP in SCP mode
  /// without shell and other tools). Transport independent: any duplex stream pair can be used.
  /// </summary>
  public class AfsScpServer {

    private const int _MaxLineLength = 8192;
    private const int _CopyBufferSize = 64 * 1024;

    private AfsSftpFileSystem _FileSystem;
    private AfsScpCommand _Command;
    private Stream _Input;
    private Stream _Output;

    public AfsScpServer(AfsSftpFileSystem fileSystem, AfsScpCommand command) {

      if (fileSystem == null) {
        throw new ArgumentNullException(nameof(fileSystem));
      }
      if (command == null) {
        throw new ArgumentNullException(nameof(command));
      }

      _FileSystem = fileSystem;
      _Command = command;

    }

    /// <summary>
    /// Runs the transfer. Returns the exit status (0 = success).
    /// </summary>
    public int Run(Stream input, Stream output) {

      _Input = input;
      _Output = output;

      try {

        if (_Command.IsSink) {
          return this.RunSink();
        }

        return this.RunSource();
      }
      catch (EndOfStreamException) {
        return 1;
      }
      catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is NotSupportedException) {

        this.TrySendError(ex.Message);

        return 1;
      }

    }

    #region " Sink (upload) "

    private int RunSink() {

      string targetPath = AfsSftpFileSystem.ResolvePath(_Command.Path);
      AfsExplorerEntry target = _FileSystem.TryGetEntry(targetPath);

      bool targetIsDirectory = (target != null && target.IsDirectory);
      if (_Command.TargetShouldBeDirectory && !targetIsDirectory) {
        throw new IOException("The target '" + targetPath + "' is not a directory.");
      }

      this.SendOk();

      Stack<string> directories = new Stack<string>();
      string currentDirectory = targetPath;
      uint pendingModificationTime = 0;
      bool hasPendingTime = false;
      bool hadWarnings = false;

      while (true) {

        int first = _Input.ReadByte();
        if (first < 0) {
          break;
        }

        string line = this.ReadLine();

        if (first == 1 || first == 2) {
          // the client reports a problem with its own files
          hadWarnings = true;
          if (first == 2) {
            return 1;
          }
          continue;
        }

        if (first == 'T') {

          string[] parts = line.Split(' ');
          if (parts.Length != 4 || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out pendingModificationTime)) {
            throw new InvalidDataException("Invalid SCP time record.");
          }

          hasPendingTime = true;
          this.SendOk();
          continue;
        }

        if (first == 'E') {

          if (directories.Count == 0) {
            throw new InvalidDataException("Unexpected SCP end-of-directory record.");
          }

          currentDirectory = directories.Pop();
          this.SendOk();
          continue;
        }

        if (first == 'C' || first == 'D') {

          string[] parts = line.Split(new char[] { ' ' }, 3);
          long size;
          if (parts.Length != 3 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out size)) {
            throw new InvalidDataException("Invalid SCP file record.");
          }

          string name = parts[2];
          ValidateName(name);

          string itemPath;
          if (directories.Count == 0 && !targetIsDirectory) {
            // single item -> the target path names the item itself
            itemPath = targetPath;
          }
          else {
            itemPath = AfsPathUtil.Combine(currentDirectory, name);
          }

          if (first == 'D') {

            if (!_Command.IsRecursive) {
              throw new IOException("Directories can only be transferred recursively (-r).");
            }

            AfsExplorerEntry existing = _FileSystem.TryGetEntry(itemPath);
            if (existing == null) {
              _FileSystem.CreateDirectory(itemPath);
            }
            else if (!existing.IsDirectory) {
              throw new IOException("The path '" + itemPath + "' is not a directory.");
            }

            directories.Push(currentDirectory);
            currentDirectory = itemPath;
            targetIsDirectory = true;
            hasPendingTime = false;

            this.SendOk();
            continue;
          }

          this.SendOk();
          this.ReceiveFile(itemPath, size);

          if (hasPendingTime) {
            _FileSystem.TrySetModificationTime(itemPath, pendingModificationTime);
            hasPendingTime = false;
          }

          this.SendOk();
          continue;
        }

        throw new InvalidDataException("Unknown SCP record type.");
      }

      if (hadWarnings) {
        return 1;
      }

      return 0;
    }

    private void ReceiveFile(string itemPath, long size) {

      string spoolFile = IO.Path.GetTempFileName();

      try {

        using (FileStream spool = new FileStream(spoolFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {

          byte[] buffer = new byte[_CopyBufferSize];
          long remaining = size;

          while (remaining > 0) {

            int read = _Input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0) {
              throw new EndOfStreamException();
            }

            spool.Write(buffer, 0, read);
            remaining -= read;

          }

          this.ReadAck();

          spool.Position = 0;
          _FileSystem.WriteContent(itemPath, spool);

        }

      }
      finally {
        File.Delete(spoolFile);
      }

    }

    #endregion

    #region " Source (download) "

    private int RunSource() {

      this.ReadAck();

      AfsExplorerEntry entry = _FileSystem.GetEntry(_Command.Path);
      this.SendEntry(entry);

      return 0;
    }

    private void SendEntry(AfsExplorerEntry entry) {

      AfsSftpAttributes attributes = AfsSftpFileSystem.BuildAttributes(entry);
      string name = entry.Name;
      if (entry.Path == "/") {
        name = "root";
      }

      if (_Command.PreserveTimes) {
        string mtime = attributes.ModificationTime.ToString(CultureInfo.InvariantCulture);
        this.SendLine("T" + mtime + " 0 " + mtime + " 0");
        this.ReadAck();
      }

      if (entry.IsDirectory) {

        if (!_Command.IsRecursive) {
          throw new IOException("'" + entry.Path + "' is a directory (use -r).");
        }

        this.SendLine("D0755 0 " + name);
        this.ReadAck();

        foreach (AfsExplorerEntry child in _FileSystem.ListDirectory(entry.Path)) {
          this.SendEntry(child);
        }

        this.SendLine("E");
        this.ReadAck();

        return;
      }

      string spoolFile = IO.Path.GetTempFileName();

      try {

        using (FileStream spool = new FileStream(spoolFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {

          // the size must be known before the content is sent -> spool the content first
          _FileSystem.ReadContentToStream(entry.Path, spool);
          spool.Position = 0;

          this.SendLine("C0644 " + spool.Length.ToString(CultureInfo.InvariantCulture) + " " + name);
          this.ReadAck();

          spool.CopyTo(_Output, _CopyBufferSize);
          this.SendOk();
          this.ReadAck();

        }

      }
      finally {
        File.Delete(spoolFile);
      }

    }

    #endregion

    #region " Protocol Helpers "

    /// <summary>
    /// Rejects names with path separators or relative segments (path jail).
    /// </summary>
    private static void ValidateName(string name) {

      if (string.IsNullOrEmpty(name) || name == "." || name == ".." || name.Contains('/') || name.Contains('\\') || name.Contains('\0')) {
        throw new InvalidDataException("Invalid file name within SCP record.");
      }

    }

    private string ReadLine() {

      List<byte> bytes = new List<byte>();

      while (true) {

        int b = _Input.ReadByte();
        if (b < 0) {
          throw new EndOfStreamException();
        }
        if (b == '\n') {
          break;
        }
        if (bytes.Count >= _MaxLineLength) {
          throw new InvalidDataException("SCP record too long.");
        }

        bytes.Add((byte)b);

      }

      return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private void ReadAck() {

      int b = _Input.ReadByte();
      if (b < 0) {
        throw new EndOfStreamException();
      }
      if (b == 0) {
        return;
      }

      string message = this.ReadLine();
      throw new IOException("The client reported an error: " + message);
    }

    private void SendOk() {

      _Output.WriteByte(0);
      _Output.Flush();

    }

    private void SendLine(string line) {

      byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
      _Output.Write(bytes, 0, bytes.Length);
      _Output.Flush();

    }

    private void TrySendError(string message) {

      try {

        byte[] bytes = Encoding.UTF8.GetBytes("\u0002scp: " + message.Replace('\n', ' ') + "\n");
        _Output.Write(bytes, 0, bytes.Length);
        _Output.Flush();

      }
      catch (IOException) {
        // the channel is already gone
      }

    }

    #endregion

  }

}
