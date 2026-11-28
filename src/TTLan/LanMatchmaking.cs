using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Armada;
using Armada.Network;
using ArmadaData;

namespace TTLan
{
    /// <summary>
    /// LAN replacement for Armada.Network.PlatformMatchmaking (GOG Galaxy lobbies).
    ///
    /// Every public static method with the same signature as one in PlatformMatchmaking is called
    /// instead of the original when LAN mode is active (prefix patch, see TTLan.Patcher).
    ///
    /// Topology: the lobby owner hosts a TCP server; every member connects to it (star).
    /// The host owns the lobby key/value store (Galaxy semantics: only the owner writes lobby data),
    /// relays chat and P2P game packets between members. Lobbies are found via UDP broadcast.
    /// All game-facing callbacks run on the game's main thread (Pump, called every frame).
    /// </summary>
    public static class LanMatchmaking
    {
        public static ulong LocalId;
        public static string LocalName = "LAN";

        private sealed class Member
        {
            public ulong Id;
            public string Name;
            public readonly Dictionary<string, string> Data = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private sealed class Lobby
        {
            public ulong Id;
            public ulong Owner;
            public uint Max = 8;
            public bool Joinable = true;
            public bool Public = true;
            public readonly List<Member> Members = new List<Member>();
            public readonly Dictionary<string, string> Data = new Dictionary<string, string>(StringComparer.Ordinal);

            public Member Find(ulong id) => Members.FirstOrDefault(m => m.Id == id);
        }

        private sealed class Ad
        {
            public ulong LobbyId;
            public ulong Owner;
            public IPEndPoint Endpoint;
            public int NumMembers;
            public uint Max;
            public bool Joinable;
            public bool Public;
            public Dictionary<string, string> Data;
        }

        private static readonly List<IPlatformMatchmakingListener> Listeners = new List<IPlatformMatchmakingListener>();
        private static readonly ConcurrentQueue<Action> MainQueue = new ConcurrentQueue<Action>();
        private static readonly ConcurrentQueue<KeyValuePair<ulong, byte[]>> Packets = new ConcurrentQueue<KeyValuePair<ulong, byte[]>>();
        private static readonly ConcurrentDictionary<ulong, Conn> Peers = new ConcurrentDictionary<ulong, Conn>();
        private static readonly Dictionary<ulong, Ad> Ads = new Dictionary<ulong, Ad>();
        private static readonly List<KeyValuePair<string, string>> PendingLobbyData = new List<KeyValuePair<string, string>>();

        private static Lobby _lobby;
        private static bool _isHost;
        private static volatile Conn _hostConn;
        private static TcpListener _listener;
        private static int _hostPort;
        private static Socket _discovery;
        private static volatile byte[] _adBytes;
        private static bool _pendingMeta;
        private static bool _localDataDirty;
        private static bool _adDirty;
        private static int _joinGeneration;
        private static ulong _joiningLobby;

        // =====================================================================================
        //  PlatformMatchmaking replacements (same names and signatures!)
        // =====================================================================================

        public static void Init()
        {
            Log.Info("LanMatchmaking.Init");
        }

        public static void Update()
        {
            // the game never calls PlatformMatchmaking.Update; we are pumped by LanPlatformManager.Update
        }

        public static void RegisterListener(IPlatformMatchmakingListener listener)
        {
            lock (Listeners)
            {
                if (!Listeners.Contains(listener))
                {
                    Listeners.Add(listener);
                }
            }
        }

        public static void UnregisterListener(IPlatformMatchmakingListener listener)
        {
            lock (Listeners)
            {
                Listeners.Remove(listener);
            }
        }

        public static void SubmitSearch(FilterMatchOptions options)
        {
            List<IPEndPoint> targets = BuildDiscoveryTargets();
            Log.Info("Suche LAN-Lobbys ({0} Ziele) ...", targets.Count);
            var t = new Thread(() =>
            {
                List<Ad> found = RunDiscovery(targets);
                MainQueue.Enqueue(() => FinishSearch(found, options));
            })
            {
                IsBackground = true,
                Name = "TTLan search",
            };
            t.Start();
        }

        public static void SendLobbyChatMsg(LobbyId lobbyid, PlayerId pid, byte[] encodedString, int length)
        {
            if (!InLobby(lobbyid) || encodedString == null)
            {
                return;
            }
            string text = Encoding.Unicode.GetString(encodedString).TrimEnd('\0');
            Conn host = _hostConn;
            if (host != null)
            {
                host.Send(MsgType.Chat, Wire.Build(w => w.Write(text)));
            }
            else
            {
                HostBroadcastChat(LocalId, text);
            }
        }

        public static string GetLobbyMemberData(LobbyId lobbyid, PlayerId playerid, LobbyHashKeys key)
        {
            if (!InLobby(lobbyid))
            {
                return "";
            }
            Member m = _lobby.Find(playerid.NetId.Handle);
            if (m != null && m.Data.TryGetValue(key.ToIntStringCached(), out string v))
            {
                return v;
            }
            return "";
        }

        public static string GetLobbyData(LobbyId lobbyid, LobbyHashKeys key)
        {
            return GetRaw(lobbyid, key.ToIntStringCached());
        }

        public static string GetListLobbyData(LobbyId lobbyid, LobbyHashKeys key)
        {
            return GetRaw(lobbyid, key.ToIntStringCached());
        }

        public static void SetLobbyData(LobbyId lobbyid, LobbyHashKeys key, string value)
        {
            SetRaw(lobbyid, key.ToIntStringCached(), value);
        }

