using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;

namespace Microsoft.AspNetCore.SelfHosting {

  /// <summary>
  /// Generic (Windows-service agnostic) convenience for self-hosted ASP.NET Core EXEs:
  /// content root next to the EXE, 'LaunchProfile=' support, branch specific configuration
  /// and loading of a configured server certificate (section 'SelfHosting:Certificate').
  /// This is a lower (earlier) initialization level than the 'SmartStandardsCheapInitializer',
  /// which only wires up services and middlewares of an already created host.
  /// </summary>
  public static class SmartStandardsSelfHosting {

    private const string _CertificateSectionName = "SelfHosting:Certificate";

    /// <summary>
    /// Creates a <see cref="WebApplicationBuilder"/> which behaves identically in every start context
    /// (Visual Studio, double-click, shortcut / other current directory, Windows service, IIS):
    /// 1. the content root is moved to the EXE directory if the current directory contains no 'appsettings.json' but the EXE directory does,
    /// 2. a 'LaunchProfile=name' argument selects environment name and URLs from the 'launchSettings.json',
    /// 3. branch specific 'appsettings.(Environment.)Branch.json' files are added,
    /// 4. the development defaults are applied unless 'ProdMode' (see 'ApplyDevelopmentDefaultsUnlessProdMode').
    /// </summary>
    public static WebApplicationBuilder CreateSelfHostingBuilder(string[] args) {

      if (args == null) {
        args = new string[] { };
      }

      string explicitLaunchProfile = null;
      LaunchProfileHelper launchProfileHelper;

      if (LaunchProfileHelper.TryPickLaunchProfileFromCommandlineArgs(args, out explicitLaunchProfile)) {
        launchProfileHelper = LaunchProfileHelper.CreateForCurrentLaunchsettingsJson();
      } else {
        launchProfileHelper = LaunchProfileHelper.CreateEmpty();
      }

      string environmentName = null;

      if (launchProfileHelper.TryGetAspEnvironmentNameFromLaunchProfile(explicitLaunchProfile, out string aspEnvironmentName)) {
        environmentName = aspEnvironmentName;
      }

      string contentRootPath = null;

      if (TryEvaluateSelfHostingContentRoot(args, out string contentRoot)) {
        Console.WriteLine($"Using the EXE directory as content root and current directory: '{contentRoot}'");
        Directory.SetCurrentDirectory(contentRoot);
        contentRootPath = contentRoot;
      }

      WebApplicationOptions options = new WebApplicationOptions {
        Args = args,
        EnvironmentName = environmentName,
        ContentRootPath = contentRootPath
      };

      WebApplicationBuilder builder = WebApplication.CreateBuilder(options);

      builder.AddBranchSpecificConfigurationFiles();

      if (launchProfileHelper.TryGetUrlsFromLaunchProfile(explicitLaunchProfile, out string[] explicitUrls)) {
        builder.WebHost.UseUrls(explicitUrls);
      }

      builder.ApplyDevelopmentDefaultsUnlessProdMode();

      return builder;
    }

    /// <summary>
    /// Evaluates whether the content root must be moved to the EXE directory (AppContext.BaseDirectory).
    /// This is the case when no explicit '--contentRoot' was given, the current directory contains
    /// no 'appsettings.json' and the EXE directory does (typical for Windows services, which are started
    /// within 'C:\Windows\System32', or for shortcuts with another working directory).
    /// </summary>
    public static bool TryEvaluateSelfHostingContentRoot(string[] args, out string contentRoot) {

      contentRoot = null;

      if (args != null) {

        bool explicitContentRootGiven = args.Any(
          (a) => a.StartsWith("--contentRoot", StringComparison.OrdinalIgnoreCase) ||
                 a.StartsWith("contentRoot=", StringComparison.OrdinalIgnoreCase) ||
                 a.StartsWith("/contentRoot", StringComparison.OrdinalIgnoreCase)
        );

        if (explicitContentRootGiven) {
          return false;
        }

      }

      string currentDirectory = Directory.GetCurrentDirectory();

      if (File.Exists(Path.Combine(currentDirectory, "appsettings.json"))) {
        return false;
      }

      string exeDirectory = AppContext.BaseDirectory;

      if (string.IsNullOrWhiteSpace(exeDirectory) || !File.Exists(Path.Combine(exeDirectory, "appsettings.json"))) {
        return false;
      }

      contentRoot = exeDirectory;
      return true;
    }

    /// <summary>
    /// Applies the server certificate configured in the section 'SelfHosting:Certificate' as Kestrel HTTPS default.
    /// Supported modes: 'None' (HTTPS URLs are removed), 'Store' ('StoreThumbprint' within 'LocalMachine\My',
    /// fallback 'CurrentUser\My') and 'File' ('FilePath' + 'FilePassword' of a .pfx file).
    /// Without the section, with an unknown mode (e.g. 'AutoGenerate', handled by other components) or when
    /// 'Kestrel:Endpoints:*:Certificate' is configured explicitly, nothing happens.
    /// Returns true, if a certificate was applied.
    /// </summary>
    public static bool UseConfiguredSelfHostingCertificate(this WebApplicationBuilder builder) {

      if (HasExplicitKestrelEndpointCertificate(builder.Configuration)) {
        return false;
      }

      string mode = GetConfiguredSelfHostingCertificateMode(builder.Configuration);

      if (string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase)) {
        builder.RemoveHttpsUrls("'SelfHosting:Certificate:Mode' is 'None'");
        return false;
      }

