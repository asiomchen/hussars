using System;
using System.IO;
using Hussars.Headless;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>
    /// docs/balance.md is generated from the user's Cossacks 3 install by <c>hussars-headless reference</c>.
    /// Regenerating it from the same import must give the identical text; a diff means the doc went stale (or the game changed).
    /// Skipped without a game install, like the parity tests.
    /// </summary>
    public sealed class ReferenceCommandTests
    {
        [Fact]
        public void BalanceDocMatchesTheImport()
        {
            var install = InstallLocator.Find(null);
            if (install == null) return;   // CI has no game install
            var repo = FindRepoRoot();
            if (repo == null) return;
            var path = Path.Combine(repo, "docs", "balance.md");
            Assert.True(File.Exists(path), "docs/balance.md is missing; run: hussars-headless reference --out docs/balance.md");
            var generated = ReferenceCommand.Render(GameImporter.Import(install), "eng");
            var committed = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Equal(committed, generated.Replace("\r\n", "\n"));
        }

        private static string? FindRepoRoot()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                    if (File.Exists(Path.Combine(dir.FullName, "Hussars.slnx"))) return dir.FullName;
            return null;
        }
    }
}
