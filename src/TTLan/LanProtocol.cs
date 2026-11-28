using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace TTLan
{
    internal enum MsgType : byte
    {
        /// <summary>client→host: ulong id, string name, string version</summary>
        Hello = 1,
        /// <summary>host→client: full lobby snapshot</summary>
        Welcome = 2,
        /// <summary>host→client: byte LobbyEnteredResponse, string message</summary>
        Reject = 3,
        /// <summary>host→client: ulong id, string name</summary>
        MemberJoined = 4,
        /// <summary>host→client: ulong id, byte LobbyMemberStateChangeType</summary>
        MemberLeft = 5,
        /// <summary>host→client: int count, (string key, string value)*; also meta changes</summary>
        LobbyData = 6,
        /// <summary>both: ulong member, int count, (key, value)*</summary>
        MemberData = 7,
        /// <summary>client→host: string text. host→client: ulong from, string text</summary>
        Chat = 8,
        /// <summary>client→host: ulong dest, bytes. host→client: ulong from, bytes</summary>
        P2P = 9,
        /// <summary>client→host: leaving</summary>
        Leave = 10,
        /// <summary>host→client: host closed the lobby</summary>
        LobbyClosed = 11,
        /// <summary>host→client: uint max, bool joinable, bool public</summary>
        LobbyMeta = 12,
    }

    internal static class LanIds
    {
        private static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

        private static ulong Random56()
        {
            var b = new byte[8];
            ulong v = 0;
            while (v == 0)
            {
                Rng.GetBytes(b);
                v = BitConverter.ToUInt64(b, 0) & 0x00FFFFFFFFFFFFFFUL;
            }
            return v;
        }

        // Same layout as Galaxy IDs: the top byte encodes the ID type (1 = lobby, 2 = user).
        public static ulong NewUserId() => (2UL << 56) | Random56();

        public static ulong NewLobbyId() => (1UL << 56) | Random56();
    }

    internal static class Wire
    {
        public const string DiscoveryQuery = "TTLAN1?";
        public const string DiscoveryReply = "TTLAN1!";
        public const int MaxFrame = 4 * 1024 * 1024;

        public static byte[] Build(Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                write(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        public static void WriteDict(BinaryWriter w, ICollection<KeyValuePair<string, string>> d)
        {
            w.Write(d.Count);
            foreach (var kv in d)
            {
                w.Write(kv.Key ?? "");
                w.Write(kv.Value ?? "");
            }
        }

        public static List<KeyValuePair<string, string>> ReadPairs(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 100000)
            {
                throw new InvalidDataException("bad pair count");
            }
            var list = new List<KeyValuePair<string, string>>(n);
            for (int i = 0; i < n; i++)
            {
                string k = r.ReadString();
                string v = r.ReadString();
                list.Add(new KeyValuePair<string, string>(k, v));
            }
            return list;
        }
    }

    /// <summary>One framed TCP connection: [int32 length][byte type][payload].</summary>
    internal sealed class Conn
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private int _closed;

        /// <summary>Remote user id (set by the reader thread as soon as Hello arrives on the host).</summary>
        public ulong PeerId;
        public string PeerName = "";
        public readonly string Remote;

        public Conn(TcpClient tcp)
        {
            _tcp = tcp;
            _tcp.NoDelay = true;
            _stream = tcp.GetStream();
            try
            {
                Remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
            }
            catch (Exception)
            {
                Remote = "?";
            }
        }

        public bool Closed => _closed != 0;

        public bool Send(MsgType type, byte[] payload)
        {
            if (Closed)
            {
                return false;
            }
            payload = payload ?? new byte[0];
            var frame = new byte[5 + payload.Length];
            int len = payload.Length + 1;
            frame[0] = (byte)len;
            frame[1] = (byte)(len >> 8);
            frame[2] = (byte)(len >> 16);
            frame[3] = (byte)(len >> 24);
            frame[4] = (byte)type;
            Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);
            try
            {
                lock (_writeLock)
                {
                    _stream.Write(frame, 0, frame.Length);
                }
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("Senden an {0} fehlgeschlagen: {1}", Remote, e.Message);
                Close();
                return false;
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
            {
                return;
            }
            try
            {
                _tcp.Close();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>Starts a background reader. onMessage runs on the reader thread.</summary>
        public void StartReader(Action<Conn, MsgType, BinaryReader> onMessage, Action<Conn> onClosed)
        {
            var t = new Thread(() =>
            {
                try
                {
                    var header = new byte[4];
                    while (!Closed)
                    {
                        if (!ReadExact(header, 4))
                        {
                            break;
                        }
                        int len = BitConverter.ToInt32(header, 0);
                        if (len < 1 || len > Wire.MaxFrame)
                        {
                            Log.Warn("Ungueltiger Frame von {0} (len={1})", Remote, len);
                            break;
                        }
                        var body = new byte[len];
                        if (!ReadExact(body, len))
                        {
                            break;
                        }
                        using (var ms = new MemoryStream(body, 1, len - 1))
                        using (var r = new BinaryReader(ms, Encoding.UTF8))
                        {
                            onMessage(this, (MsgType)body[0], r);
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!Closed)
                    {
                        Log.Warn("Verbindung {0} abgebrochen: {1}", Remote, e.Message);
                    }
                }
                Close();
                onClosed(this);
            })
            {
                IsBackground = true,
                Name = "TTLan reader " + Remote,
            };
            t.Start();
        }

        private bool ReadExact(byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = _stream.Read(buf, off, count - off);
                if (n <= 0)
                {
                    return false;
                }
                off += n;
            }
            return true;
        }
    }
}
