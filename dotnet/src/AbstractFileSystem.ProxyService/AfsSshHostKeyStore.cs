using Microsoft.AspNetCore.DataProtection;
using Microsoft.DevTunnels.Ssh.Algorithms;
using System.Security.Cryptography;
using System.Text;
using SshECDsa = Microsoft.DevTunnels.Ssh.Algorithms.ECDsa;
using SystemECDsa = System.Security.Cryptography.ECDsa;

namespace System.IO.Abstraction.ProxyService {

  /// <summary>
  /// Loads or creates the persistent host key of the SSH service. The key is generated on the first start,
  /// stored encrypted (ASP.NET Core data protection, DPAPI on Windows) and NEVER regenerated silently:
  /// if the file exists but cannot be decrypted, the start fails.
  /// Note: the SSH transport library does not support ssh-ed25519, so an ecdsa-sha2-nistp256 key is used.
  /// </summary>
  public static class AfsSshHostKeyStore {

    // unchanged since the rename to 'AFS-ProxyService' - existing host keys must stay decryptable
    private const string _ProtectorPurpose = "KornSW.AFS.Explorer.SshService.HostKey";
    private const string _FileHeader = "AFS-SSH-HOSTKEY-V1";

    /// <summary>
    /// Returns the host key from the given file (creates it, if it does not exist).
    /// </summary>
    public static IKeyPair LoadOrCreate(string hostKeyFile, IDataProtectionProvider dataProtectionProvider) {

      IDataProtector protector = dataProtectionProvider.CreateProtector(_ProtectorPurpose);

      if (File.Exists(hostKeyFile)) {

        string[] lines = File.ReadAllLines(hostKeyFile);
        if (lines.Length < 2 || lines[0] != _FileHeader) {
          throw new InvalidDataException("The host key file '" + hostKeyFile + "' has an unknown format.");
        }

        byte[] pkcs8;
        try {
          pkcs8 = protector.Unprotect(Convert.FromBase64String(lines[1]));
        }
        catch (CryptographicException ex) {
          throw new InvalidDataException(
            "The host key file '" + hostKeyFile + "' cannot be decrypted (key ring missing?). " +
            "It is not regenerated automatically - delete it explicitly to create a new host key.", ex
          );
        }

        SystemECDsa algorithm = SystemECDsa.Create();
        algorithm.ImportPkcs8PrivateKey(pkcs8, out int bytesRead);

        return new SshECDsa.KeyPair(algorithm);
      }

      SystemECDsa newAlgorithm = SystemECDsa.Create(ECCurve.NamedCurves.nistP256);
      byte[] newPkcs8 = newAlgorithm.ExportPkcs8PrivateKey();

      string directory = Path.GetDirectoryName(Path.GetFullPath(hostKeyFile));
      Directory.CreateDirectory(directory);

      File.WriteAllLines(hostKeyFile, new string[] { _FileHeader, Convert.ToBase64String(protector.Protect(newPkcs8)) });
      Console.WriteLine("AFS-ProxyService: a new host key has been generated: " + hostKeyFile);

      return new SshECDsa.KeyPair(newAlgorithm);
    }

    /// <summary>
    /// Returns the OpenSSH compatible fingerprint ('SHA256:&lt;base64 without padding&gt;').
    /// </summary>
    public static string GetFingerprint(IKeyPair keyPair) {

      byte[] blob = keyPair.GetPublicKeyBytes(keyPair.KeyAlgorithmName).ToArray();
      byte[] hash = SHA256.HashData(blob);

      return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
    }

    /// <summary>
    /// Returns the public key in the 'known_hosts'/'authorized_keys' format.
    /// </summary>
    public static string GetPublicKeyLine(IKeyPair keyPair) {

      byte[] blob = keyPair.GetPublicKeyBytes(keyPair.KeyAlgorithmName).ToArray();

      StringBuilder line = new StringBuilder();
      line.Append(keyPair.KeyAlgorithmName);
      line.Append(' ');
      line.Append(Convert.ToBase64String(blob));

      return line.ToString();
    }

  }

}
