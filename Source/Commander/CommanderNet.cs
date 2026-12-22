using System;
using System.Collections.Generic;
using System.Reflection;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

// The commander's focus state travels as a custom Mirage message on the game's own connection, addressed only
// to peers that announced themselves (CommanderHandshake). A peer in a faction receives only that faction's
// focus; a spectator peer receives every faction's, keyed by the faction name in the message. The mechanics are
// the ones the game's own messages use: a type-name-hash id, a handler on the MessageHandler and writer/reader
// delegates on Writer<T> and Reader<T>. Never sent to a peer that has not registered it: Mirage charges error
// points for an unknown id and disconnects the player when that bucket runs dry. See docs/DECISIONS.md D-009.
namespace NoCampaign.Commander
{
    /// <summary>Sent by a modded client to a modded server to say it can receive focus updates.</summary>
    internal struct CommanderHelloMessage
    {
        public byte Protocol;
    }

    /// <summary>One faction's focus, or a clear for that faction when <see cref="Revision"/> is 0, with its subtasks.</summary>
    internal struct CommanderFocusMessage
    {
        public byte Protocol;
        public byte Kind;
        public int Revision;
        public float X;
        public float Y;
        public float Z;
        public float Radius;
        public uint UnitId;
        public string Faction;
        public string Label;
        public string Reason;
        public byte StrategicReached;
        public byte HasPlan;
        public float AttackX;
        public float AttackZ;
        public float DefendX;
        public float DefendZ;
        public string AttackFromName;
        public string DefendName;
        public CommanderSubtaskMessage[] Subtasks;
        public CommanderPrepMessage[] Preparation;
    }

    internal struct CommanderSubtaskMessage
    {
        public byte Kind;
        public float X;
        public float Z;
        public float Radius;
        public uint UnitId;
        public string Code;
        public string Label;
    }

    internal struct CommanderPrepMessage
    {
        public byte Kind;
        public float X;
        public float Z;
        public float Radius;
        public uint UnitId;
        public string Code;
        public string Label;
    }

    internal static class CommanderNet
    {
        private static bool serializersReady;
        private static bool failed;
        private static NetworkManagerNuclearOption manager;
        private static bool clientHandlerRegistered;

        /// <summary>Installs the message ids, writers and readers once. A collision or API change disables sync without touching the game.</summary>
        public static bool Register()
        {
            if (serializersReady) return true;
            if (failed) return false;

            try
            {
                SetWriter<CommanderHelloMessage>(delegate(NetworkWriter writer, CommanderHelloMessage message)
                {
                    writer.WriteByte(message.Protocol);
                });
                SetReader<CommanderHelloMessage>(delegate(NetworkReader reader)
                {
                    return new CommanderHelloMessage { Protocol = reader.ReadByte() };
                });
                SetWriter<CommanderFocusMessage>(Write);
                SetReader<CommanderFocusMessage>(Read);
                MessagePacker.RegisterMessage<CommanderHelloMessage>();
                MessagePacker.RegisterMessage<CommanderFocusMessage>();
                serializersReady = true;
                return true;
            }
            catch (Exception exception)
            {
                failed = true;
                Debug.LogWarning("[NoCampaign] Commander focus sync unavailable: " + exception.Message);
                return false;
            }
        }

        /// <summary>Installs the client receive handler while a client session is active. Called every frame; cheap.</summary>
        public static void Tick()
        {
            if (!serializersReady || !CommanderService.Active) return;

            if (manager == null)
            {
                manager = UnityEngine.Object.FindAnyObjectByType<NetworkManagerNuclearOption>();
                if (manager == null) return;
            }

            if (manager.Client == null) return;
            if (manager.Client.Active)
            {
                if (clientHandlerRegistered) return;
                MessageHandler handler = manager.Client.MessageHandler;
                if (handler == null) return;
                try
                {
                    handler.RegisterHandler<CommanderFocusMessage>(OnFocus, false);
                    clientHandlerRegistered = true;
                }
                catch (Exception exception)
                {
                    failed = true;
                    Debug.LogWarning("[NoCampaign] Commander focus receive unavailable: " + exception.Message);
                }
            }
            else
            {
                clientHandlerRegistered = false;
            }
        }

