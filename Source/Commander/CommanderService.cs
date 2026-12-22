using System;
using System.Collections.Generic;
using NuclearOption;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

// Gathers the game's objective and enemy picture on the server, asks the pure focus model for a decision and
// publishes it: to the log, to the AI target patch, to the overlay, to chat and to modded clients.
// Server-authoritative; a client only ever displays what the server sent (docs/DECISIONS.md D-003).
namespace NoCampaign.Commander
{
    internal static class CommanderService
    {
        /// <summary>How often the server re-scores every faction's focus.</summary>
        public const float EvaluateSeconds = 5f;

        /// <summary>How often the server resends the current focus to modded clients, so a late or lost message recovers.</summary>
        public const float HeartbeatSeconds = 10f;

        private static readonly Dictionary<FactionHQ, Focus> FocusByHq = new Dictionary<FactionHQ, Focus>();
        private static readonly Dictionary<FactionHQ, float> SinceByHq = new Dictionary<FactionHQ, float>();
        private static readonly List<ObjectiveInput> objectives = new List<ObjectiveInput>();
        private static readonly List<EnemyContactInput> enemies = new List<EnemyContactInput>();
        private static readonly List<OwnAssetInput> airbases = new List<OwnAssetInput>();
        private static readonly List<MissionPosition.PositionResult> positions = new List<MissionPosition.PositionResult>();

        private static Mission lastMission;
        private static int revision;
        private static float nextEvaluate;
        private static float nextHeartbeat;
        private static bool loggedError;
        private static CommanderFocusState current;

        /// <summary>Config entries, set once by the plugin. Null until then, so nothing runs during startup.</summary>
        public static CommanderConfig Config;

        /// <summary>Fired when the state the map should draw changes.</summary>
        public static event Action CurrentChanged;

        /// <summary>What the overlay draws right now: the local faction's focus as the server decided it, or null for none.</summary>
        public static CommanderFocusState Current
        {
            get { return current; }
        }

        public static bool Active
        {
            get { return Config != null && Config.Enabled.Value; }
        }

        public static bool DebugLogging
        {
            get { return Config != null && Config.DebugLog.Value; }
        }

        /// <summary>Forget every focus and the displayed state. Called when the mission ends or changes.</summary>
        public static void Reset()
        {
            FocusByHq.Clear();
            SinceByHq.Clear();
            lastMission = null;
            nextEvaluate = 0f;
            nextHeartbeat = 0f;
            revision = 0;
            loggedError = false;
            SetCurrent(null);
        }

        /// <summary>The focus the server chose for this headquarters, or null. Read by the AI target patch.</summary>
        public static Focus FocusFor(FactionHQ hq)
        {
            if (hq == null) return null;
            Focus focus;
            return FocusByHq.TryGetValue(hq, out focus) ? focus : null;
        }

        /// <summary>The current state for one headquarters as it is sent, or null when it has no focus.</summary>
        public static CommanderFocusState StateFor(FactionHQ hq)
        {
            Focus focus = FocusFor(hq);
            return focus == null ? null : CommanderFocusState.FromFocus(focus, revision);
        }

        /// <summary>Server tick: re-score when due and heartbeat the focus to modded clients.</summary>
        public static void ServerTick(float now)
        {
            if (!Active) return;
            if (MissionManager.CurrentMission == null || !MissionManager.IsRunning)
            {
                if (lastMission != null) Reset();
                return;
            }

            if (!ReferenceEquals(lastMission, MissionManager.CurrentMission))
            {
                Reset();
                lastMission = MissionManager.CurrentMission;
                nextEvaluate = now;
            }

            if (now >= nextEvaluate)
            {
                nextEvaluate = now + EvaluateSeconds;
                EvaluateAll(now);
            }

            if (now >= nextHeartbeat)
            {
                nextHeartbeat = now + HeartbeatSeconds;
                Heartbeat();
            }
        }

        /// <summary>Sets the displayed focus (server locally, or a client from the network) and tells the overlay.</summary>
        public static void SetCurrent(CommanderFocusState state)
        {
            if (SameState(current, state)) return;
            current = state;
            Action handler = CurrentChanged;
            if (handler != null) handler();
        }

        /// <summary>Called by the net layer when a client receives a validated focus from the server.</summary>
        public static void ApplyReceived(CommanderFocusState state)
        {
            if (!Active) return;
            SetCurrent(state);
        }

