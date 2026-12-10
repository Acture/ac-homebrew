using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BlueprintCore.Blueprints.CustomConfigurators.Classes;
using BlueprintCore.Blueprints.Configurators.Classes.Selection;
using BlueprintCore.Utils;
using BlueprintCore.Utils.Types;
using Kingmaker.Blueprints.Classes;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Components;
using BlueprintCore.Blueprints.CustomConfigurators.UnitLogic.Buffs;
using BlueprintCore.Blueprints.CustomConfigurators.UnitLogic.Abilities;
using BlueprintCore.Blueprints.Configurators.UnitLogic.ActivatableAbilities;

namespace ACHomebrew.Feats
{
    internal enum ScalingIntent
    {
        Full,
        Half,
        Quarter,
    }

    internal static partial class Common
    {
        private static readonly ConditionalWeakTable<FeatureConfigurator, HashSet<string>> RankRegistrations = new();

        /// <summary>
        /// Pass as <c>minimal:</c> to BlueprintCore's AddContextStatBonus when the value is a penalty. BlueprintCore
        /// 2.8.6 sets the game's HasMinimal flag only when <c>minimal</c> is omitted, and the game then applies
        /// Math.Max(value, Minimal) with Minimal 0, which turns every penalty into 0. Any explicit value clears the
        /// flag, so this value itself is never used as a floor.
        /// </summary>
        public const int NoMinimal = -100;

        public static ContextValue Rank(AbilityRankType type = AbilityRankType.Default)
            => new()
            {
                ValueType = ContextValueType.Rank,
                ValueRank = type,
            };

        public static void AddRank(FeatureConfigurator cfg, StatType baseStat, AbilityRankType type, ContextRankProgression prog, int step = 0)
        {
            var registrations = RankRegistrations.GetValue(cfg, _ => new HashSet<string>());
            var key = $"{baseStat}:{type}";
            if (!registrations.Add(key))
            {
                Mod.Log?.Log($"ACHomebrew: duplicate ContextRankConfig skipped for {baseStat}/{type}.");
                return;
            }

            var config = ContextRankConfigs.StatBonus(baseStat, ModifierDescriptor.None, type, min: 0);
            switch (prog)
            {
                case ContextRankProgression.AsIs:
                    break;
                case ContextRankProgression.Div2:
                    config = config.WithDiv2Progression();
                    break;
                case ContextRankProgression.DivStep:
                    if (step <= 0)
                    {
                        Mod.Log?.Log($"ACHomebrew: DivStep without a positive step for {baseStat}/{type}; using AsIs.");
                        break;
                    }
                    config = config.WithDivStepProgression(step);
                    break;
                case ContextRankProgression.HalfMore:
                    config = config.WithHalfMoreProgression();
                    break;
                default:
                    Mod.Log?.Log($"ACHomebrew: unsupported progression {prog}, falling back to AsIs.");
                    break;
            }

            cfg.AddContextRankConfig(config);
        }

        public static ContextRankProgression ResolveProgression(PowerLevel powerLevel, ScalingIntent intent)
            => (powerLevel, intent) switch
            {
                (PowerLevel.Balanced, ScalingIntent.Full) => ContextRankProgression.AsIs,
                (PowerLevel.Balanced, ScalingIntent.Half) => ContextRankProgression.Div2,
                (PowerLevel.Balanced, ScalingIntent.Quarter) => ContextRankProgression.DivStep,
                (PowerLevel.Legacy_AllFull, ScalingIntent.Full) => ContextRankProgression.AsIs,
                (PowerLevel.Legacy_AllFull, ScalingIntent.Half) => ContextRankProgression.AsIs,
                (PowerLevel.Legacy_AllFull, ScalingIntent.Quarter) => ContextRankProgression.AsIs,
                _ => ContextRankProgression.AsIs,
            };


        public static FeatureConfigurator SetIconIfPresent(this FeatureConfigurator cfg, string internalName)
        {
            var icon = IconLoader.Get(internalName);
            if (icon != null)
            {
                cfg.SetIcon(icon);
            }
            return cfg;
        }

        public static ParametrizedFeatureConfigurator SetIconIfPresent(this ParametrizedFeatureConfigurator cfg, string internalName)
        {
            var icon = IconLoader.Get(internalName);
            if (icon != null)
            {
                cfg.SetIcon(icon);
            }
            return cfg;
        }

        public static BuffConfigurator SetIconIfPresent(this BuffConfigurator cfg, string internalName)
        {
            var icon = IconLoader.Get(internalName);
            if (icon != null)
            {
                cfg.SetIcon(icon);
            }
            return cfg;
        }

        public static ActivatableAbilityConfigurator SetIconIfPresent(this ActivatableAbilityConfigurator cfg, string internalName)
        {
            var icon = IconLoader.Get(internalName);
            if (icon != null)
            {
                cfg.SetIcon(icon);
            }
            return cfg;
        }

        public static AbilityConfigurator SetIconIfPresent(this AbilityConfigurator cfg, string internalName)
        {
            var icon = IconLoader.Get(internalName);
            if (icon != null)
            {
                cfg.SetIcon(icon);
            }
            return cfg;
        }
    }
}