        public static string GetPlayerData(LobbyId lobbyid, PlayerId id, LobbyHashKeys key)
        {
            return GetRaw(lobbyid, LobbyInterface.FormatPlayerDataKey(id, key));
        }

        public static void SetPlayerData(LobbyId lobbyid, PlayerId id, LobbyHashKeys key, string value)
        {
            SetRaw(lobbyid, LobbyInterface.FormatPlayerDataKey(id, key), value);
        }

        public static void RemovePlayerData(LobbyId lobbyid, PlayerId id)
        {
            // Galaxy implementation is a no-op as well
        }

        public static void SetLobbyMemberData(LobbyId lobbyId, LobbyHashKeys key, string value)
        {
            if (!InLobby(lobbyId))
            {
                return;
            }
            Member me = _lobby.Find(LocalId);
            if (me == null)
            {
                return;
            }
            var pair = new KeyValuePair<string, string>(key.ToIntStringCached(), value ?? "");
            me.Data[pair.Key] = pair.Value;
            _localDataDirty = true;
            byte[] payload = Wire.Build(w =>
            {
                w.Write(LocalId);
                Wire.WriteDict(w, new[] { pair });
            });
            Conn host = _hostConn;
            if (host != null)
            {
                host.Send(MsgType.MemberData, payload);
            }
            else if (_isHost)
            {
                BroadcastToPeers(MsgType.MemberData, payload, except: 0);
            }
        }

        public static int GetNumLobbyMembers(LobbyId lobbyId)
        {
            if (InLobby(lobbyId))
            {
                return _lobby.Members.Count;
            }
            return Ads.TryGetValue(lobbyId.Handle, out Ad ad) ? ad.NumMembers : 0;
        }

        public static int GetLobbyMemberLimit(LobbyId lobbyId)
        {
            if (InLobby(lobbyId))
            {
                return (int)_lobby.Max;
            }
            return Ads.TryGetValue(lobbyId.Handle, out Ad ad) ? (int)ad.Max : 0;
        }

        public static NetPlayerId GetLobbyMemberByIndex(LobbyId lobbyId, int index)
        {
            if (InLobby(lobbyId) && index >= 0 && index < _lobby.Members.Count)
            {
                return NetPlayerId.Online(_lobby.Members[index].Id);
            }
            return NetPlayerId.Online(0uL);
        }

        public static NetPlayerId GetLobbyOwner(LobbyId lobbyId)
        {
            if (InLobby(lobbyId))
            {
                return NetPlayerId.Online(_lobby.Owner);
            }
            return NetPlayerId.Online(Ads.TryGetValue(lobbyId.Handle, out Ad ad) ? ad.Owner : 0uL);
        }

        public static string GetLobbyMemberName(LobbyId lobbyId, int index)
        {
            if (InLobby(lobbyId) && index >= 0 && index < _lobby.Members.Count)
            {
                return _lobby.Members[index].Name;
            }
            return "<unknown>";
        }

        public static void SetLobbyAccess(LobbyId lobbyid, bool ispublic)
        {
            if (InLobby(lobbyid) && _lobby.Owner == LocalId)
            {
                _lobby.Public = ispublic;
                _pendingMeta = true;
                _adDirty = true;
            }
        }

        public static void SubmitCreate(bool isPrivate, uint max_lobby_members, bool isArena)
        {
            LeaveCurrent();
            TcpListener listener = null;
            int port = 0;
            for (int p = LanConfig.Port; p < LanConfig.Port + 10; p++)
            {
                try
                {
                    listener = new TcpListener(IPAddress.Any, p);
                    listener.Start();
                    port = p;
                    break;
                }
                catch (SocketException)
                {
                    listener = null;
                }
            }
            if (listener == null)
            {
                Log.Error("Kein freier TCP-Port ab {0} - Lobby kann nicht erstellt werden.", LanConfig.Port);
                MainQueue.Enqueue(() => ForEachListener(l => l.HandleLobbyCreated(LobbyId.Nil, false, "LAN: kein freier Port")));
                return;
            }

            _listener = listener;
            _hostPort = port;
            _isHost = true;
            _lobby = new Lobby
            {
                Id = LanIds.NewLobbyId(),
                Owner = LocalId,
                Max = max_lobby_members == 0 ? 8u : max_lobby_members,
                Public = !isPrivate,
            };
            _lobby.Members.Add(new Member { Id = LocalId, Name = LocalName });
            StartAcceptLoop(listener);
            StartDiscoveryResponder();
            _adDirty = true;
            Log.Info("Lobby {0} erstellt, TCP-Port {1}, max {2} Mitglieder", _lobby.Id, port, _lobby.Max);

            var lobbyId = new LobbyId(_lobby.Id);
            MainQueue.Enqueue(() =>
            {
                ForEachListener(l => l.HandleLobbyCreated(lobbyId, true, "LOBBY_CREATE_RESULT_SUCCESS"));
                FireEntered(lobbyId, LobbyEnteredResponse.Success, null);
            });
        }

