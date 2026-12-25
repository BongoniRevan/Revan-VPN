using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;

namespace RevanVpn
{
    /// <summary>Runs the tunnel with WireGuard for Windows, as its own Windows service. Needs administrator rights.</summary>
    sealed class WindowsTunnel : ITunnel
    {
        const string Name = "RevanVPN";
        const string ServicePrefix = "WireGuardTunnel$";
        const int PatienceMs = 20000;

        static readonly string ProgramDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard");
        static readonly string WireGuard = Path.Combine(ProgramDir, "wireguard.exe");
        static readonly string Wg = Path.Combine(ProgramDir, "wg.exe");
        static readonly string Folder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RevanVPN");
        static readonly string ConfigFile = Path.Combine(Folder, Name + ".conf");

        public static bool Installed { get { return File.Exists(WireGuard) && File.Exists(Wg); } }

        /// <summary>The name of another WireGuard tunnel that is on, or null.</summary>
        public static string OtherTunnel()
        {
            var other = ServiceController.GetServices().FirstOrDefault(s => s.ServiceName.StartsWith(ServicePrefix)
                && s.ServiceName != ServicePrefix + Name && s.Status != ServiceControllerStatus.Stopped);
            return other == null ? null : other.ServiceName.Substring(ServicePrefix.Length);
        }

        /// <summary>The name of another VPN's network connection that is on, or null.</summary>
        public static string OtherVpn()
        {
            var words = new[] { "proton", "turbo", "nordlynx", "tap-", "wintun", "openvpn", "warp", "tailscale" };
            var other = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up && n.Name != Name
                && words.Any(w => (n.Name + " " + n.Description).ToLowerInvariant().Contains(w)));
            return other == null ? null : other.Name;
        }

        public void Up(string config)
        {
            Down(); // In case an earlier run ended without cleaning up.
            MakePrivateFolder();
            File.WriteAllText(ConfigFile, config);
            Run(WireGuard, true, "/installtunnelservice \"" + ConfigFile + "\"");
            // This program must be running for the web tunnel to work, so don't let Windows start the VPN alone.
            Run("sc.exe", false, "config \"" + ServicePrefix + Name + "\" start= demand");
            for (int waited = 0; Traffic() == null; waited += 250)
            {
                if (waited >= PatienceMs)
                    throw new IOException("WireGuard couldn't start the connection.");
                Thread.Sleep(250);
            }
            // Without this, Windows also asks the Wi-Fi's own DNS server for every site name.
            PowerShell("Add-DnsClientNrptRule -Namespace '.' -NameServers " + DnsOf(config)
                + " -Comment '" + Name + "'; Clear-DnsClientCache");
        }

        static string DnsOf(string config)
        {
            var line = config.Split('\n').First(l => l.StartsWith("DNS = ")).Substring(6);
            IPAddress address;
            return string.Join(",", line.Split(',').Select(p => p.Trim())
                .Where(p => IPAddress.TryParse(p, out address)).Select(p => "'" + p + "'"));
        }

        public void SetEndpoint(string publicKey, IPEndPoint endpoint)
        {
            Run(Wg, true, "set " + Name + " peer " + publicKey + " endpoint " + endpoint);
        }

        public long[] Traffic()
        {
            // "wg show NAME transfer" prints: public key, received, sent.
            var output = Run(Wg, false, "show " + Name + " transfer");
            var parts = (output ?? "").Trim().Split('\t');
            long received, sent;
            return parts.Length == 3 && long.TryParse(parts[1], out received) && long.TryParse(parts[2], out sent)
                ? new[] { received, sent } : null;
        }

        public void Down()
        {
            if (Exists())
            {
                Run(WireGuard, true, "/uninstalltunnelservice " + Name);
                for (int waited = 0; Exists() && waited < PatienceMs; waited += 250)
                    Thread.Sleep(250);
            }
            if (Directory.Exists(Folder)) // Also there after a crash, together with the DNS rule.
            {
                PowerShell("Get-DnsClientNrptRule | Where-Object Comment -eq '" + Name
                    + "' | Remove-DnsClientNrptRule -Force; Clear-DnsClientCache");
                File.Delete(ConfigFile);
                Directory.Delete(Folder);
            }
        }

        static bool Exists()
        {
            return ServiceController.GetServices().Any(s => s.ServiceName == ServicePrefix + Name);
        }

        /// <summary>The setup file holds the private key, so only Windows and administrators may open it.</summary>
        static void MakePrivateFolder()
        {
            var access = new DirectorySecurity();
            access.SetAccessRuleProtection(true, false);
            foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                access.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null),
                    FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(Folder, access);
        }

        static void PowerShell(string command)
        {
            Run("powershell.exe", false, "-NoProfile -NonInteractive -Command \"" + command + "\"");
        }

        /// <summary>Returns what the program printed, or null if it failed and that is allowed.</summary>
        static string Run(string program, bool mustWork, string arguments)
        {
            using (var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0)
                    return output;
                if (mustWork)
                    throw new IOException(Path.GetFileName(program) + " failed: "
                        + (errors.Result + output).Trim() + " (" + process.ExitCode + ")");
                return null;
            }
        }
    }
}
