using System.Collections.Generic;
using Hussars.Importer;
using Hussars.Skirmish;
using Xunit;

namespace Hussars.Tests
{
    /// <summary>Building and unit names follow <c>_misc_GetUnitNameBySID</c> (data/scripts/lib/misc.script).</summary>
    public sealed class LocaleNameTests
    {
        private static GameData Data()
        {
            var data = new GameData();
            data.Locale["en"] = new Dictionary<string, Dictionary<string, string>>
            {
                ["units"] = new Dictionary<string, string>
                {
                    ["pikeman"] = "Pikeman, 17th century",
                    ["peaeng"] = "Peasant",
                    ["%nat%cen"] = "Town Hall",
                    ["%com%mil"] = "Mill",
                    ["%nat%cen.ext"] = "%def%Provides %farm% dwellings.",
                },
                ["misc"] = new Dictionary<string, string> { ["%com%xyz"] = "Misc name" },
                ["upgrades"] = new Dictionary<string, string>
                {
                    ["%nat%aca.1"] = "%color(FFFFFF)%%value%% bonus",
                },
            };
            return data;
        }

        [Fact]
        public void UnitNameComesFromItsSid()
        {
            Assert.Equal("Pikeman, 17th century", TypeCatalog.LocaleName(Data(), "pikeman"));
            Assert.Equal("Peasant", TypeCatalog.LocaleName(Data(), "peaeng"));
        }

        [Fact]
        public void BuildingNameUsesNatOrComWithoutItsPrefix()
        {
            Assert.Equal("Town Hall", TypeCatalog.LocaleName(Data(), "engcen"));
            Assert.Equal("Town Hall", TypeCatalog.LocaleName(Data(), "ruscen"));
            Assert.Equal("Mill", TypeCatalog.LocaleName(Data(), "eurmil"));
        }

        [Fact]
        public void MiscTableIsTheFallbackAndTheSidComesLast()
        {
            Assert.Equal("Misc name", TypeCatalog.LocaleName(Data(), "eurxyz"));
            Assert.Equal("enghou", TypeCatalog.LocaleName(Data(), "enghou"));
        }

        [Fact]
        public void DescriptionUsesTheSameFallbackChainAndReplacesFarm()
        {
            Assert.Equal("- Provides 10 dwellings.", TypeCatalog.LocaleDescription(Data(), "engcen", 10));
            Assert.Equal("", TypeCatalog.LocaleDescription(Data(), "pikeman"));
        }

        [Fact]
        public void UpgradeNameFallsBackToTheTemplatesAndConvertsColours()
        {
            Assert.Equal("<color=#FFFFFF>25% bonus</color>", TypeCatalog.UpgradeName(Data(), "engaca.1", 25));
            Assert.Equal("engaca.9", TypeCatalog.UpgradeName(Data(), "engaca.9", 5));
        }
    }
}
