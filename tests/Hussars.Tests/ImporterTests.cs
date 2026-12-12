using System;
using System.IO;
using System.Linq;
using System.Text;
using Hussars.Formats;
using Hussars.Importer;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>
    /// The import pipeline on a tiny fake install whose scripts mimic the shape of the real ones
    /// (written for this test; no game content).
    /// </summary>
    public sealed class ImporterTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "hussars-import-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private void Write(string relative, string text, Encoding? encoding = null)
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, (encoding ?? Encoding.UTF8).GetBytes(text.Replace("\n", "\r\n")));
        }

        private GameInstall MakeFakeInstall()
        {
            Write("data/scripts/dmscript.global", @"
section.begin
   gc_maxcountry = 2;
   gc_maxmembers = 4;
section.end
section.begin
   TCountry : struct.begin
      id = Integer
      sid = String
      members = String[gc_maxmembers]
   struct.end
   gCountry = TCountry[gc_maxcountry]
   gbool_bonus = Boolean
section.end
");
            Write("data/scripts/dmscript.source", @"
section.begin
   Code : struct.begin
      [*] = ;gbool_bonus := True;
   struct.end
   Files : struct.begin
      [*] = .\data\scripts\lib\classes.script
      [*] = .\data\scripts\lib\country.script
      [*] = .\data\scripts\lib\unit.script
      [*] = .\data\scripts\lib\weapon.script
   struct.end
section.end
");
            Write("data/scripts/lib/classes.script", @"
type TObjBase = class
   maxhp : Integer;
   buildtime : Float;
end;
type TObjProp = class
   sid : String;
   bbuilding : Boolean;
   procedure Create(); begin end;
end;
type TWeapon = class
   sid : String;
end;
global gWeapons : array [0..3] of TWeapon;
");
            Write("data/scripts/lib/country.script", @"
procedure _country_InitAll();
begin
   gCountry[0].sid := 'aaa';
   gCountry[0].members[0] := 'null';
   gCountry[0].members[1] := 'pikeman';
   gCountry[0].members[2] := 'aaahall';
   gCountry[1].sid := 'bbb';
   gCountry[1].members[1] := 'pikemanbbb';
end;
_country_InitAll;
");
            // per-nation override keyed by the sid suffix, like the real _unit_InitBase
            Write("data/scripts/lib/unit.script", @"
procedure _unit_InitBase(var objbase : TObjBase; var objprop : TObjProp; const incid, inid : Integer);
begin
   var sid : String = gCountry[incid].members[inid];
   objprop.sid := sid;
   var nation : String = SubStr(sid, StrLength(sid)-2, 3);
   case sid of
      'pikeman', 'pikemanbbb' : begin
         objbase.maxhp := 90;
         case nation of
            'bbb' : objbase.maxhp := 100;
         end;
         if gbool_bonus then objbase.maxhp := objbase.maxhp + 1;
      end;
      'aaahall' : begin
         objbase.maxhp := 5000;
         objprop.bbuilding := True;
      end;
   end;
   objbase.buildtime := 64*0.03125;
end;
");
            Write("data/scripts/lib/weapon.script", @"
procedure _weapon_Init();
begin
   gWeapons[1].sid := 'SHOT';
end;
");
            Write("data/locale/en/table.lib", @"
section.begin
   [*] : struct.begin
      id = units
      filename = .\data\locale\en\units.lng
   struct.end
section.end
");
            Write("data/locale/en/units.txt", "\t@pikeman\nPikeman\n\t@pikemanbbb\n%include(units;pikeman)% (B)\n");
            Write("data/locale/ru/table.lib", "id = units\nfilename = .\\data\\locale\\ru\\units.lng\n");
            Write("data/locale/ru/units.txt", "\t@pikeman\nПикинёр\n", CodePages1251());
            Write("data/animations/aaf/pikeman.aaf", "AAF\n2\n\"walk\",1,24,morph\n//\"old\",1,2,morph\n\"idle\",28,78,morph\n");
            // unit -> prop -> acl.lib -> .acl walk step (pikeman); 'stat' has no cycles link
            Write("data/objects/objects.lib", "section.begin\n   Name=units\n   ObjectCollection.LoadFromFile=.\\data\\objects\\units\\units.objects\nsection.end\n");
            Write("data/objects/units/units.objects", "section.begin\n   ObjectItems[*].PropertiesFileName=.\\data\\objects\\units\\pikeman.prop\n   ObjectItems[*].PropertiesFileName=.\\data\\objects\\units\\pikemanbbb.prop\nsection.end\n");
            Write("data/objects/units/pikeman.prop", "frameanimationproperty : section.begin\n   FrameAnimationCyclesLibName = pikeman\nsection.end\nmoveproperty : section.begin\n   MoveStepInterval = 20\nsection.end\n");
            Write("data/objects/units/pikemanbbb.prop", "frameanimationproperty : section.begin\n   FrameAnimationCyclesLibName = \nsection.end\n");
            Write("data/animations/acl/acl.lib", "section.begin\n   Name = pikeman\n   FileName = .\\data\\animations\\acl\\infantry.acl\nsection.end\n");
            Write("data/animations/acl/infantry.acl", AclReaderTests.Acl);
            Write("data/animations/ref/speed.acl", AclReaderTests.Speed);
            return new GameInstall(_root, InstallSource.Manual);
        }

        // Windows-1251 bytes for the test text, without needing the CodePages provider.
        private static Encoding CodePages1251() => new Cp1251ForTests();

        private sealed class Cp1251ForTests : Encoding
        {
            public override int GetByteCount(char[] chars, int index, int count) => count;
            public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
            {
                for (var i = 0; i < charCount; i++)
                {
                    var c = chars[charIndex + i];
                    bytes[byteIndex + i] = c < 0x80 ? (byte)c
                        : c == 'ё' ? (byte)0xB8
                        : c >= 'А' && c <= 'я' ? (byte)(0xC0 + (c - 'А'))
                        : (byte)'?';
                }
                return charCount;
            }
            public override int GetCharCount(byte[] bytes, int index, int count) => count;
            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => throw new NotSupportedException();
            public override int GetMaxByteCount(int charCount) => charCount;
            public override int GetMaxCharCount(int byteCount) => byteCount;
        }

        [Fact]
        public void ImportsNationsUnitsLocaleAnimationsAndWeapons()
        {
            var install = MakeFakeInstall();
            var data = GameImporter.Import(install);

            Assert.Empty(data.Problems);
            Assert.Equal(new[] { "aaa", "bbb" }, data.Nations.Select(n => n.Sid));

            var aaa = data.Nations[0];
            Assert.Equal(new[] { "pikeman", "aaahall" }, aaa.Objects.Select(o => o.Sid)); // 'null' member skipped
            var pikeman = aaa.Objects[0];
            Assert.Equal(1, pikeman.Id);
            Assert.Equal(91L, pikeman.Base["maxhp"]);          // dmscript.source Code block ran
            Assert.Equal(2.0, pikeman.Base["buildtime"]);
            Assert.Equal("Pikeman", pikeman.Name);
            Assert.True(aaa.Objects[1].IsBuilding);

            var bbb = data.Nations[1].Objects.Single();
            Assert.Equal(101L, bbb.Base["maxhp"]);             // sid-suffix override
            Assert.Equal("Pikeman (B)", bbb.Name);             // %include% resolved

            Assert.Equal("Пикинёр", data.Locale["ru"]["units"]["pikeman"]); // Windows-1251 decoded
            Assert.Equal(new[] { "walk", "idle" }, data.Animations["pikeman"].Select(c => c.Name));
            Assert.Equal("SHOT", data.Weapons.Single()["sid"]);

            var motion = pikeman.Motion!;
            Assert.Equal(("pikeman", "infantry", "walkclip"), (motion.AclLib, motion.AclFile, motion.WalkClip));
            Assert.Equal(0.03, motion.WalkMoveStep);
            Assert.Equal(20, motion.MoveStepIntervalMs);
            Assert.Equal(1.5, motion.WalkUnitsPerSecond, 9);
            Assert.Equal(new[] { "walk", "idle" }, data.Cycles["infantry"].Select(c => c.Name));
            Assert.Null(aaa.Objects[1].Motion);                // building
            Assert.Null(bbb.Motion);                           // prop with an empty cycles lib name
            Assert.Equal(64, data.Fingerprint.Sha256.Length);
        }

        [Fact]
        public void FingerprintChangesWhenAScriptChanges()
        {
            var install = MakeFakeInstall();
            var before = GameImporter.Fingerprint(install).Sha256;
            Assert.Equal(before, GameImporter.Fingerprint(install).Sha256);
            File.AppendAllText(Path.Combine(_root, "data/scripts/lib/unit.script"), "// patched\r\n");
            Assert.NotEqual(before, GameImporter.Fingerprint(install).Sha256);
        }

        [Fact]
        public void Cp1251Decoding()
        {
            Assert.Equal("Ёж Яя", GameEncoding.DecodeCp1251(new byte[] { 0xA8, 0xE6, 0x20, 0xDF, 0xFF }));
        }

        [Fact]
        public void SteamLibraryFoldersAreRead()
        {
            const string vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"/Volumes/Games/SteamLibrary\"\n\t}\n}";
            Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", "/Volumes/Games/SteamLibrary" }, InstallLocator.ParseLibraryFolders(vdf));
        }
    }
}
