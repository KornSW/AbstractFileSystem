using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Microsoft.AspNetCore {

  /// <summary>
  /// Evaluates the setting 'ProdMode' - the explicit SmartStandards replacement for 'IsDevelopment()'.
  /// 'IsDevelopment()' can only recognize exactly one environment name ('Development'), but several launch profiles
  /// are development (e.g. 'Private' and 'Internal'), so it cannot express this 1:n relation.
  /// Every development-only capability (developer exception page, OpenAPI/Swagger extras, ...) must therefore
  /// be bound to 'ProdMode' instead of 'IsDevelopment()'.
  /// </summary>
  public static class SmartStandardsProdModeExtensions {

    /// <summary>
    /// The name of the setting (top-level key in the appsettings).
    /// </summary>
    public const string ProdModeSettingName = "ProdMode";

    private const string _DeveloperExceptionPageAppliedMarker = "SmartStandards.DeveloperExceptionPageApplied";

    private static readonly string[] _WellKnownNonProdEnvironmentNames = new string[] {
      "Development", "Dev", "Local", "Internal", "Private"
    };

    /// <summary>
    /// Environment names (case-insensitive) which imply 'ProdMode = false' when the setting is not present:
    /// 'Development', 'Dev', 'Local', 'Internal', 'Private'. Every other environment implies 'ProdMode = true'.
    /// </summary>
    public static string[] WellKnownNonProdEnvironmentNames {
      get {
        return _WellKnownNonProdEnvironmentNames.ToArray();
      }
    }

    /// <summary>
    /// Returns true, if the given environment name is one of the 'WellKnownNonProdEnvironmentNames' (case-insensitive).
    /// </summary>
    public static bool IsWellKnownNonProdEnvironment(string environmentName) {

      if (String.IsNullOrWhiteSpace(environmentName)) {
        return false;
      }

      return _WellKnownNonProdEnvironmentNames.Any(
        (n) => n.Equals(environmentName.Trim(), StringComparison.OrdinalIgnoreCase)
      );
    }

    /// <summary>
    /// Evaluates the effective 'ProdMode': an explicit setting 'ProdMode' (true/false) always wins.
    /// If the setting is missing, the well-known non-prod environment names ('Development', 'Dev', 'Local',
    /// 'Internal', 'Private') result in false, every other environment (including 'Production' and a missing
    /// environment name) results in true (fail-safe).
    /// Guard: 'ProdMode = true' together with the environment 'Development' ('IsDevelopment() == true') throws,
    /// because ASP.NET Core implicitly activates development behavior for that environment name.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The setting is present but not a valid boolean, or 'ProdMode' is true while the environment is 'Development'.
    /// </exception>
    public static bool IsProdMode(this IConfiguration config, IHostEnvironment environment) {

      string environmentName = null;
      if (environment != null) {
        environmentName = environment.EnvironmentName;
      }

      return IsProdMode(config, environmentName);
    }

    /// <summary>
    /// Evaluates the effective 'ProdMode' for the given environment name (see the overload taking an
    /// 'IHostEnvironment').
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The setting is present but not a valid boolean, or 'ProdMode' is true while the environment is 'Development'.
    /// </exception>
    public static bool IsProdMode(this IConfiguration config, string environmentName) {

      string rawValue = null;
      if (config != null) {
        rawValue = config[ProdModeSettingName];
      }

      if (String.IsNullOrWhiteSpace(rawValue)) {
        return !IsWellKnownNonProdEnvironment(environmentName);
      }

      bool explicitValue;
      if (!Boolean.TryParse(rawValue.Trim(), out explicitValue)) {
        throw new InvalidOperationException(
          $"The setting '{ProdModeSettingName}' has the invalid value '{rawValue}' (expected 'true' or 'false')."
        );
      }

      if (explicitValue && IsFrameworkDevelopmentEnvironment(environmentName)) {
        throw new InvalidOperationException(
          $"The setting '{ProdModeSettingName}' is 'true', but the environment is '{Environments.Development}' " +
          "('IsDevelopment()' returns true, so ASP.NET Core implicitly activates development behavior such as the " +
          "developer exception page). This contradiction is not allowed: either set '" + ProdModeSettingName + "' to " +
          $"'false' for this environment (e.g. in 'appsettings.{Environments.Development}.json' - never 'true' there), " +
          "or find out why the environment is 'Development' (launch profile, 'ASPNETCORE_ENVIRONMENT', " +
          "'DOTNET_ENVIRONMENT', hard-coded 'EnvironmentName') and use a non-development environment name."
        );
      }

      return explicitValue;
    }

    /// <summary>
    /// Returns true, if ASP.NET Core would treat the given environment name as development ('IsDevelopment()').
    /// </summary>
    private static bool IsFrameworkDevelopmentEnvironment(string environmentName) {

      if (String.IsNullOrWhiteSpace(environmentName)) {
        return false;
      }

      return Environments.Development.Equals(environmentName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Applies the builder-phase defaults which ASP.NET Core binds implicitly to the environment name 'Development'
    /// also to every other environment with 'ProdMode = false' (e.g. 'Private', 'Internal'):
    /// DI validation ('ValidateScopes', 'ValidateOnBuild'), user secrets (if the application assembly declares a
    /// 'UserSecretsId' and the secrets file exists; inserted before the environment variables, like the framework
    /// does) and static web assets. For the environment 'Development' the framework has done this already, with
    /// 'ProdMode = true' nothing is applied. Must be called after all configuration files were added
    /// (e.g. after 'AddBranchSpecificConfigurationFiles') and before 'OnConfigureServices' / 'Build()'.
    /// Also evaluates the guard of 'IsProdMode' as early as possible (fail-fast at startup).
    /// </summary>
    /// <returns>true, if the development defaults were applied by this call.</returns>
    public static bool ApplyDevelopmentDefaultsUnlessProdMode(this WebApplicationBuilder builder) {

      if (builder.Configuration.IsProdMode(builder.Environment)) {
        return false;
      }

      if (builder.Environment.IsDevelopment()) {
        return false;
      }

      builder.Host.UseDefaultServiceProvider(
        (options) => {
          options.ValidateScopes = true;
          options.ValidateOnBuild = true;
        }
      );

      TryAddUserSecrets(builder);

      builder.WebHost.UseStaticWebAssets();

      return true;
    }

    private static bool TryAddUserSecrets(WebApplicationBuilder builder) {

      string applicationName = builder.Environment.ApplicationName;
      if (String.IsNullOrWhiteSpace(applicationName)) {
        return false;
      }

      Assembly applicationAssembly;
      try {
        applicationAssembly = Assembly.Load(new AssemblyName(applicationName));
      }
      catch (Exception) {
        return false;
      }

      UserSecretsIdAttribute userSecretsIdAttribute = applicationAssembly.GetCustomAttribute<UserSecretsIdAttribute>();
      if (userSecretsIdAttribute == null || String.IsNullOrWhiteSpace(userSecretsIdAttribute.UserSecretsId)) {
        return false;
      }

      string secretsFilePath = PathHelper.GetSecretsPathFromSecretsId(userSecretsIdAttribute.UserSecretsId);
      if (!File.Exists(secretsFilePath)) {
        return false;
      }

      IConfigurationSource userSecretsSource = new ConfigurationBuilder().AddJsonFile(
        secretsFilePath, optional: true, reloadOnChange: false
      ).Sources[0];

      IList<IConfigurationSource> sources = ((IConfigurationBuilder)builder.Configuration).Sources;

      int insertIndex = -1;
      for (int i = 0; i < sources.Count; i++) {
        if (sources[i] is EnvironmentVariablesConfigurationSource) {
          insertIndex = i;
          break;
        }
      }

      if (insertIndex < 0) {
        sources.Add(userSecretsSource);
      }
      else {
        sources.Insert(insertIndex, userSecretsSource);
      }

      return true;
    }

    /// <summary>
    /// Adds the developer exception page, unless the effective 'ProdMode' (see 'IsProdMode') is true.
    /// Idempotent: a second call on the same application does nothing (so the canonical 'Program.Main' and the
    /// 'SmartStandardsCheapInitializer' can both call it). Note: ASP.NET Core itself still adds the page implicitly
    /// when the environment name is exactly 'Development' - this cannot be suppressed via 'ProdMode'.
    /// </summary>
    /// <returns>true, if the developer exception page was added by this call.</returns>
    public static bool UseDeveloperExceptionPageUnlessProdMode(this WebApplication app, IConfiguration config) {

      IDictionary<string, object> appProperties = ((IApplicationBuilder)app).Properties;

      if (appProperties.ContainsKey(_DeveloperExceptionPageAppliedMarker)) {
        return false;
      }

      appProperties[_DeveloperExceptionPageAppliedMarker] = true;

      if (config.IsProdMode(app.Environment)) {
        return false;
      }

      app.UseDeveloperExceptionPage();

      return true;
    }

  }

}
