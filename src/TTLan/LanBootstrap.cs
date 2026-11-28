using System;
using Armada;
using Armada.Network;

namespace TTLan
{
    /// <summary>
    /// Entry point called by the patched ToothAndTail.exe (see TTLan.Patcher).
    /// The patcher replaces "new GalaxyManager(this)" in GameWrapper..ctor with CreatePlatformManager(this)
    /// and prefixes PlatformMatchmaking / some GalaxyManager methods with "if (LanBootstrap.Active) ...".
    /// </summary>
    public static class LanBootstrap
    {
        public static bool Active { get; private set; }

        public static GalaxyManager CreatePlatformManager(GameWrapper game)
        {
            try
            {
                LanConfig.Load();
            }
            catch (Exception e)
            {
                Console.WriteLine("[TTLan] config error: " + e);
            }
            Log.Init(LanConfig.GameDirectory);
            if (!LanConfig.Enabled)
            {
                Log.Info("LAN-Modus deaktiviert (TTLan.ini Enabled=false) - nutze GOG Galaxy.");
                return new GalaxyManager(game);
            }
            Active = true;
            Log.Info("LAN-Modus aktiv. Name='{0}', Port={1}, DiscoveryPort={2}, Hosts=[{3}]",
                LanConfig.PlayerName, LanConfig.Port, LanConfig.DiscoveryPort, string.Join(",", LanConfig.Hosts));
            return new LanPlatformManager(game);
        }

        // ---- small hooks used for prefix patches that only need a constant ----

        /// <summary>
        /// Prefix for GalaxyManager.OnOperationalStateChanged: Galaxy must not switch our LAN service state
        /// to NoService, but its sign-in state still drives local stats/leaderboards.
        /// </summary>
        public static void GalaxyStateChanged(GalaxyManager self, bool signedIn, bool loggedOn)
        {
            (self as LanPlatformManager)?.OnGalaxyStateChanged(signedIn, loggedOn);
        }

        /// <summary>Prefix for PlatformManager.get_ServiceInUse: LAN does not need a Galaxy sign-in.</summary>
        public static bool ServiceInUse(PlatformManager self)
        {
            return self.ServiceState == ServiceState.Using;
        }

        /// <summary>Prefix for LobbyManager.LeaveAllLobbies: the original skips everything without Galaxy sign-in.</summary>
        public static void LeaveAllLobbies(LobbyManager self)
        {
            foreach (LobbyInterface lobby in self.LobbyInterfaces.Values)
            {
                lobby.LeaveLobby();
            }
            self.ResetCustomLobbyMC();
            self.ResetArenaMC();
        }

        /// <summary>Prefix for OnlineLobby.InviteFriend: there are no Galaxy friends in LAN mode.</summary>
        public static void InviteFriend(OnlineLobby self)
        {
            Log.Info("Einladen ist im LAN-Modus nicht verfuegbar - Mitspieler finden die Lobby ueber 'Benutzerdefiniert'.");
        }

        /// <summary>Prefix for OnlineLobby.get_SupportsInvites: hide the invite button.</summary>
        public static bool SupportsInvites(OnlineLobby self)
        {
            return false;
        }
    }
}
