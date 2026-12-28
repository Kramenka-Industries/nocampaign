using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption;
using NuclearOption.Chat;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using UnityEngine;

// Gathers the game's objective and enemy picture on the server, asks the pure focus model for a decision and
// publishes it: to the log, to the AI target patch, to the overlay, to chat and to modded clients.
// Server-authoritative; a client only ever displays what the server sent (docs/DECISIONS.md D-003).
// Display scope follows the local player: in a faction only that faction's focus and chat line; a spectator
// sees every faction's focus and hears every faction's line (docs/DECISIONS.md D-014).
namespace NoCampaign.Commander
{
    internal static class CommanderService
    {
        /// <summary>How often the server re-scores every faction's focus.</summary>
        public const float EvaluateSeconds = 5f;

        /// <summary>How often the server resends the current focus to modded clients, so a late or lost message recovers.</summary>
        public const float HeartbeatSeconds = 10f;

        /// <summary>At most one preparation chat line per faction this often, so churning preparations do not spam chat.</summary>
        public const float PrepChatCooldownSeconds = 60f;

        private static readonly Dictionary<FactionHQ, Focus> FocusByHq = new Dictionary<FactionHQ, Focus>();
        private static readonly Dictionary<FactionHQ, float> SinceByHq = new Dictionary<FactionHQ, float>();
        private static readonly List<ObjectiveInput> objectives = new List<ObjectiveInput>();
        private static readonly List<EnemyContactInput> enemies = new List<EnemyContactInput>();
        private static readonly List<OwnAssetInput> airbases = new List<OwnAssetInput>();
        private static readonly List<OwnUnitInput> ownForces = new List<OwnUnitInput>();
        private static readonly Dictionary<string, GridIntelInput> intelBySquare = new Dictionary<string, GridIntelInput>();
        private static readonly List<MissionPosition.PositionResult> positions = new List<MissionPosition.PositionResult>();

        /// <summary>A client's copy of each faction's focus, keyed by faction name. Unused on the server.</summary>
        private static readonly Dictionary<string, CommanderFocusState> ReceivedByFaction = new Dictionary<string, CommanderFocusState>();
        private static readonly List<CommanderFocusState> displayed = new List<CommanderFocusState>();
        private static readonly List<CommanderFocusState> scratch = new List<CommanderFocusState>();

        private static Mission lastMission;
        private static float missionStartedAt;
        private static bool loggedGrace;
        private static MissionManager objectiveHookManager;
        private static readonly object ObjectiveEventOwner = new object();
        private static int revision;
        private static float nextEvaluate;
        private static float nextHeartbeat;
        private static bool loggedError;
        private static float nextPrepChat;
        private static float strategicSince = -1f;
        private static FactionHQ lastLocalHq;
        private static bool lastLocalHqKnown;
        private static string localFactionName = string.Empty;
        private static bool localInFaction;
        private static readonly Dictionary<FactionHQ, List<string>> rankedLinesByHq = new Dictionary<FactionHQ, List<string>>();
        /// <summary>What each unit was classified as, refreshed on every evaluation: classifying inspects the unit's
        /// stations (and GetComponent for a laser), which is far too much to repeat for every flight's target pick.</summary>
        private static readonly Dictionary<Unit, EnemyClass> unitClass = new Dictionary<Unit, EnemyClass>();

        /// <summary>Config entries, set once by the plugin. Null until then, so nothing runs during startup.</summary>
        public static CommanderConfig Config;

        /// <summary>Fired when the set of states the map should draw changes.</summary>
        public static event Action DisplayChanged;

        /// <summary>
        /// What the overlay draws right now: the local faction's focus, or every faction's focus for a spectator.
        /// Empty when there is nothing to show. Treat as read-only.
        /// </summary>
        public static IReadOnlyList<CommanderFocusState> Displayed
        {
            get { return displayed; }
        }

        /// <summary>Changes whenever <see cref="Displayed"/> changes content, so the overlay can skip a rebuild.</summary>
        public static int DisplayedVersion { get; private set; }

        /// <summary>True when the local player is in a faction; false for a spectator, who sees every faction.</summary>
        public static bool LocalInFaction
        {
            get { return localInFaction; }
        }

        /// <summary>Short name of the local player's faction, empty for a spectator.</summary>
        public static string LocalFactionName
        {
            get { return localFactionName; }
        }

        /// <summary>True when the focus belongs to the local player's own faction; always false for a spectator.</summary>
        public static bool IsLocalFaction(string faction)
        {
            return localInFaction && string.Equals(localFactionName, faction, StringComparison.Ordinal);
        }

        public static bool Active
        {
            get { return Config != null && Config.Enabled.Value; }
        }

        public static bool DebugLogging
        {
            get { return Config != null && Config.DebugLog.Value; }
        }

