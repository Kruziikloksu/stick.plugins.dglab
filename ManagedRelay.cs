using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace StickPluginsDgLab
{
    // Owns one Official or Bundled child process. Data files stay outside the versioned executable directory.
    internal sealed class ManagedRelay : IDisposable
    {
        private Process process;
        private readonly ProcessStartInfo options;
        internal readonly string Token = Guid.NewGuid().ToString("N");
        internal bool Running { get { return process != null && !process.HasExited; } }

        private static string Digest(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        internal readonly int ApiPort;

        private static int PrivatePort(int avoid)
        {
            int port;
            do
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                try
                {
                    listener.Start();
                    port = ((IPEndPoint)listener.LocalEndpoint).Port;
                }
                finally { listener.Stop(); }
            } while (port == avoid);
            return port;
        }

        private static void Extract(string name, string dest)
        {
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var resource = Assets.Open(name))
                using (Stream input = name == "official.exe.gz" ? (Stream)new GZipStream(resource, CompressionMode.Decompress) : resource)
                using (var output = File.Create(temp))
                {
                    byte[] buffer = new byte[81920];
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, n);
                }
                if (!File.Exists(dest)) File.Move(temp, dest);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal ManagedRelay(string directory, int port, string protocol, string host, bool official)
        {
            // Fail before extraction and give a useful error instead of a dead child and an empty QR.
            var probe=new TcpListener(IPAddress.Any,port);
            try { probe.Start(1); }
            catch (SocketException ex)
            {
                throw new IOException("TCP "+port+" ("+ex.ErrorCode+"): "+ex.Message+" Choose another port.",ex);
            }
            finally { probe.Stop(); }
            ApiPort = official ? PrivatePort(port) : port;
            string hash;
            if (official)
            {
                using (var reader = new StreamReader(Assets.Open("official.sha256"))) hash = reader.ReadToEnd().Trim();
            }
            else
            {
                using (var input = Assets.Open("relay.exe")) hash = Digest(input);
            }
            directory = Path.GetFullPath(directory);
            string dir = Path.Combine(directory, hash.Substring(0, 16));
            Directory.CreateDirectory(dir);
            string exe = Path.Combine(dir, official ? "dglab-official.exe" : "simple-custom-dg-lab-server.exe");
            if (!File.Exists(exe)) Extract(official ? "official.exe.gz" : "relay.exe", exe);
            using (var file = File.OpenRead(exe))
                if (Digest(file) != hash) throw new IOException("Relay verification failed: " + exe);
            options = new ProcessStartInfo {
                FileName = exe, Arguments = official ? "" : "--managed", WorkingDirectory = dir,
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
            };
            options.EnvironmentVariables["DGLAB_HTTP_TOKEN"] = Token;
            if (official)
            {
                options.EnvironmentVariables["DGLAB_PROTOCOL"] = protocol;
                options.EnvironmentVariables["DGLAB_API_PORT"] = ApiPort.ToString();
                options.EnvironmentVariables["DGLAB_HOST"] = DirectLink.ResolveHost(host);
                options.EnvironmentVariables["PORT"] = port.ToString();
            }
            else
            {
                string config = Path.Combine(directory, "config.toml");
                if (!File.Exists(config)) Extract("config.toml", config);
                if(!string.IsNullOrEmpty(host))
                    options.EnvironmentVariables["DGLAB_PAIR_HOST"]=DirectLink.ResolveHost(host);
                string projectHash;
                using (var input = Assets.Open("wave-projects.json")) projectHash = Digest(input);
                string projects = Path.Combine(dir, "projects-" + projectHash.Substring(0, 16) + ".json");
                if (!File.Exists(projects)) Extract("wave-projects.json", projects);
                using (var file = File.OpenRead(projects))
                    if (Digest(file) != projectHash) throw new IOException("Invalid project configuration");
                options.EnvironmentVariables["DGLAB_WAVE_PROJECTS"] = projects;
                options.EnvironmentVariables["DGLAB_WAVE_FILE"] = WavePaths.LibraryFile();
                options.EnvironmentVariables["DGLAB_CONFIG"] = config;
                options.EnvironmentVariables["DGLAB_PORT"] = port.ToString();
            }
        }

        internal void Start()
        {
            process = Process.Start(options);
        }

        public void Dispose()
        {
            if (process == null) return;
            try
            {
                if (!Running) return;
                process.StandardInput.Close();
                if (!process.WaitForExit(6000) && !process.HasExited)
                {
                    process.Kill();
                    if (!process.WaitForExit(2000)) throw new IOException("Relay shutdown timed out");
                }
            }
            finally { process.Dispose(); process = null; }
        }
    }
}
