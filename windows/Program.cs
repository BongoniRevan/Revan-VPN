using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace VpnApp
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "VPN-App", out first))
            {
                if (!first)
                {
                    MessageBox.Show("VPN is already open. Look for it on the taskbar.", "VPN");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var tunnel = new WindowsTunnel();
                try { tunnel.Down(); } // In case the app was ended while connected.
                catch (Exception e) { MessageBox.Show(e.Message, "VPN"); }
                Application.Run(new MainForm(new Engine(tunnel), new Store(), Blocker));
            }
        }

        static string Blocker()
        {
            if (!WindowsTunnel.Installed)
                return "This program needs WireGuard for Windows. Install it from www.wireguard.com/install, then try again.";
            var tunnel = WindowsTunnel.OtherTunnel();
            if (tunnel != null)
                return "The tunnel \"" + tunnel + "\" is on in the WireGuard app. Click Deactivate there, then try again.";
            var vpn = WindowsTunnel.OtherVpn();
            if (vpn != null)
                return "Another VPN is on (" + vpn + "). Turn it off and close it, then try again.";
            return null;
        }
    }

    /// <summary>Remembers the server and the connection type. The setup is encrypted for this Windows account.</summary>
    sealed class Store
    {
        readonly string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPN-App");

        public Setup Setup { get; private set; }

        string ServerFile { get { return Path.Combine(folder, "server.dat"); } }
        string ModeFile { get { return Path.Combine(folder, "mode.txt"); } }

        public Store()
        {
            try
            {
                if (File.Exists(ServerFile))
                    Setup = Setup.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(
                        File.ReadAllBytes(ServerFile), null, DataProtectionScope.CurrentUser)));
            }
            catch (Exception) { } // Can't be read any more, so ask for it again.
        }

        public void Save(string text)
        {
            Directory.CreateDirectory(folder);
            if (text == null)
                File.Delete(ServerFile);
            else
                File.WriteAllBytes(ServerFile, ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
            Setup = text == null ? null : Setup.Parse(text);
        }

        public Mode Mode
        {
            get
            {
                Mode mode;
                return File.Exists(ModeFile) && Enum.TryParse(File.ReadAllText(ModeFile), out mode) ? mode : Mode.Automatic;
            }
            set
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(ModeFile, value.ToString());
            }
        }
    }
}
