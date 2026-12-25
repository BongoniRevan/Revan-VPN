using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace RevanVpn
{
    enum Mode { Automatic, Fast, Web }

    enum State { Off, Connecting, On, NoReply }

    /// <summary>The WireGuard tunnel on this computer.</summary>
    interface ITunnel
    {
        void Up(string config);
        void SetEndpoint(string publicKey, IPEndPoint endpoint);
        /// <summary>Bytes received and sent, or null if not known.</summary>
        long[] Traffic();
        void Down();
    }

    /// <summary>
    /// Keeps the VPN connected. In Automatic mode it first tries WireGuard directly (UDP, fastest). When no data
    /// comes back it moves the same connection into the web tunnel (TCP 443), and back again if that stops working.
    /// </summary>
    sealed class Engine
    {
        const int FastPatienceMs = 8000;
        const int WebPatienceMs = 20000;
        const int CheckEveryMs = 10000;
        const int FailedChecks = 2;
        public const int WebPort = 443;
        /// <summary>WireGuard's own port on the server. The setup may name 443, which the server forwards to it.</summary>
        const int WireGuardPort = 51820;

        readonly ITunnel tunnel;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread worker;

        public volatile State State = State.Off;
        public volatile bool UsingWeb;
        /// <summary>Traffic is only read while someone is looking.</summary>
        public volatile bool Watched = true;
        public long Received, Sent;
        public DateTime ConnectedAt;
        /// <summary>Called on a background thread with a message for the user, after the VPN has stopped.</summary>
        public Action<string> Failed = m => { };
        /// <summary>Called on a background thread whenever anything above changes.</summary>
        public Action Changed = () => { };

        public Engine(ITunnel tunnel)
        {
            this.tunnel = tunnel;
        }

        public void Connect(Setup setup, Mode mode)
        {
            if (worker != null)
                return;
            stop.Reset();
            Received = Sent = 0;
            ConnectedAt = DateTime.MinValue;
            UsingWeb = mode == Mode.Web;
            Set(State.Connecting);
            worker = new Thread(() => Run(setup, mode)) { IsBackground = true };
            worker.Start();
        }

        /// <summary>Returns once the VPN is fully off.</summary>
        public void Disconnect()
        {
            stop.Set();
            var current = worker;
            if (current != null)
                current.Join();
            worker = null;
        }

        void Run(Setup setup, Mode mode)
        {
            string error = null;
            WebTunnel web = null;
            try
            {
                var server = Dns.GetHostAddresses(setup.Host)
                    .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).First();
                var direct = new IPEndPoint(server, setup.Port);
                bool up = false;
                bool useWeb = mode == Mode.Web;
                while (!stop.WaitOne(0))
                {
                    if (useWeb && web == null)
                        web = new WebTunnel(server, WebPort, WireGuardPort);
                    else if (!useWeb && web != null)
                    {
                        web.Dispose();
                        web = null;
                    }
                    var endpoint = useWeb ? new IPEndPoint(IPAddress.Loopback, web.LocalPort) : direct;
                    if (up)
                        tunnel.SetEndpoint(setup.PublicKey, endpoint);
                    else
                        tunnel.Up(setup.ToConfig(server, endpoint));
                    up = true;
                    UsingWeb = useWeb;
                    Changed();

                    if (Answers(setup, endpoint, useWeb ? WebPatienceMs : FastPatienceMs))
                    {
                        if (ConnectedAt == DateTime.MinValue)
                            ConnectedAt = DateTime.UtcNow;
                        Set(State.On);
                        StayOn(setup, endpoint);
                        if (stop.WaitOne(0))
                            break;
                        Set(State.Connecting);
                    }
                    else if (useWeb || mode == Mode.Fast)
                    {
                        Set(State.NoReply); // Every way in this mode has failed once. Keep trying.
                    }
                    if (mode == Mode.Automatic)
                        useWeb = !useWeb;
                }
            }
            catch (SocketException)
            {
                error = "The server's address couldn't be found. Check your internet connection.";
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            if (web != null)
                web.Dispose();
            try { tunnel.Down(); }
            catch (Exception e) { error = error ?? e.Message; }
            Set(State.Off);
            if (error != null && !stop.WaitOne(0))
            {
                worker = null;
                Failed(error);
            }
        }

        /// <summary>Returns when the connection has stopped working, or when the user disconnects.</summary>
        void StayOn(Setup setup, IPEndPoint endpoint)
        {
            int failed = 0;
            int sinceCheck = 0;
            while (!stop.WaitOne(1000))
            {
                if (Watched)
                {
                    var traffic = tunnel.Traffic();
                    if (traffic != null)
                    {
                        Received = traffic[0];
                        Sent = traffic[1];
                    }
                    Changed();
                }
                sinceCheck += 1000;
                if (failed == 0 && sinceCheck < CheckEveryMs)
                    continue;
                sinceCheck = 0;
                failed = Answers(setup, endpoint, 5000) ? 0 : failed + 1;
                if (failed >= FailedChecks)
                    return;
            }
        }

        /// <summary>
        /// Looks up a name through the VPN. This shows that data really comes back, which a WireGuard handshake
        /// alone does not: some networks let the first packets through and block the rest.
        /// </summary>
        bool Answers(Setup setup, IPEndPoint endpoint, int patienceMs)
        {
            var until = DateTime.UtcNow.AddMilliseconds(patienceMs);
            while (DateTime.UtcNow < until && !stop.WaitOne(0))
            {
                if (Lookup(setup.Local, setup.DnsServer))
                    return true;
                // A late packet from the server's other address makes WireGuard switch back to it.
                tunnel.SetEndpoint(setup.PublicKey, endpoint);
                stop.WaitOne(250);
            }
            return false;
        }

        static readonly byte[] Question =
        {
            0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, // One question, recursion wanted. The first two bytes are its number.
            7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e',
            3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1
        };

        static bool Lookup(IPAddress local, IPAddress dnsServer)
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    var question = (byte[])Question.Clone();
                    var number = Guid.NewGuid().ToByteArray();
                    question[0] = number[0];
                    question[1] = number[1];
                    socket.Bind(new IPEndPoint(local, 0)); // So that it can't go around the VPN.
                    socket.Connect(dnsServer, 53);
                    socket.ReceiveTimeout = 1500;
                    socket.Send(question);
                    var answer = new byte[1500];
                    return socket.Receive(answer) >= 12 && answer[0] == number[0] && answer[1] == number[1];
                }
            }
            catch (SocketException)
            {
                return false;
            }
        }

        void Set(State state)
        {
            State = state;
            Changed();
        }
    }
}