        public static void SubmitJoin(LobbyId lobbyid)
        {
            if (_lobby != null && _lobby.Id == lobbyid.Handle)
            {
                return;
            }
            LeaveCurrent();
            if (!Ads.TryGetValue(lobbyid.Handle, out Ad ad))
            {
                Log.Warn("Lobby {0} unbekannt (nicht in der Suche gefunden).", lobbyid);
                MainQueue.Enqueue(() => FireEntered(lobbyid, LobbyEnteredResponse.LobbyDoesNotExist, null));
                return;
            }
            int generation = ++_joinGeneration;
            _joiningLobby = ad.LobbyId;
            IPEndPoint ep = ad.Endpoint;
            ulong owner = ad.Owner;
            Log.Info("Verbinde zu Lobby {0} bei {1} ...", ad.LobbyId, ep);
            var t = new Thread(() =>
            {
                Conn conn = null;
                string error = null;
                try
                {
                    var tcp = new TcpClient(AddressFamily.InterNetwork);
                    IAsyncResult ar = tcp.BeginConnect(ep.Address, ep.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
                    {
                        tcp.Close();
                        throw new TimeoutException("Zeitueberschreitung");
                    }
                    tcp.EndConnect(ar);
                    conn = new Conn(tcp) { PeerId = owner };
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
                MainQueue.Enqueue(() =>
                {
                    if (generation != _joinGeneration)
                    {
                        conn?.Close();
                        return;
                    }
                    if (conn == null)
                    {
                        Log.Warn("Verbindung zu {0} fehlgeschlagen: {1}", ep, error);
                        _joiningLobby = 0;
                        FireEntered(lobbyid, LobbyEnteredResponse.LobbyDoesNotExist, null);
                        return;
                    }
                    _hostConn = conn;
                    conn.StartReader(ClientOnMessage, ClientOnClosed);
                    conn.Send(MsgType.Hello, Wire.Build(w =>
                    {
                        w.Write(LocalId);
                        w.Write(LocalName);
                        w.Write(GameWrapper.VersionHash ?? "");
                    }));
                });
            })
            {
                IsBackground = true,
                Name = "TTLan connect",
            };
            t.Start();
        }

        public static void SetJoinable(LobbyId lobbyid, bool joinable)
        {
            if (InLobby(lobbyid) && _lobby.Owner == LocalId)
            {
                _lobby.Joinable = joinable;
                _pendingMeta = true;
                _adDirty = true;
            }
        }

        public static void SubmitLeave(LobbyId lobbyid)
        {
            if (_lobby != null && _lobby.Id != lobbyid.Handle)
            {
                Log.Warn("SubmitLeave fuer fremde Lobby {0} (aktuell {1}) ignoriert", lobbyid, _lobby.Id);
                return;
            }
            LeaveCurrent();
        }

        // =====================================================================================
        //  API used by LanPlatformManager
        // =====================================================================================

        public static void Pump()
        {
            int guard = 0;
            while (guard++ < 1000 && MainQueue.TryDequeue(out Action a))
            {
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    Log.Error("Fehler in LAN-Callback: {0}", e);
                }
            }

            if (_lobby == null)
            {
                return;
            }

            if (PendingLobbyData.Count > 0)
            {
                var batch = PendingLobbyData.ToList();
                PendingLobbyData.Clear();
                if (_isHost)
                {
                    BroadcastToPeers(MsgType.LobbyData, Wire.Build(w => Wire.WriteDict(w, batch)), except: 0);
                }
                _adDirty = true;
            }
            if (_pendingMeta)
            {
                _pendingMeta = false;
                if (_isHost)
                {
                    BroadcastToPeers(MsgType.LobbyMeta, MetaPayload(), except: 0);
                }
            }
            if (_adDirty)
            {
                _adDirty = false;
                RebuildAd();
            }
            if (_localDataDirty)
            {
                _localDataDirty = false;
                FireDataUpdated(new LobbyId(_lobby.Id));
            }
        }

        public static bool TryReceivePacket(out ulong from, out byte[] data)
        {
            if (Packets.TryDequeue(out KeyValuePair<ulong, byte[]> p))
            {
                from = p.Key;
                data = p.Value;
                return true;
            }
            from = 0;
            data = null;
            return false;
        }

        public static void SendPacket(ulong dest, byte[] bytes, int numBytes)
        {
            if (bytes == null || numBytes <= 0)
            {
                return;
            }
            var data = new byte[numBytes];
            Buffer.BlockCopy(bytes, 0, data, 0, numBytes);
            if (dest == LocalId)
            {
                Packets.Enqueue(new KeyValuePair<ulong, byte[]>(LocalId, data));
                return;
            }
            if (_isHost)
            {
                if (Peers.TryGetValue(dest, out Conn c))
                {
                    c.Send(MsgType.P2P, P2PPayload(LocalId, data));
                }
                return;
            }
            Conn host = _hostConn;
            host?.Send(MsgType.P2P, P2PPayload(dest, data));
        }

        public static string GetKnownName(ulong id)
        {
            if (id == LocalId)
            {
                return LocalName;
            }
            Member m = _lobby?.Find(id);
            return m?.Name;
        }

        public static void Shutdown()
        {
            LeaveCurrent();
        }

        // =====================================================================================
        //  Internals: lobby data
        // =====================================================================================

        private static bool InLobby(LobbyId id)
        {
            return _lobby != null && id.Handle != 0 && _lobby.Id == id.Handle;
        }

        private static string GetRaw(LobbyId lobbyid, string key)
        {
            if (InLobby(lobbyid))
            {
                return _lobby.Data.TryGetValue(key, out string v) ? v : "";
            }
            if (Ads.TryGetValue(lobbyid.Handle, out Ad ad) && ad.Data.TryGetValue(key, out string av))
            {
                return av;
            }
            return "";
        }

        private static void SetRaw(LobbyId lobbyid, string key, string value)
        {
            if (!InLobby(lobbyid))
            {
                return;
            }
            if (_lobby.Owner != LocalId)
            {
                // Galaxy semantics: only the owner may write lobby data; members send requests instead.
                Log.Warn("SetLobbyData als Nicht-Owner ignoriert: {0}", key);
                return;
            }
            value = value ?? "";
            _lobby.Data[key] = value;
            PendingLobbyData.Add(new KeyValuePair<string, string>(key, value));
            _localDataDirty = true;
        }

        private static byte[] MetaPayload()
        {
            uint max = _lobby.Max;
            bool joinable = _lobby.Joinable;
            bool pub = _lobby.Public;
            return Wire.Build(w =>
            {
                w.Write(max);
                w.Write(joinable);
                w.Write(pub);
            });
        }

        private static byte[] P2PPayload(ulong id, byte[] data)
        {
            var payload = new byte[8 + data.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(id), 0, payload, 0, 8);
            Buffer.BlockCopy(data, 0, payload, 8, data.Length);
            return payload;
        }

        private static byte[] ReadRest(BinaryReader r)
        {
            return r.ReadBytes((int)(r.BaseStream.Length - r.BaseStream.Position));
        }

        private static void LeaveCurrent()
        {
            _joinGeneration++;
            _joiningLobby = 0;
            Conn host = _hostConn;
            _hostConn = null;
            if (host != null)
            {
                host.Send(MsgType.Leave, null);
                host.Close();
            }
            if (_isHost)
            {
                foreach (Conn c in Peers.Values)
                {
                    c.Send(MsgType.LobbyClosed, null);
                    c.Close();
                }
                Peers.Clear();
                try
                {
                    _listener?.Stop();
                }
                catch (Exception)
                {
                }
                _listener = null;
                StopDiscoveryResponder();
            }
            if (_lobby != null)
            {
                Log.Info("Lobby {0} verlassen", _lobby.Id);
            }
            _isHost = false;
            _lobby = null;
            _adBytes = null;
            PendingLobbyData.Clear();
            _pendingMeta = false;
            _localDataDirty = false;
            while (Packets.TryDequeue(out _))
            {
            }
        }

        // =====================================================================================
        //  Internals: firing game callbacks (main thread only)
        // =====================================================================================

        private static void ForEachListener(Action<IPlatformMatchmakingListener> action)
        {
            IPlatformMatchmakingListener[] copy;
            lock (Listeners)
            {
                copy = Listeners.ToArray();
            }
            foreach (IPlatformMatchmakingListener l in copy)
            {
                try
                {
                    action(l);
                }
                catch (Exception e)
                {
                    Log.Error("Listener-Fehler: {0}", e);
                }
            }
        }

        private static void FireEntered(LobbyId lobbyId, LobbyEnteredResponse response, string message)
        {
            if (message == null)
            {
                try
                {
                    message = Localization.Get(response);
                }
                catch (Exception)
                {
                    message = response.ToString();
                }
            }
            ForEachListener(l =>
            {
                l.HandleLobbyEntered(lobbyId, response, message);
                l.HandleLobbyDataUpdated(lobbyId, true, "");
            });
        }

        private static void FireDataUpdated(LobbyId lobbyId)
        {
            ForEachListener(l => l.HandleLobbyDataUpdated(lobbyId, true, ""));
        }

        private static void FireMemberChange(ulong member, LobbyMemberStateChangeType change)
        {
            var lobbyId = new LobbyId(_lobby.Id);
            var nid = NetPlayerId.Online(member);
            ForEachListener(l =>
            {
                l.HandleLobbyMemberStateChange(lobbyId, nid, change);
                l.HandleLobbyDataUpdated(lobbyId, true, "");
            });
        }

        private static void FireChat(ulong from, string text)
        {
            if (_lobby == null)
            {
                return;
            }
            var lobbyId = new LobbyId(_lobby.Id);
            var nid = NetPlayerId.Online(from);
            ForEachListener(l => l.HandleLobbyChatMessage(lobbyId, nid, text));
        }

        // =====================================================================================
        //  Host side
        // =====================================================================================

        private static void BroadcastToPeers(MsgType type, byte[] payload, ulong except)
        {
            foreach (KeyValuePair<ulong, Conn> kv in Peers)
            {
                if (kv.Key != except)
                {
                    kv.Value.Send(type, payload);
                }
            }
        }

        private static void HostBroadcastChat(ulong from, string text)
        {
            BroadcastToPeers(MsgType.Chat, Wire.Build(w =>
            {
                w.Write(from);
                w.Write(text);
            }), except: 0);
            // Galaxy delivers lobby messages to the sender too (the game relies on it).
            MainQueue.Enqueue(() => FireChat(from, text));
        }

        private static void StartAcceptLoop(TcpListener listener)
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    TcpClient client;
                    try
                    {
                        client = listener.AcceptTcpClient();
                    }
                    catch (Exception)
                    {
                        break; // listener stopped
                    }
                    try
                    {
                        var conn = new Conn(client);
                        Log.Info("Eingehende Verbindung von {0}", conn.Remote);
                        conn.StartReader(HostOnMessage, HostOnClosed);
                    }
                    catch (Exception e)
                    {
                        Log.Warn("Accept-Fehler: {0}", e.Message);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "TTLan accept",
            };
            t.Start();
        }

