using Logging.SmartStandards;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;


namespace AFS.TestApp {

  static class Program {

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main() {
      Application.SetHighDpiMode(HighDpiMode.SystemAware);
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      Application.Run(new FormMain());
    }

  }

  /// <summary>
  /// Defines a reusable application initializer that can be used by a real ASP.NET Core WebAPI
  /// application and by an embedded WebView adapter.
  /// </summary>
  public abstract class ApplicationInitializer {
    /// <summary>
    /// Registers services before the host is built.
    /// </summary>
    public abstract void ConfigureServices(IConfiguration configuration, IServiceCollection services);

    /// <summary>
    /// Wires the ASP.NET Core request pipeline after the host has been built.
    /// </summary>
    public abstract void ConfigureApplication(
        IConfiguration configuration,
        IApplicationBuilder applicationBuilder,
        IHostApplicationLifetime applicationLifetime);
  }

  /// <summary>
  /// Example singleton service.
  /// </summary>
  public sealed class DemoMessageService {
    private readonly string _Message;

    /// <summary>
    /// Creates a new service instance.
    /// </summary>
    public DemoMessageService() {
      this._Message = "Hello from the shared ASP.NET Core pipeline.";
    }

    /// <summary>
    /// Gets the configured demo message.
    /// </summary>
    public string GetMessage() {
      return this._Message;
    }
  }

  /// <summary>
  /// Default initializer shared by WebAPI and WebView hosting.
  /// </summary>
  public sealed class DemoApplicationInitializer : ApplicationInitializer {
    /// <inheritdoc />
    public override void ConfigureServices(IConfiguration configuration, IServiceCollection services) {
      services.AddSingleton<DemoMessageService>();

      services
          .AddControllers()
          .AddApplicationPart(typeof(DemoController).Assembly);
    }

    /// <inheritdoc />
    public override void ConfigureApplication(
        IConfiguration configuration,
        IApplicationBuilder applicationBuilder,
        IHostApplicationLifetime applicationLifetime) {
      applicationBuilder.UseRouting();

     // endpointRouteBuilder.MapControllers();

      applicationLifetime.ApplicationStarted.Register(() => {
        DevLogger.LogTrace(0, 99999, "Demo ASP.NET Core application pipeline started.");
      });
    }

  }





  /// <summary>
  /// Example API controller that consumes a singleton service.
  /// </summary>
  [ApiController]
  [Route("api/demo")]
  public sealed class DemoController : ControllerBase {
    private readonly DemoMessageService _DemoMessageService;

    /// <summary>
    /// Creates a new controller instance.
    /// </summary>
    public DemoController(DemoMessageService demoMessageService) {
      this._DemoMessageService = demoMessageService;
    }

    /// <summary>
    /// Returns a demo message from the shared singleton service.
    /// </summary>
    [HttpGet("message")]
    public IActionResult GetMessage() {
      string message = this._DemoMessageService.GetMessage();

      return this.Ok(new {
        Message = message
      });
    }
  }





//  using Demo.Shared;
//using Microsoft.AspNetCore.Builder;
//using Microsoft.Extensions.Configuration;
//using Microsoft.Extensions.DependencyInjection;
//using Microsoft.Extensions.Hosting;

//WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

//  ApplicationInitializer initializer = new DemoApplicationInitializer();

//  initializer.ConfigureServices(
//      builder.Configuration,
//      builder.Services);

//WebApplication application = builder.Build();

//  initializer.ConfigureApplication(
//      application.Configuration,
//      application,
//      application,
//      application.Lifetime);

//application.Run();











}
