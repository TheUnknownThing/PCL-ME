using System.Reflection;
using Avalonia.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.ViewModels;
using PCL.Frontend.Avalonia.Workflows;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendLauncherAssetTest
{
    [TestMethod]
    public void PackagedAssetRoot_IsFullyExpandedBeforeLookups()
    {
        var field = typeof(FrontendLauncherAssetLocator).GetField(
            "PackagedRootDirectory", BindingFlags.Static | BindingFlags.NonPublic)!;
        var root = (string)field.GetValue(null)!;

        Assert.IsTrue(Path.IsPathFullyQualified(root));
        Assert.AreEqual(Path.GetFullPath(root), root, StringComparer.Ordinal);
    }

    [TestMethod]
    public async Task BitmapCache_ReusesResolvedPathsAndCachesAliasesAndMisses()
    {
        await RunOnUiThread(() =>
        {
            var root = FrontendLauncherAssetLocator.RootDirectory;
            var path = Path.Combine(root, "Images", "Blocks", "Grass.png");
            var alias = Path.Combine(root, "Images", "Blocks", "..", "Blocks", "Grass.png");

            var bitmap = LoadBitmap(alias);
            Assert.IsNotNull(bitmap);
            Assert.AreSame(bitmap, LoadBitmap(alias));
            Assert.AreSame(bitmap, LoadBitmap(path));
            AssertCachedPath(path);
            AssertCachedPath(alias);

            var missingPath = Path.Combine(root, "Images", "Blocks", "PCL-Missing-Bitmap-Test.png");
            Assert.IsNull(LoadBitmap(missingPath));
            Assert.IsNull(LoadBitmap(missingPath));
            AssertCachedPath(missingPath);
        });
    }

    private static Bitmap? LoadBitmap(string path)
    {
        return (Bitmap?)typeof(LauncherViewModel).GetMethod(
            "LoadCachedBitmapFromPath", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [path]);
    }

    private static void AssertCachedPath(string path)
    {
        var cache = (Dictionary<string, Bitmap?>)typeof(LauncherViewModel).GetField(
            "LauncherBitmapCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Assert.IsTrue(cache.ContainsKey(path), $"The resolved cache should contain a fast-path entry for {path}");
    }
}
