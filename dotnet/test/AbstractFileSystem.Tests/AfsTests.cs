using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace System.IO.Abstraction {

  [TestClass]
  public class AfsTests2 {

    /// <summary>A missing child is empty, but a missing root is not an empty database.</summary>
    [TestMethod]
    public void StrictEnumerationDistinguishesMissingRoot() {
      string root = Path.Combine(Path.GetTempPath(), "afs-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
      try {
        AfsLocalRepository repository = new AfsLocalRepository(root, true);
        Dictionary<string, string> filter = new Dictionary<string, string> {
          { AfsWellknownAttributeNames.Directory, "/missing" }
        };
        Assert.AreEqual(0, repository.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileFullName, 100, 0).Length);
        Directory.Delete(root);
        bool failed = false;
        try {
          repository.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileFullName, 100, 0);
        } catch (IOException) {
          failed = true;
        }
        Assert.IsTrue(failed);
      } finally {
        if (Directory.Exists(root)) { Directory.Delete(root, true); }
      }
    }

    [TestMethod]
    public void AfsTest2() {


      IAfsRepository repo = new AfsLocalRepository("C:\\Temp");



      var x = repo.ListAllFiles(AfsWellknownAttributeNames.FileSizeBytes, 100, 0);



      Assert.IsFalse(false);

    }

  }

}
