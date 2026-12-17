using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Creates bare repositories in a temp directory and inspects them via the git command line.
  /// </summary>
  internal class GitTestEnvironment : IDisposable {

    private string _RootDirectory;
    private int _WorkDirCounter = 0;

    public GitTestEnvironment() {
      _RootDirectory = Path.Combine(Path.GetTempPath(), "AfsGitTests_" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(_RootDirectory);
    }

    public string RootDirectory {
      get {
        return _RootDirectory;
      }
    }

    public string GetBareRepositoryPath(string name) {
      return Path.Combine(_RootDirectory, name + ".git");
    }

    public string CreateBareRepository(string name, bool allowFilter) {

      string path = this.GetBareRepositoryPath(name);
      RunGit(_RootDirectory, "init --bare -b main \"" + path + "\"");

      if (allowFilter) {
        RunGitOnBare(path, "config uploadpack.allowFilter true");
        RunGitOnBare(path, "config uploadpack.allowAnySHA1InWant true");
      }

      return path;
    }

    /// <summary>
    /// Commits the given files (path -> content) to the branch of the bare repository (via a separate clone).
    /// </summary>
    public void PushFiles(string repositoryName, string branch, string message, params string[] pathAndContentPairs) {

      _WorkDirCounter++;
      string workDir = Path.Combine(_RootDirectory, "work" + _WorkDirCounter.ToString());

      RunGit(_RootDirectory, "clone -q \"" + this.GetBareRepositoryPath(repositoryName) + "\" \"" + workDir + "\"");
      RunGit(workDir, "checkout -q -B " + branch);

      string remoteHead = RunGit(workDir, "ls-remote origin refs/heads/" + branch).Trim();
      if (remoteHead.Length > 0) {
        RunGit(workDir, "reset -q --hard origin/" + branch);
      }

      for (int i = 0; i < pathAndContentPairs.Length; i += 2) {
        string fullPath = Path.Combine(workDir, pathAndContentPairs[i].Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes(pathAndContentPairs[i + 1]));
      }

      RunGit(workDir, "add -A");
      RunGit(workDir, "commit -q -m \"" + message + "\"");
      RunGit(workDir, "push -q origin " + branch);
    }

    public string Show(string repositoryName, string revisionAndPath) {
      return RunGitOnBare(this.GetBareRepositoryPath(repositoryName), "show " + revisionAndPath);
    }

    public bool PathExists(string repositoryName, string revisionAndPath) {
      return TryRunGit(_RootDirectory, "--git-dir=\"" + this.GetBareRepositoryPath(repositoryName) + "\" cat-file -e " + revisionAndPath);
    }

    public string[] GetLog(string repositoryName, string branch) {
      string log = RunGitOnBare(this.GetBareRepositoryPath(repositoryName), "log --format=%s " + branch);
      return log.Replace("\r", "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }

    public void Fsck(string repositoryName) {
      RunGitOnBare(this.GetBareRepositoryPath(repositoryName), "fsck --strict --no-dangling");
    }

    /// <summary>
    /// Bare repositories are addressed explicitly (some setups use 'safe.bareRepository=explicit').
    /// </summary>
    private static string RunGitOnBare(string bareRepositoryPath, string arguments) {
      return RunGit(Path.GetDirectoryName(bareRepositoryPath), "--git-dir=\"" + bareRepositoryPath + "\" " + arguments);
    }

    public static string RunGit(string workingDirectory, string arguments) {

      string output;
      string error;
      int exitCode = Execute(workingDirectory, arguments, out output, out error);

      if (exitCode != 0) {
        throw new InvalidOperationException("git " + arguments + " failed (" + exitCode.ToString() + "): " + error + output);
      }

      return output;
    }

    public static bool TryRunGit(string workingDirectory, string arguments) {
      string output;
      string error;
      return (Execute(workingDirectory, arguments, out output, out error) == 0);
    }

    private static int Execute(string workingDirectory, string arguments, out string output, out string error) {

      ProcessStartInfo startInfo = new ProcessStartInfo(
        "git",
        "-c core.autocrlf=false -c user.name=Tester -c user.email=tester@example.com -c init.defaultBranch=main " + arguments
      );
      startInfo.WorkingDirectory = workingDirectory;
      startInfo.UseShellExecute = false;
      startInfo.RedirectStandardOutput = true;
      startInfo.RedirectStandardError = true;
      startInfo.CreateNoWindow = true;
      startInfo.Environment.Remove("GIT_DIR");
      startInfo.Environment.Remove("GIT_PROTOCOL");

      using (Process process = Process.Start(startInfo)) {
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        error = errorTask.Result;
        return process.ExitCode;
      }

    }

    public void Dispose() {

      try {
        foreach (string file in Directory.GetFiles(_RootDirectory, "*", SearchOption.AllDirectories)) {
          File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(_RootDirectory, true);
      } catch {
        // best effort cleanup of the temp directory
      }

    }

  }

}
