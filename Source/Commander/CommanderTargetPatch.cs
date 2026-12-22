using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// The one place the commander changes what the game's AI does in this slice: a guarded postfix on the static
// target chooser. If the game's pick is already inside the focus area it stands; otherwise an enemy inside the
// focus is scored with the game's own AnalyzeTarget and replaces the pick only when it comes close enough to
// the game's own choice. Any error leaves the game's answer alone. See docs/SLICE-01-FOCUS.md section 3.
namespace NoCampaign.Commander
{
    internal static class CommanderTargetPatch
    {
        private static bool _loggedError;

        /// <summary>Patches the game's target chooser. A missing or changed method is logged and leaves the game's AI alone.</summary>
        public static void Apply(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(CombatAI), "ChooseHQTarget",
                    new[] { typeof(Unit), typeof(float), typeof(List<WeaponStation>) });
                if (target == null)
                {
                    Debug.LogWarning("[NoCampaign] CombatAI.ChooseHQTarget was not found: the commander will not bias AI targets.");
                    return;
                }

                harmony.Patch(target, postfix: new HarmonyMethod(typeof(CommanderTargetPatch), nameof(Postfix)));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Commander target bias unavailable: " + exception.Message);
            }
        }

        private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
        {
            try
            {
                if (!CommanderService.Active) return;
                CommanderConfig config = CommanderService.Config;
                float bias = config.Bias();
                if (bias <= 0f) return;

                var aircraft = searcher as Aircraft;
                if (aircraft == null) return;

                // An aircraft on a commander flight picks its own targets from the flight's task; the focus bias
                // must not pull it off them.
                CommanderFlight flight;
                if (CommanderAirService.TryGetFlight(aircraft, out flight)) return;

                FactionHQ hq = searcher.NetworkHQ;
                if (hq == null) return;

                Focus focus = CommanderService.FocusFor(hq);
                if (focus == null) return;
                if (stationList == null || stationList.Count == 0) return;

                Unit current = __result.target;
                if (current != null && Inside(current.GlobalPosition(), focus)) return;

                Unit bestUnit = null;
                WeaponStation bestStation = null;
                float bestOpportunity = 0f;
                float bestScore = 0f;

                foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
                {
                    TrackingInfo info = pair.Value;
                    if (info == null) continue;

                    Unit unit;
                    if (!info.TryGetUnit(out unit) || unit == null || unit.disabled) continue;
                    if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;

                    GlobalPosition position = info.GetPosition();
                    if (!Inside(position, focus)) continue;
                    if (!hq.IsTargetPositionAccurate(unit, 1000f)) continue;

                    float range = FastMath.Distance(position, searcher.GlobalPosition());
                    for (int i = 0; i < stationList.Count; i++)
                    {
                        WeaponStation station = stationList[i];
                        if (station == null || station.Ammo <= 0 || station.Cargo) continue;
                        WeaponInfo weapon = station.WeaponInfo;
                        if (weapon == null) continue;
                        if (weapon.energy && searcher.GetPowerSupply().GetCharge() < 0.6f) continue;

                        bool waitingForAlliedAttacks;
                        OpportunityThreat threat = CombatAI.AnalyzeTarget(station, searcher, info, out waitingForAlliedAttacks, 0f, range, 100f);
                        if (threat.opportunity <= 0f) continue;

                        float score = threat.opportunity * (1f + threat.threat) / Mathf.Max(range, 1f);
                        if (range > weapon.targetRequirements.maxRange * 1.2f)
                        {
                            score *= 0.5f;
                        }

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestUnit = unit;
                            bestStation = station;
                            bestOpportunity = threat.opportunity;
                        }
                    }
                }

                if (bestUnit == null) return;
                if (bestOpportunity < __result.opportunity * bias) return;

                if (CommanderService.DebugLogging)
                {
                    Debug.Log("[NoCampaign] Commander target swap on " + aircraft.unitName + ": " +
                        (current != null ? current.unitName : "none") + " -> " + bestUnit.unitName +
                        " (focus " + focus.Label + ", opportunity " + __result.opportunity.ToString("0.00") + " -> " +
                        bestOpportunity.ToString("0.00") + ").");
                }

                __result = new CombatAI.TargetSearchResults(bestUnit, bestStation, bestOpportunity,
                    __result.outOfAmmo, __result.waitingForAlliedAttacks);
            }
            catch (Exception exception)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    Debug.LogWarning("[NoCampaign] Commander target bias failed, game choice kept: " + exception.Message);
                }
            }
        }

        private static bool Inside(GlobalPosition position, Focus focus)
        {
            float east = position.x - focus.Position.East;
            float north = position.z - focus.Position.North;
            return east * east + north * north <= focus.Radius * focus.Radius;
        }
    }
}
