using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Test helper: forwards all calls to an inner repository, but hides the 'TimeOfLastWrite'
  /// (like sources without a modification date, for example Git).
  /// </summary>
  public class AfsTimeStampHidingProxy : DispatchProxy {

    private IAfsRepository _Inner;

    public static IAfsRepository Create(IAfsRepository inner) {

      IAfsRepository proxy = DispatchProxy.Create<IAfsRepository, AfsTimeStampHidingProxy>();
      ((AfsTimeStampHidingProxy)(object)proxy)._Inner = inner;

      return proxy;
    }

    protected override object Invoke(MethodInfo targetMethod, object[] args) {

      object result;
      try {
        result = targetMethod.Invoke(_Inner, args);
      }
      catch (TargetInvocationException ex) {
        throw ex.InnerException;
      }

      if (targetMethod.Name == nameof(IAfsRepository.LoadFileAttributes) && result != null) {

        Dictionary<string, string>[] attributes = (Dictionary<string, string>[])result;
        foreach (Dictionary<string, string> fileAttributes in attributes.Where((Dictionary<string, string> a) => a != null)) {
          fileAttributes.Remove(AfsWellknownAttributeNames.TimeOfLastWrite);
        }

      }

      return result;
    }

  }

}
