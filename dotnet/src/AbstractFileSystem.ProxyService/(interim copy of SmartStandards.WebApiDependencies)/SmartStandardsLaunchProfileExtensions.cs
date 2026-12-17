using Logging.SmartStandards.CopyForAbstractFileSystem; // interim: the embedded logging copy of AFS (origin: 'using Logging.SmartStandards;')
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;
using System.Text.Json;

namespace Microsoft.AspNetCore {

  public class LaunchProfileHelper {

    private const string _LaunchProfileMarkerFileName = "LaunchProfile.marker";

    private static bool _MissingLaunchProfileHintPrinted = false;

    private static bool _MarkerUsageInfoPrinted = false;

    /// <summary>
    /// Picks the launch profile from a 'LaunchProfile=name' argument. If no such argument was given, the profile
    /// persisted in the marker file 'LaunchProfile.marker' next to the EXE (written by 'ConfigureService LaunchProfile=name')
    /// is used - except for Visual Studio starts ('ASPNETCORE_URLS' is set), which keep their own launch profile.
    /// An explicit but empty 'LaunchProfile=' disables the marker file.
    /// </summary>
    public static bool TryPickLaunchProfileFromCommandlineArgs(string[] args, out string launchProfile) {

      string foundArg = args.Where(
        (a) => a.StartsWith("LaunchProfile=", StringComparison.CurrentCultureIgnoreCase)
      ).FirstOrDefault();

      if (foundArg == null) {

        if (TryPickLaunchProfileFromMarkerFile(out launchProfile)) {
          return true;
        }

        PrintMissingLaunchProfileHintIfRequired(args);
        return false;
      }

      if (foundArg.IndexOf('=') > foundArg.Length - 2) {
        launchProfile = null;
        PrintMissingLaunchProfileHintIfRequired(args);
        return false;
      }

      launchProfile = foundArg.Substring(foundArg.IndexOf('=') + 1);

      return true;
    }

    /// <summary>
    /// Returns the full file name of the launch profile marker file (next to the EXE).
    /// </summary>
    public static string GetLaunchProfileMarkerFullFileName() {

      return Path.Combine(AppContext.BaseDirectory, _LaunchProfileMarkerFileName);
    }

    /// <summary>
    /// Reads the launch profile persisted in the marker file next to the EXE (first non-empty line).
    /// </summary>
    public static bool TryReadLaunchProfileMarker(out string launchProfile) {

      launchProfile = null;

      string markerFileName = GetLaunchProfileMarkerFullFileName();

      if (!File.Exists(markerFileName)) {
        return false;
      }

      string[] lines = File.ReadAllLines(markerFileName);

      foreach (string line in lines) {

        string trimmedLine = line.Trim();

        if (trimmedLine.Length > 0) {
          launchProfile = trimmedLine;
          return true;
        }

      }

      return false;
    }

    /// <summary>
    /// Persists the given launch profile in the marker file next to the EXE
    /// (an empty value deletes the marker file). Requires write access to the EXE directory.
    /// </summary>
    public static void WriteLaunchProfileMarker(string launchProfile) {

      string markerFileName = GetLaunchProfileMarkerFullFileName();

      if (string.IsNullOrWhiteSpace(launchProfile)) {

        if (File.Exists(markerFileName)) {
          File.Delete(markerFileName);
        }

        return;
      }

      File.WriteAllText(markerFileName, launchProfile.Trim() + Environment.NewLine);
    }

    /// <summary>
    /// Returns the names of all profiles of the current 'launchSettings.json' (empty, if no file was found).
    /// </summary>
    public static string[] GetAvailableLaunchProfileNames() {

      if (!TryFindLaunchSettingsFile(out string fullFileName, false)) {
        return new string[] { };
      }

      JObject document = JObject.Parse(File.ReadAllText(fullFileName));
      JObject profiles = document["profiles"] as JObject;

      if (profiles == null) {
        return new string[] { };
      }

      return profiles.Properties().Select((p) => p.Name).ToArray();
    }

