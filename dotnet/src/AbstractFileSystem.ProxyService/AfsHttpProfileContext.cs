using Microsoft.AspNetCore.Http;
using System.IO.Abstraction.Explorer;

namespace System.IO.Abstraction.ProxyService {

  /// <summary>
  /// Uses the authenticated user name as profile (otherwise 'default').
  /// </summary>
  public class AfsHttpProfileContext : IAfsProfileContext {

    private IHttpContextAccessor _Accessor;

    public AfsHttpProfileContext(IHttpContextAccessor accessor) {
      _Accessor = accessor;
    }

    /// <summary>
    /// Returns the name of the authenticated user or 'default'.
    /// </summary>
    public string GetCurrentProfileId() {

      HttpContext context = _Accessor.HttpContext;

      if (context != null && context.User != null && context.User.Identity != null && context.User.Identity.IsAuthenticated) {
        return context.User.Identity.Name;
      }

      return "default";
    }

  }

}
