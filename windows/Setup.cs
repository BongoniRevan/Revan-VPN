using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace RevanVpn
{
    /// <summary>A WireGuard setup with one server, as made by the server's install script.</summary>
    sealed class Setup
    {
        public string PrivateKey, Address, Dns, Mtu, PublicKey, PresharedKey, Host;
        public int Port;

        public static Setup Parse(string text)
        {
            var setup = new Setup();
            string section = "";
            int peers = 0;
            foreach (var raw in (text ?? "").Replace("\uFEFF", "").Split('\n'))
            {
                var line = raw.Split('#')[0].Trim();
                if (line.StartsWith("["))
                {
                    section = line.ToLowerInvariant();
                    if (section == "[peer]")
                        peers++;
                    continue;
                }
                int equals = line.IndexOf('=');
                if (equals < 0)
                    continue;
                var value = line.Substring(equals + 1).Trim();
                switch (section + line.Substring(0, equals).Trim().ToLowerInvariant())
                {
                    case "[interface]privatekey": setup.PrivateKey = Key(value); break;
                    case "[interface]address": setup.Address = Join(setup.Address, value); break;
                    case "[interface]dns": setup.Dns = Join(setup.Dns, value); break;
                    case "[interface]mtu": setup.Mtu = value; break;
                    case "[peer]publickey": setup.PublicKey = Key(value); break;
                    case "[peer]presharedkey": setup.PresharedKey = Key(value); break;
                    case "[peer]endpoint":
                        int colon = value.LastIndexOf(':');
                        if (colon < 1 || !int.TryParse(value.Substring(colon + 1), out setup.Port))
                            throw new FormatException("The Endpoint line isn't complete.");
                        setup.Host = value.Substring(0, colon).Trim('[', ']');
                        break;
                }
            }
            if (setup.PrivateKey == null || setup.Address == null || setup.PublicKey == null || setup.Host == null)
                throw new FormatException("This isn't a complete WireGuard setup.");
            if (peers != 1)
                throw new FormatException("The setup must have exactly one [Peer].");
            LocalAddress(setup.Address);
            return setup;
        }

        static string Join(string before, string value)
        {
            return before == null ? value : before + ", " + value;
        }

        static string Key(string value)
        {
            if (value.Length != 44 || Convert.FromBase64String(value).Length != 32)
                throw new FormatException("A key in the setup isn't complete.");
            return value;
        }

        static IPAddress LocalAddress(string addresses)
        {
            return addresses.Split(',').Select(a => IPAddress.Parse(a.Split('/')[0].Trim()))
                .First(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
        }

        /// <summary>This computer's address inside the VPN.</summary>
        public IPAddress Local { get { return LocalAddress(Address); } }

        /// <summary>The DNS server that names are looked up with while connected.</summary>
        public IPAddress DnsServer
        {
            get
            {
                IPAddress found;
                foreach (var part in (Dns ?? "").Split(','))
                    if (IPAddress.TryParse(part.Trim(), out found)
                            && found.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        return found;
                return IPAddress.Parse("1.1.1.1");
            }
        }

        /// <summary>
        /// Writes the setup for WireGuard. All traffic goes through the VPN except to the server itself, so that
        /// the web tunnel, which is a separate program to WireGuard, can reach the server from outside the VPN.
        /// </summary>
        public string ToConfig(IPAddress server, IPEndPoint endpoint)
        {
            var text = new StringBuilder();
            text.Append("[Interface]\r\nPrivateKey = ").Append(PrivateKey);
            text.Append("\r\nAddress = ").Append(Address);
            text.Append("\r\nDNS = ").Append(Dns ?? DnsServer.ToString());
            text.Append("\r\nMTU = ").Append(Mtu ?? "1280");
            text.Append("\r\n\r\n[Peer]\r\nPublicKey = ").Append(PublicKey);
            if (PresharedKey != null)
                text.Append("\r\nPresharedKey = ").Append(PresharedKey);
            text.Append("\r\nAllowedIPs = ").Append(string.Join(", ", EverythingExcept(server)));
            text.Append("\r\nEndpoint = ").Append(endpoint);
            text.Append("\r\nPersistentKeepalive = 25\r\n");
            return text.ToString();
        }

        /// <summary>
        /// Never returns a /0, because WireGuard for Windows then blocks every other program's own connections,
        /// including the web tunnel's.
        /// </summary>
        public static List<string> EverythingExcept(IPAddress server)
        {
            var ranges = new List<string>();
            var bytes = server.GetAddressBytes();
            for (int bit = 0; bit < bytes.Length * 8; bit++)
            {
                // Same first bits as the server, then the opposite bit.
                var other = new byte[bytes.Length];
                for (int i = 0; i < bit; i++)
                    other[i / 8] |= (byte)(bytes[i / 8] & 0x80 >> i % 8);
                other[bit / 8] |= (byte)(~bytes[bit / 8] & 0x80 >> bit % 8);
                ranges.Add(new IPAddress(other) + "/" + (bit + 1));
            }
            ranges.AddRange(bytes.Length == 4 ? new[] { "::/1", "8000::/1" } : new[] { "0.0.0.0/1", "128.0.0.0/1" });
            return ranges;
        }
    }
}
