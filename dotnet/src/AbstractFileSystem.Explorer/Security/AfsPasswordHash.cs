using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace System.IO.Abstraction.Explorer.Security {

  /// <summary>
  /// Creates and verifies the password hashes, which are stored in the configuration (for example for SSH users).
  /// The hash only protects the password at rest in the configuration file - the client sends the plain password
  /// (inside the encrypted transport) and it is hashed and compared here.
  /// Supported formats: 'SHA256$&lt;hex&gt;' and 'PBKDF2-SHA256$&lt;iterations&gt;$&lt;salt-base64&gt;$&lt;hash-base64&gt;'.
  /// </summary>
  public static class AfsPasswordHash {

    /// <summary>
    /// Prefix of the plain SHA256 format.
    /// </summary>
    public const string Sha256Prefix = "SHA256$";

    /// <summary>
    /// Prefix of the PBKDF2 format.
    /// </summary>
    public const string Pbkdf2Prefix = "PBKDF2-SHA256$";

    /// <summary>
    /// Default iteration count for new PBKDF2 hashes.
    /// </summary>
    public const int DefaultPbkdf2Iterations = 310000;

    private const int _Pbkdf2SaltBytes = 16;
    private const int _Pbkdf2HashBytes = 32;

    /// <summary>
    /// Used for the dummy verification of unknown users (equal timing, no user enumeration).
    /// </summary>
    private static readonly string _DummyHash = CreateSha256("dummy-password-for-timing-equalization");

    /// <summary>
    /// Creates a hash in the format 'SHA256$&lt;hex&gt;'.
    /// </summary>
    public static string CreateSha256(string password) {

      if (password == null) {
        throw new ArgumentNullException(nameof(password));
      }

      byte[] hash;
      using (SHA256 sha = SHA256.Create()) {
        hash = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
      }

      return Sha256Prefix + ToHex(hash);
    }

    /// <summary>
    /// Creates a hash in the format 'PBKDF2-SHA256$&lt;iterations&gt;$&lt;salt-base64&gt;$&lt;hash-base64&gt;'.
    /// </summary>
    public static string CreatePbkdf2(string password, int iterations) {

      if (password == null) {
        throw new ArgumentNullException(nameof(password));
      }

      if (iterations < 1000) {
        throw new ArgumentOutOfRangeException(nameof(iterations), "At least 1000 iterations are required.");
      }

      byte[] salt = new byte[_Pbkdf2SaltBytes];
      using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) {
        rng.GetBytes(salt);
      }

      byte[] hash = DerivePbkdf2(password, salt, iterations);

      return Pbkdf2Prefix + iterations.ToString(CultureInfo.InvariantCulture) + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
    }

    /// <summary>
    /// Verifies the password against the configured hash (constant-time comparison).
    /// Returns false for null/empty or unknown hash formats.
    /// </summary>
    public static bool Verify(string password, string configuredHash) {

      if (password == null || string.IsNullOrWhiteSpace(configuredHash)) {
        return false;
      }

      string trimmedHash = configuredHash.Trim();

      if (trimmedHash.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase)) {

        byte[] expected;
        if (!TryParseHex(trimmedHash.Substring(Sha256Prefix.Length), out expected)) {
          return false;
        }

        byte[] actual;
        using (SHA256 sha = SHA256.Create()) {
          actual = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
        }

        return CryptographicOperations.FixedTimeEquals(actual, expected);
      }

      if (trimmedHash.StartsWith(Pbkdf2Prefix, StringComparison.OrdinalIgnoreCase)) {

        string[] parts = trimmedHash.Substring(Pbkdf2Prefix.Length).Split('$');
        if (parts.Length != 3) {
          return false;
        }

        int iterations;
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out iterations) || iterations < 1) {
          return false;
        }

        byte[] salt;
        byte[] expected;
        try {
          salt = Convert.FromBase64String(parts[1]);
          expected = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException) {
          return false;
        }

        byte[] actual = DerivePbkdf2(password, salt, iterations, expected.Length);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
      }

      return false;
    }

    /// <summary>
    /// Performs a verification against a dummy hash (to equalize the timing for unknown users).
    /// Always returns false.
    /// </summary>
    public static bool VerifyDummy(string password) {

      if (password == null) {
        password = string.Empty;
      }

      Verify(password, _DummyHash);

      return false;
    }

    private static byte[] DerivePbkdf2(string password, byte[] salt, int iterations) {

      return DerivePbkdf2(password, salt, iterations, _Pbkdf2HashBytes);
    }

    private static byte[] DerivePbkdf2(string password, byte[] salt, int iterations, int length) {

      return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, length);
    }

    private static string ToHex(byte[] bytes) {

      StringBuilder sb = new StringBuilder(bytes.Length * 2);
      foreach (byte b in bytes) {
        sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
      }

      return sb.ToString();
    }

    private static bool TryParseHex(string hex, out byte[] bytes) {

      bytes = null;
      if (hex == null || hex.Length == 0 || hex.Length % 2 != 0) {
        return false;
      }

      byte[] result = new byte[hex.Length / 2];
      for (int i = 0; i < result.Length; i++) {

        byte value;
        if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) {
          return false;
        }
        result[i] = value;

      }

      bytes = result;
      return true;
    }

  }

}
