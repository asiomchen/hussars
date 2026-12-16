using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Formats;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Struct text parsing/inheritance and the object catalog, on tiny synthetic files written for these tests.</summary>
    public sealed class StructTextTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-st-" + Guid.NewGuid().ToString("N"));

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

        private static Dictionary<string, string> Flat(StructSection s) => s.Keys.ToDictionary(k => k, k => s.Get(k)!);

        [Fact]
        public void BlocksEqualFlatPathsAndCommentsAreIgnored()
        {
            Write("data/a.lib", @"
// comment
{refurl=.\data\unused.lib}
section.begin
   // another
   A : struct.begin
      B = 1
      C : struct.begin
         D = x = y
      struct.end
   struct.end
   A.E = 2
   Url = .\data\x\y.dds
section.end
Named : section.begin
   Z = 1
section.end
");
            var problems = new List<string>();
            var secs = new StructText(_root, problems).Sections(@".\data\a.lib");
            Assert.Equal(2, secs.Count);
            Assert.Null(secs[0].Name);
            Assert.Equal("Named", secs[1].Name);
            Assert.Equal(new[] { "A.B", "A.C.D", "A.E", "Url" }, secs[0].Keys);
            Assert.Equal("x = y", secs[0].Get("A.C.D")); // value is everything after the first '='
            Assert.Equal(@".\data\x\y.dds", secs[0].Get("Url"));
            Assert.Empty(problems);
        }

        [Fact]
        public void AppendUsesNextFreeIndexIncludingInheritedElements()
        {
            Write("data/base.lib", @"
tmpl : section.begin
   A.B[0] = 1
   L : struct.begin
      [*] = x
      [*] = x2
   struct.end
section.end
");
            Write("data/kid.lib", @"
section.begin {refurl=.\data\base.lib; refkey=tmpl}
   A.B[0] = 2
   L[*] = y
   Items[*] : struct.begin {refurl=.\data\base.lib; refkey=tmpl.A}
      C = 3
   struct.end
   Items[*] : struct.begin {refurl=.\data\base.lib; refkey=tmpl.A}
   struct.end
section.end
");
            var flat = Flat(new StructText(_root).Sections(@".\data\kid.lib")[0]);
            Assert.Equal("2", flat["A.B[0]"]);          // override, siblings stay
            Assert.Equal("x", flat["L[0]"]);
            Assert.Equal("x2", flat["L[1]"]);
            Assert.Equal("y", flat["L[2]"]);            // after inherited elements
            Assert.Equal("1", flat["Items[0].B[0]"]);   // block-level ref copies the subtree under the block path
            Assert.Equal("3", flat["Items[0].C"]);
            Assert.Equal("1", flat["Items[1].B[0]"]);
            Assert.False(flat.ContainsKey("Items[1].C"));
        }

        [Fact]
        public void RefkeyFormsNamePathNamePathAndSameFile()
        {
            Write("data/anon.lib", @"
section.begin
   Root.X = 1
   Root.Y.Z = 2
section.end
");
            Write("data/named.lib", @"
one : section.begin
   Mesh[0].M = a
   Mesh[1].M = b
section.end
two : section.begin
   Other = 1
section.end
");
            Write("data/use.lib", @"
one : section.begin {refurl=.\data\named.lib; refkey=one}
   Q = 1
   Mesh[2] : struct.begin {refkey=one.Mesh[0]}
      Extra = e
   struct.end
section.end
section.begin {refurl=.\data\named.lib; refkey=one.Mesh[1]}
section.end
section.begin {refurl=.\data\anon.lib}
section.end
section.begin
   P : struct.begin {refurl=.\data\anon.lib; refkey=.Root}
   struct.end
   R : struct.begin {refurl=.\data\anon.lib; refkey=.Root.Y}
   struct.end
section.end
");
            var problems = new List<string>();
            var secs = new StructText(_root, problems).Sections(@".\data\use.lib");
            var byName = Flat(secs[0]);
            Assert.Equal("a", byName["Mesh[0].M"]);                // name
            Assert.Equal("a", byName["Mesh[2].M"]);                // same-file block ref (current section)
            Assert.Equal("e", byName["Mesh[2].Extra"]);
            Assert.Equal(new[] { "M" }, Flat(secs[1]).Keys);       // name.path: subtree becomes the whole section
            Assert.Equal("b", secs[1].Get("M"));
            Assert.Equal("2", Flat(secs[2])["Root.Y.Z"]);          // refurl only: first section
            var rel = Flat(secs[3]);
            Assert.Equal("1", rel["P.X"]);                         // .path
            Assert.Equal("2", rel["P.Y.Z"]);
            Assert.Equal("2", rel["R.Z"]);
            Assert.Empty(problems);
        }

        [Fact]
        public void DanglingRefsGiveEmptyBaseAndProblem()
        {
            Write("data/named.lib", "one : section.begin\n A = 1\nsection.end\n");
            Write("data/bad.lib", @"
section.begin {refurl=.\data\named.lib; refkey=nope}
   B = 2
section.end
section.begin {refurl=.\data\missing.lib; refkey=x}
   C = 3
section.end
");
            var problems = new List<string>();
            var secs = new StructText(_root, problems).Sections(@".\data\bad.lib");
            Assert.Equal(new[] { "B" }, secs[0].Keys);
            Assert.Equal(new[] { "C" }, secs[1].Keys);
            Assert.Equal(2, problems.Count);
            Assert.Contains("nope", problems[0]);
            Assert.Contains("missing.lib", problems[1]);
        }

        [Fact]
        public void MapPathIgnoresCase()
        {
            Write("data/Sub/File.DDS");
            var st = new StructText(_root);
            Assert.Equal(Path.Combine(_root, "data", "Sub", "File.DDS"), st.MapPath(@".\data\sub\file.dds"));
            Assert.Null(st.MapPath(@".\data\sub\nope.dds"));
        }

        [Theory]
        [InlineData("buildings", "auscen", "auscen.mesh", MeshRole.Finished, 0)]
        [InlineData("buildings", "auscen", "AUSCEN3.mesh", MeshRole.Construction, 3)]
        [InlineData("buildings", "auscen", "auscen_death2.mesh", MeshRole.Death, 2)]
        [InlineData("buildings", "auscen", "auscen5.mesh", MeshRole.Other, 0)]
        [InlineData("buildings", "auscen", "auscen_death3.mesh", MeshRole.Other, 0)]
        [InlineData("units", "battleship", "battleship_death1.mesh", MeshRole.Death, 1)]
        [InlineData("buildings", "auscena", "auscena.mesh", MeshRole.Finished, 0)]    // scaffold child
        [InlineData("buildings", "auscena", "auscen4a.mesh", MeshRole.Construction, 4)]
        [InlineData("buildings", "auscena", "auscen_death1a.mesh", MeshRole.Death, 1)]
        [InlineData("buildings", "eurcoa", "eurcoa2.mesh", MeshRole.Construction, 2)]   // actor itself ends in 'a'
        [InlineData("env", "burchstump", "burchstump1.mesh", MeshRole.Other, 0)]       // random variant, not a stage
        [InlineData("env", "bags1", "bags1.mesh", MeshRole.Finished, 0)]
        public void ClassifyMeshFollowsTheScriptNamingRule(string category, string actor, string mesh, MeshRole role, int stage)
        {
            Assert.Equal(role, ActorCatalog.ClassifyMesh(category, actor, mesh, out var s));
            Assert.Equal(stage, s);
        }

        [Fact]
        public void CatalogResolvesObjectToMeshesMaterialsAndTextures()
        {
            Write("data/objects/objects.lib", @"
section.begin
   Name=units
   ObjectCollection.LoadFromFile=.\data\objects\units\units.objects
section.end
section.begin
   Name=progress
section.end
");
            Write("data/objects/units/units.objects", @"
section.begin
   // test
   ObjectItems[*].PropertiesFileName=.\data\objects\units\archer.prop
   ObjectItems[*].PropertiesFileName=.\data\objects\units\box.prop
   ObjectItems[*].PropertiesFileName=.\data\objects\units\firsmall.prop
   ObjectItems[*].PropertiesFileName=.\data\objects\units\firsmall1.prop
section.end
");
            Write("data/objects/units/firsmall.prop", "mainproperty : section.begin\n CustomName = firsmall1\nsection.end\n");
            Write("data/objects/units/firsmall1.prop", "mainproperty : section.begin\n CustomName = firsmall1.1\nsection.end\n");
            Write("data/objects/ref/refunit.prop", @"
actorproperty : section.begin
   DefaultMeshName =
section.end
");
            Write("data/objects/units/archer.prop", @"
{refurl=.\data\objects\ref\refunit.prop}
mainproperty : section.begin
   CustomName = archer.1
section.end
actorproperty : section.begin {refurl=.\data\objects\ref\refunit.prop; refkey=actorproperty}
   LODActorName = archer
   DefaultMeshName = archer_b.mesh
section.end
materialproperty : section.begin
   Mesh[0].DefaultMaterialName = tex
   Mesh[0].UseableSummerMaterials[0] = tex
   Mesh[0].UseableWinterMaterials[0] = texw
   Mesh[1].DefaultMaterialName = ghost
section.end
autochildrenproperty : section.begin
   Enabled = True
   Mesh[0].Children[0] : struct.begin
      BaseName = archer_horse
      DefaultMaterialName = texw
   struct.end
section.end
");
            Write("data/objects/units/box.prop", @"
actorproperty : section.begin
   LODActorName =
section.end
");
            Write("data/actors/ref/refactors.lib", @"
units : section.begin
   MaterialLibraryInterfaceName = units
section.end
");
            Write("data/actors/actors.lib", @"
section.begin {refurl=.\data\actors\ref\refactors.lib; refkey=units}
   LODActorName = archer
   LODActorFileName = .\data\Actors\units\Archer.actor
section.end
");
            Write("data/actors/ref/refunit.actor", @"
section.begin
   Reference = aarNone
   ActorList.Items[0].LODList.Items[0].MeshObjects.LoadFromFile =
section.end
");
            Write("data/actors/units/archer.actor", @"
section.begin {refurl=.\data\actors\ref\refunit.actor}
   Animations.LoadFromFile = .\data\animations\aaf\archer.aaf
   TransformationFrameList.LoadFromFile = .\data\actors\units\archer.tlf
   ActorList.Items[0].Name = archer.mesh
   ActorList.Items[0].LODList.Items[0].MeshObjects.LoadFromFile = .\data\actors\units\archer.oss
   ActorList.Items[0].LODList.Items[1].MeshObjects.LoadFromFile = .\data\actors\units\archer_lo.oss
   ActorList.Items[1].Name = archer_b.mesh
   ActorList.Items[1].LODList.Items[0].MeshObjects.LoadFromFile = .\data\actors\units\archer_b.osm
section.end
");
            Write("data/materials/materials.lib", @"
section.begin
   MaterialLibraryInterfaceName=units
   MaterialLibraryInterfaceFileName= .\data\materials\units\units.mat
section.end
");
            Write("data/materials/ref/refunit.mat", "section.begin\n Material.BlendingMode = bmOpaque\n Material.Texture.textureformat = tfRGBA\nsection.end\n");
            Write("data/materials/units/units.mat", @"
section.begin {refurl=.\data\materials\ref\refunit.mat}
   Material.Name = tex
   Material.Texture.image = .\data\materials\units\tex.dds
section.end
section.begin {refurl=.\data\materials\ref\refunit.mat}
   Material.Name = texw
   Material.Texture.image = .\data\materials\units\texw.dds
   Material.BlendingMode = w bmAlphaTest50
   Material.FaceCulling = fcNoCull
   Material.FrontProperties.Diffuse.Red = 0
   Material.FrontProperties.Emission.Red = 0.5
   Material.FrontProperties.Emission.Green = 0.25
   Material.FrontProperties.Emission.Blue = 1
section.end
");
            foreach (var f in new[] { "animations/aaf/archer.aaf", "actors/units/archer.tlf", "actors/units/archer.oss", "actors/units/archer_lo.oss",
                                      "actors/units/archer_b.osm", "materials/units/tex.dds", "materials/units/texw.dds" })
                Write("data/" + f);

            var problems = new List<string>();
            var catalog = ActorCatalog.Load(new GameInstall(_root, InstallSource.Manual), problems);

            Assert.Equal(new[] { "archer", "archer.1", "box", "firsmall", "firsmall1", "firsmall1.1" }, catalog.Keys.OrderBy(k => k));
            Assert.Equal("firsmall", catalog["firsmall1"].Sid);
            Assert.Equal("firsmall1", catalog["firsmall1.1"].Sid);
            var box = catalog["box"];
            Assert.Null(box.ActorName);
            Assert.Empty(box.Meshes);

            var archer = catalog["archer"];
            Assert.Same(archer, catalog["archer.1"]);
            Assert.Equal("archer_b.mesh", archer.DefaultMeshName);
            Assert.Equal("units", archer.Category);
            Assert.Equal("units", archer.MaterialLibrary);
            Assert.Equal(Path.Combine(_root, "data", "actors", "units", "archer.actor"), archer.ActorFile);
            Assert.Equal(Path.Combine(_root, "data", "animations", "aaf", "archer.aaf"), archer.AnimationsFile);
            Assert.Equal(Path.Combine(_root, "data", "actors", "units", "archer.tlf"), archer.TransformFramesFile);
            Assert.Equal(2, archer.Meshes.Count);

            var m0 = archer.Meshes[0];
            Assert.Equal("archer.mesh", m0.Name);
            Assert.Equal(MeshRole.Finished, m0.Role);
            Assert.Equal(MeshRole.Other, archer.Meshes[1].Role);
            Assert.Equal(new[] { 0, 1 }, m0.Lods.Select(l => l.Level));
            Assert.Equal(new[] { "archer.oss", "archer_lo.oss" }, m0.Lods.Select(l => Path.GetFileName(l.File)));
            Assert.Equal("tex", m0.Material!.Name);
            Assert.True(m0.Material.PlayerColorMask);                 // inherited tfRGBA + bmOpaque
            var winter = m0.WinterMaterials.Single();
            Assert.True(winter.AlphaTest && winter.DoubleSided && !winter.PlayerColorMask); // typo'd blend mode still read
            Assert.False(m0.Material.EmissionOnly);
            Assert.True(winter.EmissionOnly);                          // diffuse 0 and an emission: drawn unlit (the fields)
            Assert.Equal(new[] { 0.5f, 0.25f, 1f }, winter.Emission);
            Assert.Equal((0f, 1f), (winter.Diffuse, winter.Ambient));      // written Diffuse 0, no Ambient: the lighting factors default to 1
            Assert.Equal((1f, 1f), (m0.Material.Diffuse, m0.Material.Ambient));
            Assert.Equal(Path.Combine(_root, "data", "materials", "units", "tex.dds"), m0.Material.Texture);
            Assert.Equal(new[] { "tex" }, m0.SummerMaterials.Select(m => m.Name));
            Assert.Equal(Path.Combine(_root, "data", "materials", "units", "texw.dds"), m0.WinterMaterials.Single().Texture);

            var m1 = archer.Meshes[1];
            Assert.Equal("archer_b.osm", Path.GetFileName(m1.Lods.Single().File));
            Assert.Null(m1.Material);                       // 'ghost' is not in the library
            var child = archer.Children.Single();
            Assert.Equal((0, "archer_horse", "texw"), (child.ParentMesh, child.Sid, child.Material!.Name));
            Assert.Equal(new[] { "catalog: archer: material 'ghost' not in library 'units'" }, problems);
        }
    }
}
