using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Explorer.Security {

  /// <summary>
  /// ASP.NET Core middleware, which rejects requests of clients that are not covered by the AfsClientAllowList
  /// (HTTP 403 without further information).
  /// </summary>
  public class AfsClientAllowListMiddleware {

    private RequestDelegate _Next;
    private AfsClientAllowList _AllowList;

    /// <summary>
    /// Creates the middleware.
    /// </summary>
    public AfsClientAllowListMiddleware(RequestDelegate next, AfsClientAllowList allowList) {
      _Next = next;
      _AllowList = allowList;
    }

    /// <summary>
    /// Checks the remote address of the connection and continues the pipeline, if it is allowed.
    /// </summary>
    public Task Invoke(HttpContext context) {

      if (!_AllowList.IsAllowed(context.Connection.RemoteIpAddress)) {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
      }

      return _Next.Invoke(context);
    }

  }

  /// <summary>
  /// Registration helpers for the AfsClientAllowListMiddleware.
  /// </summary>
  public static class AfsClientAllowListExtensions {

    /// <summary>
    /// Adds the allowlist check to the pipeline (nothing is added, if the allowlist is unrestricted).
    /// It must be registered before any other middleware, which serves content.
    /// </summary>
    public static IApplicationBuilder UseAfsClientAllowList(this IApplicationBuilder app, AfsClientAllowList allowList) {

      if (allowList == null || allowList.IsUnrestricted) {
        return app;
      }

      return app.UseMiddleware<AfsClientAllowListMiddleware>(allowList);
    }

  }

}