        private static void EvaluateAll(float now)
        {
            CommanderTuning tuning = Config.Tuning();
            FactionHQ localHq = LocalHq();
            try
            {
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                {
                    if (hq == null || hq.faction == null) continue;

                    Focus previous;
                    FocusByHq.TryGetValue(hq, out previous);
                    float since;
                    if (!SinceByHq.TryGetValue(hq, out since)) since = now;

                    CommanderInputs inputs = Gather(hq, now, previous, since);
                    FocusDecision decision = CommanderFocusModel.Evaluate(inputs, tuning);

                    FocusByHq[hq] = decision.Focus;
                    if (decision.Changed)
                    {
                        SinceByHq[hq] = now;
                        Announce(hq, decision, localHq);
                    }
                }

                // The host's own faction can change without a focus change; keep the local display in step.
                if (localHq != null)
                {
                    SetCurrent(StateFor(localHq));
                }
            }
            catch (Exception exception)
            {
                if (!loggedError)
                {
                    loggedError = true;
                    Debug.LogError("[NoCampaign] Commander evaluation failed: " + exception);
                }
            }
        }

        private static void Announce(FactionHQ hq, FocusDecision decision, FactionHQ localHq)
        {
            Focus focus = decision.Focus;
            CommanderFocusState state = null;

            if (focus == null)
            {
                Debug.Log("[NoCampaign] Commander " + hq.faction.factionName + ": no priority focus.");
            }
            else
            {
                revision++;
                state = StateFor(hq);
                Debug.Log("[NoCampaign] Commander " + hq.faction.factionName + ": priority " + focus.Label +
                    " (" + focus.Kind + ", score " + focus.Score.ToString("0.000") + ", " + focus.Reason + ")" +
                    Factors(focus));

                if (Config.AnnounceInChat.Value)
                {
                    AnnounceInChat(hq, focus);
                }
            }

            if (Config.SyncFocus.Value)
            {
                CommanderNet.SendToHq(hq, state);
            }

            if (hq == localHq)
            {
                SetCurrent(state);
            }
        }

        private static string Factors(Focus focus)
        {
            var builder = new System.Text.StringBuilder();
            for (int i = 0; i < focus.Factors.Count; i++)
            {
                builder.Append(i == 0 ? " [" : ", ");
                builder.Append(focus.Factors[i].Name).Append('=').Append(focus.Factors[i].Value.ToString("0.00"));
            }

            if (focus.Factors.Count > 0) builder.Append(']');
            return builder.ToString();
        }

        private static void AnnounceInChat(FactionHQ hq, Focus focus)
        {
            if (!NetworkManagerNuclearOption.IsLoaded) return;
            NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
            if (manager == null || manager.Server == null || !manager.Server.Active) return;

            string faction = hq.faction.factionExtendedName;
            if (string.IsNullOrEmpty(faction)) faction = hq.faction.factionName;
            try
            {
                ServerChat.SendToAll("COMMAND (" + faction + "): priority " + focus.Label + " - " + focus.Reason, false);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Commander chat line failed: " + exception.Message);
            }
        }

