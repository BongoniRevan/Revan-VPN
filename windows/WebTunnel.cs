using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RevanVpn
{
    /// <summary>
    /// Carries WireGuard's UDP packets inside an encrypted web connection (WebSocket over TLS, TCP port 443),
    /// for networks that let websites through but not VPN traffic. WireGuard talks to LocalPort on this
    /// computer, and wstunnel on the server hands the packets to WireGuard there. Reconnects by itself.
    /// </summary>
    sealed class WebTunnel : IDisposable
    {
        const int MaxPacket = 65535;
        const int ConnectMs = 10000;
        const int PingMs = 10000;
        const int SilenceMs = 35000; // The server answers every ping, so a longer silence means a dead connection.
        const int RetryMs = 1000;

        readonly IPAddress server;
        readonly int serverPort;
        readonly int wireGuardPort;
        readonly Socket udp;
        readonly object writeLock = new object();
        readonly RandomNumberGenerator random = RandomNumberGenerator.Create();
        readonly Timer pinger;

        volatile bool closed;
        volatile Stream web; // Null while not connected.
        volatile TcpClient tcp;
        volatile EndPoint wireGuard; // Where the local WireGuard sends from.

        public int LocalPort { get; private set; }
        public string LastError { get; private set; }

        /// <param name="wireGuardPort">WireGuard's own port on the server.</param>
        public WebTunnel(IPAddress server, int serverPort, int wireGuardPort)
        {
            this.server = server;
            this.serverPort = serverPort;
            this.wireGuardPort = wireGuardPort;
            udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                udp.IOControl(unchecked((int)0x9800000C), new byte[4], null); // Ignore "port unreachable" replies.
            udp.ReceiveBufferSize = 512 * 1024;
            udp.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            LocalPort = ((IPEndPoint)udp.LocalEndPoint).Port;
            Start(UdpToWeb);
            Start(WebToUdp);
            pinger = new Timer(_ => Ping(), null, PingMs, PingMs);
        }

        static void Start(ThreadStart work)
        {
            new Thread(work) { IsBackground = true }.Start();
        }

        public void Dispose()
        {
            closed = true;
            pinger.Dispose();
            Drop();
            udp.Close();
        }

        void Drop()
        {
            web = null;
            var current = tcp;
            if (current != null)
                current.Close();
        }

        void Ping()
        {
            var stream = web;
            if (stream == null)
                return;
            try { Send(stream, 9, new byte[0], 0); }
            catch (Exception) { Drop(); }
        }

        void UdpToWeb()
        {
            var packet = new byte[MaxPacket];
            while (!closed)
            {
                try
                {
                    EndPoint from = new IPEndPoint(IPAddress.Loopback, 0);
                    int length = udp.ReceiveFrom(packet, ref from);
                    wireGuard = from;
                    var stream = web;
                    if (stream != null) // Otherwise drop it. WireGuard sends again.
                        Send(stream, 2, packet, length);
                }
                catch (SocketException) { if (!closed) Thread.Sleep(10); }
                catch (Exception) { if (!closed) Drop(); }
            }
        }

        void WebToUdp()
        {
            while (!closed)
            {
                try
                {
                    var stream = Connect();
                    web = stream;
                    LastError = null;
                    if (closed)
                        Drop();
                    ReadFrames(stream);
                }
                catch (Exception e)
                {
                    LastError = e.Message;
                }
                Drop();
                if (!closed)
                    Thread.Sleep(RetryMs);
            }
        }

        Stream Connect()
        {
            var client = new TcpClient(server.AddressFamily) { NoDelay = true };
            tcp = client;
            var wait = client.BeginConnect(server, serverPort, null, null);
            if (!wait.AsyncWaitHandle.WaitOne(ConnectMs))
                throw new TimeoutException("The server didn't answer on port " + serverPort);
            client.EndConnect(wait);
            client.ReceiveTimeout = SilenceMs;
            client.SendTimeout = SilenceMs;

            // The server's certificate is self-signed and isn't checked. This layer only gets the packets through
            // the network: WireGuard inside it does the encryption and proves that the server is the real one.
            var tls = new SslStream(client.GetStream(), false, (s, cert, chain, errors) => true);
            tls.AuthenticateAsClient(server.ToString(), null, SslProtocols.Tls12, false);

            var request = Encoding.ASCII.GetBytes(Request());
            tls.Write(request, 0, request.Length);
            tls.Flush();
            var status = ReadHeaders(tls);
            if (!status.StartsWith("HTTP/1.1 101"))
                throw new IOException("Unexpected answer: " + status);
            return tls;
        }

        string Request()
        {
            var key = new byte[16];
            random.GetBytes(key);
            var body = "{\"id\":\"" + Guid.NewGuid() + "\",\"p\":{\"Udp\":{\"timeout\":null}},\"r\":\"127.0.0.1\",\"rp\":"
                + wireGuardPort + "}";
            // wstunnel reads where to send the packets from this token and doesn't check its signature.
            var token = Base64Url("{\"typ\":\"JWT\",\"alg\":\"HS256\"}") + "." + Base64Url(body) + "."
                + Base64Url("unsigned");
            return "GET /v1/events HTTP/1.1\r\nHost: " + server + "\r\nUpgrade: websocket\r\nConnection: upgrade\r\n"
                + "Sec-WebSocket-Key: " + Convert.ToBase64String(key) + "\r\nSec-WebSocket-Version: 13\r\n"
                + "Sec-WebSocket-Protocol: v1, authorization.bearer." + token + "\r\n\r\n";
        }

        static string Base64Url(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Reads up to the end of the headers, byte by byte so that no frame data is taken with them.</summary>
        static string ReadHeaders(Stream stream)
        {
            var text = new StringBuilder();
            while (!text.ToString().EndsWith("\r\n\r\n"))
            {
                int b = stream.ReadByte();
                if (b < 0 || text.Length > 8192)
                    throw new IOException("The server closed the connection");
                text.Append((char)b);
            }
            return text.ToString().Split('\r')[0];
        }

        void ReadFrames(Stream stream)
        {
            var input = new BufferedStream(stream, 64 * 1024);
            var head = new byte[8];
            var payload = new byte[MaxPacket];
            while (!closed)
            {
                Fill(input, head, 2);
                int type = head[0] & 0x0F;
                long length = head[1] & 0x7F;
                if ((head[1] & 0x80) != 0)
                    throw new IOException("Unexpected masked frame");
                if (length >= 126)
                {
                    int size = length == 126 ? 2 : 8;
                    Fill(input, head, size);
                    length = 0;
                    for (int i = 0; i < size; i++)
                        length = length << 8 | head[i];
                }
                if (length < 0 || length > MaxPacket)
                    throw new IOException("Frame is too large");
                Fill(input, payload, (int)length);

                if (type == 8)
                    throw new IOException("The server closed the connection");
                if (type == 9)
                    Send(stream, 10, payload, (int)length);
                var target = wireGuard;
                if (type <= 2 && length > 0 && target != null)
                {
                    try { udp.SendTo(payload, (int)length, SocketFlags.None, target); }
                    catch (SocketException) { } // WireGuard is restarting.
                }
            }
        }

        static void Fill(Stream stream, byte[] buffer, int count)
        {
            for (int done = 0; done < count; )
            {
                int n = stream.Read(buffer, done, count - done);
                if (n <= 0)
                    throw new IOException("The server closed the connection");
                done += n;
            }
        }

        void Send(Stream stream, int type, byte[] payload, int length)
        {
            int header = length < 126 ? 2 : 4;
            var frame = new byte[header + 4 + length];
            frame[0] = (byte)(0x80 | type);
            frame[1] = (byte)(0x80 | (length < 126 ? length : 126));
            if (header == 4)
            {
                frame[2] = (byte)(length >> 8);
                frame[3] = (byte)length;
            }
            // The 4 mask bytes stay zero, which leaves the payload as it is. wstunnel doesn't unmask by default.
            Buffer.BlockCopy(payload, 0, frame, header + 4, length);
            lock (writeLock)
            {
                stream.Write(frame, 0, frame.Length);
                stream.Flush();
            }
        }
    }
}
