
using AbstractFileSystem.TestApp;
using System.IO.Abstraction;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace AFS.TestApp {
  partial class FormMain {
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing) {
      if (disposing && (components != null)) {
        components.Dispose();
      }
      base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent() {
      System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(FormMain));
      txtPathOrUrl = new TextBox();
      txtAccessToken = new TextBox();
      panelTop = new Panel();
      lblAccessToken = new Label();
      lblPathOrUrl = new Label();
      tabControl1 = new TabControl();
      tabPage1 = new TabPage();
      tabPage2 = new TabPage();
      button1 = new Button();
      webView2Control = new WebView2();
      button2 = new Button();
      panelTop.SuspendLayout();
      tabControl1.SuspendLayout();
      tabPage2.SuspendLayout();
      ((System.ComponentModel.ISupportInitialize)webView2Control).BeginInit();
      this.SuspendLayout();
      // 
      // txtPathOrUrl
      // 
      txtPathOrUrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
      txtPathOrUrl.Location = new System.Drawing.Point(3, 20);
      txtPathOrUrl.Name = "txtPathOrUrl";
      txtPathOrUrl.Size = new System.Drawing.Size(796, 23);
      txtPathOrUrl.TabIndex = 1;
      txtPathOrUrl.Text = "c:\\Temp";
      txtPathOrUrl.TextChanged += this.txtPathOrUrl_TextChanged;
      // 
      // txtAccessToken
      // 
      txtAccessToken.Anchor = AnchorStyles.Top | AnchorStyles.Right;
      txtAccessToken.Location = new System.Drawing.Point(805, 21);
      txtAccessToken.Name = "txtAccessToken";
      txtAccessToken.Size = new System.Drawing.Size(162, 23);
      txtAccessToken.TabIndex = 1;
      txtAccessToken.TextChanged += this.txtAccessToken_TextChanged;
      // 
      // panelTop
      // 
      panelTop.Controls.Add(lblAccessToken);
      panelTop.Controls.Add(lblPathOrUrl);
      panelTop.Controls.Add(txtPathOrUrl);
      panelTop.Controls.Add(txtAccessToken);
      panelTop.Dock = DockStyle.Top;
      panelTop.Location = new System.Drawing.Point(0, 0);
      panelTop.Name = "panelTop";
      panelTop.Size = new System.Drawing.Size(970, 49);
      panelTop.TabIndex = 2;
      // 
      // lblAccessToken
      // 
      lblAccessToken.Anchor = AnchorStyles.Top | AnchorStyles.Right;
      lblAccessToken.AutoSize = true;
      lblAccessToken.Location = new System.Drawing.Point(805, 3);
      lblAccessToken.Name = "lblAccessToken";
      lblAccessToken.Size = new System.Drawing.Size(81, 15);
      lblAccessToken.TabIndex = 2;
      lblAccessToken.Text = "Access Token:";
      // 
      // lblPathOrUrl
      // 
      lblPathOrUrl.AutoSize = true;
      lblPathOrUrl.Location = new System.Drawing.Point(3, 3);
      lblPathOrUrl.Name = "lblPathOrUrl";
      lblPathOrUrl.Size = new System.Drawing.Size(146, 15);
      lblPathOrUrl.TabIndex = 2;
      lblPathOrUrl.Text = "Local-Path OR Service-Url:";
      // 
      // tabControl1
      // 
      tabControl1.Alignment = TabAlignment.Bottom;
      tabControl1.Controls.Add(tabPage1);
      tabControl1.Controls.Add(tabPage2);
      tabControl1.Dock = DockStyle.Fill;
      tabControl1.Location = new System.Drawing.Point(0, 49);
      tabControl1.Name = "tabControl1";
      tabControl1.SelectedIndex = 0;
      tabControl1.Size = new System.Drawing.Size(970, 624);
      tabControl1.TabIndex = 3;
      // 
      // tabPage1
      // 
      tabPage1.Location = new System.Drawing.Point(4, 4);
      tabPage1.Name = "tabPage1";
      tabPage1.Padding = new Padding(3);
      tabPage1.Size = new System.Drawing.Size(962, 596);
      tabPage1.TabIndex = 0;
      tabPage1.Text = "Win-UI";
      tabPage1.UseVisualStyleBackColor = true;
      // 
      // tabPage2
      // 
      tabPage2.Controls.Add(button2);
      tabPage2.Controls.Add(button1);
      tabPage2.Controls.Add(webView2Control);
      tabPage2.Location = new System.Drawing.Point(4, 4);
      tabPage2.Name = "tabPage2";
      tabPage2.Padding = new Padding(3);
      tabPage2.Size = new System.Drawing.Size(962, 596);
      tabPage2.TabIndex = 1;
      tabPage2.Text = "Web-UI";
      tabPage2.UseVisualStyleBackColor = true;
      // 
      // button1
      // 
      button1.Location = new System.Drawing.Point(70, 96);
      button1.Name = "button1";
      button1.Size = new System.Drawing.Size(75, 23);
      button1.TabIndex = 1;
      button1.Text = "button1";
      button1.UseVisualStyleBackColor = true;
      button1.Click += this.button1_Click_1;
      // 
      // webView2Control
      // 
      webView2Control.AllowExternalDrop = true;
      webView2Control.BackColor = System.Drawing.Color.White;
      webView2Control.CreationProperties = null;
      webView2Control.DefaultBackgroundColor = System.Drawing.Color.White;
      webView2Control.Dock = DockStyle.Fill;
      webView2Control.Location = new System.Drawing.Point(3, 3);
      webView2Control.Name = "webView2Control";
      webView2Control.Size = new System.Drawing.Size(956, 590);
      webView2Control.TabIndex = 0;
      webView2Control.ZoomFactor = 1D;
      webView2Control.Click += this.webView2Control_Click;
      // 
      // button2
      // 
      button2.Location = new System.Drawing.Point(21, 359);
      button2.Name = "button2";
      button2.Size = new System.Drawing.Size(75, 23);
      button2.TabIndex = 3;
      button2.Text = "button2";
      button2.UseVisualStyleBackColor = true;
      button2.Click += this.button2_Click;
      // 
      // FormMain
      // 
      this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
      this.AutoScaleMode = AutoScaleMode.Font;
      this.ClientSize = new System.Drawing.Size(970, 673);
      this.Controls.Add(tabControl1);
      this.Controls.Add(panelTop);
      this.Icon = (System.Drawing.Icon)resources.GetObject("$this.Icon");
      this.MinimumSize = new System.Drawing.Size(480, 290);
      this.Name = "FormMain";
      this.StartPosition = FormStartPosition.CenterScreen;
      this.Text = "AFS Testapp";
      this.Load += this.FormMain_Load;
      panelTop.ResumeLayout(false);
      panelTop.PerformLayout();
      tabControl1.ResumeLayout(false);
      tabPage2.ResumeLayout(false);
      ((System.ComponentModel.ISupportInitialize)webView2Control).EndInit();
      this.ResumeLayout(false);
    }

    #endregion

    private AfsExplorer afsExplorer;
    private System.Windows.Forms.TextBox txtPathOrUrl;
    private System.Windows.Forms.TextBox txtAccessToken;
    private System.Windows.Forms.Panel panelTop;
    private System.Windows.Forms.Label lblPathOrUrl;
    private System.Windows.Forms.Label lblAccessToken;
    private System.Windows.Forms.TabControl tabControl1;
    private System.Windows.Forms.TabPage tabPage1;
    private System.Windows.Forms.TabPage tabPage2;
    private Microsoft.Web.WebView2.WinForms.WebView2 webView2Control;
    private Button button1;
    private Button button2;
  }
}

