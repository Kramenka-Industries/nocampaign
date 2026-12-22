using System;
using System.Collections.Generic;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using Mirage;
using UnityEngine;

// Tells the server which clients run this mod, without ever sending a custom message to a client that cannot
// read it. The server registers a chat command; the game syncs its descriptor to every client in
// ChatCommandManager.modServerCommandDescriptors. A modded client that sees the descriptor runs the command,
// which resolves locally and only reaches a server that advertised it. See docs/DECISIONS.md D-010.
namespace NoCampaign.Commander
{
    internal static class CommanderHandshake
    {
        public const string CommandName = "nocampaign";

        internal sealed class Peer
        {
            public INetworkPlayer Player;
            public FactionHQ Hq;
            public byte Protocol;
        }

        private static readonly List<Peer> peers = new List<Peer>();
        private static bool registered;
        private static bool helloSent;
        private static Mission helloMission;
        private static bool loggedFailure;

        /// <summary>The modded clients on this server, each with the faction whose focus it should be sent.</summary>
        public static IList<Peer> Peers
        {
            get { return peers; }
        }

        /// <summary>Registers the server chat command once at plugin load, before any session starts.</summary>
        public static void RegisterCommand()
        {
            if (registered) return;
            try
            {
                var arguments = new[] { new ChatCommandArgument("protocol", ChatArgumentType.Int, true) };
                registered = ChatCommands.RegisterServerCommand(CommandName, "Dynamic Campaign focus sync", OnCommand,
                    arguments, PermissionLevel.Player, null);
                if (!registered)
                {
                    Debug.LogWarning("[NoCampaign] Chat command '/" + CommandName + "' is already taken: focus sync to clients is off.");
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Commander focus handshake unavailable: " + exception.Message);
            }
        }

        /// <summary>Server side: prunes peers when the session ends. Client side: sends the one hello per mission.</summary>
        public static void Tick()
        {
            if (!CommanderService.Active) return;
            if (!NetworkManagerNuclearOption.IsLoaded) return;

            NetworkManagerNuclearOption manager;
            try
            {
                manager = NetworkManagerNuclearOption.i;
            }
            catch (Exception)
            {
                return;
            }

            if (manager == null) return;

            if (manager.Server != null && !manager.Server.Active && peers.Count > 0)
            {
                peers.Clear();
            }

            if (manager.Client == null || !manager.Client.Active)
            {
                helloSent = false;
                helloMission = null;
                return;
            }

            // A host player is sent its focus by the service directly, so it never needs the round trip.
            if (manager.Server != null && manager.Server.Active) return;

            if (!registered) return;

            Mission mission = MissionManager.CurrentMission;
            if (!ReferenceEquals(mission, helloMission))
            {
                helloMission = mission;
                helloSent = false;
            }

            if (helloSent || mission == null || !MissionManager.IsRunning) return;

            try
            {
                ChatCommandManager chat = NetworkSceneSingleton<ChatCommandManager>.i;
                if (chat == null) return;
                ChatCommandDescriptor descriptor;
                if (!chat.TryGetServerCommandDescriptor(CommandName, out descriptor)) return;

                helloSent = true;
                chat.ExecuteCommandLocal(CommandName, CommanderFocusState.CurrentProtocol.ToString());
            }
            catch (Exception exception)
            {
                if (!loggedFailure)
                {
                    loggedFailure = true;
                    Debug.LogWarning("[NoCampaign] Commander hello failed: " + exception.Message);
                }
            }
        }

        private static ChatCommandResult OnCommand(ChatCommandRequest request)
        {
            try
            {
                if (request == null || !request.IsServer) return ChatCommandResult.Ok();

                byte protocol = CommanderFocusState.CurrentProtocol;
                int value;
                string error;
                if (request.Args != null && request.Args.Count > 0 &&
                    request.TryGetInt(0, out value, out error) && value > 0 && value <= 255)
                {
                    protocol = (byte)value;
                }

                Player player = request.Sender.GetInternalPlayer();
                if (player == null) return ChatCommandResult.Ok();

                INetworkPlayer owner = player.Owner;
                if (owner == null) return ChatCommandResult.Ok();

                Peer peer = Record(owner, player.HQ, protocol);
                if (CommanderService.DebugLogging)
                {
                    Debug.Log("[NoCampaign] Commander focus sync peer registered: " + player.SteamID + " protocol " + protocol + ".");
                }

                CommanderNet.SendCurrentTo(peer);
            }
            catch (Exception exception)
            {
                if (!loggedFailure)
                {
                    loggedFailure = true;
                    Debug.LogWarning("[NoCampaign] Commander handshake handler failed: " + exception.Message);
                }
            }

            return ChatCommandResult.Ok();
        }

        private static Peer Record(INetworkPlayer owner, FactionHQ hq, byte protocol)
        {
            for (int i = 0; i < peers.Count; i++)
            {
                if (ReferenceEquals(peers[i].Player, owner))
                {
                    peers[i].Hq = hq;
                    peers[i].Protocol = protocol;
                    return peers[i];
                }
            }

            var peer = new Peer();
            peer.Player = owner;
            peer.Hq = hq;
            peer.Protocol = protocol;
            peers.Add(peer);
            return peer;
        }

        /// <summary>Drops every registered peer. Called when the mission changes.</summary>
        public static void Reset()
        {
            peers.Clear();
            helloSent = false;
            helloMission = null;
        }
    }
}
