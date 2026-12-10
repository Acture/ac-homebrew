using Kingmaker.AreaLogic.Cutscenes;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules.Damage;

namespace ACHomebrew.OfflineTests
{
    /// <summary>
    /// Damage and healing that the game's rulebook resolves, for the mechanism regression tests.
    /// The game's "green NPC" check compares the target with the main character, which an offline session lacks; the
    /// game skips that check inside cutscene commands, so the rules run in that context.
    /// </summary>
    internal static class MechanicTestHelpers
    {
        /// <summary>Deals flat damage and leaves the target hurt. Returns the damage the rule produced.</summary>
        internal static int Hurt(UnitEntityData source, UnitEntityData target, int amount)
        {
            var rule = new RuleDealDamage(source, target, new DirectDamage(new DiceFormula(0, DiceType.Zero), amount));
            using (ContextData<CommandAction.PlayerData>.Request()) return Rulebook.Trigger(rule).Result;
        }

        /// <summary>Heals the target by up to <paramref name="amount"/> hit points. Returns the hit points restored.</summary>
        internal static int Heal(UnitEntityData source, UnitEntityData target, int amount)
        {
            var rule = new RuleHealDamage(source, target, amount);
            using (ContextData<CommandAction.PlayerData>.Request()) Rulebook.Trigger(rule);
            return rule.Value;
        }
    }
}
