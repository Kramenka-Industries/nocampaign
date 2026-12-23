using NuclearOption.SavedMission;
using UnityEngine;

// The commander's per-frame driver, a persistent object created by the plugin. It only ticks the service and
// delegates real work to timers, the network layer and the overlay, so its cost is a few null checks a frame.
namespace NoCampaign.Commander
{
    internal sealed class CommanderRunner : MonoBehaviour
    {
        private readonly FocusOverlay _overlay = new FocusOverlay();
        private readonly FocusHudCallout _callout = new FocusHudCallout();
        private readonly CommanderDebugView _debugView = new CommanderDebugView();
        private bool _server;
        private bool _wasActive;
        private bool _wasRunning;
        private Mission _clientMission;

        private void Awake()
        {
            CommanderService.DisplayChanged += OnDisplayChanged;
        }

        private void OnDestroy()
        {
            CommanderService.DisplayChanged -= OnDisplayChanged;
            _callout.Reset();
            _debugView.Reset();
        }

        private void OnDisplayChanged()
        {
            _overlay.Refresh();
        }

        private void Update()
        {
            CommanderConfig config = CommanderService.Config;
            if (config == null) return;

            if (!config.Enabled.Value)
            {
                if (_wasActive)
                {
                    _wasActive = false;
                    _wasRunning = false;
                    CommanderService.Reset();
                    CommanderHandshake.Reset();
                    _overlay.Refresh();
                }

                return;
            }

            _wasActive = true;
            _server = false;

            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            bool running = manager != null && MissionManager.IsRunning && MissionManager.CurrentMission != null;

            if (!running)
            {
                if (_wasRunning)
                {
                    _wasRunning = false;
                    _clientMission = null;
                    CommanderService.Reset();
                    CommanderHandshake.Reset();
                    _overlay.Refresh();
                }

                return;
            }

            _wasRunning = true;
            _server = manager.IsServer;
            if (manager.IsServer)
            {
                CommanderService.ServerTick(Time.timeSinceLevelLoad);
            }
            else
            {
                // A client only displays what the server sent; a mission change drops the previous one.
                Mission current = MissionManager.CurrentMission;
                if (!ReferenceEquals(current, _clientMission))
                {
                    _clientMission = current;
                    CommanderService.Reset();
                }
            }

            // Follows the local player joining or leaving a faction: spectators show every faction, a member one.
            CommanderService.TickDisplay(manager.IsServer);

            CommanderHandshake.Tick();
            CommanderNet.Tick();
            _overlay.Update();
            _callout.Update();
        }

        /// <summary>The on-screen debug list (per-client setting), drawn by IMGUI.</summary>
        private void OnGUI()
        {
            if (!_wasRunning || CommanderService.Config == null) return;
            try
            {
                _debugView.Draw(_server);
            }
            catch (System.Exception)
            {
                // IMGUI errors must never break the game loop; the view is a diagnostic only.
            }
        }

    }
}