        /// <summary>Forget every focus and every displayed state. Called when the mission ends or changes.</summary>
        public static void Reset()
        {
            FocusByHq.Clear();
            SinceByHq.Clear();
            ReceivedByFaction.Clear();
            rankedLinesByHq.Clear();
            unitClass.Clear();
            lastMission = null;
            missionStartedAt = 0f;
            loggedGrace = false;
            objectiveHookManager = null;
            nextEvaluate = 0f;
            nextHeartbeat = 0f;
            nextPrepChat = 0f;
            strategicSince = -1f;
            CommanderAirService.Reset();
            revision = 0;
            loggedError = false;
            lastLocalHq = null;
            lastLocalHqKnown = false;
            localFactionName = string.Empty;
            localInFaction = false;
            SetDisplayed(null);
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
            return focus == null ? null : CommanderFocusState.FromFocus(focus, revision, FactionName(hq));
        }

        /// <summary>The faction's short name as it travels on the wire and in labels; empty when unavailable.</summary>
        public static string FactionName(FactionHQ hq)
        {
            if (hq == null || hq.faction == null) return string.Empty;
            string name = hq.faction.factionName;
            if (string.IsNullOrEmpty(name)) name = hq.faction.factionExtendedName;
            return CommanderText.Clamp(name, CommanderFocusState.MaxFaction);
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
                missionStartedAt = now;
                nextEvaluate = now;
            }

            // An objective finishing means the plan's target may just have been reached: re-evaluate on the same
            // frame instead of waiting for the 5 s tick, so the commander replans at once.
            EnsureObjectiveHook();

            // Opening grace period: the commander neither plans nor commands while the battlefield develops. The
            // mission's own clock is used, so a loaded savegame (whose mission time continues) skips the wait.
            float missionTime = MissionTime(now);
            float graceSeconds = Config.GraceSeconds();
            if (graceSeconds > 0f && missionTime < graceSeconds)
            {
                if (!loggedGrace)
                {
                    loggedGrace = true;
                    Debug.Log("[NoCampaign] Commander holding for the opening " + graceSeconds.ToString("0") +
                        " s (mission time " + missionTime.ToString("0") + " s).");
                }

                // Evaluate the moment the grace ends.
                nextEvaluate = now;
                return;
            }

            if (now >= nextEvaluate)
            {
                nextEvaluate = now + EvaluateSeconds;
                EvaluateAll(now);
                RebuildServerDisplayed();
            }

            if (now >= nextHeartbeat)
            {
                nextHeartbeat = now + HeartbeatSeconds;
                Heartbeat();
            }
        }