        /// <summary>Runs on the connection's reader thread.</summary>
        private static void HostOnMessage(Conn conn, MsgType type, BinaryReader r)
        {
            switch (type)
            {
                case MsgType.Hello:
                {
                    ulong id = r.ReadUInt64();
                    string name = r.ReadString();
                    string version = r.ReadString();
                    conn.PeerId = id;
                    conn.PeerName = name;
                    MainQueue.Enqueue(() => HostHandleHello(conn, id, name, version));
                    break;
                }
                case MsgType.P2P:
                {
                    ulong dest = r.ReadUInt64();
                    byte[] data = ReadRest(r);
                    ulong from = conn.PeerId;
                    if (from == 0)
                    {
                        break;
                    }
                    if (dest == LocalId)
                    {
                        Packets.Enqueue(new KeyValuePair<ulong, byte[]>(from, data));
                    }
                    else if (Peers.TryGetValue(dest, out Conn target))
                    {
                        target.Send(MsgType.P2P, P2PPayload(from, data));
                    }
                    break;
                }
                case MsgType.Chat:
                {
                    string text = r.ReadString();
                    ulong from = conn.PeerId;
                    MainQueue.Enqueue(() =>
                    {
                        if (_isHost && Peers.TryGetValue(from, out Conn c) && c == conn)
                        {
                            HostBroadcastChat(from, text);
                        }
                    });
                    break;
                }
                case MsgType.MemberData:
                {
                    r.ReadUInt64();
                    List<KeyValuePair<string, string>> pairs = Wire.ReadPairs(r);
                    ulong from = conn.PeerId;
                    MainQueue.Enqueue(() =>
                    {
                        Member m = _lobby?.Find(from);
                        if (!_isHost || m == null)
                        {
                            return;
                        }
                        foreach (var kv in pairs)
                        {
                            m.Data[kv.Key] = kv.Value;
                        }
                        BroadcastToPeers(MsgType.MemberData, Wire.Build(w =>
                        {
                            w.Write(from);
                            Wire.WriteDict(w, pairs);
                        }), except: from);
                        _localDataDirty = true;
                    });
                    break;
                }
                case MsgType.Leave:
                    MainQueue.Enqueue(() => HostRemoveMember(conn, LobbyMemberStateChangeType.Left));
                    break;
                default:
                    Log.Warn("Host: unerwartete Nachricht {0} von {1}", type, conn.Remote);
                    break;
            }
        }

