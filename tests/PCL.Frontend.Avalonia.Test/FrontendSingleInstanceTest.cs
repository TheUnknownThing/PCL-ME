using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.Desktop;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
public sealed class FrontendSingleInstanceTest
{
    [TestMethod]
    public void SecondaryInstance_SignalsPrimaryAndReturnsFalse()
    {
        var root = CreateTempDirectory();
        try
        {
            var activated = new ManualResetEventSlim(false);
            using var primary = new DesktopSingleInstanceGuard(root, root);
            primary.SetActivationHandler(() => activated.Set());

            Assert.IsTrue(primary.TryAcquireOrActivateExisting());
            Assert.IsTrue(primary.IsPrimaryOwner);

            using var secondary = new DesktopSingleInstanceGuard(root, root);
            Assert.IsFalse(secondary.TryAcquireOrActivateExisting(TimeSpan.FromSeconds(2)));
            Assert.IsFalse(secondary.IsPrimaryOwner);
            Assert.IsTrue(activated.Wait(TimeSpan.FromSeconds(2)), "Primary instance should receive the activation signal.");
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    [TestMethod]
    public void PendingActivation_IsDeliveredWhenHandlerIsAttachedLater()
    {
        var root = CreateTempDirectory();
        try
        {
            using var primary = new DesktopSingleInstanceGuard(root, root);
            Assert.IsTrue(primary.TryAcquireOrActivateExisting());

            using var secondary = new DesktopSingleInstanceGuard(root, root);
            Assert.IsFalse(secondary.TryAcquireOrActivateExisting(TimeSpan.FromSeconds(2)));

            var delivered = false;
            primary.SetActivationHandler(() => delivered = true);
            Assert.IsTrue(delivered, "Activation received before handler attachment must be delivered once attached.");
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    [TestMethod]
    public void DynamicToggle_ReleasesAndReacquiresSingleInstanceOwnership()
    {
        var root = CreateTempDirectory();
        try
        {
            using var first = new DesktopSingleInstanceGuard(root, root);
            Assert.IsTrue(first.TryAcquireOrActivateExisting());
            Assert.IsTrue(first.IsPrimaryOwner);

            // Disabling singleton mode releases the lock so another instance can start and take ownership.
            first.SetEnabled(false);
            Assert.IsFalse(first.IsPrimaryOwner);

            var secondActivated = new ManualResetEventSlim(false);
            using var second = new DesktopSingleInstanceGuard(root, root);
            second.SetActivationHandler(() => secondActivated.Set());
            Assert.IsTrue(second.TryAcquireOrActivateExisting());
            Assert.IsTrue(second.IsPrimaryOwner);

            // Re-enabling on the first while second owns the lock does not steal or throw.
            first.SetEnabled(true);
            Assert.IsFalse(first.IsPrimaryOwner);

            // Releasing the second allows the first to acquire and handle activations.
            second.Dispose();
            var firstActivated = new ManualResetEventSlim(false);
            first.SetActivationHandler(() => firstActivated.Set());
            first.SetEnabled(true);
            Assert.IsTrue(first.IsPrimaryOwner);

            using var third = new DesktopSingleInstanceGuard(root, root);
            Assert.IsFalse(third.TryAcquireOrActivateExisting(TimeSpan.FromSeconds(2)));
            Assert.IsTrue(firstActivated.Wait(TimeSpan.FromSeconds(2)));
            Assert.IsFalse(secondActivated.IsSet);
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    [TestMethod]
    public void DifferentDirectories_DoNotBlockEachOther()
    {
        var rootA = CreateTempDirectory();
        var rootB = CreateTempDirectory();
        try
        {
            using var guardA = new DesktopSingleInstanceGuard(rootA, rootA);
            using var guardB = new DesktopSingleInstanceGuard(rootB, rootB);
            Assert.IsTrue(guardA.TryAcquireOrActivateExisting());
            Assert.IsTrue(guardB.TryAcquireOrActivateExisting());
        }
        finally
        {
            DeleteTempDirectory(rootA);
            DeleteTempDirectory(rootB);
        }
    }

    [TestMethod]
    public void StaleUnixSocket_IsCleanedUpOnAcquireAndRemovedOnDispose()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = CreateTempDirectory();
        try
        {
            var probe = new DesktopSingleInstanceGuard(root, root);
            var socketPath = probe.UnixSocketPath;
            probe.Dispose();

            // Simulate a stale socket file left behind after a hard crash.
            File.WriteAllText(socketPath, "stale");
            Assert.IsTrue(File.Exists(socketPath));

            var activated = new ManualResetEventSlim(false);
            using (var primary = new DesktopSingleInstanceGuard(root, root))
            {
                primary.SetActivationHandler(() => activated.Set());
                Assert.IsTrue(primary.TryAcquireOrActivateExisting());

                using var secondary = new DesktopSingleInstanceGuard(root, root);
                Assert.IsFalse(secondary.TryAcquireOrActivateExisting(TimeSpan.FromSeconds(2)));
                Assert.IsTrue(activated.Wait(TimeSpan.FromSeconds(2)));
            }

            Assert.IsFalse(File.Exists(socketPath), "Disposing the primary owner must remove its Unix socket file.");
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "pcl-si-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
