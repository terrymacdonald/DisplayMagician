using System;
using System.IO;
using System.Reflection;
using Xunit;

namespace DisplayMagician.UserAgent.Tests;

public sealed class UpdateInstallerTests
{
    [Fact]
    public void VerifyPublisherRejectsAnUnsignedInstaller()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("DisplayMagician-UpdateTrust-");
        try
        {
            string package = Path.Combine(directory.FullName, "DisplayMagicianSetup.exe");
            File.WriteAllText(package, "Unsigned fixture");
            Type installerType = typeof(DisplayMagician.Program).Assembly.GetType("DisplayMagician.UpdateInstaller", throwOnError: true)!;
            MethodInfo verifyPublisher = installerType.GetMethod("VerifyPublisher", BindingFlags.Static | BindingFlags.NonPublic)!;

            TargetInvocationException failure = Assert.Throws<TargetInvocationException>(() =>
                verifyPublisher.Invoke(null, [package, new[] { "CN=DisplayMagician Test Publisher" }]));

            Assert.Contains("failed Windows signature verification", Assert.IsType<InvalidDataException>(failure.InnerException).Message);
        }
        finally { directory.Delete(recursive: true); }
    }
}