        private static void HostOnClosed(Conn conn)
        {
            MainQueue.Enqueue(() => HostRemoveMember(conn, LobbyMemberStateChangeType.Disconnected));
        }

        private static void HostReject(Conn conn, LobbyEnteredResponse response, string message)
        {
            Log.Info("Lehne {0} ({1}) ab: {2}", conn.PeerName, conn.Remote, message);
            conn.Send(MsgType.Reject, Wire.Build(w =>
            {
                w.Write((byte)response);
                w.Write(message ?? "");
            }));
            conn.Close();
        }

        private static void HostHandleHello(Conn conn, ulong id, string name, string version)
        {
            if (!_isHost || _lobby == null)
            {
                HostReject(conn, LobbyEnteredResponse.LobbyDoesNotExist, null);
                return;
            }
            bool ignoreVersion = false;
            try
            {
                ignoreVersion = OptionsData.Active.Network.IgnoreBuildNumber;
            }
            catch (Exception)
            {
            }
            if (!ignoreVersion && !string.Equals(version, GameWrapper.VersionHash ?? "", StringComparison.Ordinal))
            {
                HostReject(conn, LobbyEnteredResponse.NotAllowed, $"Andere Spielversion ({version} != {GameWrapper.VersionHash})");
                return;
            }
            if (!_lobby.Joinable)
            {
                HostReject(conn, LobbyEnteredResponse.NotAllowed, null);
                return;
            }
            if (_lobby.Members.Count >= _lobby.Max)
            {
                HostReject(conn, LobbyEnteredResponse.LobbyFull, null);
                return;
            }
            if (id == 0 || _lobby.Find(id) != null)
            {
                HostReject(conn, LobbyEnteredResponse.ErrorCatchAll, "Doppelte Spieler-ID");
                return;
            }

            var member = new Member { Id = id, Name = string.IsNullOrEmpty(name) ? "LAN" : name };
            _lobby.Members.Add(member);
            Peers[id] = conn;

            Lobby lobby = _lobby;
            conn.Send(MsgType.Welcome, Wire.Build(w =>
            {
                w.Write(lobby.Id);
                w.Write(lobby.Owner);
                w.Write(lobby.Max);
                w.Write(lobby.Joinable);
                w.Write(lobby.Public);
                w.Write(lobby.Members.Count);
                foreach (Member m in lobby.Members)
                {
                    w.Write(m.Id);
                    w.Write(m.Name ?? "");
                    Wire.WriteDict(w, m.Data);
                }
                Wire.WriteDict(w, lobby.Data);
            }));
            BroadcastToPeers(MsgType.MemberJoined, Wire.Build(w =>
            {
                w.Write(id);
                w.Write(member.Name);
            }), except: id);
            Log.Info("{0} ({1}) ist der Lobby beigetreten ({2}/{3})", member.Name, conn.Remote, _lobby.Members.Count, _lobby.Max);
            _adDirty = true;
            FireMemberChange(id, LobbyMemberStateChangeType.Entered);
        }

