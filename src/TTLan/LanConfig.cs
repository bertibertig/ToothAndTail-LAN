using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace TTLan
{
    /// <summary>
    /// Settings from TTLan.ini (next to ToothAndTail.exe), overridable per launch:
    ///   command line: --lan-name NAME  --lan-port N  --lan-hosts a,b  --lan-off  --lan-instance TAG
    ///   environment:  TTLAN_NAME, TTLAN_PORT, TTLAN_HOSTS, TTLAN_ENABLED=0, TTLAN_INSTANCE
    /// </summary>
    public static class LanConfig
    {
        public const string FileName = "TTLan.ini";

        public static bool Enabled = true;
        public static string PlayerName = "";
        public static int Port = 27820;
        public static int DiscoveryPort = 27821;
        public static List<string> Hosts = new List<string>();
        public static int SearchMilliseconds = 1000;
        public static string InstanceTag = "";
        public static string GameDirectory = AppDomain.CurrentDomain.BaseDirectory;

        public static void Load()
        {
            string path = Path.Combine(GameDirectory, FileName);
            if (File.Exists(path))
            {
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";") || line.StartsWith("["))
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                }
            }
            else
            {
                WriteDefault(path);
            }

            ApplyEnv("TTLAN_ENABLED", "Enabled");
            ApplyEnv("TTLAN_NAME", "PlayerName");
            ApplyEnv("TTLAN_PORT", "Port");
            ApplyEnv("TTLAN_DISCOVERY_PORT", "DiscoveryPort");
            ApplyEnv("TTLAN_HOSTS", "Hosts");
            ApplyEnv("TTLAN_INSTANCE", "Instance");

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (a.ToLowerInvariant())
                {
                    case "--lan-off":
                        Enabled = false;
                        break;
                    case "--lan-name" when next != null:
                        Apply("PlayerName", next);
                        i++;
                        break;
                    case "--lan-port" when next != null:
                        Apply("Port", next);
                        i++;
                        break;
                    case "--lan-hosts" when next != null:
                        Apply("Hosts", next);
                        i++;
                        break;
                    case "--lan-instance" when next != null:
                        Apply("Instance", next);
                        i++;
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(PlayerName))
            {
                PlayerName = Environment.UserName;
            }
            if (string.IsNullOrWhiteSpace(PlayerName))
            {
                PlayerName = "LAN-Spieler";
            }
            PlayerName = Sanitize(PlayerName);
        }

        private static void ApplyEnv(string env, string key)
        {
            string v = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(v))
            {
                Apply(key, v);
            }
        }

        private static void Apply(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "enabled":
                    Enabled = !(value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Equals("no", StringComparison.OrdinalIgnoreCase));
                    break;
                case "playername":
                case "name":
                    PlayerName = value;
                    break;
                case "port":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) && p > 0 && p < 65536)
                    {
                        Port = p;
                    }
                    break;
                case "discoveryport":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d > 0 && d < 65536)
                    {
                        DiscoveryPort = d;
                    }
                    break;
                case "hosts":
                    Hosts = new List<string>();
                    foreach (string h in value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        Hosts.Add(h.Trim());
                    }
                    break;
                case "searchms":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) && ms >= 200)
                    {
                        SearchMilliseconds = ms;
                    }
                    break;
                case "instance":
                    InstanceTag = value;
                    break;
            }
        }

        /// <summary>The game replaces non-ASCII chars and uses some chars as separators in lobby keys.</summary>
        private static string Sanitize(string name)
        {
            var chars = new List<char>();
            foreach (char c in name)
            {
                if (c < 32 || c > 126 || c == '@' || c == '|' || c == ';' || c == ':')
                {
                    continue;
                }
                chars.Add(c);
            }
            string s = new string(chars.ToArray()).Trim();
            if (s.Length > 24)
            {
                s = s.Substring(0, 24);
            }
            return s.Length == 0 ? "LAN-Spieler" : s;
        }

        private static void WriteDefault(string path)
        {
            try
            {
                File.WriteAllText(path,
                    "# Tooth and Tail LAN-Mod\r\n" +
                    "# Enabled=false schaltet zurueck auf GOG-Galaxy-Online.\r\n" +
                    "Enabled=true\r\n" +
                    "# Anzeigename im LAN (leer = Windows/Linux-Benutzername)\r\n" +
                    "PlayerName=\r\n" +
                    "# TCP-Port des Hosts (bei Belegung werden die naechsten 9 Ports probiert)\r\n" +
                    "Port=27820\r\n" +
                    "# UDP-Port fuer die Lobby-Suche (muss bei allen gleich sein)\r\n" +
                    "DiscoveryPort=27821\r\n" +
                    "# Zusaetzliche Host-IPs, falls Broadcast nicht funktioniert (z.B. VPN): 192.168.1.20,10.0.0.5\r\n" +
                    "Hosts=\r\n");
            }
            catch (Exception)
            {
                // read-only install dir: defaults are fine
            }
        }
    }
}
