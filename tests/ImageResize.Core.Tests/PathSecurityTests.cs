using ImageResize.Core.Utilities;
using NUnit.Framework;
using Shouldly;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class PathSecurityTests
{
    private string _tempRoot = null!;
    private string _webRoot = null!;
    private string _siblingSecretDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempRoot = TestPaths.AllocateTempDir(nameof(PathSecurityTests));
        _webRoot = Path.Combine(_tempRoot, "wwwroot");
        _siblingSecretDir = Path.Combine(_tempRoot, "wwwroot_secrets");
        Directory.CreateDirectory(Path.Combine(_webRoot, "images"));
        Directory.CreateDirectory(_siblingSecretDir);
    }

    [TearDown]
    public void TearDown() => TestPaths.SafeDeleteDir(_tempRoot);

    [Test]
    public void ResolveSafePath_ValidRelativePath_Succeeds()
    {
        var resolved = PathSecurity.ResolveSafePath(_webRoot, "images/photo.jpg");
        resolved.ShouldBe(Path.Combine(_webRoot, "images", "photo.jpg"));
    }

    [Test]
    public void ResolveSafePath_SiblingPrefixBypass_ThrowsUnauthorizedAccessException()
    {
        // Regression test for prefix collision: /tmp/wwwroot_secrets starts with /tmp/wwwroot!
        Should.Throw<UnauthorizedAccessException>(() =>
            PathSecurity.ResolveSafePath(_webRoot, "../wwwroot_secrets/secret.jpg"));
    }

    [TestCase("../outside.jpg")]
    [TestCase("images/../../outside.jpg")]
    [TestCase(@"images\..\..\outside.jpg")]
    [TestCase("C:/Windows/win.ini")]
    [TestCase("C:secret.jpg")]
    [TestCase("images/bad\0name.jpg")]
    public void ResolveSafePath_TraversalOrRooted_ThrowsUnauthorizedAccessException(string maliciousPath)
    {
        Should.Throw<UnauthorizedAccessException>(() =>
            PathSecurity.ResolveSafePath(_webRoot, maliciousPath));
    }
}