        private static void HostRemoveMember(Conn conn, LobbyMemberStateChangeType change)
        {
            ulong id = conn.PeerId;
            conn.Close();
            if (!_isHost || _lobby == null || id == 0)
            {
                return;
            }
            if (!Peers.TryGetValue(id, out Conn current) || current != conn)
            {
                return;
            }
            Peers.TryRemove(id, out _);
            Member m = _lobby.Find(id);
            if (m == null)
            {
                return;
            }
            _lobby.Members.Remove(m);
            Log.Info("{0} hat die Lobby verlassen ({1})", m.Name, change);
            BroadcastToPeers(MsgType.MemberLeft, Wire.Build(w =>
            {
                w.Write(id);
                w.Write((byte)change);
            }), except: id);
            _adDirty = true;
            FireMemberChange(id, change);
        }

        // =====================================================================================
        //  Client side
        // =====================================================================================

        /// <summary>Runs on the reader thread of the connection to the host.</summary>
        private static void ClientOnMessage(Conn conn, MsgType type, BinaryReader r)
        {
            switch (type)
            {
                case MsgType.P2P:
                {
                    ulong from = r.ReadUInt64();
                    byte[] data = ReadRest(r);
                    if (conn == _hostConn)
                    {
                        Packets.Enqueue(new KeyValuePair<ulong, byte[]>(from, data));
                    }
                    break;
                }
                case MsgType.Welcome:
                {
                    var lobby = new Lobby
                    {
                        Id = r.ReadUInt64(),
                        Owner = r.ReadUInt64(),
                        Max = r.ReadUInt32(),
                        Joinable = r.ReadBoolean(),
                        Public = r.ReadBoolean(),
                    };
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        var m = new Member { Id = r.ReadUInt64(), Name = r.ReadString() };
                        foreach (var kv in Wire.ReadPairs(r))
                        {
                            m.Data[kv.Key] = kv.Value;
                        }
                        lobby.Members.Add(m);
                    }
                    foreach (var kv in Wire.ReadPairs(r))
                    {
                        lobby.Data[kv.Key] = kv.Value;
                    }
                    OnMain(conn, () =>
                    {
                        _lobby = lobby;
                        _isHost = false;
                        _joiningLobby = 0;
                        Log.Info("Lobby {0} beigetreten ({1} Mitglieder)", lobby.Id, lobby.Members.Count);
                        FireEntered(new LobbyId(lobby.Id), LobbyEnteredResponse.Success, null);
                    });
                    break;
                }
                case MsgType.Reject:
                {
                    var response = (LobbyEnteredResponse)r.ReadByte();
                    string message = r.ReadString();
                    OnMain(conn, () =>
                    {
                        ulong lobbyId = _joiningLobby;
                        _hostConn = null;
                        _joiningLobby = 0;
                        conn.Close();
                        Log.Warn("Beitritt abgelehnt: {0} {1}", response, message);
                        FireEntered(new LobbyId(lobbyId), response, string.IsNullOrEmpty(message) ? null : message);
                    });
                    break;
                }
                case MsgType.MemberJoined:
                {
                    ulong id = r.ReadUInt64();
                    string name = r.ReadString();
                    OnMain(conn, () =>
                    {
                        if (_lobby == null || _lobby.Find(id) != null)
                        {
                            return;
                        }
                        _lobby.Members.Add(new Member { Id = id, Name = name });
                        FireMemberChange(id, LobbyMemberStateChangeType.Entered);
                    });
                    break;
                }
                case MsgType.MemberLeft:
                {
                    ulong id = r.ReadUInt64();
                    var change = (LobbyMemberStateChangeType)r.ReadByte();
                    OnMain(conn, () =>
                    {
                        Member m = _lobby?.Find(id);
                        if (m == null)
                        {
                            return;
                        }
                        _lobby.Members.Remove(m);
                        FireMemberChange(id, change);
                    });
                    break;
                }
                case MsgType.LobbyData:
                {
                    List<KeyValuePair<string, string>> pairs = Wire.ReadPairs(r);
                    OnMain(conn, () =>
                    {
                        if (_lobby == null)
                        {
                            return;
                        }
                        foreach (var kv in pairs)
                        {
                            _lobby.Data[kv.Key] = kv.Value;
                        }
                        _localDataDirty = true;
                    });
                    break;
                }
                case MsgType.MemberData:
                {
                    ulong id = r.ReadUInt64();
                    List<KeyValuePair<string, string>> pairs = Wire.ReadPairs(r);
                    OnMain(conn, () =>
                    {
                        Member m = _lobby?.Find(id);
                        if (m == null)
                        {
                            return;
                        }
                        foreach (var kv in pairs)
                        {
                            m.Data[kv.Key] = kv.Value;
                        }
                        _localDataDirty = true;
                    });
                    break;
                }
                case MsgType.LobbyMeta:
                {
                    uint max = r.ReadUInt32();
                    bool joinable = r.ReadBoolean();
                    bool pub = r.ReadBoolean();
                    OnMain(conn, () =>
                    {
                        if (_lobby == null)
                        {
                            return;
                        }
                        _lobby.Max = max;
                        _lobby.Joinable = joinable;
                        _lobby.Public = pub;
                    });
                    break;
                }
                case MsgType.Chat:
                {
                    ulong from = r.ReadUInt64();
                    string text = r.ReadString();
                    OnMain(conn, () => FireChat(from, text));
                    break;
                }
                case MsgType.LobbyClosed:
                    OnMain(conn, () => HostLost("Host hat die Lobby geschlossen"));
                    break;
                default:
                    Log.Warn("Client: unerwartete Nachricht {0}", type);
                    break;
            }
        }

        private static void OnMain(Conn conn, Action action)
        {
            MainQueue.Enqueue(() =>
            {
                if (conn == _hostConn)
                {
                    action();
                }
            });
        }

