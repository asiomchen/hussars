using System;
using System.IO;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    public sealed class InstallLocatorTests : IDisposable
    {
        private readonly string _root;

        public InstallLocatorTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "hussars-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private void MakeFakeInstall()
        {
            var scripts = Path.Combine(_root, "data", "scripts");
            Directory.CreateDirectory(scripts);
            File.WriteAllText(Path.Combine(scripts, "dmscript.global"), "// fake");
        }

        [Fact]
        public void EmptyFolderIsNotAnInstall()
        {
            Assert.False(InstallLocator.IsValidInstall(_root));
        }

        [Fact]
        public void MissingFolderIsNotAnInstall()
        {
            Assert.False(InstallLocator.IsValidInstall(Path.Combine(_root, "nope")));
            Assert.False(InstallLocator.IsValidInstall(null));
            Assert.False(InstallLocator.IsValidInstall("   "));
        }

        [Fact]
        public void FolderWithScriptsIsAnInstall()
        {
            MakeFakeInstall();
            Assert.True(InstallLocator.IsValidInstall(_root));
        }

        [Fact]
        public void ManualPathWins()
        {
            MakeFakeInstall();
            var install = InstallLocator.Find(_root);
            Assert.NotNull(install);
            Assert.Equal(InstallSource.Manual, install!.Source);
            Assert.Equal(_root, install.Root);
            Assert.False(install.HasWindowsExecutable);
        }

        [Fact]
        public void InvalidManualPathReturnsNull()
        {
            Assert.Null(InstallLocator.Find(_root));
        }

        [Fact]
        public void CandidatesAreListed()
        {
            Assert.NotEmpty(InstallLocator.Candidates());
        }
    }
}
