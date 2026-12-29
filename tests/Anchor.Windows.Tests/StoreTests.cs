using System.IO;
using System.Xml.Linq;
using Anchor.Windows.Startup;

namespace Anchor.Windows.Tests;

public class StoreTests
{
    [Fact]
    public void The_Store_manifest_and_the_code_use_the_same_names()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Anchor.slnx"))) root = root.Parent!;
        var manifest = XDocument.Load(Path.Combine(root.FullName, "store", "Package.appxmanifest"));
        string? Value(string element, string attribute) => manifest.Descendants().Single(e => e.Name.LocalName == element).Attribute(attribute)?.Value;
        Assert.Equal(StorePackage.Name, Value("Identity", "Name"));
        Assert.Equal(StorePackage.StartupTaskId, Value("StartupTask", "TaskId"));
        Assert.Null(StorePackage.FamilyName); // this test does not run from the Store package
    }
}
