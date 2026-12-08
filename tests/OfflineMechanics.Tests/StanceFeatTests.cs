using System.Collections.Generic;
using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using WotR.Testing.Offline;
using Xunit;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Grandmaster's Gambit (Intelligence stance) on a real unit: attacks of opportunity gain the Intelligence
    /// modifier and other attack rolls take an equal penalty, both from a modifier of at least 0.
    /// The game clamps a rank config after its progression, so this guards the sign of the penalty.
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class StanceFeatTests
    {
        private readonly ACHomebrewGame fixture;

        public StanceFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        [Theory]
        [InlineData(18, 4)]
        [InlineData(10, 0)]
        [InlineData(6, 0)] // a negative modifier must not turn the penalty into a bonus
        public void IntelligenceStanceTradesOtherAttacksForAttacksOfOpportunity(int intelligence, int modifier)
        {
            fixture.RequireGame();
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(Guids.Stance.Buff.Int);
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            unit.Stats.Intelligence.BaseValue = intelligence;
            var buff = unit.AddBuff(buffBlueprint, unit, null, null);
            Assert.NotNull(buff);

            var bonuses = buffBlueprint.ComponentsArray.OfType<AttackOfOpportunityAttackBonus>().ToArray();
            int Bonus(bool otherAttacks) => bonuses.Single(c => c.NotAttackOfOpportunity == otherAttacks).Bonus.Calculate(buff.Context);
            fixture.Observations[$"stance.intelligence.{intelligence}"] = new
            {
                intelligence = unit.Stats.Intelligence.ModifiedValue,
                attacksOfOpportunity = Bonus(false),
                otherAttacks = Bonus(true),
            };
            Assert.Equal(modifier, Bonus(false));
            Assert.Equal(-modifier, Bonus(true));
        }

        /// <summary>The stance buffs whose equal penalty is an AddContextStatBonus with a negative multiplier.</summary>
        public static readonly TheoryData<string, StatType, StatType[]> PenaltyStances = new()
        {
            { Guids.Stance.Buff.Str, StatType.Strength, new[] { StatType.AC } },
            { Guids.Stance.Buff.Dex, StatType.Dexterity, new[] { StatType.AdditionalAttackBonus } },
            { Guids.Stance.Buff.Con, StatType.Constitution, new[] { StatType.AdditionalAttackBonus, StatType.AttackOfOpportunityCount } },
            { Guids.Stance.Buff.Wis, StatType.Wisdom, new[] { StatType.AdditionalAttackBonus, StatType.AdditionalDamage } },
            { Guids.Stance.Buff.Cha, StatType.Charisma, new[] { StatType.AC } },
        };

        /// <summary>
        /// Every negative AddContextStatBonus in the stances and Gorum's Last Stand must not keep the game's minimal
        /// flag: with it the component applies Math.Max(value, 0), and the penalty never reaches the stat.
        /// </summary>
        [Fact]
        public void PenaltyStatBonusesAreNotClampedToZero()
        {
            fixture.RequireGame();
            var buffs = new[]
            {
                Guids.Stance.Buff.Str, Guids.Stance.Buff.Dex, Guids.Stance.Buff.Con, Guids.Stance.Buff.Wis,
                Guids.Stance.Buff.Cha, Guids.Conditional2.TriggerBuff.BerserkersLastStand,
            };
            var penalties = buffs
                .SelectMany(guid => OfflineGame.Blueprint<BlueprintBuff>(guid).ComponentsArray.OfType<AddContextStatBonus>()
                    .Where(c => c.Multiplier < 0)
                    .Select(c => new { buff = OfflineGame.Blueprint<BlueprintBuff>(guid).name, c.Stat, c.HasMinimal }))
                .ToArray();
            fixture.Observations["stance.penaltyComponents"] = penalties;
            Assert.Equal(8, penalties.Length);
            Assert.All(penalties, p => Assert.False(p.HasMinimal, $"{p.buff} {p.Stat} keeps the minimal flag and is clamped to 0."));
        }

        /// <summary>
        /// The stance on a real unit: with a modifier of 4 every penalized stat drops by 4, as an untyped modifier from
        /// the stance buff. Before the fix the modifier was added as 0.
        /// </summary>
        [Theory]
        [MemberData(nameof(PenaltyStances))]
        public void StancePenaltyReachesTheStat(string buffGuid, StatType baseStat, StatType[] penalized)
        {
            fixture.RequireGame();
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(buffGuid);
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            unit.Stats.GetStat(baseStat).BaseValue = 18;
            var expected = MainAttributeFeatTests.AbilityModifier(unit, baseStat);
            Assert.True(expected > 0, $"Precondition: the unit needs a positive {baseStat} modifier.");
            var before = penalized.ToDictionary(s => s, s => unit.Stats.GetStat(s).ModifiedValue);

            var buff = unit.AddBuff(buffBlueprint, unit, null, null);
            Assert.NotNull(buff);

            var observed = new Dictionary<string, object>();
            foreach (var stat in penalized)
            {
                var modifiers = unit.Stats.GetStat(stat).Modifiers.Where(m => m.Source?.Blueprint == buffBlueprint).Select(m => m.ModValue).ToArray();
                observed[stat.ToString()] = new { before = before[stat], after = unit.Stats.GetStat(stat).ModifiedValue, modifiers };
                Assert.Contains(-expected, modifiers);
                Assert.Equal(before[stat] - expected, unit.Stats.GetStat(stat).ModifiedValue);
            }
            fixture.Observations[$"stance.penalty.{baseStat}"] = new { modifier = expected, stats = observed };
        }

        /// <summary>A negative modifier is ranked as 0, so the unclamped penalty must not become a bonus.</summary>
        [Theory]
        [MemberData(nameof(PenaltyStances))]
        public void StancePenaltyNeverTurnsIntoABonus(string buffGuid, StatType baseStat, StatType[] penalized)
        {
            fixture.RequireGame();
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(buffGuid);
            var unit = OfflineGame.CreateUnit(MainAttributeFeatTests.VanillaUnit);
            unit.Stats.GetStat(baseStat).BaseValue = 6;
            var rawModifier = unit.Stats.GetStat(baseStat).ModifiedValue / 2 - 5; // the game's own attribute bonus
            Assert.True(rawModifier < 0, $"Precondition: the unit needs a negative {baseStat} modifier, has {rawModifier}.");

            var buff = unit.AddBuff(buffBlueprint, unit, null, null);
            Assert.NotNull(buff);

            foreach (var stat in penalized)
            {
                Assert.All(unit.Stats.GetStat(stat).Modifiers.Where(m => m.Source?.Blueprint == buffBlueprint), m => Assert.Equal(0, m.ModValue));
            }
        }
    }
}