        private static void ClientOnClosed(Conn conn)
        {
            MainQueue.Enqueue(() =>
            {
                if (conn != _hostConn)
                {
                    return;
                }
                if (_lobby == null)
                {
                    ulong lobbyId = _joiningLobby;
                    _hostConn = null;
                    _joiningLobby = 0;
                    FireEntered(new LobbyId(lobbyId), LobbyEnteredResponse.ErrorCatchAll, "LAN: Verbindung zum Host verloren");
                    return;
                }
                HostLost("Verbindung zum Host verloren");
            });
        }

        /// <summary>
        /// The host is gone. Like Galaxy's ownership transition, we stay in the (now local-only) lobby
        /// and become its owner; every other member is reported as disconnected.
        /// </summary>
        private static void HostLost(string reason)
        {
            Conn host = _hostConn;
            _hostConn = null;
            host?.Close();
            if (_lobby == null)
            {
                return;
            }
            Log.Warn("{0} - alle anderen Spieler werden als getrennt gemeldet.", reason);
            _lobby.Owner = LocalId;
            _lobby.Joinable = false;
            foreach (Member m in _lobby.Members.Where(m => m.Id != LocalId).ToList())
            {
                _lobby.Members.Remove(m);
                FireMemberChange(m.Id, LobbyMemberStateChangeType.Disconnected);
            }
        }

        // =====================================================================================
        //  Discovery (UDP)
        // =====================================================================================

        private static void RebuildAd()
        {
            if (!_isHost || _lobby == null)
            {
                _adBytes = null;
                return;
            }
            Lobby lobby = _lobby;
            var listData = lobby.Data.Where(kv => kv.Key.IndexOf('@') < 0).ToList();
            _adBytes = Wire.Build(w =>
            {
                w.Write(Wire.DiscoveryReply);
                w.Write(lobby.Id);
                w.Write(lobby.Owner);
                w.Write(_hostPort);
                w.Write(lobby.Members.Count);
                w.Write(lobby.Max);
                w.Write(lobby.Joinable);
                w.Write(lobby.Public);
                Wire.WriteDict(w, listData);
            });
        }

        private static void StartDiscoveryResponder()
        {
            StopDiscoveryResponder();
            Socket s;
            try
            {
                s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                s.EnableBroadcast = true;
                s.Bind(new IPEndPoint(IPAddress.Any, LanConfig.DiscoveryPort));
            }
            catch (Exception e)
            {
                Log.Error("Discovery-Port {0} nicht verfuegbar: {1} (Lobby nur per Hosts= erreichbar)", LanConfig.DiscoveryPort, e.Message);
                return;
            }
            _discovery = s;
            var t = new Thread(() =>
            {
                var buf = new byte[2048];
                byte[] query = Encoding.UTF8.GetBytes(Wire.DiscoveryQuery);
                while (true)
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int n;
                    try
                    {
                        n = s.ReceiveFrom(buf, ref remote);
                    }
                    catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
                    {
                        continue;
                    }
                    catch (Exception)
                    {
                        break; // socket closed
                    }
                    if (n < query.Length || !buf.Take(query.Length).SequenceEqual(query))
                    {
                        continue;
                    }
                    byte[] ad = _adBytes;
                    if (ad == null)
                    {
                        continue;
                    }
                    try
                    {
                        s.SendTo(ad, remote);
                    }
                    catch (Exception e)
                    {
                        Log.Warn("Discovery-Antwort an {0} fehlgeschlagen: {1}", remote, e.Message);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "TTLan discovery",
            };
            t.Start();
        }

        private static void StopDiscoveryResponder()
        {
            Socket s = _discovery;
            _discovery = null;
            try
            {
                s?.Close();
            }
            catch (Exception)
            {
            }
        }

        private static List<IPEndPoint> BuildDiscoveryTargets()
        {
            int port = LanConfig.DiscoveryPort;
            var set = new HashSet<string>();
            var list = new List<IPEndPoint>();

            void Add(IPAddress a)
            {
                if (a != null && a.AddressFamily == AddressFamily.InterNetwork && set.Add(a.ToString()))
                {
                    list.Add(new IPEndPoint(a, port));
                }
            }

            Add(IPAddress.Broadcast);
            Add(IPAddress.Loopback);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null)
                        {
                            continue;
                        }
                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mask = ua.IPv4Mask.GetAddressBytes();
                        if (mask.All(b => b == 0))
                        {
                            continue;
                        }
                        var bc = new byte[4];
                        for (int i = 0; i < 4; i++)
                        {
                            bc[i] = (byte)(ip[i] | ~mask[i]);
                        }
                        Add(new IPAddress(bc));
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warn("Netzwerk-Interfaces nicht lesbar: {0}", e.Message);
            }
            foreach (string h in LanConfig.Hosts)
            {
                try
                {
                    if (IPAddress.TryParse(h, out IPAddress ip))
                    {
                        Add(ip);
                    }
                    else
                    {
                        foreach (IPAddress a in Dns.GetHostAddresses(h))
                        {
                            Add(a);
                        }
                    }
                }
                catch (Exception e)
                {
                    Log.Warn("Host '{0}' nicht aufloesbar: {1}", h, e.Message);
                }
            }
            return list;
        }

