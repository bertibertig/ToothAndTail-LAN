using System;
using System.Collections.Generic;
using System.Text;
using Armada;
using Armada.Network;
using Microsoft.Xna.Framework;

namespace TTLan
{
    /// <summary>A local LAN user (replaces GalaxyManager.SUser).</summary>
    internal sealed class LanUser : User
    {
        public bool InUse = true;
        public PlayerIndex Index;
        public ulong OnlineId;
        public int OfflineId;
        public string UserName;

        public bool IsReleased => !InUse;
        public PlayerIndex PlayerIndex => Index;
        public int OfflineHandle => OfflineId;
        public ulong OnlineHandle => OnlineId;
        public string Name => UserName;
        public bool AllowOnline => InUse;
        public bool LoggedInToRemoteService => InUse;

        public ulong Handle(IdType type)
        {
            switch (type)
            {
                case IdType.Offline:
                    return (ulong)OfflineId;
                case IdType.Online:
                    return OnlineId;
                default:
                    return 0uL;
            }
        }

        public override string ToString() => UserName;
    }

    /// <summary>
    /// Platform manager for LAN mode. Derives from GalaxyManager because some game code casts
    /// PlatformManager.Use to GalaxyManager. Galaxy is still initialised (offline) for local stats,
    /// but identity, "online" state and P2P packets are provided by the LAN layer.
    /// </summary>
    public class LanPlatformManager : GalaxyManager
    {
        private float _time;

        public LanPlatformManager(GameWrapper game)
            : base(game)
        {
        }

        public override void Init()
        {
            try
            {
                base.Init();
            }
            catch (Exception e)
            {
                Log.Warn("Galaxy-Init fehlgeschlagen (fuer LAN egal): {0}", e.Message);
            }
            // _apiOk keeps reflecting the real Galaxy sign-in (stats/leaderboards check it).
            // LAN "online" availability is provided via the ServiceInUse hook instead.
            _hasInternet = true;
            LanMatchmaking.LocalId = LanIds.NewUserId();
            LanMatchmaking.LocalName = LanConfig.PlayerName;
            Log.Info("Lokale LAN-ID {0}", LanMatchmaking.LocalId);
        }

        /// <summary>Called instead of GalaxyManager.OnOperationalStateChanged.</summary>
        internal void OnGalaxyStateChanged(bool signedIn, bool loggedOn)
        {
            _apiOk = signedIn;
            if (loggedOn)
            {
                try
                {
                    Galaxy.Api.GalaxyInstance.Stats().RequestUserStatsAndAchievements();
                    PlatformLeaderboard.FindLeaderboards();
                }
                catch (Exception e)
                {
                    Log.Warn("Galaxy-Stats: {0}", e.Message);
                }
            }
        }

        public override User AquireLocalUser(PlayerIndex index)
        {
            int count = _users.All.Count;
            var user = new LanUser
            {
                Index = index,
                OnlineId = LanMatchmaking.LocalId,
                UserName = count == 0 ? LanMatchmaking.LocalName : $"{LanMatchmaking.LocalName} {count + 1}",
            };
            user.OfflineId = user.OnlineId.GetHashCode() ^ index.GetHashCode();
            _users.All.Add(user);
            return user;
        }

        public override void ClearActiveUser(object sender)
        {
            base.SetActiveUser(-1, sender);
            foreach (User u in _users.All)
            {
                if (u is LanUser lu)
                {
                    lu.InUse = false;
                }
            }
            _users.All.Clear();
        }

        public override float ElapsedSinceRealtimeMultiplayerUsed(User user)
        {
            return 42f;
        }

        public override void PrintUsers()
        {
            var sb = new StringBuilder();
            sb.AppendFormat("LAN Users({0})\n", _users.All.Count);
            foreach (User u in _users.All)
            {
                sb.AppendFormat("   {0} idx={1} online={2} offline={3}\n", u.Name, u.PlayerIndex, u.OnlineHandle, u.OfflineHandle);
            }
            Console.WriteLine(sb);
        }

        public override string GetKnownPlayerName(NetPlayerId netPlayerId)
        {
            return LanMatchmaking.GetKnownName(netPlayerId.Handle) ?? "";
        }

        public override void Update(float elapsedTime)
        {
            _time += elapsedTime;
            try
            {
                base.Update(elapsedTime);
            }
            catch (Exception e)
            {
                // Galaxy.ProcessData may fail when Galaxy is unavailable; keep the game's own async work running.
                try
                {
                    AsyncOperationManager.Use.Update();
                }
                catch (Exception)
                {
                }
                if (_time > 5f)
                {
                    _time = 0f;
                    Log.Warn("Galaxy-Update: {0}", e.Message);
                }
            }
            LanMatchmaking.Pump();
        }

        public override bool GetIncomingPacket(out NetPlayerId from, out uint msgSize, out byte[] msg)
        {
            if (LanMatchmaking.TryReceivePacket(out ulong sender, out msg))
            {
                from = NetPlayerId.Online(sender);
                msgSize = (uint)msg.Length;
                return true;
            }
            from = NetPlayerId.Nil;
            msgSize = 0u;
            msg = null;
            return false;
        }

        public override void SendMessage(PlayerId identity, byte[] bytes, int numBytes, bool reliable = false)
        {
            LanMatchmaking.SendPacket(identity.NetId.Handle, bytes, numBytes);
        }

        public override void TryEnterOnline(User user, Action<TryEnterOnlineResult> callback)
        {
            callback(new TryEnterOnlineResult { Success = user != null });
        }

        public override uint GetPlatformTime()
        {
            return (uint)DateTime.UtcNow.Subtract(new DateTime(1970, 1, 1)).TotalSeconds;
        }

        public override void SetPlayedWith(List<Player> players)
        {
        }

        public override void Dispose()
        {
            try
            {
                LanMatchmaking.Shutdown();
            }
            catch (Exception)
            {
            }
            try
            {
                base.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
