using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Blueprints.Classes;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using WotR.Testing.Offline;
using Xunit;
using Xunit.Sdk;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// DevouredVigor: every ten enemies the owner kills permanently raises its maximum hit points by one. The kills are
    /// counted in a hidden ranked feature whose rank, divided by ten, is the bonus. The unit is a real vanilla Seelah,
    /// a leveled player-faction companion, and the victims are CR2 Dretches of the Mobs faction, which the game itself
    /// treats as enemies.
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class KillGrowthFeatTests
    {
        private readonly ACHomebrewGame fixture;

        public KillGrowthFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        /// <summary>
        /// Ten kills by the owner grant exactly one point of maximum hit points, and the hidden counter feature holds the
        /// kill count. The expected bonus is the documented "one point for every ten enemies", computed here from the
        /// number of kills.
        /// </summary>
        [Fact]
        public void DevouredVigorAddsOneHitPointForEveryTenKills()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigor);
            var counter = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigorCounter);
            var hpBefore = unit.MaxHP;
            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive, "The game did not activate the feat.");

            for (var kill = 0; kill < 10; kill++) Kill(unit);

            AssertGrowth(unit, counter, hpBefore, 10);
            fixture.Observations["growth.devouredVigor"] = new
            {
                unit = unit.Blueprint.name,
                hpBefore,
                hpAfter = unit.MaxHP,
                kills = 10,
            };
        }

        /// <summary>
        /// Nine kills are not ten, and a kill by somebody else is not the owner's kill: neither may raise the bonus.
        /// </summary>
        [Fact]
        public void DevouredVigorGrantsNothingBeforeTenKillsAndIgnoresKillsByOthers()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigor);
            var counter = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigorCounter);
            var hpBefore = unit.MaxHP;
            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive, "The game did not activate the feat.");

            for (var kill = 0; kill < 9; kill++) Kill(unit);

            var counted = unit.Progression.Features.GetFact(counter);
            Assert.NotNull(counted);
            Assert.Equal(9, counted.GetRank());
            Assert.Equal(hpBefore, unit.MaxHP);

            // A kill by somebody else is not the owner's kill.
            var killer = Enemy();
            var victim = Enemy();
            var damage = MechanicTestHelpers.Hurt(killer, victim, victim.MaxHP + 10);
            Assert.True(damage > 0, "The lethal hit must deal damage.");
            Assert.True(victim.HPLeft <= 0, $"Precondition: the victim must be dead, has {victim.HPLeft} of {victim.MaxHP}.");
            Assert.Equal(9, unit.Progression.Features.GetFact(counter).GetRank());
            Assert.Equal(hpBefore, unit.MaxHP);
            fixture.Observations["growth.devouredVigor.restriction"] = new
            {
                hpBefore,
                hpAfter = unit.MaxHP,
                kills = 9,
            };
        }

        /// <summary>Without the kill counter the feat grants nothing, so the same assertion must fail.</summary>
        [Fact]
        public void DevouredVigorFailureControlWithoutTheKillCounterAddsNoHitPoints()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigor);
            var counter = OfflineGame.Blueprint<BlueprintFeature>(Guids.Playstyle.DevouredVigorCounter);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is KillGrowth);
            Assert.True(removed > 0, "The feat must own the kill counter, or this control means nothing.");
            try
            {
                // Deliberately remove the effect from the real blueprint; everything else stays the same.
                feat.ComponentsArray = original.Where(c => c is not KillGrowth).ToArray();
                var unit = Hero();
                var hpBefore = unit.MaxHP;
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                for (var kill = 0; kill < 10; kill++) Kill(unit);

                var failure = Assert.ThrowsAny<XunitException>(() => AssertGrowth(unit, counter, hpBefore, 10));
                fixture.Observations["growth.failureControl"] = new { removedComponents = removed, assertionMessage = failure.Message };
            }
            finally
            {
                feat.ComponentsArray = original;
            }
        }

        /// <summary>The assertions of the positive case, shared with the failure control.</summary>
        private static void AssertGrowth(UnitEntityData unit, BlueprintFeature counter, int hpBefore, int kills)
        {
            var fact = unit.Progression.Features.GetFact(counter);
            Assert.NotNull(fact);
            Assert.Equal(kills, fact.GetRank());
            Assert.Equal(hpBefore + kills / 10, unit.MaxHP);
            var modifiers = unit.Stats.GetStat(StatType.HitPoints).Modifiers.Where(m => m.Source?.Blueprint == counter).ToArray();
            Assert.True(modifiers.Length == 1, $"Expected one modifier from {counter.name}, found {modifiers.Length}.");
            Assert.Equal(ModifierDescriptor.UntypedStackable, modifiers[0].ModDescriptor);
            Assert.Equal(kills / 10, modifiers[0].ModValue);
        }

        /// <summary>Kills a Dretch with the given unit and checks that the creature is dead.</summary>
        private static void Kill(UnitEntityData killer)
        {
            var victim = Enemy();
            Assert.True(victim.IsEnemy(killer), "Precondition: the Dretch must be an enemy of the owner.");
            var damage = MechanicTestHelpers.Hurt(killer, victim, victim.MaxHP + 10);
            Assert.True(damage > 0, "The lethal hit must deal damage.");
            Assert.True(victim.HPLeft <= 0, $"Precondition: the Dretch must be dead, has {victim.HPLeft} of {victim.MaxHP}.");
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
