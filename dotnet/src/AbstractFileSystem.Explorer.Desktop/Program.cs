using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Windows;
using System.Reflection;
using System.Windows.Forms;

namespace System.IO.Abstraction.Explorer.Desktop {

  /// <summary>
  /// Desktop host: WinForms + WebView2, the ASP.NET Core pipeline runs in-memory (no TCP port).
  /// </summary>
  public static class Program {

    private static WebViewAspNetCoreAdapter _AspApplication;
    private static FormMain _MainWindow;

    /// <summary>
    /// Entry point.
    /// </summary>
    [STAThread]
    public static void Main() {

      Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);

      try {

        // the main window must exist before the services are configured,
        // because the shell provider needs a control of the UI thread (clipboard, drag-out)
        _MainWindow = new FormMain();
        IntPtr forceHandleCreation = _MainWindow.Handle;

        string settingsDirectory = Path.Combine(
          Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AFS-Explorer"
        );

        // secrets (refresh tokens) are encrypted
        AfsDataProtectionSecretProtector secretProtector = AfsDataProtectionSecretProtector.CreateForDirectory(
          Path.Combine(settingsDirectory, "KeyRing"), "KornSW.AFS.Explorer.Desktop"
        );

        AfsOneDriveConnectionManager oneDriveConnectionManager = new AfsOneDriveConnectionManager(settingsDirectory, secretProtector);
        AfsRemoteConnectionManager remoteConnectionManager = new AfsRemoteConnectionManager(settingsDirectory, secretProtector);

        _AspApplication = new WebViewAspNetCoreAdapter(
          Assembly.GetExecutingAssembly(),
          (services, config) => {

            //HACK: NewtonsoftJson is required, because System.Text.Json fails with the TestServer's PipeWriter
            // see: https://github.com/dotnet/runtime/issues/108075
            services.AddControllers().AddNewtonsoftJson();

            services.AddAfsExplorer((AfsExplorerOptions options) => {
              options.HostKind = "Desktop";
              options.HostDisplayName = "AFS-Explorer (" + Environment.MachineName + ")";
              options.AllowMountConfiguration = true;
              options.MountTreeStore = new AfsJsonFileMountTreeStore(settingsDirectory);
              options.ProfileContextFactory = (IServiceProvider sp) => new AfsFixedProfileContext(Environment.UserName);
              options.ShellProvider = new AfsWindowsShellConvenienceProvider(_MainWindow);
              options.DefaultMountPointsFactory = (string profileId) => CreateDefaultMountPoints();

              // the in-memory pipeline is not reachable from the network -> no token required
              // (remote backends are administrated via their 'ujmw' mounts)
              options.OneDriveConnectionManager = oneDriveConnectionManager;
              options.RemoteConnectionManager = remoteConnectionManager;
              options.BackendAdministration.IsEnabled = true;
              options.BackendAdministration.IsTrustedHost = true;
            });

          },
          (app, config, serviceProvider, environment, lifetime) => {
            app.MapControllers();
            app.MapAfsExplorer();
          }
        );

        _MainWindow.AttachAspApplication(_AspApplication);

        Application.Run(_MainWindow);

      }
      finally {

        if (_MainWindow != null) {
          _MainWindow.Dispose();
        }

        if (_AspApplication != null) {
          _AspApplication.Dispose();
        }

      }

    }

    /// <summary>
    /// The initial mount tree for a new user: the user profile and all ready drives.
    /// </summary>
    private static AfsMountPointDefinition[] CreateDefaultMountPoints() {

      List<AfsMountPointDefinition> mountPoints = new List<AfsMountPointDefinition>();

      mountPoints.Add(CreateLocalMount("/Home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

      foreach (DriveInfo drive in DriveInfo.GetDrives()) {

        if (!drive.IsReady) {
          continue;
        }

        string driveLetter = drive.Name.Substring(0, 1).ToUpperInvariant();
        mountPoints.Add(CreateLocalMount("/Drives/" + driveLetter, drive.RootDirectory.FullName));

      }

      return mountPoints.ToArray();
    }

    private static AfsMountPointDefinition CreateLocalMount(string mountPath, string rootDirectory) {

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.MountPath = mountPath;
      mountPoint.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      mountPoint.IsReadOnly = false;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = rootDirectory;

      return mountPoint;
    }

  }

}