        private static void Heartbeat()
        {
            if (!Config.SyncFocus.Value) return;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null) continue;
                CommanderFocusState state = StateFor(hq);
                if (state == null) continue;
                CommanderNet.SendToHq(hq, state);
            }
        }

        /// <summary>The headquarters the local player belongs to, falling back to the first one so a solo host still sees a focus.</summary>
        public static FactionHQ LocalHq()
        {
            FactionHQ local;
            if (GameManager.GetLocalHQ(out local) && local != null) return local;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null) continue;
                if (hq.GetPlayers(false).Count > 0) return hq;
            }

            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq != null) return hq;
            }

            return null;
        }

        private static CommanderInputs Gather(FactionHQ hq, float now, Focus previous, float since)
        {
            var inputs = new CommanderInputs();
            inputs.Now = now;
            inputs.Previous = previous;
            inputs.PreviousSince = since;
            inputs.FreeAiSlots = FreeAiSlots(hq);

            GatherAirbases(hq, inputs);
            GatherEnemies(hq, inputs);
            GatherObjectives(hq, inputs);
            return inputs;
        }

        private static void GatherObjectives(FactionHQ hq, CommanderInputs inputs)
        {
            positions.Clear();
            MissionPosition.GetAllPositionsResults(hq, Datum.originPosition.ToGlobalPosition(), false, positions);

            // The game returns one position per objective *position*, and an objective can hold several. Keep one
            // candidate per objective, at the position nearest our own launch base, so ids stay unique.
            var byObjective = new Dictionary<string, ObjectiveInput>();
            for (int i = 0; i < positions.Count; i++)
            {
                MissionPosition.PositionResult result = positions[i];
                Objective objective = result.Objective;
                if (objective == null || objective.SavedObjective == null) continue;
                if (objective.Status == ObjectiveStatus.Complete) continue;

                string id = objective.SavedObjective.UniqueName ?? string.Empty;
                var position = new MapPos(result.Position.x, result.Position.z);
                ObjectiveInput existing;
                if (byObjective.TryGetValue(id, out existing))
                {
                    if (NearestLaunchDistance(position, inputs.Airbases) < NearestLaunchDistance(existing.Position, inputs.Airbases))
                    {
                        existing.Position = position;
                        existing.Radius = result.Range.HasValue ? result.Range.Value : 0f;
                    }

                    continue;
                }

                var input = new ObjectiveInput();
                input.Id = id;
                input.Label = string.IsNullOrEmpty(objective.SavedObjective.DisplayName)
                    ? id
                    : objective.SavedObjective.DisplayName;
                input.Type = (int)objective.SavedObjective.ObjectiveTypeEnum;
                input.Progress = objective.CompletePercent;
                input.Position = position;
                input.Radius = result.Range.HasValue ? result.Range.Value : 0f;
                input.HasPosition = true;
                input.FactionMatches = objective.FactionHQ == null || objective.FactionHQ == hq;
                byObjective.Add(id, input);
                inputs.Objectives.Add(input);
            }

            positions.Clear();
        }

        private static float NearestLaunchDistance(MapPos at, List<OwnAssetInput> airbases)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < airbases.Count; i++)
            {
                if (!airbases[i].CanLaunch) continue;
                float distance = MapPos.Distance(airbases[i].Position, at);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }

        private static void GatherEnemies(FactionHQ hq, CommanderInputs inputs)
        {
            if (hq.trackingDatabase == null) return;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo info = pair.Value;
                if (info == null) continue;

                Unit unit;
                if (!info.TryGetUnit(out unit) || unit == null || unit.disabled) continue;
                if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;

                GlobalPosition position = info.GetPosition();
                var contact = new EnemyContactInput();
                contact.UnitId = pair.Key.Id;
                contact.Position = new MapPos(position.x, position.z);
                contact.StrategicPriority = info.GetStrategicPriority();
                inputs.Enemies.Add(contact);
            }
        }

        private static void GatherAirbases(FactionHQ hq, CommanderInputs inputs)
        {
            foreach (Airbase airbase in hq.GetAirbases())
            {
                if (airbase == null || airbase.center == null || airbase.SavedAirbase == null) continue;
                GlobalPosition center = airbase.center.GlobalPosition();
                var asset = new OwnAssetInput();
                asset.Name = string.IsNullOrEmpty(airbase.SavedAirbase.DisplayName)
                    ? airbase.SavedAirbase.UniqueName
                    : airbase.SavedAirbase.DisplayName;
                asset.Position = new MapPos(center.x, center.z);
                asset.CanLaunch = !airbase.disabled;
                inputs.Airbases.Add(asset);
            }
        }

        private static int FreeAiSlots(FactionHQ hq)
        {
            int ownPlayers = hq.GetPlayers(false).Count;
            int enemyPlayers = 0;
            foreach (FactionHQ other in FactionRegistry.GetAllHQs())
            {
                if (other != null && other != hq)
                {
                    enemyPlayers += other.GetPlayers(false).Count;
                }
            }

            float limit = hq.AIAircraftLimit + enemyPlayers * hq.addAIPerEnemyPlayer - ownPlayers * hq.reduceAIPerFriendlyPlayer;
            int active = 0;
            foreach (Aircraft aircraft in hq.GetActiveAircraft(false))
            {
                if (aircraft != null && aircraft.Player == null) active++;
            }

            int free = (int)Mathf.Round(limit) - active;
            return free < 0 ? 0 : free;
        }

        private static bool SameState(CommanderFocusState left, CommanderFocusState right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return left.Revision == right.Revision && left.Kind == right.Kind && left.X == right.X &&
                   left.Z == right.Z && left.Radius == right.Radius && left.Label == right.Label &&
                   left.Reason == right.Reason;
        }
    }
}