        /// <summary>
        /// Hooks the mission's objective-complete event once per mission manager. Safe to call every frame: one
        /// reference compare unless the manager was replaced (a new mission), then the listener is re-added.
        /// </summary>
        private static void EnsureObjectiveHook()
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            if (manager == null || ReferenceEquals(objectiveHookManager, manager)) return;
            objectiveHookManager = manager;
            try
            {
                MissionManager.onObjectiveComplete.RemoveListener(ObjectiveEventOwner);
                MissionManager.onObjectiveComplete.AddListener(ObjectiveEventOwner, OnObjectiveCompleted);
            }
            catch (Exception exception)
            {
                if (!loggedError)
                {
                    loggedError = true;
                    Debug.LogWarning("[NoCampaign] Commander objective hook unavailable: " + exception.Message);
                }
            }
        }

        /// <summary>
        /// Mission time in seconds: the game's own clock when it is usable (a loaded savegame continues from its
        /// saved mission time, so the opening grace is not re-armed), else the server's elapsed time since the
        /// mission started.
        /// </summary>
        private static float MissionTime(float now)
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            if (manager != null)
            {
                try
                {
                    float time = manager.MissionTime;
                    if (CommanderText.Finite(time) && time >= 0f) return time;
                }
                catch (Exception)
                {
                }
            }

            float fallback = now - missionStartedAt;
            return fallback < 0f ? 0f : fallback;
        }

        private static void OnObjectiveCompleted(Objective objective)
        {
            // Replan at once: the next ServerTick evaluates on this or the next frame.
            nextEvaluate = 0f;
        }

        /// <summary>
        /// Rebuilds the display when the local player joins or leaves a faction. Cheap every frame: one reference compare.
        /// </summary>
        public static void TickDisplay(bool server)
        {
            if (!Active) return;
            FactionHQ local;
            if (!GameManager.GetLocalHQ(out local)) local = null;
            if (lastLocalHqKnown && ReferenceEquals(local, lastLocalHq))
            {
                return;
            }

            lastLocalHq = local;
            lastLocalHqKnown = true;
            localInFaction = local != null;
            localFactionName = local != null ? FactionName(local) : string.Empty;
            if (server) RebuildServerDisplayed();
            else RefreshClientDisplay();
        }

        /// <summary>Called by the net layer when a client receives a validated focus from the server.</summary>
        public static void ApplyReceived(CommanderFocusState state)
        {
            if (!Active || state == null || string.IsNullOrEmpty(state.Faction)) return;
            if (state.Revision <= 0)
            {
                ReceivedByFaction.Remove(state.Faction);
            }
            else
            {
                ReceivedByFaction[state.Faction] = state;
            }

            RefreshClientDisplay();
        }

        /// <summary>Called by the net layer when the server says a faction has no focus any more.</summary>
        public static void ClearReceived(string faction)
        {
            if (!Active || string.IsNullOrEmpty(faction)) return;
            if (ReceivedByFaction.Remove(faction))
            {
                RefreshClientDisplay();
            }
        }

        private static void RefreshClientDisplay()
        {
            FactionHQ local;
            bool inFaction = GameManager.GetLocalHQ(out local) && local != null;
            string localName = inFaction ? FactionName(local) : null;

            scratch.Clear();
            foreach (KeyValuePair<string, CommanderFocusState> pair in ReceivedByFaction)
            {
                CommanderFocusState state = pair.Value;
                if (state == null || state.Revision <= 0) continue;
                if (inFaction && !string.Equals(state.Faction, localName, StringComparison.Ordinal)) continue;
                scratch.Add(state);
            }

            SortByFaction(scratch);
            SetDisplayed(scratch);
        }

        private static void RebuildServerDisplayed()
        {
            FactionHQ local;
            bool inFaction = GameManager.GetLocalHQ(out local) && local != null;

            scratch.Clear();
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq.faction == null) continue;
                if (inFaction && hq != local) continue;
                CommanderFocusState state = StateFor(hq);
                if (state != null) scratch.Add(state);
            }

            SortByFaction(scratch);
            SetDisplayed(scratch);
        }

        private static void SortByFaction(List<CommanderFocusState> list)
        {
            list.Sort((left, right) => string.CompareOrdinal(left.Faction ?? string.Empty, right.Faction ?? string.Empty));
        }

        private static void SetDisplayed(List<CommanderFocusState> next)
        {
            if (SameList(displayed, next)) return;
            displayed.Clear();
            if (next != null)
            {
                for (int i = 0; i < next.Count; i++) displayed.Add(next[i]);
            }

            DisplayedVersion++;
            Action handler = DisplayChanged;
            if (handler != null) handler();
        }

        private static void EvaluateAll(float now)
        {
            CommanderTuning tuning = Config.Tuning();
            unitClass.Clear();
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
                    RecordRanked(hq, decision);
                    CommanderAirService.ServerTick(hq, decision.Focus, now);
                    bool subtasksChanged = SubtasksDiffer(previous, decision.Focus);
                    bool prepChanged = PrepDiffer(previous, decision.Focus);
                    bool strategicChanged = StrategicChanged(previous, decision.Focus);
                    bool planChanged = PlanDiffer(previous, decision.Focus);
                    if (decision.Changed || subtasksChanged || prepChanged || strategicChanged || planChanged)
                    {
                        if (decision.Changed) SinceByHq[hq] = now;
                        Announce(hq, decision, decision.Changed, prepChanged, strategicChanged, planChanged, now);
                    }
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

        private static void Announce(FactionHQ hq, FocusDecision decision, bool focusChanged, bool prepChanged,
            bool strategicChanged, bool planChanged, float now)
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
                    Factors(focus) + " intel=" + IntelText(focus) + EscalationText(focus) +
                    PlanText(focus) + Subtasks(focus) + PreparationText(focus));

                if (Config.AnnounceInChat.Value)
                {
                    if (planChanged)
                    {
                        AnnounceLine(hq, PlanLine(FactionName(hq), focus));
                    }

                    if (focusChanged)
                    {
                        AnnounceInChat(hq, focus);
                    }
                    else if (prepChanged && now >= nextPrepChat)
                    {
                        nextPrepChat = now + PrepChatCooldownSeconds;
                        AnnounceLine(hq, PrepLine(FactionName(hq), focus));
                    }

                    if (strategicChanged && focus.Escalation != null && focus.Escalation.StrategicReached)
                    {
                        AnnounceLine(hq, "COMMAND (" + FactionName(hq) + "): strategic escalation - nuclear release");
                    }
                }
            }

            if (Config.SyncFocus.Value)
            {
                CommanderNet.SendToHq(hq, state);
            }
        }

        /// <summary>The grand plan in the log line: target, attack line origin and anchor base.</summary>
        private static string PlanText(Focus focus)
        {
            CommanderPlan plan = focus.Plan;
            if (plan == null || string.IsNullOrEmpty(plan.TargetId)) return string.Empty;
            return " plan=[" + plan.TargetLabel + " from " + plan.AttackFromName + ", hold " + plan.DefendName + "]";
        }

        /// <summary>The chat line announcing a new grand plan.</summary>
        private static string PlanLine(string faction, Focus focus)
        {
            CommanderPlan plan = focus.Plan;
            if (plan == null || string.IsNullOrEmpty(plan.TargetId)) return null;
            return "COMMAND (" + faction + "): plan - take " + plan.TargetLabel + " from " + plan.AttackFromName +
                   ", hold " + plan.DefendName;
        }

        /// <summary>True when the grand plan changed (new target, attack line or anchor) between two evaluations.</summary>
        private static bool PlanDiffer(Focus left, Focus right)
        {
            CommanderPlan a = left == null ? null : left.Plan;
            CommanderPlan b = right == null ? null : right.Plan;
            if (a == null || b == null) return !ReferenceEquals(a, b) && (a != null || b != null);
            if (a.TargetId != b.TargetId || a.AttackFromName != b.AttackFromName || a.DefendName != b.DefendName) return true;
            return a.AttackFromPosition.East != b.AttackFromPosition.East || a.AttackFromPosition.North != b.AttackFromPosition.North ||
                   a.DefendPosition.East != b.DefendPosition.East || a.DefendPosition.North != b.DefendPosition.North;
        }

        private static string EscalationText(Focus focus)
        {
            EscalationInput escalation = focus.Escalation;
            if (escalation == null) return string.Empty;
            string phase = escalation.StrategicReached
                ? "strategic"
                : escalation.TacticalReached ? "tactical" : "below tactical";
            return " escalation=" + phase + "(" + escalation.Score.ToString("0") + "/" + escalation.StrategicThreshold.ToString("0") + ")";
        }

        private static string PreparationText(Focus focus)
        {
            if (focus.Preparation.Count == 0) return string.Empty;
            var builder = new System.Text.StringBuilder();
            builder.Append(" prep=[");
            for (int i = 0; i < focus.Preparation.Count; i++)
            {
                if (i > 0) builder.Append(", ");
                builder.Append(focus.Preparation[i].Code).Append(' ').Append(focus.Preparation[i].Label);
            }

            return builder.Append(']').ToString();
        }

        private static bool PrepDiffer(Focus left, Focus right)
        {
            int leftCount = left == null ? 0 : left.Preparation.Count;
            int rightCount = right == null ? 0 : right.Preparation.Count;
            if (leftCount != rightCount) return true;
            for (int i = 0; i < leftCount; i++)
            {
                PrepTask a = left.Preparation[i];
                PrepTask b = right.Preparation[i];
                if (a.Kind != b.Kind || a.Code != b.Code || a.Label != b.Label ||
                    a.Position.East != b.Position.East || a.Position.North != b.Position.North ||
                    a.Radius != b.Radius || a.UnitId != b.UnitId) return true;
            }

            return false;
        }

        private static bool StrategicChanged(Focus left, Focus right)
        {
            bool before = left != null && left.Escalation != null && left.Escalation.StrategicReached;
            bool after = right != null && right.Escalation != null && right.Escalation.StrategicReached;
            return before != after;
        }

        /// <summary>The chat line naming the preparations, or null when there are none.</summary>
        private static string PrepLine(string faction, Focus focus)
        {
            if (focus.Preparation.Count == 0) return null;
            var builder = new System.Text.StringBuilder();
            builder.Append("COMMAND (").Append(faction).Append("): prep ");
            for (int i = 0; i < focus.Preparation.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                builder.Append(focus.Preparation[i].Code).Append(' ').Append(focus.Preparation[i].Label);
            }

            return builder.ToString();
        }

        /// <summary>Sends one line to the faction's own players and to spectators.</summary>
        internal static void AnnounceLine(FactionHQ hq, string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!NetworkManagerNuclearOption.IsLoaded) return;
            NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
            if (manager == null || manager.Server == null || !manager.Server.Active) return;

            ChatManager chat = NetworkSceneSingleton<ChatManager>.i;
            if (chat == null) return;

            IReadOnlyList<INetworkPlayer> players = manager.Server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                INetworkPlayer networkPlayer = players[i];
                if (networkPlayer == null || !networkPlayer.IsConnected) continue;
                if (!ShouldHear(networkPlayer, hq)) continue;
                try
                {
                    chat.RpcTargetServerMessage(networkPlayer, message, false);
                }
                catch (Exception exception)
                {
                    if (!loggedError)
                    {
                        loggedError = true;
                        Debug.LogWarning("[NoCampaign] Commander chat line failed: " + exception.Message);
                    }
                }
            }
        }

        private static string IntelText(Focus focus)
        {
            if (CommanderText.IsMax(focus.IntelAgeSeconds)) return "none";
            return ((int)focus.IntelAgeSeconds) + "s";
        }

        private static string Subtasks(Focus focus)
        {
            if (focus.Subtasks.Count == 0) return string.Empty;
            var builder = new System.Text.StringBuilder();
            builder.Append(" tasks=[");
            for (int i = 0; i < focus.Subtasks.Count; i++)
            {
                if (i > 0) builder.Append(", ");
                builder.Append(focus.Subtasks[i].Code).Append(' ').Append(focus.Subtasks[i].Label);
            }

            return builder.Append(']').ToString();
        }

        /// <summary>True when the subtask list differs between two focuses (or one of them has none).</summary>
        private static bool SubtasksDiffer(Focus left, Focus right)
        {
            int leftCount = left == null ? 0 : left.Subtasks.Count;
            int rightCount = right == null ? 0 : right.Subtasks.Count;
            if (leftCount != rightCount) return true;
            for (int i = 0; i < leftCount; i++)
            {
                Subtask a = left.Subtasks[i];
                Subtask b = right.Subtasks[i];
                if (a.Kind != b.Kind || a.Code != b.Code || a.Label != b.Label ||
                    a.Position.East != b.Position.East || a.Position.North != b.Position.North ||
                    a.Radius != b.Radius || a.UnitId != b.UnitId) return true;
            }

            return false;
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

        /// <summary>
        /// One line per focus change, sent to the faction's own players and to spectators; players of another
        /// faction never see it. Sent per player because the game's broadcast helper cannot address one side.
        /// </summary>
        private static void AnnounceInChat(FactionHQ hq, Focus focus)
        {
            if (!NetworkManagerNuclearOption.IsLoaded) return;
            NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
            if (manager == null || manager.Server == null || !manager.Server.Active) return;

            ChatManager chat = NetworkSceneSingleton<ChatManager>.i;
            if (chat == null) return;

            string faction = FactionName(hq);
            string message = "COMMAND (" + faction + "): priority " + focus.Label + " - " + focus.Reason;
            string tasks = TasksLine(faction, focus);
            string prep = PrepLine(faction, focus);

            IReadOnlyList<INetworkPlayer> players = manager.Server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                INetworkPlayer networkPlayer = players[i];
                if (networkPlayer == null || !networkPlayer.IsConnected) continue;
                if (!ShouldHear(networkPlayer, hq)) continue;
                try
                {
                    chat.RpcTargetServerMessage(networkPlayer, message, false);
                    if (tasks != null) chat.RpcTargetServerMessage(networkPlayer, tasks, false);
                    if (prep != null) chat.RpcTargetServerMessage(networkPlayer, prep, false);
                }
                catch (Exception exception)
                {
                    if (!loggedError)
                    {
                        loggedError = true;
                        Debug.LogWarning("[NoCampaign] Commander chat line failed: " + exception.Message);
                    }
                }
            }
        }

        /// <summary>The second chat line naming the subtasks, or null when there are none.</summary>
        private static string TasksLine(string faction, Focus focus)
        {
            if (focus.Subtasks.Count == 0) return null;
            var builder = new System.Text.StringBuilder();
            builder.Append("COMMAND (").Append(faction).Append("): tasks ");
            for (int i = 0; i < focus.Subtasks.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                builder.Append(focus.Subtasks[i].Code).Append(' ').Append(focus.Subtasks[i].Label);
            }

            return builder.ToString();
        }

        /// <summary>True for a player in the focus's faction, and for a spectator (no faction) who watches both sides.</summary>
        public static bool ShouldHear(INetworkPlayer networkPlayer, FactionHQ hq)
        {
            Player player;
            if (!networkPlayer.TryGetPlayer<Player>(out player) || player == null)
            {
                // A spectator (SpectatorPlayer) or a connection without a normal player watches both factions.
                return true;
            }

            return player.HQ == null || player.HQ == hq;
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

        private static CommanderInputs Gather(FactionHQ hq, float now, Focus previous, float since)
        {
            var inputs = new CommanderInputs();
            inputs.Now = now;
            inputs.Previous = previous;
            inputs.PreviousSince = since;
            inputs.FreeAiSlots = FreeAiSlots(hq);

            inputs.Escalation = ReadEscalation(now);

            GatherAirbases(hq, inputs);
            GatherOwnForces(hq, inputs);
            GatherOwnAirDefence(hq, inputs);
            GatherEnemies(hq, inputs, inputs.Now);
            GatherObjectives(hq, inputs);
            return inputs;
        }

        /// <summary>The escalation state: the score against the mission's nuclear release thresholds.</summary>
        private static EscalationInput ReadEscalation(float now)
        {
            var escalation = new EscalationInput();
            try
            {
                MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
                if (manager != null)
                {
                    escalation.Score = manager.currentEscalation;
                    escalation.TacticalThreshold = manager.tacticalThreshold;
                    escalation.StrategicThreshold = manager.strategicThreshold;
                }

                Mission mission = MissionManager.CurrentMission;
                if (mission != null && mission.missionSettings != null)
                {
                    if (escalation.TacticalThreshold <= 0f)
                    {
                        escalation.TacticalThreshold = mission.missionSettings.nuclearEscalationThreshold;
                    }

                    if (escalation.StrategicThreshold <= 0f)
                    {
                        escalation.StrategicThreshold = mission.missionSettings.strategicEscalationThreshold;
                    }
                }
            }
            catch (Exception)
            {
            }

            // Remember when the strategic threshold was crossed so a spent TBM launcher can be judged later. The
            // score is mission-wide (the game raises it from whichever faction scored), so one clock serves all.
            if (escalation.StrategicReached)
            {
                if (strategicSince < 0f) strategicSince = now;
                escalation.SecondsSinceStrategic = now - strategicSince;
            }
            else
            {
                strategicSince = -1f;
            }

            return escalation;
        }

        /// <summary>Our own surface air-defence units: the Boltstrikes, StratoLance launchers and any other SAM.</summary>
        private static void GatherOwnAirDefence(FactionHQ hq, CommanderInputs inputs)
        {
            foreach (GroundVehicle vehicle in hq.GetActiveGroundVehicles())
            {
                if (vehicle == null || vehicle.disabled || vehicle.definition == null) continue;
                if (vehicle.definition.roleIdentity.antiAir < 0.2f) continue;
                var unit = new OwnAirDefenceInput();
                unit.Name = DisplayName(vehicle);
                GlobalPosition position = vehicle.GlobalPosition();
                unit.Position = new MapPos(position.x, position.z, position.y);
                inputs.OwnAirDefence.Add(unit);
            }

            foreach (Unit unit in UnitRegistry.allUnits)
            {
                var ship = unit as Ship;
                if (ship == null || ship.disabled || ship.NetworkHQ != hq || ship.definition == null) continue;
                if (ship.definition.roleIdentity.antiAir < 0.2f) continue;
                var own = new OwnAirDefenceInput();
                own.Name = DisplayName(ship);
                GlobalPosition position = ship.GlobalPosition();
                own.Position = new MapPos(position.x, position.z, position.y);
                inputs.OwnAirDefence.Add(own);
            }
        }

        /// <summary>The unit's definition name when there is one ("T9K41 Boltstrike"), else its instance name.</summary>
        private static string DisplayName(Unit unit)
        {
            if (unit.definition != null && !string.IsNullOrEmpty(unit.definition.unitName)) return unit.definition.unitName;
            return unit.unitName ?? string.Empty;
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
                var position = new MapPos(result.Position.x, result.Position.z, result.Position.y);
                AirbaseOwnership owner = CaptureTargetOwnerAt(objective, position, hq, AirbaseOwnership.Unknown);

                // A capture objective can list several airbases: our own airbases among them are not targets and must
                // never be chosen as the objective's point (the commander only orders attacks on enemy territory).
                if (objective is CaptureAirbaseObjective && owner == AirbaseOwnership.Own) continue;

                ObjectiveInput existing;
                if (byObjective.TryGetValue(id, out existing))
                {
                    if (NearestLaunchDistance(position, inputs.Airbases) < NearestLaunchDistance(existing.Position, inputs.Airbases))
                    {
                        existing.Position = position;
                        existing.Radius = result.Range.HasValue ? result.Range.Value : 0f;
                        existing.CaptureTargetOwner = owner;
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
                input.CaptureTargetOwner = owner;
                input.Square = SquareName(new GlobalPosition(result.Position.x, 0f, result.Position.z));
                byObjective.Add(id, input);
                inputs.Objectives.Add(input);
            }

            positions.Clear();
        }

        /// <summary>
        /// Who owns the airbase a capture objective's position stands for, from <paramref name="hq"/>'s side: a
        /// neutral airbase is not a valid OCA target, only an enemy one is. Matched by nearest target airbase.
        /// </summary>
        private static AirbaseOwnership CaptureTargetOwnerAt(Objective objective, MapPos position, FactionHQ hq, AirbaseOwnership fallback)
        {
            var capture = objective as CaptureAirbaseObjective;
            if (capture == null) return fallback;

            CaptureAirbaseSavedObjective saved;
            try
            {
                saved = capture.Saved;
            }
            catch (Exception)
            {
                return fallback;
            }

            if (saved == null || saved.targetAirbases == null) return fallback;

            AirbaseOwnership owner = fallback;
            float nearest = float.MaxValue;
            bool found = false;
            for (int i = 0; i < saved.targetAirbases.Count; i++)
            {
                Airbase airbase;
                if (!FactionRegistry.airbaseLookup.TryGetValue(saved.targetAirbases[i], out airbase) || airbase == null) continue;
                GlobalPosition centre = airbase.SavedAirbase != null
                    ? airbase.SavedAirbase.Center
                    : (airbase.center != null ? airbase.center.GlobalPosition() : default(GlobalPosition));
                float distance = MapPos.Distance(new MapPos(centre.x, centre.z), position);
                if (distance >= nearest) continue;

                nearest = distance;
                owner = Ownership(airbase, hq);
                found = true;
            }

            return found ? owner : fallback;
        }

        private static AirbaseOwnership Ownership(Airbase airbase, FactionHQ hq)
        {
            if (airbase.CurrentHQ == null) return AirbaseOwnership.Neutral;
            return airbase.CurrentHQ == hq ? AirbaseOwnership.Own : AirbaseOwnership.Enemy;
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

        private static void GatherEnemies(FactionHQ hq, CommanderInputs inputs, float now)
        {
            intelBySquare.Clear();
            if (hq.trackingDatabase == null) return;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo info = pair.Value;
                if (info == null) continue;

                Unit unit;
                if (!info.TryGetUnit(out unit) || unit == null || unit.disabled) continue;
                if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;

                GlobalPosition position = info.GetPosition();
                float age = now - info.lastSpottedTime;
                if (age < 0f) age = 0f;

                var contact = new EnemyContactInput();
                contact.UnitId = pair.Key.Id;
                contact.Position = new MapPos(position.x, position.z, position.y);
                contact.StrategicPriority = info.GetStrategicPriority();
                EnemyClass contactClass = Classify(unit);
                contact.Class = contactClass;
                contact.Name = DisplayName(unit);
                contact.AgeSeconds = age;
                unitClass[unit] = contactClass;
                inputs.Enemies.Add(contact);

                // Per grid square: how much is known there and how fresh it is.
                string square = SquareName(position);
                if (square.Length == 0) continue;
                GridIntelInput entry;
                if (!intelBySquare.TryGetValue(square, out entry))
                {
                    entry = new GridIntelInput();
                    entry.Square = square;
                    entry.AgeSeconds = age;
                    entry.Contacts = 1;
                    intelBySquare.Add(square, entry);
                }
                else
                {
                    entry.Contacts++;
                    if (age < entry.AgeSeconds) entry.AgeSeconds = age;
                }
            }

            foreach (KeyValuePair<string, GridIntelInput> pair in intelBySquare)
            {
                inputs.Intel.Add(pair.Value);
            }
        }

        /// <summary>
        /// The game's own grid square label for a position (e.g. "Aa12"), the same one the map grid readout
        /// shows. Empty when the map or its grid labels are not available.
        /// </summary>
        private static string SquareName(GlobalPosition position)
        {
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map == null || map.gridLabels == null) return string.Empty;
                string name = map.gridLabels.GetGridPosition(position);
                return name ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>Keeps a short ranked list per faction for the debug view (server side only).</summary>
        private static void RecordRanked(FactionHQ hq, FocusDecision decision)
        {
            // Only the local debug view reads these lines, so they are built only when it is on: no strings per
            // evaluation for a player who never opens it.
            if (Config == null || !Config.DebugView.Value)
            {
                if (rankedLinesByHq.Count > 0) rankedLinesByHq.Clear();
                RankedVersion++;
                return;
            }

            var lines = new List<string>();
            if (decision.Ranked != null)
            {
                for (int i = 0; i < decision.Ranked.Count && i < 8; i++)
                {
                    FocusCandidate candidate = decision.Ranked[i];
                    if (candidate == null) continue;
                    lines.Add(candidate.Score.ToString("0.00") + "  " + candidate.Id + "  v=" +
                        candidate.Value.ToString("0.00") + " u=" + candidate.Urgency.ToString("0.00") + " f=" +
                        candidate.Feasibility.ToString("0.00") + " d=" + candidate.DistanceDecay.ToString("0.00") +
                        " i=" + candidate.Intel.ToString("0.00") + "  " + candidate.Label);
                }
            }

            rankedLinesByHq[hq] = lines;
            RankedVersion++;
        }

        /// <summary>Changes whenever the ranked debug lines change, so the debug view can cache its text.</summary>
        public static int RankedVersion { get; private set; }

        /// <summary>The ranked candidates for a faction, for the debug view; empty when none were scored.</summary>
        public static IReadOnlyList<string> RankedLines(FactionHQ hq)
        {
            List<string> lines;
            return hq != null && rankedLinesByHq.TryGetValue(hq, out lines) ? lines : (IReadOnlyList<string>)Array.Empty<string>();
        }

        /// <summary>The faction headquarters the local player belongs to, or the first one with players (host fallback).</summary>
        public static FactionHQ LocalHq()
        {
            if (lastLocalHqKnown) return lastLocalHq;
            FactionHQ local;
            if (GameManager.GetLocalHQ(out local) && local != null) return local;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq != null && hq.GetPlayers(false).Count > 0) return hq;
            }

            return null;
        }

        /// <summary>
        /// What an enemy contact is for tasking (air defence, TBM launcher, laser aircraft, ...). Answer cached from
        /// the last evaluation; a unit not seen then is classified now.
        /// </summary>
        public static EnemyClass ClassOf(Unit unit)
        {
            if (unit == null) return EnemyClass.Other;
            EnemyClass known;
            return unitClass.TryGetValue(unit, out known) ? known : Classify(unit);
        }

        /// <summary>
        /// What an enemy contact is for tasking. Aircraft are never air defence: SEAD/DEAD targets only surface air
        /// defence. An aircraft carrying a laser weapon is an airborne laser; a ground vehicle carrying a TBM is a
        /// launcher. Ships stay ships.
        /// </summary>
        private static EnemyClass Classify(Unit unit)
        {
            if (unit is Aircraft)
            {
                return HasLaserWeapon(unit) ? EnemyClass.LaserAir : EnemyClass.Air;
            }

            float antiAir = unit.definition != null ? unit.definition.roleIdentity.antiAir : 0f;
            if (unit is GroundVehicle)
            {
                if (IsTbmLauncher(unit)) return EnemyClass.TbmLauncher;
                return antiAir >= 0.2f ? EnemyClass.AirDefence : EnemyClass.Ground;
            }

            if (unit is Building)
            {
                return antiAir >= 0.2f ? EnemyClass.AirDefence : EnemyClass.Other;
            }

            if (unit is Ship) return EnemyClass.Ship;
            return EnemyClass.Other;
        }

        /// <summary>
        /// True for an aircraft actually carrying a laser weapon (a <c>Laser</c> weapon component): the EW-25 Medusa
        /// and the laser-fitted C-75 Mercator. A power-hungry weapon is not enough: the jamming pod and other
        /// electronic-warfare gear also draw on the aircraft's power supply, and a bomber such as the AB-4 Alkyon or
        /// the SFB-81 Darkreach is an ordinary air target (CAP), never an airborne-laser target.
        /// </summary>
        private static bool HasLaserWeapon(Unit unit)
        {
            List<WeaponStation> stations = unit.weaponStations;
            if (stations == null) return false;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation station = stations[i];
                if (station == null) continue;

                List<Weapon> weapons = station.Weapons;
                if (weapons != null)
                {
                    for (int j = 0; j < weapons.Count; j++)
                    {
                        Weapon weapon = weapons[j];
                        if (weapon == null) continue;
                        if (weapon is Laser || weapon.GetComponent<Laser>() != null) return true;
                    }
                }

                // Fall back to the weapon's prefab while the station has no spawned weapon objects yet.
                WeaponInfo info = station.WeaponInfo;
                if (info != null && info.weaponPrefab != null && info.weaponPrefab.GetComponent<Laser>() != null) return true;
            }

            return false;
        }

        /// <summary>True for a ground vehicle carrying a tactical ballistic missile launcher (a Piledriver TBM truck).</summary>
        private static bool IsTbmLauncher(Unit unit)
        {
            string name = DisplayName(unit);
            if (name.IndexOf("TBM", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            List<WeaponStation> stations = unit.weaponStations;
            if (stations == null) return false;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation station = stations[i];
                if (station == null || station.WeaponInfo == null) continue;
                string weapon = station.WeaponInfo.weaponName ?? string.Empty;
                if (weapon.IndexOf("TBM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    weapon.IndexOf("Piledriver", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void GatherOwnForces(FactionHQ hq, CommanderInputs inputs)
        {
            ownForces.Clear();
            foreach (GroundVehicle vehicle in hq.GetActiveGroundVehicles())
            {
                if (vehicle == null || vehicle.disabled) continue;
                var unit = new OwnUnitInput();
                unit.Name = vehicle.unitName ?? string.Empty;
                GlobalPosition position = vehicle.GlobalPosition();
                unit.Position = new MapPos(position.x, position.z, position.y);
                unit.IsGround = true;
                inputs.OwnForces.Add(unit);
            }

            foreach (Unit unit in UnitRegistry.allUnits)
            {
                var ship = unit as Ship;
                if (ship == null || ship.disabled || ship.NetworkHQ != hq) continue;
                var own = new OwnUnitInput();
                own.Name = ship.unitName ?? string.Empty;
                GlobalPosition position = ship.GlobalPosition();
                own.Position = new MapPos(position.x, position.z, position.y);
                own.IsGround = false;
                inputs.OwnForces.Add(own);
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
                asset.Position = new MapPos(center.x, center.z, center.y);
                asset.CanLaunch = !airbase.disabled;
                asset.Square = SquareName(center);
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

        private static bool SameList(List<CommanderFocusState> left, List<CommanderFocusState> right)
        {
            int rightCount = right == null ? 0 : right.Count;
            if (left.Count != rightCount) return false;
            for (int i = 0; i < left.Count; i++)
            {
                if (!SameState(left[i], right[i])) return false;
            }

            return true;
        }

        private static bool SameState(CommanderFocusState left, CommanderFocusState right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left.Revision != right.Revision || left.Kind != right.Kind || left.X != right.X ||
                left.Z != right.Z || left.Radius != right.Radius || left.Label != right.Label ||
                left.Reason != right.Reason || left.Faction != right.Faction) return false;
            if (left.Subtasks.Count != right.Subtasks.Count) return false;
            for (int i = 0; i < left.Subtasks.Count; i++)
            {
                CommanderSubtaskState a = left.Subtasks[i];
                CommanderSubtaskState b = right.Subtasks[i];
                if (a.Kind != b.Kind || a.Code != b.Code || a.Label != b.Label || a.X != b.X || a.Z != b.Z ||
                    a.Radius != b.Radius || a.UnitId != b.UnitId) return false;
            }

            if (left.StrategicReached != right.StrategicReached) return false;

            CommanderPlanState leftPlan = left.Plan;
            CommanderPlanState rightPlan = right.Plan;
            if ((leftPlan == null) != (rightPlan == null)) return false;
            if (leftPlan != null)
            {
                if (leftPlan.AttackFromName != rightPlan.AttackFromName || leftPlan.DefendName != rightPlan.DefendName ||
                    leftPlan.AttackFromX != rightPlan.AttackFromX || leftPlan.AttackFromZ != rightPlan.AttackFromZ ||
                    leftPlan.DefendX != rightPlan.DefendX || leftPlan.DefendZ != rightPlan.DefendZ) return false;
            }
            if (left.Preparation.Count != right.Preparation.Count) return false;
            for (int i = 0; i < left.Preparation.Count; i++)
            {
                CommanderPrepState a = left.Preparation[i];
                CommanderPrepState b = right.Preparation[i];
                if (a.Kind != b.Kind || a.Code != b.Code || a.Label != b.Label || a.X != b.X || a.Z != b.Z ||
                    a.Radius != b.Radius || a.UnitId != b.UnitId) return false;
            }

            return true;
        }
    }
}
