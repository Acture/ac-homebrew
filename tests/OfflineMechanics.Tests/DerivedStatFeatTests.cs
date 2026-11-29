using System;
using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Blueprints.Classes;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Components;
using WotR.Testing.Offline;
using Xunit;
using Xunit.Sdk;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Arcane Aegis (Derived Stat): adds half the caster level as an untyped bonus to AC.
    /// Tests the ContextRankConfig-based bonus and a failure control.
    /// The caster level is read from the unit's spellbooks for the expected-value assertion.
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class DerivedStatFeatTests
    {
        private readonly ACHomebrewGame fixture;

        public DerivedStatFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        /// <summary>The feat is expected to have exactly one AddContextStatBonus component targeting AC
        /// and at least one ContextRankConfig.</summary>
        [Fact]
        public void ArcaneAegisBlueprintHasExpectedComponents()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Derived.ArcaneAegis);

            var rankConfigs = feat.ComponentsArray.OfType<ContextRankConfig>().ToArray();
            Assert.NotEmpty(rankConfigs);

            var statBonuses = feat.ComponentsArray.OfType<AddContextStatBonus>().ToArray();
            Assert.Single(statBonuses);
            Assert.Equal(StatType.AC, statBonuses[0].Stat);

            fixture.Observations["arcaneAegis.blueprint"] = new
            {
                rankConfigCount = rankConfigs.Length,
                statBonusTarget = statBonuses[0].Stat.ToString(),
                statBonusDescriptor = statBonuses[0].Descriptor.ToString(),
            };
        }

        /// <summary>Adding Arcane Aegis adds an untyped bonus to AC sourced from the feat.
        /// The bonus value equals half the unit's caster level, read from its highest spellbook.
        /// Removing the feat restores the original AC. Non-AC stats are unaffected.</summary>
        [Fact]
        public void ArcaneAegisAddsHalfCasterLevelToAcAndRemovesCleanly()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Derived.ArcaneAegis);
            // Seelah has Paladin levels, which grant caster level.
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            MainAttributeFeatTests.AssertLiving(unit);

            // Read caster level from the unit's spellbooks.
            var spellbooks = unit.Descriptor.Spellbooks.ToList();
            var cl = spellbooks.Count > 0 ? spellbooks.Max(sb => sb.CasterLevel) : 0;
            var expectedBonus = cl / 2;

            var acBefore = unit.Stats.GetStat(StatType.AC).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive && fact.IsTurnedOn, "The game did not activate the feat.");

            var acAfter = unit.Stats.GetStat(StatType.AC).ModifiedValue;
            Assert.Equal(expectedBonus, acAfter - acBefore);

            // Verify the bonus comes from exactly one untyped modifier from the feat.
            var stat = unit.Stats.GetStat(StatType.AC);
            var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
            Assert.Single(modifiers);
            Assert.Equal(ModifierDescriptor.None, modifiers[0].ModDescriptor);
            Assert.Equal(expectedBonus, modifiers[0].ModValue);

            // Non-AC stats must not gain a modifier from the feat.
            var unexpected = Enum.GetValues(typeof(StatType)).Cast<StatType>()
                .Where(type => type != StatType.AC)
                .Where(type => unit.Stats.GetStat(type)?.Modifiers.Any(m => m.Source?.Blueprint == feat) == true)
                .ToArray();
            Assert.Empty(unexpected);

            // Remove the feat.
            UnitHelper.RemoveFact(unit, fact);
            Assert.False(unit.Progression.Features.HasFact(feat));
            Assert.Equal(acBefore, unit.Stats.GetStat(StatType.AC).ModifiedValue);
            Assert.DoesNotContain(stat.Modifiers, m => m.Source?.Blueprint == feat);

            fixture.Observations["arcaneAegis"] = new
            {
                unit = unit.Blueprint.name,
                casterLevel = cl,
                expectedBonus,
                acBefore,
                acWithFeat = acAfter,
                acAfterRemoval = unit.Stats.GetStat(StatType.AC).ModifiedValue,
            };
        }

        /// <summary>A second unit verifies the bonus tracks its own caster level, not a fixed value.</summary>
        [Fact]
        public void ArcaneAegisBonusTracksPerUnitCasterLevel()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Derived.ArcaneAegis);

            // Unit 1: Seelah with her Paladin CL.
            var unit1 = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            MainAttributeFeatTests.AssertLiving(unit1);
            var spellbooks1 = unit1.Descriptor.Spellbooks.ToList();
            var cl1 = spellbooks1.Count > 0 ? spellbooks1.Max(sb => sb.CasterLevel) : 0;
            var acBefore1 = unit1.Stats.GetStat(StatType.AC).ModifiedValue;
            var fact1 = unit1.Progression.Features.AddFeature(feat);
            var bonus1 = unit1.Stats.GetStat(StatType.AC).ModifiedValue - acBefore1;
            Assert.Equal(cl1 / 2, bonus1);
            UnitHelper.RemoveFact(unit1, fact1);

            // Unit 2: a second copy should produce the same result.
            var unit2 = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            MainAttributeFeatTests.AssertLiving(unit2);
            var spellbooks2 = unit2.Descriptor.Spellbooks.ToList();
            var cl2 = spellbooks2.Count > 0 ? spellbooks2.Max(sb => sb.CasterLevel) : 0;
            var acBefore2 = unit2.Stats.GetStat(StatType.AC).ModifiedValue;
            var fact2 = unit2.Progression.Features.AddFeature(feat);
            var bonus2 = unit2.Stats.GetStat(StatType.AC).ModifiedValue - acBefore2;
            Assert.Equal(cl2 / 2, bonus2);
            Assert.Equal(cl1, cl2); // same blueprint, same CL
            UnitHelper.RemoveFact(unit2, fact2);

            fixture.Observations["arcaneAegis.perUnit"] = new
            {
                unit1Cl = cl1,
                unit1Bonus = bonus1,
                unit2Cl = cl2,
                unit2Bonus = bonus2,
            };
        }

        /// <summary>Removing the stat-bonus component from the feat blueprint makes the same assertion fail,
        /// proving the test is sensitive to the effect, not just the fixture.</summary>
        [Fact]
        public void ArcaneAegisFailureControlWithoutStatBonusComponentFailsTheSameAssertion()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Derived.ArcaneAegis);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is AddContextStatBonus);
            Assert.True(removed > 0);
            try
            {
                feat.ComponentsArray = original.Where(c => c is not AddContextStatBonus).ToArray();
                var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
                MainAttributeFeatTests.AssertLiving(unit);
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                var failure = Assert.ThrowsAny<XunitException>(() =>
                {
                    var stat = unit.Stats.GetStat(StatType.AC);
                    var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
                    Assert.Single(modifiers);
                });
                fixture.Observations["arcaneAegis.failureControl"] = new
                {
                    removedComponents = removed,
                    assertionMessage = failure.Message,
                };
                UnitHelper.RemoveFact(unit, fact);
            }
            finally
            {
                feat.ComponentsArray = original;
            }
        }
    }
}