        /// <summary>Runs on a background thread.</summary>
        private static List<Ad> RunDiscovery(List<IPEndPoint> targets)
        {
            var found = new Dictionary<ulong, Ad>();
            Socket s = null;
            try
            {
                s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                s.Bind(new IPEndPoint(IPAddress.Any, 0));
                byte[] query = Encoding.UTF8.GetBytes(Wire.DiscoveryQuery);
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(LanConfig.SearchMilliseconds);
                DateTime resend = DateTime.MinValue;
                var buf = new byte[65536];
                while (true)
                {
                    DateTime now = DateTime.UtcNow;
                    if (now >= deadline)
                    {
                        break;
                    }
                    if (now >= resend)
                    {
                        // UDP may drop packets: send the query a few times during the search window
                        foreach (IPEndPoint t in targets)
                        {
                            try
                            {
                                s.SendTo(query, t);
                            }
                            catch (Exception)
                            {
                            }
                        }
                        resend = now.AddMilliseconds(300);
                    }
                    int wait = (int)Math.Max(1, Math.Min((deadline - now).TotalMilliseconds, (resend - now).TotalMilliseconds));
                    if (!s.Poll(wait * 1000, SelectMode.SelectRead))
                    {
                        continue;
                    }
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int n;
                    try
                    {
                        n = s.ReceiveFrom(buf, ref remote);
                    }
                    catch (SocketException)
                    {
                        continue;
                    }
                    Ad ad = ParseAd(buf, n, (IPEndPoint)remote);
                    if (ad != null && !found.ContainsKey(ad.LobbyId))
                    {
                        found[ad.LobbyId] = ad;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error("Lobby-Suche fehlgeschlagen: {0}", e.Message);
            }
            finally
            {
                try
                {
                    s?.Close();
                }
                catch (Exception)
                {
                }
            }
            return found.Values.ToList();
        }

        private static Ad ParseAd(byte[] buf, int n, IPEndPoint remote)
        {
            try
            {
                using (var ms = new MemoryStream(buf, 0, n))
                using (var r = new BinaryReader(ms, Encoding.UTF8))
                {
                    if (r.ReadString() != Wire.DiscoveryReply)
                    {
                        return null;
                    }
                    var ad = new Ad
                    {
                        LobbyId = r.ReadUInt64(),
                        Owner = r.ReadUInt64(),
                    };
                    int port = r.ReadInt32();
                    ad.Endpoint = new IPEndPoint(remote.Address, port);
                    ad.NumMembers = r.ReadInt32();
                    ad.Max = r.ReadUInt32();
                    ad.Joinable = r.ReadBoolean();
                    ad.Public = r.ReadBoolean();
                    ad.Data = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var kv in Wire.ReadPairs(r))
                    {
                        ad.Data[kv.Key] = kv.Value;
                    }
                    return ad;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void FinishSearch(List<Ad> found, FilterMatchOptions options)
        {
            var result = new List<LobbyId>();
            foreach (Ad ad in found)
            {
                if (_lobby != null && ad.LobbyId == _lobby.Id)
                {
                    continue; // our own lobby
                }
                Ads[ad.LobbyId] = ad;
                string reason = RejectReason(ad, options);
                if (reason == null)
                {
                    result.Add(new LobbyId(ad.LobbyId));
                }
                else
                {
                    Log.Info("Lobby {0} bei {1} ausgeblendet: {2}", ad.LobbyId, ad.Endpoint, reason);
                }
            }
            Log.Info("Suche fertig: {0} Lobby(s) gefunden, {1} passend", found.Count, result.Count);
            ForEachListener(l => l.HandleLobbyList(result, true, ""));
        }

        private static string RejectReason(Ad ad, FilterMatchOptions options)
        {
            string Get(LobbyHashKeys k) => ad.Data.TryGetValue(k.ToIntStringCached(), out string v) ? v : "";

            bool ignoreVersion = false;
            try
            {
                ignoreVersion = OptionsData.Active.Network.IgnoreBuildNumber;
            }
            catch (Exception)
            {
            }
            if (!ignoreVersion && Get(LobbyHashKeys.VERSION_HASH) != (GameWrapper.VersionHash ?? ""))
            {
                return "andere Spielversion " + Get(LobbyHashKeys.VERSION_HASH);
            }
            if (Get(LobbyHashKeys.LOBBY_TYPE) != ((int)options.LobbyType).ToString(CultureInfo.InvariantCulture))
            {
                return "anderer Lobby-Typ";
            }
            string pw = Get(LobbyHashKeys.LOBBY_PASSWORD);
            bool lobbyHasNoPassword = pw.Length == 0 || pw == LobbyInterface.DefaultPassword;
            bool searchHasNoPassword = string.IsNullOrEmpty(options.Password) || options.Password == LobbyInterface.DefaultPassword;
            if (searchHasNoPassword ? !lobbyHasNoPassword : pw != options.Password)
            {
                return "Passwort";
            }
            if (!ad.Joinable)
            {
                return "nicht beitretbar (Spiel laeuft?)";
            }
            int.TryParse(Get(LobbyHashKeys.PLAYER_SLOTS_AVAILABLE), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slots);
            if (options.PlayOrSpectate == FilterMatchOptions.PlayOrSpectateType.SpectateOnly && slots != 0)
            {
                return "Filter: nur Zuschauen";
            }
            if (options.PlayOrSpectate == FilterMatchOptions.PlayOrSpectateType.PlayOnly && slots <= 0)
            {
                return "Filter: keine freien Plaetze";
            }
            if (options.LobbyType == LobbyType.Ranked && Get(LobbyHashKeys.MATCH_PROGRESS) != "0" && Get(LobbyHashKeys.MATCH_PROGRESS) != "")
            {
                return "Ranked-Match laeuft schon";
            }
            return null;
        }
    }
}
