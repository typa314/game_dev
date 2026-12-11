using Game.Core.Localization;
using Game.Domain.MasterData;

namespace Game.Unity.UI
{
    internal static class BattleSkillText
    {
        internal static string Describe(ILocalizationService loc, CharacterSkillDef skill)
        {
            string targets = skill.Range > 0
                ? loc.Get("ui.battle.skill_targets_range", skill.Range)
                : loc.Get("ui.battle.skill_targets_all");
            double duration = skill.DurationSec;
            switch (skill.EffectType)
            {
                case "heal":
                    return loc.Get("ui.battle.effect_heal", skill.Value);
                case "buff_atk":
                    return loc.Get("ui.battle.effect_buff", skill.Value, duration > 0 ? duration : 6);
                case "slow":
                    return loc.Get("ui.battle.effect_slow", targets, skill.Value > 0 ? skill.Value : 50, duration > 0 ? duration : 6);
                case "poison":
                    return loc.Get("ui.battle.effect_poison", targets, skill.Value > 0 ? skill.Value : 40, duration > 0 ? duration : 6);
                case "burn":
                    return loc.Get("ui.battle.effect_burn", targets, skill.Value, System.Math.Max(10, skill.Value / 3), duration > 0 ? duration : 5);
                case "stun":
                    return loc.Get("ui.battle.effect_stun", targets, duration > 0 ? duration : 3);
                case "cannon":
                    return loc.Get("ui.battle.effect_cannon", targets, skill.Value);
                default:
                    return loc.Get("ui.battle.effect_damage", targets, skill.Value);
            }
        }
    }
}
