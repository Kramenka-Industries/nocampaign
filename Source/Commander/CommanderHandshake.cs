using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

// Tells the server which clients run this mod, without ever sending a custom message to a client that cannot
// read it. The server registers a chat command; the game syncs its descriptor to every client in
// ChatCommandManager.modServerCommandDescriptors. Seeing that descriptor is the client's proof the server runs
// the mod. A modded client then sends one CommanderHelloMessage to the server, which is safe for spectators
// too: the chat command path itself disconnects any sender without a normal Player, so it is not used for the
// announcement. See docs/DECISIONS.md D-010 and D-014.
namespace NoCampaign.Commander
{
    internal static class CommanderHandshake
    {
        public const string CommandName = "nocampaign";

        internal sealed class Peer
        {
            public INetworkPlayer Player;
            public byte Protocol;
        }

        private static readonly List<Peer> peers = new List<Peer>();
        private static bool registered;
        private static bool helloSent;
        private static Mission helloMission;
        private static bool loggedFailure;
        private static bool serverHandlerRegistered;
        private static NetworkManagerNuclearOption manager;

        /// <summary>The modded clients on this server. Faction is read from the connection when sending.</summary>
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
                registered = ChatCommands.RegisterServerCommand(CommandName, "Dynamic Campaign focus sync (automatic)", OnCommand,
                    null, PermissionLevel.Player, null);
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

        /// <summary>Server: installs the hello handler per session. Client: sends the one hello per mission.</summary>
        public static void Tick()
        {
            if (!CommanderService.Active) return;
            if (!ResolveManager()) return;

            if (manager.Server != null)
            {
                if (manager.Server.Active)
                {
                    if (!serverHandlerRegistered)
                    {
                        serverHandlerRegistered = CommanderNet.EnsureServerHelloHandler(manager.Server.MessageHandler);
                    }
                }
                else
                {
                    serverHandlerRegistered = false;
                    if (peers.Count > 0) peers.Clear();
                }
            }

            if (manager.Client == null || !manager.Client.Active)
            {
                helloSent = false;
                helloMission = null;
                return;
            }

            // A host player is sent its focus directly by the service, so it never needs the round trip.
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

                INetworkPlayer server = manager.Client.Player;
                if (server == null || !server.IsConnected) return;

                helloSent = true;
                server.Send(new CommanderHelloMessage { Protocol = CommanderFocusState.CurrentProtocol }, Channel.Reliable);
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

        /// <summary>Server side: a modded client said it can receive focus updates.</summary>
        public static void OnHello(INetworkPlayer player, CommanderHelloMessage message)
        {
            try
            {
                if (player == null || !CommanderService.Active) return;
                if (message.Protocol != CommanderFocusState.CurrentProtocol) return;

                Peer peer = Record(player, message.Protocol);
                if (CommanderService.DebugLogging)
                {
                    FactionHQ hq = CommanderNet.PeerHq(player);
                    Debug.Log("[NoCampaign] Commander focus sync peer registered: " + player +
                        " (" + (hq != null ? hq.faction.factionName : "spectator") + ", protocol " + message.Protocol + ").");
                }

                CommanderNet.SendCurrentTo(peer);
            }
            catch (Exception exception)
            {
                LogOnce("Commander handshake handler failed", exception);
            }
        }

        /// <summary>A player ran the command by hand: same as a hello, at the current protocol.</summary>
        private static ChatCommandResult OnCommand(ChatCommandRequest request)
        {
            try
            {
                if (request != null && request.IsServer)
                {
                    Player player = request.Sender.GetInternalPlayer();
                    INetworkPlayer owner = player != null ? player.Owner : null;
                    if (owner != null)
                    {
                        Peer peer = Record(owner, CommanderFocusState.CurrentProtocol);
                        CommanderNet.SendCurrentTo(peer);
                    }
                }
            }
            catch (Exception exception)
            {
                LogOnce("Commander handshake command failed", exception);
            }

            return ChatCommandResult.Ok();
        }

        private static Peer Record(INetworkPlayer owner, byte protocol)
        {
            for (int i = 0; i < peers.Count; i++)
            {
                if (ReferenceEquals(peers[i].Player, owner))
                {
                    peers[i].Protocol = protocol;
                    return peers[i];
                }
            }

            var peer = new Peer();
            peer.Player = owner;
            peer.Protocol = protocol;
            peers.Add(peer);
            return peer;
        }

        /// <summary>Drops every registered peer and the session handler state. Called on plugin teardown.</summary>
        public static void Reset()
        {
            peers.Clear();
            helloSent = false;
            helloMission = null;
            serverHandlerRegistered = false;
            manager = null;
        }

        private static bool ResolveManager()
        {
            if (manager != null) return true;
            if (!NetworkManagerNuclearOption.IsLoaded) return false;
            try
            {
                manager = NetworkManagerNuclearOption.i;
            }
            catch (Exception)
            {
                return false;
            }

            return manager != null;
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (loggedFailure) return;
            loggedFailure = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
