using System.Drawing;
using System.Windows.Forms;

namespace System.IO.Abstraction.Explorer.Desktop {

  /// <summary>
  /// The main window, which only contains the WebView2 control showing the shared AFS-Explorer UI.
  /// </summary>
  public class FormMain : Form {

    private Microsoft.Web.WebView2.WinForms.WebView2 _WebView;
    private WebViewAspNetCoreAdapter _AspApplication;

    public FormMain() {

      this.Text = "AFS-Explorer";
      this.ClientSize = new Size(1200, 760);
      this.StartPosition = FormStartPosition.CenterScreen;
      this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

      _WebView = new Microsoft.Web.WebView2.WinForms.WebView2();
      _WebView.Dock = DockStyle.Fill;
      this.Controls.Add(_WebView);

    }

    /// <summary>
    /// Connects the WebView2 control with the in-memory ASP.NET Core pipeline.
    /// </summary>
    internal void AttachAspApplication(WebViewAspNetCoreAdapter aspApplication) {
      _AspApplication = aspApplication;
    }

    /// <summary>
    /// Attaches the WebView2 (after the window has been shown).
    /// </summary>
    protected override void OnLoad(EventArgs e) {

      base.OnLoad(e);

      if (_AspApplication != null) {
        _AspApplication.Attach(_WebView, "/afs-explorer/");
      }

    }

  }

}
