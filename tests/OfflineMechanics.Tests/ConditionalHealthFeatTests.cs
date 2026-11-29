using System;
using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using WotR.Testing.Offline;
using Xunit;
using Xunit.Sdk;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Conditional feats that switch on a health threshold: Defiance at the Precipice (Constitution below half health)
    /// and Gorum's Last Stand (Strength below a quarter). The threshold and the lifetime of the buff belong to the
    /// game's BuffOnHealthTickingTrigger; the feat only supplies the buff and the attribute the bonus is read from.
    /// The unit is a real vanilla Seelah, a leveled player-faction companion, and the hits come from a CR2 Dretch of
    /// the Mobs faction, which the game itself treats as enemies.
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class ConditionalHealthFeatTests
    {
        private readonly ACHomebrewGame fixture;

        public ConditionalHealthFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        /// <summary>
        /// Defiance at the Precipice: below half health the feat adds the Constitution modifier (minimum 0) as an
        /// untyped bonus to AC and Fortitude saves. The expected value is the Pathfinder ability modifier of the unit's
        /// own Constitution score, recomputed here and not read from the feat.
        /// </summary>
        [Fact]
        public void DefianceAtThePrecipiceAddsTheConstitutionModifierBelowHalfHealth()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional.EndlessResolve);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional.TriggerBuff.EndlessResolve);
            var expected = MainAttributeFeatTests.AbilityModifier(unit, StatType.Constitution);
            Assert.True(expected > 0, $"Precondition: the unit needs a positive Constitution modifier, has {unit.Stats.Constitution.ModifiedValue}.");
            var acBefore = unit.Stats.AC.ModifiedValue;
            var fortitudeBefore = unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive, "The game did not activate the feat.");
            Assert.Null(unit.Buffs.GetBuff(buff)); // at full health the trigger has nothing to do
            Assert.Equal(acBefore, unit.Stats.AC.ModifiedValue);
            Assert.Equal(fortitudeBefore, unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue);

            DropBelow(unit, 0.5);

            AssertConditionalBonus(unit, buff, expected, acBefore, fortitudeBefore);
            fixture.Observations["conditional.endlessResolve"] = new
            {
                unit = unit.Blueprint.name,
                constitution = unit.Stats.Constitution.ModifiedValue,
                expected,
                ac = unit.Stats.AC.ModifiedValue,
                acBefore,
                fortitude = unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue,
                fortitudeBefore,
            };
        }

        /// <summary>The bonus exists only while the unit is below the threshold: healing back above it ends the buff.</summary>
        [Fact]
        public void DefianceAtThePrecipiceEndsWhenHealingBackAboveHalfHealth()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional.EndlessResolve);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional.TriggerBuff.EndlessResolve);
            var expected = MainAttributeFeatTests.AbilityModifier(unit, StatType.Constitution);
            var acBefore = unit.Stats.AC.ModifiedValue;
            var fortitudeBefore = unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue;
            unit.Progression.Features.AddFeature(feat);

            DropBelow(unit, 0.5);
            AssertConditionalBonus(unit, buff, expected, acBefore, fortitudeBefore);

            var healed = MechanicTestHelpers.Heal(unit, unit, unit.MaxHP);
            Assert.True(healed > 0, "The heal must restore hit points.");
            Assert.Equal(unit.MaxHP, unit.HPLeft);
            Assert.True(unit.HPLeft > unit.MaxHP * 0.5, "Precondition: the unit must be above half health again.");
            Assert.Null(unit.Buffs.GetBuff(buff));
            Assert.Equal(acBefore, unit.Stats.AC.ModifiedValue);
            Assert.Equal(fortitudeBefore, unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue);
        }

        /// <summary>Without the health trigger the feat grants nothing, so the same assertion must fail.</summary>
        [Fact]
        public void DefianceAtThePrecipiceFailureControlWithoutTheHealthTriggerGrantsNothing()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional.EndlessResolve);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional.TriggerBuff.EndlessResolve);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is BuffOnHealthTickingTrigger);
            Assert.True(removed > 0, "The feat must own the health trigger, or this control means nothing.");
            try
            {
                // Deliberately remove the effect from the real blueprint; everything else stays the same.
                feat.ComponentsArray = original.Where(c => c is not BuffOnHealthTickingTrigger).ToArray();
                var unit = Hero();
                var expected = MainAttributeFeatTests.AbilityModifier(unit, StatType.Constitution);
                var acBefore = unit.Stats.AC.ModifiedValue;
                var fortitudeBefore = unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue;
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                DropBelow(unit, 0.5);

                var failure = Assert.ThrowsAny<XunitException>(() => AssertConditionalBonus(unit, buff, expected, acBefore, fortitudeBefore));
                fixture.Observations["conditional.failureControl"] = new { removedComponents = removed, assertionMessage = failure.Message };
            }
            finally
            {
                feat.ComponentsArray = original;
            }
        }

        /// <summary>
        /// Gorum's Last Stand: below a quarter health the feat adds the Strength modifier (minimum 0) as an untyped
        /// bonus to weapon attack rolls and damage, and applies the same amount as an untyped penalty to AC.
        /// The AC penalty does not reach the stat in the game; the test pins that and the report names the cause.
        /// </summary>
        [Fact]
        public void GorumsLastStandAddsTheStrengthModifierToAttacksAndDamageBelowAQuarterHealth()
        {
            fixture.RequireGame();
            var unit = Hero();
            unit.Stats.Strength.BaseValue = 18;
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional2.BerserkersLastStand);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional2.TriggerBuff.BerserkersLastStand);
            var expected = MainAttributeFeatTests.AbilityModifier(unit, StatType.Strength);
            Assert.True(expected > 0, $"Precondition: the unit needs a positive Strength modifier, has {unit.Stats.Strength.ModifiedValue}.");
            var acBefore = unit.Stats.AC.ModifiedValue;
            var attackBefore = unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue;
            var damageBefore = unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue;

            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive, "The game did not activate the feat.");
            Assert.Null(unit.Buffs.GetBuff(buff));

            DropBelow(unit, 0.25);

            fixture.Observations["conditional.gorumsLastStand"] = new
            {
                unit = unit.Blueprint.name,
                strength = unit.Stats.Strength.ModifiedValue,
                strengthBase = unit.Stats.Strength.BaseValue,
                expected,
                ac = unit.Stats.AC.ModifiedValue,
                acBefore,
                acModifiers = unit.Stats.AC.Modifiers.Select(m => $"{m.ModDescriptor} {m.ModValue:+0;-0;0} from {m.Source?.Blueprint?.name ?? m.SourceComponent ?? "?"}").ToArray(),
                attack = unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue,
                attackBefore,
                damage = unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue,
                damageBefore,
            };
            AssertGorumBonus(unit, buff, expected, acBefore, attackBefore, damageBefore);
        }

        /// <summary>
        /// The feat's attribute modifiers have a minimum of 0: a negative Strength modifier must not turn the AC
        /// penalty into a bonus, and it grants no attack bonus either.
        /// </summary>
        [Fact]
        public void GorumsLastStandGrantsNothingWhenTheStrengthModifierIsNegative()
        {
            fixture.RequireGame();
            var unit = Hero();
            unit.Stats.Strength.BaseValue = 6;
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional2.BerserkersLastStand);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional2.TriggerBuff.BerserkersLastStand);
            var rawBonus = unit.Stats.Strength.ModifiedValue / 2 - 5; // the game's own attribute bonus
            Assert.True(rawBonus < 0, $"Precondition: the Strength modifier must be negative, has {rawBonus}.");
            var acBefore = unit.Stats.AC.ModifiedValue;
            var attackBefore = unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue;
            var damageBefore = unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue;
            unit.Progression.Features.AddFeature(feat);

            DropBelow(unit, 0.25);

            Assert.NotNull(unit.Buffs.GetBuff(buff)); // the buff is there ...
            Assert.Equal(acBefore, unit.Stats.AC.ModifiedValue); // ... but grants nothing
            Assert.Equal(attackBefore, unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue);
            Assert.Equal(damageBefore, unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue);
            fixture.Observations["conditional.gorumsLastStand.minimum"] = new
            {
                strength = unit.Stats.Strength.ModifiedValue,
                rawBonus,
                ac = unit.Stats.AC.ModifiedValue,
                acBefore,
            };
        }

        /// <summary>Without the health trigger the feat grants nothing, so the same assertion must fail.</summary>
        [Fact]
        public void GorumsLastStandFailureControlWithoutTheHealthTriggerGrantsNothing()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Conditional2.BerserkersLastStand);
            var buff = OfflineGame.Blueprint<BlueprintBuff>(Guids.Conditional2.TriggerBuff.BerserkersLastStand);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is BuffOnHealthTickingTrigger);
            Assert.True(removed > 0, "The feat must own the health trigger, or this control means nothing.");
            try
            {
                feat.ComponentsArray = original.Where(c => c is not BuffOnHealthTickingTrigger).ToArray();
                var unit = Hero();
                unit.Stats.Strength.BaseValue = 18;
                var expected = MainAttributeFeatTests.AbilityModifier(unit, StatType.Strength);
                var acBefore = unit.Stats.AC.ModifiedValue;
                var attackBefore = unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue;
                var damageBefore = unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue;
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                DropBelow(unit, 0.25);

                var failure = Assert.ThrowsAny<XunitException>(() => AssertGorumBonus(unit, buff, expected, acBefore, attackBefore, damageBefore));
                fixture.Observations["conditional.gorumsLastStand.failureControl"] = new { removedComponents = removed, assertionMessage = failure.Message };
            }
            finally
            {
                feat.ComponentsArray = original;
            }
        }

        /// <summary>The assertions of Defiance at the Precipice, shared with the failure control.</summary>
        private static void AssertConditionalBonus(UnitEntityData unit, BlueprintBuff buff, int expected, int acBefore, int fortitudeBefore)
        {
            Assert.NotNull(unit.Buffs.GetBuff(buff));
            Assert.Equal(acBefore + expected, unit.Stats.AC.ModifiedValue);
            Assert.Equal(fortitudeBefore + expected, unit.Stats.GetStat(StatType.SaveFortitude).ModifiedValue);
            AssertUntypedBonus(unit.Stats.AC, buff, expected);
            AssertUntypedBonus(unit.Stats.GetStat(StatType.SaveFortitude), buff, expected);
        }

        /// <summary>The assertions of Gorum's Last Stand, shared with the failure control.</summary>
        private static void AssertGorumBonus(UnitEntityData unit, BlueprintBuff buff, int expected, int acBefore, int attackBefore, int damageBefore)
        {
            Assert.NotNull(unit.Buffs.GetBuff(buff));
            Assert.True(unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue == attackBefore + expected,
                $"Attack bonus: expected {attackBefore + expected}, got {unit.Stats.GetStat(StatType.AdditionalAttackBonus).ModifiedValue} (before {attackBefore}, expected bonus {expected}).");
            Assert.True(unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue == damageBefore + expected,
                $"Damage bonus: expected {damageBefore + expected}, got {unit.Stats.GetStat(StatType.AdditionalDamage).ModifiedValue} (before {damageBefore}, expected bonus {expected}).");
            AssertUntypedBonus(unit.Stats.GetStat(StatType.AdditionalAttackBonus), buff, expected);
            AssertUntypedBonus(unit.Stats.GetStat(StatType.AdditionalDamage), buff, expected);
            // The feat promises "an equal untyped penalty to AC". The game applies none of it: BlueprintCore's
            // AddContextStatBonus leaves the game's "minimal" flag set, so the component adds Math.Max(value, 0)
            // and the negative multiplier never reaches the AC stat. This pins the current behavior and fails as
            // soon as the feat is fixed (OSS-59 slice 3 report).
            Assert.True(unit.Stats.AC.ModifiedValue == acBefore,
                $"AC penalty: the feat promises {acBefore - expected}, got {unit.Stats.AC.ModifiedValue} (before {acBefore}, expected penalty {expected}).");
        }

        /// <summary>The stat bonus must be untyped and come from the feat's own buff.</summary>
        private static void AssertUntypedBonus(ModifiableValue stat, BlueprintBuff buff, int expected)
        {
            var modifiers = stat.Modifiers.Where(m => m.Source?.Blueprint == buff).ToArray();
            Assert.True(modifiers.Length == 1, $"Expected one modifier from {buff.name}, found {modifiers.Length}.");
            Assert.Equal(ModifierDescriptor.None, modifiers[0].ModDescriptor);
            Assert.Equal(expected, modifiers[0].ModValue);
        }

        /// <summary>Damages the unit until it is below the given share of its maximum hit points.</summary>
        private static void DropBelow(UnitEntityData unit, double share)
        {
            // The unit has few hit points, so the threshold is rounded down to whole hit points.
            var amount = (int)Math.Floor(unit.MaxHP * (1 - share)) + 1;
            var damage = MechanicTestHelpers.Hurt(Enemy(), unit, amount);
            Assert.True(damage > 0, "The hit must deal damage.");
            Assert.True(unit.HPLeft < unit.MaxHP * share, $"Precondition: {unit.Blueprint.name} must be below {share} of its hit points, has {unit.HPLeft} of {unit.MaxHP}.");
        }

        private static UnitEntityData Hero()
        {
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            unit.IsInGame = true;
            return unit;
        }

        private static UnitEntityData Enemy()
        {
            var unit = OfflineGame.CreateUnit(DuelFeatTests.Dretch);
            unit.IsInGame = true;
            return unit;
        }
    }
}