        /// <summary>Server side: installs the hello handler while a server session is active.</summary>
        public static bool EnsureServerHelloHandler(MessageHandler handler)
        {
            if (!serializersReady || failed || handler == null) return false;
            try
            {
                handler.RegisterHandler<CommanderHelloMessage>(CommanderHandshake.OnHello, false);
                return true;
            }
            catch (Exception exception)
            {
                failed = true;
                Debug.LogWarning("[NoCampaign] Commander handshake receive unavailable: " + exception.Message);
                return false;
            }
        }

        /// <summary>Sends the faction's focus (or its clearing when null) to modded peers in that faction and to spectators.</summary>
        public static void SendToHq(FactionHQ hq, CommanderFocusState state)
        {
            if (!serializersReady || failed) return;
            IList<CommanderHandshake.Peer> peers = CommanderHandshake.Peers;
            if (peers.Count == 0) return;
            if (CommanderService.Config != null && !CommanderService.Config.SyncFocus.Value) return;

            string faction = CommanderService.FactionName(hq);
            CommanderFocusMessage message = BuildMessage(state, faction);
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                CommanderHandshake.Peer peer = peers[i];
                if (peer == null || peer.Player == null || !peer.Player.IsConnected)
                {
                    peers.RemoveAt(i);
                    continue;
                }

                if (peer.Protocol != CommanderFocusState.CurrentProtocol) continue;
                FactionHQ peerHq = PeerHq(peer.Player);
                if (peerHq != null && peerHq != hq) continue;

                Send(peer.Player, message);
            }
        }

