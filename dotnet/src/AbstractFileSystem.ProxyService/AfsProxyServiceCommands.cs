using System.IO.Abstraction.Explorer.Security;
using System.Text;

namespace System.IO.Abstraction.ProxyService {

  /// <summary>
  /// Pure console utilities of the AFS-ProxyService, which are handled before any hosting code
  /// (the Windows service verbs are handled by the 'WindowsServiceAspNetCoreAdapter').
  /// </summary>
  internal static class AfsProxyServiceCommands {

    /// <summary>
    /// Handles 'hash-password [--pbkdf2] [password]' (creates a value for 'AfsExplorer:SshService:Users:n:PasswordHash').
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <param name="exitCode">The exit code of the handled verb.</param>
    /// <returns>True, if a utility verb has been handled (the process must exit with 'exitCode').</returns>
    public static bool TryHandleUtilityCommandlineArgs(string[] args, out int exitCode) {

      exitCode = 0;

      if (args == null || args.Length < 1) {
        return false;
      }

      if (string.Equals(args[0], "hash-password", StringComparison.OrdinalIgnoreCase)) {
        exitCode = HashPassword(args);
        return true;
      }

      return false;
    }

    /// <summary>
    /// Creates a password hash for the configuration ('--pbkdf2' for the PBKDF2 format).
    /// The password is read from the console without echo, if it is not passed as argument.
    /// </summary>
    private static int HashPassword(string[] args) {

      bool usePbkdf2 = false;
      string password = null;

      for (int i = 1; i < args.Length; i++) {

        if (string.Equals(args[i], "--pbkdf2", StringComparison.OrdinalIgnoreCase)) {
          usePbkdf2 = true;
        }
        else {
          password = args[i];
        }

      }

      if (password == null) {

        Console.Write("Password: ");
        password = ReadHiddenLine();
        Console.Write("Repeat password: ");
        string repeated = ReadHiddenLine();

        if (!string.Equals(password, repeated, StringComparison.Ordinal)) {
          Console.Error.WriteLine("The passwords do not match.");
          return 1;
        }

      }

      if (string.IsNullOrEmpty(password)) {
        Console.Error.WriteLine("The password must not be empty.");
        return 1;
      }

      if (usePbkdf2) {
        Console.WriteLine(AfsPasswordHash.CreatePbkdf2(password, AfsPasswordHash.DefaultPbkdf2Iterations));
      }
      else {
        Console.WriteLine(AfsPasswordHash.CreateSha256(password));
      }

      return 0;
    }

    private static string ReadHiddenLine() {

      if (Console.IsInputRedirected) {
        return Console.ReadLine();
      }

      StringBuilder input = new StringBuilder();

      while (true) {

        ConsoleKeyInfo key = Console.ReadKey(true);

        if (key.Key == ConsoleKey.Enter) {
          Console.WriteLine();
          break;
        }

        if (key.Key == ConsoleKey.Backspace) {
          if (input.Length > 0) {
            input.Length = input.Length - 1;
          }
          continue;
        }

        input.Append(key.KeyChar);

      }

      return input.ToString();
    }

  }

}