      X509Certificate2 certificate = null;

      if (string.Equals(mode, "Store", StringComparison.OrdinalIgnoreCase)) {

        string thumbprint = builder.Configuration.GetValue<string>(_CertificateSectionName + ":StoreThumbprint");

        if (!TryFindCertificateInStores(thumbprint, out certificate)) {
          throw new InvalidOperationException(
            $"The certificate with thumbprint '{thumbprint}' configured in '{_CertificateSectionName}' was not found within 'LocalMachine\\My' or 'CurrentUser\\My' (or its private key is not accessible)."
          );
        }

      } else if (string.Equals(mode, "File", StringComparison.OrdinalIgnoreCase)) {

        string filePath = builder.Configuration.GetValue<string>(_CertificateSectionName + ":FilePath");
        string filePassword = builder.Configuration.GetValue<string>(_CertificateSectionName + ":FilePassword");

        if (string.IsNullOrWhiteSpace(filePath)) {
          throw new InvalidOperationException($"'{_CertificateSectionName}:FilePath' is required for mode 'File'.");
        }

        if (!Path.IsPathRooted(filePath)) {
          filePath = Path.Combine(builder.Environment.ContentRootPath, filePath);
        }

        certificate = X509CertificateLoader.LoadPkcs12FromFile(filePath, filePassword);

      } else {
        return false;
      }

      builder.UseSelfHostingCertificate(certificate);
      return true;
    }

    /// <summary>
    /// Applies the given certificate as Kestrel HTTPS default certificate (used for every HTTPS URL without own certificate).
    /// </summary>
    public static void UseSelfHostingCertificate(this WebApplicationBuilder builder, X509Certificate2 certificate) {

      if (certificate == null) {
        throw new ArgumentNullException(nameof(certificate));
      }

      Console.WriteLine($"Using HTTPS server certificate '{certificate.Subject}' (thumbprint {certificate.Thumbprint}, valid until {certificate.NotAfter:yyyy-MM-dd}).");

      builder.WebHost.ConfigureKestrel(
        (KestrelServerOptions kestrelOptions) => {
          kestrelOptions.ConfigureHttpsDefaults(
            (httpsOptions) => {
              httpsOptions.ServerCertificate = certificate;
            }
          );
        }
      );

    }

    /// <summary>
    /// Returns the configured value of 'SelfHosting:Certificate:Mode' or an empty string.
    /// </summary>
    public static string GetConfiguredSelfHostingCertificateMode(IConfiguration configuration) {

      string mode = configuration.GetValue<string>(_CertificateSectionName + ":Mode");

      if (string.IsNullOrWhiteSpace(mode)) {
        return string.Empty;
      }

      return mode.Trim();
    }

    /// <summary>
    /// Returns true, if at least one 'Kestrel:Endpoints:*:Certificate' section is configured explicitly
    /// (in this case the ASP.NET Core default handling wins and 'SelfHosting:Certificate' is ignored).
    /// </summary>
    public static bool HasExplicitKestrelEndpointCertificate(IConfiguration configuration) {

      IConfigurationSection endpoints = configuration.GetSection("Kestrel:Endpoints");

      foreach (IConfigurationSection endpoint in endpoints.GetChildren()) {

        if (endpoint.GetSection("Certificate").GetChildren().Any()) {
          return true;
        }

      }

      return false;
    }

    /// <summary>
    /// Removes all 'https://' entries from the effective listening URLs (--urls / 'Urls' / launch profile),
    /// so that the application runs HTTP only. If no HTTP URL remains, 'http://localhost:5000' is used.
    /// </summary>
    public static void RemoveHttpsUrls(this WebApplicationBuilder builder, string reason) {

      string currentUrls = builder.WebHost.GetSetting(WebHostDefaults.ServerUrlsKey);

      if (string.IsNullOrWhiteSpace(currentUrls)) {
        return;
      }

      string[] allUrls = currentUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

      string[] httpUrls = allUrls.Where(
        (u) => !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
      ).ToArray();

      if (httpUrls.Length == allUrls.Length) {
        return;
      }

      if (httpUrls.Length == 0) {
        httpUrls = new string[] { "http://localhost:5000" };
      }

      Console.WriteLine($"HTTPS endpoints skipped ({reason}) - listening on: {string.Join(";", httpUrls)}");

      builder.WebHost.UseUrls(httpUrls);
    }

    /// <summary>
    /// Searches a certificate with private key by thumbprint within 'LocalMachine\My' and 'CurrentUser\My'.
    /// </summary>
    private static bool TryFindCertificateInStores(string thumbprint, out X509Certificate2 certificate) {

      certificate = null;

      if (string.IsNullOrWhiteSpace(thumbprint)) {
        return false;
      }

      string normalizedThumbprint = thumbprint.Replace(" ", string.Empty).Trim();

      StoreLocation[] locations = new StoreLocation[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser };

      foreach (StoreLocation location in locations) {

        using (X509Store store = new X509Store(StoreName.My, location)) {

          store.Open(OpenFlags.ReadOnly);

          X509Certificate2Collection found = store.Certificates.Find(
            X509FindType.FindByThumbprint, normalizedThumbprint, false
          );

          foreach (X509Certificate2 candidate in found) {

            if (candidate.HasPrivateKey) {
              certificate = candidate;
              return true;
            }

          }

        }

      }

      return false;
    }

  }

}
