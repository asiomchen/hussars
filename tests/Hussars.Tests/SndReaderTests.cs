using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>.snd sound indexes on tiny synthetic files (no game content), plus a smoke test of an installed copy.</summary>
    public sealed class SndReaderTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-snd-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private void Write(string relative, string text = "")
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text.Replace("\n", "\r\n"));
        }

        [Fact]
        public void ReadsClipsWithInheritedDefaultsAndResolvesOggFiles()
        {
            Write("data/sounds/test/one.ogg");
            Write("data/sounds/test/two.ogg");
            Write("data/sounds/test/test.snd", @"
sound : section.begin
   Name =
   Path =
   DefPriority = 100
   DefVolume = 1
   VolumeGroup = svgSFX
section.end
section.begin {refkey=sound}
   Name = shot1
   Path = .\data\sounds\test\one.ogg
   DefPriority = 1000
section.end
section.begin {refkey=sound}
   Name = quiet
   Path = .\data\sounds\test\two.ogg
   DefVolume = 0.25
   VolumeGroup = svgInterface
section.end
section.begin {refkey=sound}
   Name = gone
   Path = .\data\sounds\test\missing.ogg
section.end
section.begin {refkey=sound}
   Name = shot1
   Path = .\data\sounds\test\two.ogg
section.end
");
            var problems = new List<string>();
            var lib = SndReader.Read(_root, @".\data\sounds\test\test.snd", problems);

            Assert.Equal("test", lib.Name);
            Assert.Equal(3, lib.Clips.Count);
            Assert.True(lib.TryGet("SHOT1", out var shot));                    // names match case-insensitively
            Assert.Equal(1000, shot.Priority);
            Assert.Equal(1f, shot.Volume);
            Assert.Equal("svgSFX", shot.VolumeGroup);                           // inherited from the same-file template
            Assert.Equal(@".\data\sounds\test\one.ogg", shot.Path);
            Assert.Equal(Path.Combine(_root, "data", "sounds", "test", "one.ogg"), shot.File);

            Assert.True(lib.TryGet("quiet", out var quiet));
            Assert.Equal(0.25f, quiet.Volume);
            Assert.Equal(100, quiet.Priority);                                 // inherited default, not the fallback 1000
            Assert.Equal("svgInterface", quiet.VolumeGroup);

            Assert.True(lib.TryGet("gone", out var gone));
            Assert.Null(gone.File);
            Assert.Contains(problems, p => p.Contains("missing.ogg"));
            Assert.Contains(problems, p => p.Contains("duplicate") && p.Contains("shot1"));
            Assert.Equal(2, problems.Count);
            Assert.False(lib.TryGet("nope", out _));
        }

        [Fact]
        public void TemplateThatIsAlsoTheFirstClipIsKeptAndInherited()
        {
            foreach (var name in new[] { "alg", "eng", "wind", "sea" }) Write($"data/sounds/ambient/{name}.ogg");
            Write("data/sounds/ambient/ambient.snd", @"
music : section.begin
   Name = alg
   Path = .\data\sounds\ambient\alg.ogg
   DefPriority = 100000
   DefVolume = 1
   VolumeGroup = svgMusic
section.end
section.begin {refkey=music}
   Name = eng
   Path = .\data\sounds\ambient\eng.ogg
section.end
ambient : section.begin
   Name = wind
   Path = .\data\sounds\ambient\wind.ogg
   DefPriority = 90000
   DefVolume = 0.8
   VolumeGroup = svgAmbient
section.end
section.begin {refkey=ambient}
   Name = sea
   Path = .\data\sounds\ambient\sea.ogg
section.end
");
            var problems = new List<string>();
            var lib = SndReader.Read(_root, @".\data\sounds\ambient\ambient.snd", problems);

            Assert.Empty(problems);
            Assert.Equal(new[] { "alg", "eng", "wind", "sea" }, lib.Clips.Select(c => c.Name));
            Assert.True(lib.TryGet("eng", out var eng));
            Assert.Equal(100000, eng.Priority);
            Assert.Equal("svgMusic", eng.VolumeGroup);
            Assert.True(lib.TryGet("sea", out var sea));
            Assert.Equal(90000, sea.Priority);
            Assert.Equal(0.8f, sea.Volume);
            Assert.Equal("svgAmbient", sea.VolumeGroup);
        }

        [Fact]
        public void ReadAllFindsEveryLibraryUnderDataSounds()
        {
            Write("data/sounds/interface/interface.snd", @"
sound : section.begin
   Name =
   Path =
section.end
section.begin {refkey=sound}
   Name = btnclick
   Path = .\data\sounds\interface\btnclick.ogg
   DefVolume = 0.5
section.end
");
            Write("data/sounds/units/units.snd", @"
sound : section.begin
   Name =
   Path =
section.end
section.begin {refkey=sound}
   Name = musket1
   Path = .\data\sounds\units\musket1.ogg
section.end
");
            Write("data/sounds/interface/btnclick.ogg");
            var problems = new List<string>();
            var libs = SndReader.ReadAll(_root, problems);

            Assert.Equal(new[] { "interface", "units" }, libs.Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal));
            var problem = Assert.Single(problems);
            Assert.Contains("musket1.ogg", problem);
            Assert.NotNull(libs.Single(l => l.Name == "interface").Clips.Single().File);
            Assert.Null(libs.Single(l => l.Name == "units").Clips.Single().File);
            Assert.Empty(SndReader.ReadAll(Path.Combine(_root, "nowhere")));
        }

        [SkirmishFact]
        public void ReadsTheInstalledLibraries()
        {
            var install = InstallLocator.Find(null)!;
            var problems = new List<string>();
            var libs = SndReader.ReadAll(install.Root, problems);
            Assert.Empty(problems);
            var by = libs.ToDictionary(l => l.Name, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(new[] { "ambient", "interface", "units" }, by.Keys.OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal(27, by["ambient"].Clips.Count);
            Assert.Equal(51, by["interface"].Clips.Count);
            Assert.Equal(247, by["units"].Clips.Count);
            Assert.All(libs.SelectMany(l => l.Clips), clip =>
            {
                Assert.NotNull(clip.File);
                Assert.True(File.Exists(clip.File), clip.File);
                Assert.EndsWith(".ogg", clip.Path, StringComparison.OrdinalIgnoreCase);
            });
            Assert.True(by["ambient"].TryGet("eng", out var eng));
            Assert.Equal("svgMusic", eng.VolumeGroup);
            Assert.Equal(100000, eng.Priority);
            Assert.True(by["interface"].TryGet("bldcen", out var cen));
            Assert.Equal("svgInterface", cen.VolumeGroup);
            Assert.Equal(10000, cen.Priority);
            Assert.True(by["units"].TryGet("musket1", out var musket));
            Assert.Equal(1000, musket.Priority);
            Assert.True(by["units"].TryGet("shotcannon1", out _));
            Assert.True(by["units"].TryGet("workconstruct1", out _));
        }
    }
}
