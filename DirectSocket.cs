using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace StickPluginsDgLab
{
    // Unity's .NET 3.5 profile has no System.Net.WebSockets. Accept only the
    // QR endpoint and one App at a time, without compression or extensions.
    internal sealed class DirectSocket : IDisposable
    {
        private const int MaxMessage = 262144;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly TcpListener listener;
        private readonly object writeLock = new object();
        private readonly string path;
        private readonly Action connected;
        private readonly Action<string> receive;
        private readonly Action closed;
        private volatile bool stopped;
        private volatile TcpClient current;
        private NetworkStream stream;

        internal DirectSocket(int port, string path, Action connected, Action<string> receive, Action closed)
        {
            this.path = path;
            this.connected = connected;
            this.receive = receive;
            this.closed = closed;
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start(3);
            new Thread(Run) { IsBackground = true, Name = "DG-LAB direct" }.Start();
        }

        private void Run()
        {
            while (!stopped)
            {
                bool paired = false;
                try
                {
                    using (TcpClient socket = listener.AcceptTcpClient())
                    {
                        current = socket;
                        if (stopped) return;
                        socket.NoDelay = true;
                        socket.ReceiveTimeout = 3000;
                        socket.SendTimeout = 750;
                        NetworkStream input = socket.GetStream();
                        if (!Upgrade(input)) continue;
                        socket.ReceiveTimeout = 75000;
                        lock (writeLock) stream = input;
                        paired = true;
                        connected();
                        using (var timer = new Timer(Ping, socket, 20000, 20000))
                            ReadMessages(input);
                    }
                }
                catch (Exception ex)
                {
                    if (!stopped && paired) System.Diagnostics.Debug.WriteLine(ex.Message);
                }
                finally
                {
                    lock (writeLock) stream = null;
                    current = null;
                    if (paired) closed();
                }
            }
        }

        private bool Upgrade(NetworkStream input)
        {
            var header = new StringBuilder();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (header.Length < 8192 && DateTime.UtcNow < deadline)
            {
                int b = input.ReadByte();
                if (b < 0 || b > 127) return false;
                header.Append((char)b);
                if (b != 10 || header.Length < 4 || header.ToString(header.Length - 4, 4) != "\r\n\r\n")
                    continue;
                string[] lines = header.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length < 2 || lines[0] != "GET " + path + " HTTP/1.1") return false;
                var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int pos = lines[i].IndexOf(':');
                    if (pos < 1) return false;
                    headers[lines[i].Substring(0, pos)] = lines[i].Substring(pos + 1).Trim();
                }
                string key, version, upgrade, connection;
                if (!headers.TryGetValue("Sec-WebSocket-Key", out key) || Convert.FromBase64String(key).Length != 16 ||
                    !headers.TryGetValue("Sec-WebSocket-Version", out version) || version != "13" ||
                    !headers.TryGetValue("Upgrade", out upgrade) || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase) ||
                    !headers.TryGetValue("Connection", out connection) || connection.IndexOf("upgrade", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                using (var sha = SHA1.Create())
                {
                    var digest = sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"));
                    var response = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + Convert.ToBase64String(digest) + "\r\n\r\n");
                    input.Write(response, 0, response.Length);
                }
                return true;
            }
            return false;
        }

        private static int Byte(Stream input)
        {
            int b = input.ReadByte();
            if (b < 0) throw new EndOfStreamException();
            return b;
        }

        private void ReadMessages(NetworkStream input)
        {
            using (var message = new MemoryStream())
            {
                bool fragmented = false;
                int count = 0;
                DateTime window = DateTime.UtcNow;
                while (!stopped)
                {
                    int first = Byte(input), second = Byte(input);
                    if ((DateTime.UtcNow - window).TotalSeconds >= 1) { count = 0; window = DateTime.UtcNow; }
                    if (++count > 240 || (first & 112) != 0 || (second & 128) == 0) return;
                    bool final = (first & 128) != 0;
                    int op = first & 15, size = second & 127;
                    if (op >= 8 && (!final || size > 125)) return;
                    if (size >= 126)
                    {
                        int bytes = size == 126 ? 2 : 8;
                        size = 0;
                        for (int i = 0; i < bytes; i++)
                        {
                            size = size * 256 + Byte(input);
                            if (size > MaxMessage) return;
                        }
                    }
                    if (message.Length + size > MaxMessage) return;
                    byte[] mask = new byte[4], payload = new byte[size];
                    for (int i = 0; i < 4; i++) mask[i] = (byte)Byte(input);
                    for (int i = 0; i < size;)
                    {
                        int read = input.Read(payload, i, size - i);
                        if (read == 0) return;
                        i += read;
                    }
                    for (int i = 0; i < size; i++) payload[i] ^= mask[i & 3];
                    if (op == 8) { Write(8, payload); return; }
                    if (op == 9) { Write(10, payload); continue; }
                    if (op == 10) continue;
                    if (fragmented ? op != 0 : op != 1 && op != 2) return;
                    message.Write(payload, 0, size);
                    fragmented = !final;
                    if (final)
                    {
                        receive(Utf8.GetString(message.ToArray()));
                        message.SetLength(0);
                    }
                }
            }
        }

        private void Ping(object owner)
        {
            lock (writeLock)
            {
                if (owner != current || stream == null) return;
                try { Write(9, new byte[0]); }
                catch (Exception) { ((TcpClient)owner).Close(); }
            }
        }

        internal void Send(string text) { Write(1, Utf8.GetBytes(text)); }

        private void Write(int op, byte[] data)
        {
            lock (writeLock)
            {
                if (stream == null || stopped) throw new IOException("App offline");
                int size = data.Length, offset = size < 126 ? 2 : size <= 65535 ? 4 : 10;
                var frame = new byte[offset + size];
                frame[0] = (byte)(128 | op);
                frame[1] = (byte)(offset == 2 ? size : offset == 4 ? 126 : 127);
                for (int i = offset - 1, n = size; i >= 2; i--, n >>= 8) frame[i] = (byte)n;
                Buffer.BlockCopy(data, 0, frame, offset, size);
                stream.Write(frame, 0, frame.Length);
            }
        }

        public void Dispose()
        {
            stopped = true;
            listener.Stop();
            var socket = current;
            if (socket != null) socket.Close();
        }
    }
}
