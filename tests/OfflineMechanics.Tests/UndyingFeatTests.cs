using System;
using System.Linq;
using ACHomebrew.Feats;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Controllers.Units;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using WotR.Testing.Offline;
using Xunit;
using Xunit.Sdk;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Undying: when damage drops the owner to zero hit points or fewer, the feat gives it an hour of immortality and
    /// ferocity, so it keeps acting at zero hit points instead of dying. The unit is a real vanilla Seelah, a leveled
    /// player-faction companion, and the hits come from a CR2 Dretch of the Mobs faction.
    /// </summary>
    [Collection(ACHomebrewGameCollection.Name)]
    public sealed class UndyingFeatTests
    {
        private readonly ACHomebrewGame fixture;

        public UndyingFeatTests(ACHomebrewGame fixture) => this.fixture = fixture;

        /// <summary>
        /// The hit that reaches zero hit points starts the feat: the buff lasts one hour, it retains the owner's
        /// immortality and ferocity, and the owner keeps acting at zero hit points where it would die otherwise.
        /// </summary>
        [Fact]
        public void UndyingStartsAtZeroHitPointsAndKeepsTheUnitActing()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Survival.Undying);
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(Guids.Survival.UndyingBuff);
            Assert.True(unit.Stats.Constitution.ModifiedValue > 0, "Precondition: the unit needs a positive Constitution, its hit points are the death threshold.");
            var fact = unit.Progression.Features.AddFeature(feat);
            Assert.True(fact.IsActive, "The game did not activate the feat.");

            // A hit that leaves the unit above zero hit points does not start the feat.
            MechanicTestHelpers.Hurt(Enemy(), unit, unit.MaxHP - 1);
            Assert.Equal(1, unit.HPLeft);
            Assert.Null(unit.Buffs.GetBuff(buffBlueprint));
            Assert.Equal(0, unit.State.Features.Immortality.Count);

            // The hit that reaches zero hit points starts it.
            MechanicTestHelpers.Hurt(Enemy(), unit, 1);
            Assert.Equal(0, unit.HPLeft);
            var buff = unit.Buffs.GetBuff(buffBlueprint);
            Assert.NotNull(buff);
            Assert.InRange(buff.TimeLeft.TotalSeconds, TimeSpan.FromHours(1).TotalSeconds - 5, TimeSpan.FromHours(1).TotalSeconds);
            Assert.Equal(1, unit.State.Features.Immortality.Count);
            Assert.Equal(1, unit.State.Features.Ferocity.Count);

            // The unit keeps acting at zero hit points.
            Tick(unit);
            Assert.Equal(UnitLifeState.Conscious, unit.State.LifeState);
            Assert.False(unit.State.IsDead);
            Assert.False(unit.State.IsFinallyDead);

            // Ending the buff gives the flags back.
            buff.Remove();
            Assert.Equal(0, unit.State.Features.Immortality.Count);
            Assert.Equal(0, unit.State.Features.Ferocity.Count);
            fixture.Observations["survival.undying"] = new
            {
                unit = unit.Blueprint.name,
                hpLeft = unit.HPLeft,
                maxHp = unit.MaxHP,
                buffSeconds = buff.TimeLeft.TotalSeconds,
                lifeState = unit.State.LifeState.ToString(),
            };
        }

        /// <summary>The feat starts only at zero hit points or fewer, and it cannot start a second time.</summary>
        [Fact]
        public void UndyingStartsOnlyAtZeroHitPointsAndOnlyOnce()
        {
            fixture.RequireGame();
            var unit = Hero();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Survival.Undying);
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(Guids.Survival.UndyingBuff);
            unit.Progression.Features.AddFeature(feat);

            MechanicTestHelpers.Hurt(Enemy(), unit, 1);
            Assert.Equal(unit.MaxHP - 1, unit.HPLeft);
            Assert.Null(unit.Buffs.GetBuff(buffBlueprint));

            MechanicTestHelpers.Hurt(Enemy(), unit, unit.MaxHP - 1);
            Assert.Equal(0, unit.HPLeft);
            var buff = unit.Buffs.GetBuff(buffBlueprint);
            Assert.NotNull(buff);

            // Further damage does not start a second hour of Undying.
            MechanicTestHelpers.Hurt(Enemy(), unit, 5);
            Assert.Equal(-5, unit.HPLeft);
            Assert.Same(buff, unit.Buffs.GetBuff(buffBlueprint));
            Assert.Equal(1, unit.State.Features.Immortality.Count);
            Assert.Equal(1, unit.State.Features.Ferocity.Count);
        }

        /// <summary>Without the trigger the feat never starts, so the same assertion must fail.</summary>
        [Fact]
        public void UndyingFailureControlWithoutTheTriggerStartsNoBuff()
        {
            fixture.RequireGame();
            var feat = OfflineGame.Blueprint<BlueprintFeature>(Guids.Survival.Undying);
            var buffBlueprint = OfflineGame.Blueprint<BlueprintBuff>(Guids.Survival.UndyingBuff);
            var original = feat.ComponentsArray;
            var removed = original.Count(c => c is UndyingTrigger);
            Assert.True(removed > 0, "The feat must own the trigger, or this control means nothing.");
            try
            {
                // Deliberately remove the effect from the real blueprint; everything else stays the same.
                feat.ComponentsArray = original.Where(c => c is not UndyingTrigger).ToArray();
                var unit = Hero();
                var fact = unit.Progression.Features.AddFeature(feat);
                Assert.True(fact.IsActive, "The control feat must still be added; only its effect is missing.");

                MechanicTestHelpers.Hurt(Enemy(), unit, unit.MaxHP);
                Assert.Equal(0, unit.HPLeft);

                var failure = Assert.ThrowsAny<XunitException>(() => AssertUndying(unit, buffBlueprint));
                fixture.Observations["survival.undying.failureControl"] = new { removedComponents = removed, assertionMessage = failure.Message };
            }
            finally
            {
                feat.ComponentsArray = original;
            }
        }

        /// <summary>The assertions of the positive case, shared with the failure control.</summary>
        private static void AssertUndying(UnitEntityData unit, BlueprintBuff buffBlueprint)
        {
            Assert.NotNull(unit.Buffs.GetBuff(buffBlueprint));
            Assert.Equal(1, unit.State.Features.Immortality.Count);
            Assert.Equal(1, unit.State.Features.Ferocity.Count);
        }

        /// <summary>
        /// Runs the game's life controller. A view-less unit cannot play its death animation, so for deaths the test
        /// raises the life-state event the controller raises right after that call.
        /// </summary>
        private static void Tick(UnitEntityData unit)
        {
            var previous = unit.State.LifeState;
            try
            {
                UnitLifeController.ForceTickOnUnit(unit);
            }
            catch (NullReferenceException) when (unit.View == null && unit.State.LifeState == UnitLifeState.Dead)
            {
                DuelFeatTests.RaiseLifeState(unit, previous);
            }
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