        /// <summary>Sends the current focus (or every faction's, for a spectator) to one newly registered peer.</summary>
        public static void SendCurrentTo(CommanderHandshake.Peer peer)
        {
            if (!serializersReady || failed || peer == null || peer.Player == null || !peer.Player.IsConnected) return;
            if (CommanderService.Config != null && !CommanderService.Config.SyncFocus.Value) return;
            if (peer.Protocol != CommanderFocusState.CurrentProtocol) return;

            FactionHQ peerHq = PeerHq(peer.Player);
            if (peerHq != null)
            {
                Send(peer.Player, BuildMessage(CommanderService.StateFor(peerHq), CommanderService.FactionName(peerHq)));
                return;
            }

            // A spectator sees every faction's focus.
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq.faction == null) continue;
                Send(peer.Player, BuildMessage(CommanderService.StateFor(hq), CommanderService.FactionName(hq)));
            }
        }

        /// <summary>The faction of the player behind a connection, or null for a spectator or a player not in a faction.</summary>
        public static FactionHQ PeerHq(INetworkPlayer networkPlayer)
        {
            if (networkPlayer == null) return null;
            Player player;
            if (!networkPlayer.TryGetPlayer<Player>(out player) || player == null) return null;
            return player.HQ;
        }

        private static void Send(INetworkPlayer target, CommanderFocusMessage message)
        {
            try
            {
                target.Send(message, Channel.Reliable);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Commander focus send failed: " + exception.Message);
            }
        }

        private static CommanderFocusMessage BuildMessage(CommanderFocusState state, string faction)
        {
            var message = new CommanderFocusMessage();
            message.Protocol = CommanderFocusState.CurrentProtocol;
            message.Faction = faction ?? string.Empty;
            if (state == null)
            {
                message.Revision = 0;
                message.Radius = CommanderFocusState.MinRadius;
                message.Label = string.Empty;
                message.Reason = string.Empty;
                return message;
            }

            message.Kind = (byte)state.Kind;
            message.Revision = state.Revision;
            message.X = state.X;
            message.Y = state.Y;
            message.Z = state.Z;
            message.Radius = state.Radius;
            message.UnitId = state.UnitId;
            message.Label = state.Label;
            message.Reason = state.Reason;
            message.StrategicReached = (byte)(state.StrategicReached ? 1 : 0);

            if (state.Plan != null)
            {
                message.HasPlan = 1;
                message.AttackX = state.Plan.AttackFromX;
                message.AttackZ = state.Plan.AttackFromZ;
                message.DefendX = state.Plan.DefendX;
                message.DefendZ = state.Plan.DefendZ;
                message.AttackFromName = state.Plan.AttackFromName;
                message.DefendName = state.Plan.DefendName;
            }

            int prepCount = state.Preparation == null
                ? 0
                : state.Preparation.Count > CommanderFocusState.MaxPrep ? CommanderFocusState.MaxPrep : state.Preparation.Count;
            if (prepCount > 0)
            {
                message.Preparation = new CommanderPrepMessage[prepCount];
                for (int i = 0; i < prepCount; i++)
                {
                    CommanderPrepState prep = state.Preparation[i];
                    var wire = new CommanderPrepMessage();
                    if (prep != null)
                    {
                        wire.Kind = (byte)prep.Kind;
                        wire.X = prep.X;
                        wire.Z = prep.Z;
                        wire.Radius = prep.Radius;
                        wire.UnitId = prep.UnitId;
                        wire.Code = prep.Code;
                        wire.Label = prep.Label;
                    }

                    message.Preparation[i] = wire;
                }
            }

            int count = state.Subtasks == null
                ? 0
                : state.Subtasks.Count > CommanderFocusState.MaxSubtasks ? CommanderFocusState.MaxSubtasks : state.Subtasks.Count;
            if (count == 0) return message;

            message.Subtasks = new CommanderSubtaskMessage[count];
            for (int i = 0; i < count; i++)
            {
                CommanderSubtaskState subtask = state.Subtasks[i];
                var wire = new CommanderSubtaskMessage();
                if (subtask != null)
                {
                    wire.Kind = (byte)subtask.Kind;
                    wire.X = subtask.X;
                    wire.Z = subtask.Z;
                    wire.Radius = subtask.Radius;
                    wire.UnitId = subtask.UnitId;
                    wire.Code = subtask.Code;
                    wire.Label = subtask.Label;
                }

                message.Subtasks[i] = wire;
            }

            return message;
        }

        private static void Write(NetworkWriter writer, CommanderFocusMessage message)
        {
            writer.WriteByte(message.Protocol);
            writer.WriteByte(message.Kind);
            writer.WriteInt32(message.Revision);
            writer.WriteSingle(message.X);
            writer.WriteSingle(message.Y);
            writer.WriteSingle(message.Z);
            writer.WriteSingle(message.Radius);
            writer.WriteUInt32(message.UnitId);
            writer.WriteString(message.Faction ?? string.Empty, CommanderFocusState.MaxFaction);
            writer.WriteString(message.Label ?? string.Empty, CommanderFocusState.MaxLabel);
            writer.WriteString(message.Reason ?? string.Empty, CommanderFocusState.MaxReason);
            writer.WriteByte(message.StrategicReached);
            writer.WriteByte(message.HasPlan);
            if (message.HasPlan != 0)
            {
                writer.WriteSingle(message.AttackX);
                writer.WriteSingle(message.AttackZ);
                writer.WriteSingle(message.DefendX);
                writer.WriteSingle(message.DefendZ);
                writer.WriteString(message.AttackFromName ?? string.Empty, CommanderFocusState.MaxFaction);
                writer.WriteString(message.DefendName ?? string.Empty, CommanderFocusState.MaxFaction);
            }


            int prepCount = message.Preparation == null
                ? 0
                : message.Preparation.Length > CommanderFocusState.MaxPrep ? CommanderFocusState.MaxPrep : message.Preparation.Length;
            writer.WriteByte((byte)prepCount);
            for (int i = 0; i < prepCount; i++)
            {
                CommanderPrepMessage prep = message.Preparation[i];
                writer.WriteByte(prep.Kind);
                writer.WriteSingle(prep.X);
                writer.WriteSingle(prep.Z);
                writer.WriteSingle(prep.Radius);
                writer.WriteUInt32(prep.UnitId);
                writer.WriteString(prep.Code ?? string.Empty, CommanderFocusState.MaxCode);
                writer.WriteString(prep.Label ?? string.Empty, CommanderFocusState.MaxSubtaskLabel);
            }

            int count = message.Subtasks == null
                ? 0
                : message.Subtasks.Length > CommanderFocusState.MaxSubtasks ? CommanderFocusState.MaxSubtasks : message.Subtasks.Length;
            writer.WriteByte((byte)count);
            for (int i = 0; i < count; i++)
            {
                CommanderSubtaskMessage subtask = message.Subtasks[i];
                writer.WriteByte(subtask.Kind);
                writer.WriteSingle(subtask.X);
                writer.WriteSingle(subtask.Z);
                writer.WriteSingle(subtask.Radius);
                writer.WriteUInt32(subtask.UnitId);
                writer.WriteString(subtask.Code ?? string.Empty, CommanderFocusState.MaxCode);
                writer.WriteString(subtask.Label ?? string.Empty, CommanderFocusState.MaxSubtaskLabel);
            }
        }

        private static CommanderFocusMessage Read(NetworkReader reader)
        {
            var message = new CommanderFocusMessage();
            message.Protocol = reader.ReadByte();
            message.Kind = reader.ReadByte();
            message.Revision = reader.ReadInt32();
            message.X = reader.ReadSingle();
            message.Y = reader.ReadSingle();
            message.Z = reader.ReadSingle();
            message.Radius = reader.ReadSingle();
            message.UnitId = reader.ReadUInt32();
            message.Faction = reader.ReadString(CommanderFocusState.MaxFaction);
            message.Label = reader.ReadString(CommanderFocusState.MaxLabel);
            message.Reason = reader.ReadString(CommanderFocusState.MaxReason);
            message.StrategicReached = reader.ReadByte();
            message.HasPlan = reader.ReadByte();
            if (message.HasPlan != 0)
            {
                message.AttackX = reader.ReadSingle();
                message.AttackZ = reader.ReadSingle();
                message.DefendX = reader.ReadSingle();
                message.DefendZ = reader.ReadSingle();
                message.AttackFromName = reader.ReadString(CommanderFocusState.MaxFaction);
                message.DefendName = reader.ReadString(CommanderFocusState.MaxFaction);
            }


            int prepCount = reader.ReadByte();
            if (prepCount > CommanderFocusState.MaxPrep) prepCount = CommanderFocusState.MaxPrep;
            message.Preparation = new CommanderPrepMessage[prepCount];
            for (int i = 0; i < prepCount; i++)
            {
                var prep = new CommanderPrepMessage();
                prep.Kind = reader.ReadByte();
                prep.X = reader.ReadSingle();
                prep.Z = reader.ReadSingle();
                prep.Radius = reader.ReadSingle();
                prep.UnitId = reader.ReadUInt32();
                prep.Code = reader.ReadString(CommanderFocusState.MaxCode);
                prep.Label = reader.ReadString(CommanderFocusState.MaxSubtaskLabel);
                message.Preparation[i] = prep;
            }

            int count = reader.ReadByte();
            if (count > CommanderFocusState.MaxSubtasks) count = CommanderFocusState.MaxSubtasks;
            message.Subtasks = new CommanderSubtaskMessage[count];
            for (int i = 0; i < count; i++)
            {
                var subtask = new CommanderSubtaskMessage();
                subtask.Kind = reader.ReadByte();
                subtask.X = reader.ReadSingle();
                subtask.Z = reader.ReadSingle();
                subtask.Radius = reader.ReadSingle();
                subtask.UnitId = reader.ReadUInt32();
                subtask.Code = reader.ReadString(CommanderFocusState.MaxCode);
                subtask.Label = reader.ReadString(CommanderFocusState.MaxSubtaskLabel);
                message.Subtasks[i] = subtask;
            }

            return message;
        }

        private static void OnFocus(INetworkPlayer player, CommanderFocusMessage message)
        {
            if (message.Protocol != CommanderFocusState.CurrentProtocol) return;

            string faction = CommanderText.Clamp(message.Faction, CommanderFocusState.MaxFaction);
            if (faction.Length == 0) return;

            if (message.Revision <= 0)
            {
                CommanderService.ClearReceived(faction);
                return;
            }

            var state = new CommanderFocusState();
            state.Protocol = message.Protocol;
            state.Kind = (FocusKind)message.Kind;
            state.Revision = message.Revision;
            state.X = message.X;
            state.Y = message.Y;
            state.Z = message.Z;
            state.Radius = message.Radius;
            state.UnitId = message.UnitId;
            state.Faction = faction;
            state.Label = message.Label ?? string.Empty;
            state.Reason = message.Reason ?? string.Empty;
            if (message.Subtasks != null)
            {
                for (int i = 0; i < message.Subtasks.Length && state.Subtasks.Count < CommanderFocusState.MaxSubtasks; i++)
                {
                    CommanderSubtaskMessage wire = message.Subtasks[i];
                    var subtask = new CommanderSubtaskState();
                    subtask.Kind = (SubtaskKind)wire.Kind;
                    subtask.X = wire.X;
                    subtask.Z = wire.Z;
                    subtask.Radius = wire.Radius;
                    subtask.UnitId = wire.UnitId;
                    subtask.Code = wire.Code ?? string.Empty;
                    subtask.Label = wire.Label ?? string.Empty;
                    state.Subtasks.Add(subtask);
                }
            }

            state.StrategicReached = message.StrategicReached != 0;
            if (message.HasPlan != 0)
            {
                string attackName = CommanderText.Clamp(message.AttackFromName, CommanderFocusState.MaxFaction);
                string defendName = CommanderText.Clamp(message.DefendName, CommanderFocusState.MaxFaction);
                var plan = new CommanderPlanState();
                plan.AttackFromX = message.AttackX;
                plan.AttackFromZ = message.AttackZ;
                plan.DefendX = message.DefendX;
                plan.DefendZ = message.DefendZ;
                plan.AttackFromName = attackName;
                plan.DefendName = defendName;
                state.Plan = plan;
            }

            if (message.Preparation != null)
            {
                for (int i = 0; i < message.Preparation.Length && state.Preparation.Count < CommanderFocusState.MaxPrep; i++)
                {
                    CommanderPrepMessage wire = message.Preparation[i];
                    var prep = new CommanderPrepState();
                    prep.Kind = (PrepKind)wire.Kind;
                    prep.X = wire.X;
                    prep.Z = wire.Z;
                    prep.Radius = wire.Radius;
                    prep.UnitId = wire.UnitId;
                    prep.Code = wire.Code ?? string.Empty;
                    prep.Label = wire.Label ?? string.Empty;
                    state.Preparation.Add(prep);
                }
            }

            string error;
            if (!CommanderFocusState.TryValidate(state, out error))
            {
                Debug.LogWarning("[NoCampaign] Dropped an invalid commander focus (" + error + ").");
                return;
            }

            CommanderService.ApplyReceived(state);
        }

        private static void SetWriter<T>(Action<NetworkWriter, T> write)
        {
            PropertyInfo property = typeof(Writer<T>).GetProperty("Write", BindingFlags.Public | BindingFlags.Static);
            MethodInfo setter = property == null ? null : property.GetSetMethod(true);
            if (setter == null) throw new MissingMethodException("Writer<" + typeof(T).Name + ">.Write");
            setter.Invoke(null, new object[] { write });
        }

        private static void SetReader<T>(Func<NetworkReader, T> read)
        {
            PropertyInfo property = typeof(Reader<T>).GetProperty("Read", BindingFlags.Public | BindingFlags.Static);
            MethodInfo setter = property == null ? null : property.GetSetMethod(true);
            if (setter == null) throw new MissingMethodException("Reader<" + typeof(T).Name + ">.Read");
            setter.Invoke(null, new object[] { read });
        }
    }
}
