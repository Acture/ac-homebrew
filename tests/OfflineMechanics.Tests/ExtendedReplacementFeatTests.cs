using System;
using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Blueprints.Classes;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.FactLogic;
using WotR.Testing.Offline;
using Xunit;
using Xunit.Sdk;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Extended Replacement feats: stat-modifier bonuses to a target stat.
    /// Ascetic's Ward (WIS → AC, light/no armor) and Monarch's Stature (CHA → CMD).
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class ExtendedReplacementFeatTests
    {
        // Dretch: a vanilla unit with no class levels, no equipment (no armor).
        private const string CleanUnit = "2d643696b0653b846bf95c62be792e85";

        private readonly ACHomebrewGame fixture;

        public ExtendedReplacementFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        /// <summary>Adding Ascetic's Ward adds the Wisdom modifier as an untyped bonus to AC
        /// while wearing no armor or light armor. The Dretch has no armor, so the restriction is met.
        /// A second unit with a different Wisdom value verifies the bonus tracks the stat.
        /// Removing the feat restores the original value.</summary>
        [Fact]
        public void AsceticsWardAddsWisdomModifierToAcAndRecalculates()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Replacement.Extended.InnerSentinel);
            var unit = OfflineGame.CreateUnit(CleanUnit);
            unit.Stats.Strength.BaseValue = 14; // Dretch has STR 12; AssertLiving needs modifier >= 2.
            MainAttributeFeatTests.AssertLiving(unit);
            // Dretch has WIS 10 (modifier 0); set to 16 so the feat has a non-zero bonus.
            unit.Stats.Wisdom.BaseValue = 16;

            var acBefore = unit.Stats.GetStat(StatType.AC).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive && fact.IsTurnedOn, "The game did not activate the feat.");

            var wisMod = MainAttributeFeatTests.AbilityModifier(unit, StatType.Wisdom);
            var acAfter = unit.Stats.GetStat(StatType.AC).ModifiedValue;
            Assert.Equal(wisMod, acAfter - acBefore);

            // Verify the bonus comes from exactly one untyped modifier from the feat.
            var stat = unit.Stats.GetStat(StatType.AC);
            var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
            Assert.Single(modifiers);
            Assert.Equal(ModifierDescriptor.None, modifiers[0].ModDescriptor);
            Assert.Equal(wisMod, modifiers[0].ModValue);

            // Verify the bonus tracks Wisdom by testing a second unit with a different WIS value.
            var unit2 = OfflineGame.CreateUnit(CleanUnit);
            unit2.Stats.Strength.BaseValue = 14;
            MainAttributeFeatTests.AssertLiving(unit2);
            unit2.Stats.Wisdom.BaseValue = 12; // modifier 1
            var acBefore2 = unit2.Stats.GetStat(StatType.AC).ModifiedValue;
            var fact2 = unit2.Progression.Features.AddFeature(feat);
            Assert.True(fact2.IsActive && fact2.IsTurnedOn);
            var wisMod2 = MainAttributeFeatTests.AbilityModifier(unit2, StatType.Wisdom);
            Assert.Equal(1, wisMod2); // sanity: WIS 12 => modifier 1
            var acAfter2 = unit2.Stats.GetStat(StatType.AC).ModifiedValue;
            Assert.Equal(wisMod2, acAfter2 - acBefore2);
            var modifiers2 = unit2.Stats.GetStat(StatType.AC).Modifiers
                .Where(m => m.Source?.Blueprint == feat).ToArray();
            Assert.Single(modifiers2);
            Assert.Equal(wisMod2, modifiers2[0].ModValue);
            UnitHelper.RemoveFact(unit2, fact2);

            // Non-AC stats must not gain a modifier from the feat.
            AssertNoUnexpectedModifiers(unit, feat, StatType.AC);

            // Remove the feat.
            UnitHelper.RemoveFact(unit, fact);
            Assert.False(unit.Progression.Features.HasFact(feat));
            Assert.Equal(acBefore, unit.Stats.GetStat(StatType.AC).ModifiedValue);
            Assert.DoesNotContain(stat.Modifiers, m => m.Source?.Blueprint == feat);

            fixture.Observations["asceticsWard"] = new
            {
                unit = unit.Blueprint.name,
                wisdom = unit.Stats.Wisdom.ModifiedValue,
                wisdomModifier = wisMod,
                acBefore,
                acWithFeat = acAfter,
                unit2WisdomModifier = wisMod2,
            };
        }

        /// <summary>A Dretch with high Wisdom but wearing medium armor should not receive the AC bonus
        /// because the light/no-armor restriction blocks it, proving the restriction is active.</summary>
        [Fact]
        public void AsceticsWardRestrictionBlocksBonusInArmor()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Replacement.Extended.InnerSentinel);
            // Use Seelah who wears armor (medium or heavy) to test the restriction.
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            MainAttributeFeatTests.AssertLiving(unit);
            unit.Stats.Wisdom.BaseValue = 20; // modifier 5 — should be blocked by armor

            var acBefore = unit.Stats.GetStat(StatType.AC).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive && fact.IsTurnedOn, "The game did not activate the feat.");

            var acAfter = unit.Stats.GetStat(StatType.AC).ModifiedValue;
            // The bonus should be 0 because Seelah wears armor that is not light.
            Assert.Equal(acBefore, acAfter);
            Assert.DoesNotContain(
                unit.Stats.GetStat(StatType.AC).Modifiers,
                m => m.Source?.Blueprint == feat);

            UnitHelper.RemoveFact(unit, fact);

            fixture.Observations["asceticsWard.restriction"] = new
            {
                unit = unit.Blueprint.name,
                wisdomModifier = MainAttributeFeatTests.AbilityModifier(unit, StatType.Wisdom),
                acBefore,
                acAfter,
                bonusBlocked = true,
            };
        }

        /// <summary>Removing the stat-bonus component from the feat blueprint makes the same assertion fail,
        /// proving the test is sensitive to the effect, not just the fixture.</summary>
        [Fact]
        public void AsceticsWardFailureControlWithoutStatBonusComponentFailsTheSameAssertion()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Replacement.Extended.InnerSentinel);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is AddContextStatBonus);
            Assert.True(removed > 0);
            try
            {
                feat.ComponentsArray = original.Where(c => c is not AddContextStatBonus).ToArray();
                var unit = OfflineGame.CreateUnit(CleanUnit);
                unit.Stats.Strength.BaseValue = 14;
                MainAttributeFeatTests.AssertLiving(unit);
                unit.Stats.Wisdom.BaseValue = 16;
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                var failure = Assert.ThrowsAny<XunitException>(() =>
                {
                    var stat = unit.Stats.GetStat(StatType.AC);
                    var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
                    Assert.Single(modifiers);
                });
                fixture.Observations["asceticsWard.failureControl"] = new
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

        /// <summary>Adding Monarch's Stature adds the Charisma modifier as an untyped bonus to CMD.
        /// A second unit with a different Charisma value verifies the bonus tracks the stat.
        /// Removing the feat restores the original value.</summary>
        [Fact]
        public void MonarchsStatureAddsCharismaModifierToCmdAndRecalculates()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Replacement.Extended.UnyieldingWill);
            var unit = OfflineGame.CreateUnit(CleanUnit);
            unit.Stats.Strength.BaseValue = 14;
            MainAttributeFeatTests.AssertLiving(unit);
            // Dretch has CHA 7 (modifier 0 with min-0 clamp); set to 18 so the feat has a non-zero bonus.
            unit.Stats.Charisma.BaseValue = 18;

            var cmdBefore = unit.Stats.GetStat(StatType.AdditionalCMD).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive && fact.IsTurnedOn, "The game did not activate the feat.");

            var chaMod = MainAttributeFeatTests.AbilityModifier(unit, StatType.Charisma);
            Assert.Equal(4, chaMod); // sanity: CHA 18 => modifier 4
            var cmdAfter = unit.Stats.GetStat(StatType.AdditionalCMD).ModifiedValue;
            Assert.Equal(chaMod, cmdAfter - cmdBefore);

            var stat = unit.Stats.GetStat(StatType.AdditionalCMD);
            var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
            Assert.Single(modifiers);
            Assert.Equal(ModifierDescriptor.None, modifiers[0].ModDescriptor);
            Assert.Equal(chaMod, modifiers[0].ModValue);

            // Verify the bonus tracks Charisma by testing a second unit with a different CHA value.
            var unit2 = OfflineGame.CreateUnit(CleanUnit);
            unit2.Stats.Strength.BaseValue = 14;
            MainAttributeFeatTests.AssertLiving(unit2);
            unit2.Stats.Charisma.BaseValue = 12; // modifier 1
            var cmdBefore2 = unit2.Stats.GetStat(StatType.AdditionalCMD).ModifiedValue;
            var fact2 = unit2.Progression.Features.AddFeature(feat);
            Assert.True(fact2.IsActive && fact2.IsTurnedOn);
            var chaMod2 = MainAttributeFeatTests.AbilityModifier(unit2, StatType.Charisma);
            Assert.Equal(1, chaMod2); // sanity: CHA 12 => modifier 1
            var cmdAfter2 = unit2.Stats.GetStat(StatType.AdditionalCMD).ModifiedValue;
            Assert.Equal(chaMod2, cmdAfter2 - cmdBefore2);
            var modifiers2 = unit2.Stats.GetStat(StatType.AdditionalCMD).Modifiers
                .Where(m => m.Source?.Blueprint == feat).ToArray();
            Assert.Single(modifiers2);
            Assert.Equal(chaMod2, modifiers2[0].ModValue);
            UnitHelper.RemoveFact(unit2, fact2);

            // Non-CMD stats must not gain a modifier from the feat.
            AssertNoUnexpectedModifiers(unit, feat, StatType.AdditionalCMD);

            // Remove the feat.
            UnitHelper.RemoveFact(unit, fact);
            Assert.False(unit.Progression.Features.HasFact(feat));
            Assert.Equal(cmdBefore, unit.Stats.GetStat(StatType.AdditionalCMD).ModifiedValue);
            Assert.DoesNotContain(stat.Modifiers, m => m.Source?.Blueprint == feat);

            fixture.Observations["monarchsStature"] = new
            {
                unit = unit.Blueprint.name,
                charisma = unit.Stats.Charisma.ModifiedValue,
                charismaModifier = chaMod,
                cmdBefore,
                cmdWithFeat = cmdAfter,
                unit2CharismaModifier = chaMod2,
            };
        }

        /// <summary>Removing the stat-bonus component from Monarch's Stature makes the same assertion fail.</summary>
        [Fact]
        public void MonarchsStatureFailureControlWithoutStatBonusComponentFailsTheSameAssertion()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Replacement.Extended.UnyieldingWill);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is AddContextStatBonus);
            Assert.True(removed > 0);
            try
            {
                feat.ComponentsArray = original.Where(c => c is not AddContextStatBonus).ToArray();
                var unit = OfflineGame.CreateUnit(CleanUnit);
                unit.Stats.Strength.BaseValue = 14;
                MainAttributeFeatTests.AssertLiving(unit);
                unit.Stats.Charisma.BaseValue = 18;
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                var failure = Assert.ThrowsAny<XunitException>(() =>
                {
                    var stat = unit.Stats.GetStat(StatType.AdditionalCMD);
                    var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == feat).ToArray();
                    Assert.Single(modifiers);
                });
                fixture.Observations["monarchsStature.failureControl"] = new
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

        /// <summary>Asserts that the feat modifies only the expected stat and no others.</summary>
        private static void AssertNoUnexpectedModifiers(UnitEntityData unit, BlueprintFeature feat, StatType expectedStat)
        {
            var unexpected = Enum.GetValues(typeof(StatType)).Cast<StatType>()
                .Where(type => type != expectedStat)
                .Where(type => unit.Stats.GetStat(type)?.Modifiers.Any(m => m.Source?.Blueprint == feat) == true)
                .ToArray();
            Assert.True(unexpected.Length == 0,
                $"{feat.name} also modified: {string.Join(", ", unexpected)}");
        }
    }
}