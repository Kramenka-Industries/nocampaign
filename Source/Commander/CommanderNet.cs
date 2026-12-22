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

    /// <summary>One faction's focus, or a clear for that faction when <see cref="Revision"/> is 0.</summary>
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