    /// <summary>
    /// Uses the marker file as fallback, unless Visual Studio (or anybody else) has set 'ASPNETCORE_URLS'.
    /// </summary>
    private static bool TryPickLaunchProfileFromMarkerFile(out string launchProfile) {

      launchProfile = null;

      if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))) {
        return false;
      }

      if (!TryReadLaunchProfileMarker(out launchProfile)) {
        return false;
      }

      if (!_MarkerUsageInfoPrinted) {
        _MarkerUsageInfoPrinted = true;
        Console.WriteLine($"Using launch profile '{launchProfile}' from marker file '{GetLaunchProfileMarkerFullFileName()}'");
      }

      return true;
    }

    /// <summary>
    /// Prints (once per process and only for interactive starts) how to select a launch profile,
    /// if neither 'LaunchProfile=' nor '--urls' nor 'ASPNETCORE_URLS' was given
    /// (Visual Studio sets 'ASPNETCORE_URLS' itself, so the hint only appears for direct EXE starts).
    /// </summary>
    private static void PrintMissingLaunchProfileHintIfRequired(string[] args) {

      if (_MissingLaunchProfileHintPrinted || !Environment.UserInteractive) {
        return;
      }

      bool hasUrlsArgument = args.Any((a) => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase));
      bool hasUrlsVariable = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"));

      if (hasUrlsArgument || hasUrlsVariable) {
        return;
      }

      _MissingLaunchProfileHintPrinted = true;

      string exeName = Path.GetFileName(Environment.ProcessPath);

      Console.WriteLine("HINT: no launch profile given - ASP.NET Core defaults apply (http://localhost:5000, no HTTPS).");
      Console.WriteLine("      Select a profile from 'launchSettings.json' (URLs + environment) like this:");
      Console.WriteLine("        " + exeName + " LaunchProfile=<ProfileName>");
    }

    /// <summary>
    /// Evaluates the listening URLs which result from the given commandline args:
    /// '--urls' wins over 'LaunchProfile=', otherwise the ASP.NET Core default 'http://localhost:5000' applies.
    /// 'source' describes where the URLs come from (for console output).
    /// </summary>
    public static void EvaluateListeningUrlsFromCommandlineArgs(string[] args, out string[] urls, out string source) {

      for (int i = 0; i < args.Length; i++) {

        string arg = args[i];

        if (string.Equals(arg, "--urls", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) {
          urls = args[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
          source = "argument '--urls'";
          return;
        }

        if (arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase)) {
          urls = arg.Substring("--urls=".Length).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
          source = "argument '--urls'";
          return;
        }

      }

      if (TryPickLaunchProfileFromCommandlineArgs(args, out string launchProfile)) {

        LaunchProfileHelper launchProfileHelper = CreateForCurrentLaunchsettingsJson();

        if (launchProfileHelper.TryGetUrlsFromLaunchProfile(launchProfile, out string[] profileUrls)) {
          urls = profileUrls;
          source = "launch profile '" + launchProfile + "' (launchSettings.json)";
          return;
        }

      }

      urls = new string[] { "http://localhost:5000" };
      source = "ASP.NET Core default - no 'LaunchProfile=' or '--urls' given";
    }

    public static LaunchProfileHelper CreateEmpty() {
      return new LaunchProfileHelper(null);
    }

    public static LaunchProfileHelper CreateForLaunchsettingsJson(string fullFileName) {
      if (!File.Exists(fullFileName)) {
        throw new FileNotFoundException(fullFileName);
      }
      return new LaunchProfileHelper(fullFileName);
    }

    public static LaunchProfileHelper CreateForCurrentLaunchsettingsJson(bool throwIfNotFound = true) {
   
      if (TryFindLaunchSettingsFile(out string fullFileName)) {
        return CreateForLaunchsettingsJson(fullFileName);
      }
      else if (throwIfNotFound) {
        Console.WriteLine($"No launchSettings.json file found at expected locations (maybe you've missed to set enable copy on build for your 'Properties/launchSettings.json').");
        throw new Exception($"No launchSettings.json file found at expected locations.");
      }
      else {
        return CreateEmpty();
      }
    }

    private string _FullFileName;
    private LaunchProfileHelper(string fullFileName) {
      _FullFileName = fullFileName;
    }

    public bool IsEmpty {
      get {
        return string.IsNullOrWhiteSpace(_FullFileName);
      }
    }

    public bool TryGetAspEnvironmentNameFromLaunchProfile(string profileNameOrIndex, out string aspEnvironmentName) {

      if (this.IsEmpty || string.IsNullOrWhiteSpace(profileNameOrIndex)) {
        aspEnvironmentName = null;
        return false;
      }

      JProperty selectedProfile = FindLaunchProfile(_FullFileName, profileNameOrIndex);

      return TryGetEnvironmentNameFromLaunchProfile(selectedProfile, out aspEnvironmentName);
    }

    public bool TryGetUrlsFromLaunchProfile(string profileNameOrIndex, out string[] urlsFromLaunchProfile) {

      if (this.IsEmpty || string.IsNullOrWhiteSpace(profileNameOrIndex)) {
        urlsFromLaunchProfile = null;
        return false;
      }

      JProperty selectedProfile = FindLaunchProfile(_FullFileName, profileNameOrIndex);

      return TryGetUrlsFromLaunchProfile(selectedProfile, out urlsFromLaunchProfile);

    }

    public bool TryApplyUrlsFromLaunchProfile(IWebHostBuilder webHost, string profileNameOrIndex) {

      if (TryGetUrlsFromLaunchProfile(profileNameOrIndex, out string[] urlsFromLaunchProfile)) {

        InsLogger.LogInformation(
          $"Using explicit listening-URLs from launch profile '{profileNameOrIndex}' ({_FullFileName}): {String.Join(";", urlsFromLaunchProfile)}"
        );

        webHost.UseUrls(urlsFromLaunchProfile);

        return true;
      }
      return false;
    }

  #region " Helpers "

    private static bool TryFindLaunchSettingsFile(out string fileFullName) {

      return TryFindLaunchSettingsFile(out fileFullName, true);
    }

    private static bool TryFindLaunchSettingsFile(out string fileFullName, bool printLocation) {

      // the EXE dir (AppContext.BaseDirectory) is probed first, so that the lookup does not depend
      // on the current directory (which is 'C:\Windows\System32' when running as Windows service)
      string[] referenceDirectories = new string[] {
        AppContext.BaseDirectory,
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
        Directory.GetCurrentDirectory()
      };

      string[] potentialLaunchSettingsLocations = new string[] {
        "./", "./Properties/", "../Properties", "../../Properties"
      };

      string launchProfileFullFileName;

      foreach (string referenceDirectory in referenceDirectories) {

        if (string.IsNullOrWhiteSpace(referenceDirectory)) {
          continue;
        }

        foreach (string locationProbe in potentialLaunchSettingsLocations) {
          launchProfileFullFileName = Path.GetFullPath(Path.Combine(referenceDirectory, locationProbe, "launchSettings.json"));
          if (File.Exists(launchProfileFullFileName)) {

            if (printLocation) {
              Console.WriteLine($"Found 'launchSettings.json' under '{Path.GetDirectoryName(launchProfileFullFileName)}'");
            }

            fileFullName = launchProfileFullFileName;
            return true;
          }
        }

      }

      fileFullName = null;
      return false;
    }

    /// <summary>
    /// Loads the launchSettings.json file and resolves the requested launch profile by name or index.
    /// </summary>
    private static JProperty FindLaunchProfile(
      string launchProfileFullFileName,
      string profileNameOrIndex
    ) {
      JObject document = JObject.Parse(File.ReadAllText(launchProfileFullFileName));

      JToken profilesToken = document["profiles"];

      if (profilesToken == null || profilesToken.Type != JTokenType.Object) {
        throw new InvalidOperationException("The launchSettings.json file does not contain a valid profiles section.");
      }

      JObject profiles = (JObject)profilesToken;

      int profileIndex;

      if (Int32.TryParse(profileNameOrIndex, out profileIndex)) {
        JProperty[] profileProperties = profiles.Properties().ToArray();

        if (profileIndex < 0 || profileIndex >= profileProperties.Length) {
          throw new IndexOutOfRangeException("The requested launch profile index is out of range.");
        }

        return profileProperties[profileIndex];
      }

      JProperty[] matchingProfiles = profiles.Properties().Where(
        (p) => p.Name.Equals(profileNameOrIndex, StringComparison.OrdinalIgnoreCase)
      ).ToArray();

      if (matchingProfiles.Length == 0) {
        throw new InvalidOperationException("The requested launch profile name was not found.");
      }

      return matchingProfiles[0];
    }

    /// <summary>
    /// Reads the application URLs from the selected launch profile.
    /// </summary>
    private static bool TryGetUrlsFromLaunchProfile(JProperty selectedProfile, out string[] urls) {
      if (selectedProfile == null) {
        throw new ArgumentNullException(nameof(selectedProfile));
      }

      JObject profile = (JObject)selectedProfile.Value;

      JToken applicationUrlToken = profile["applicationUrl"];

      if (applicationUrlToken == null || applicationUrlToken.Type != JTokenType.String) {
        urls = null;
        return false;
      }

      string applicationUrl = applicationUrlToken.Value<string>();

      if (String.IsNullOrWhiteSpace(applicationUrl)) {
        urls = null;
        return false;
      }

      urls = applicationUrl.Split(';', StringSplitOptions.RemoveEmptyEntries);
      return true;
    }

    /// <summary>
    /// Reads the configured ASP.NET Core environment name from the selected launch profile.
    /// </summary>
    private static bool TryGetEnvironmentNameFromLaunchProfile(JProperty selectedProfile, out string aspEnvironmentName) {
      if (selectedProfile == null) {
        aspEnvironmentName = null ;
        return false;
      }

      JObject profile = (JObject)selectedProfile.Value;

      JToken environmentVariablesToken = profile["environmentVariables"];

      if (environmentVariablesToken == null || environmentVariablesToken.Type != JTokenType.Object) {
        aspEnvironmentName = null;
        return false;
      }

      JObject environmentVariables = (JObject)environmentVariablesToken;

      aspEnvironmentName = environmentVariables.Value<string>("ASPNETCORE_ENVIRONMENT");

      if (String.IsNullOrWhiteSpace(aspEnvironmentName)) {
        aspEnvironmentName = environmentVariables.Value<string>("DOTNET_ENVIRONMENT");
      }

      if (String.IsNullOrWhiteSpace(aspEnvironmentName)) {
        aspEnvironmentName = null;
        return false;
      }

      return true;
    }

    #endregion

  }

  public static class SmartStandardsLaunchProfileExtensions {

    public static void UseUrlsFromLaunchProfileIfRequested(this IWebHostBuilder webHost, string[] args) {

      if(LaunchProfileHelper.TryPickLaunchProfileFromCommandlineArgs(args,out string launchProfile)) {
        LaunchProfileHelper.CreateForCurrentLaunchsettingsJson(false).TryApplyUrlsFromLaunchProfile(webHost, launchProfile);
      }

    }

    public static void AddBranchSpecificConfigurationFiles(this WebApplicationBuilder builder) {
      string referenceDirWirhinGitRepo = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
      if (TryGetActiveGitBranch(referenceDirWirhinGitRepo, out string branchName)) {
        Console.WriteLine($"Adding branch-specific configuration files: 'appsettings.{branchName}.json' and 'appsettings.{builder.Environment.EnvironmentName}.{branchName}.json'");
        builder.Configuration.AddJsonFile($"appsettings.{branchName}.json", optional: true);
        builder.Configuration.AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.{branchName}.json", optional: true);
      }
    }

    internal static bool TryGetActiveGitBranch(string directoryName, out string branchName) {
      branchName = null;

      if (!Directory.Exists(directoryName)) {
        return false;
      }

      ProcessStartInfo processStartInfo = new ProcessStartInfo {
        FileName = "git",
        Arguments = "rev-parse --abbrev-ref HEAD",
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = directoryName
      };

      try {
        using (Process process = Process.Start(processStartInfo)) {

          if (process == null) {
            return false;
          }

          // Standardausgabe und Fehlerausgabe einlesen
          branchName = process.StandardOutput.ReadToEnd().Trim();
          string error = process.StandardError.ReadToEnd();

          process.WaitForExit(5000);

          if (process.ExitCode != 0) {
            //Git command ist fehlgeschlagen
            return false;
          }

          return !string.IsNullOrWhiteSpace(branchName);
        }
      }
      catch (Exception ex) {
        //z.B. wenn Git nicht installiert oder im system PATH nicht eingetragen ist
        return false;
      }

    }
  }

}
