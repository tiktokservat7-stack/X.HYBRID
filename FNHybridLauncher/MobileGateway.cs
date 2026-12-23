using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace FNHybrid
{
    // Passerelle pour l'application Android X.HYBRID Mobile.
    //
    // L'application Android intercepte uniquement le DNS de Fortnite (VPN local)
    // et repond l'adresse IP locale du PC pour les domaines du jeu. Le jeu se
    // connecte alors directement au PC :
    //   - port 443  : TLS transparent. Le certificat FNHybrid CA est choisi avec
    //                 le SNI du client, puis on aiguille exactement comme le proxy
    //                 PC (ShopRouter pour fngw/fortnitecontent, sinon LawinServer
    //                 sur 80 ou 8081).
    //   - port 8082 : HTTP d'information pour l'application (etat du serveur et
    //                 telechargement du certificat CA).
    //
    // La passerelle est optionnelle : si un port est occupe (pare-feu, autre
    // programme), elle l'ecrit dans le journal et le proxy PC n'est pas touche.
    public static class MobileGateway
    {
        public const int InfoPort = 8082;
        const int TlsPort = 443;

        sealed class Entry
        {
            public TcpListener Listener;
            public bool Info;
        }

        static readonly object _lock = new object();
        static readonly List<Entry> _entries = new List<Entry>();
        static readonly List<string> _ips = new List<string>();
        static volatile bool _running;

        public static string[] Addresses
        {
            get { lock (_ips) return _ips.ToArray(); }
        }

        public static bool Running { get { return _running; } }

        public static void Start()
        {
            if (_running) return;
            _running = true;
            try
            {
                HybridProxy.EnsureCa();

                var ips = LanAddresses();
                foreach (var ip in ips) StartListener(ip, TlsPort, false);
                foreach (var ip in ips) StartListener(ip, InfoPort, true);

                if (ips.Count > 0)
                {
                    EnsureFirewallRule();
                    FileLog.Write("[MOBILE] Passerelle Android prete : " + string.Join(", ", Addresses)
                        + " (TLS " + TlsPort + ", infos " + InfoPort + ")");
                }
                else
                {
                    FileLog.Write("[MOBILE] Aucune adresse reseau locale : passerelle Android non demarree.");
                }
            }
            catch (Exception e)
            {
                FileLog.Write("[MOBILE] demarrage impossible : " + e.Message);
            }
        }

        public static void Stop()
        {
            _running = false;
            lock (_lock)
            {
                foreach (var e in _entries)
                {
                    try { if (e.Listener != null) e.Listener.Stop(); } catch (Exception) { }
                }
                _entries.Clear();
            }
            lock (_ips) _ips.Clear();
        }

        // IPv4 locales joignables depuis le telephone (Wi-Fi / Ethernet du PC).
        // Les cartes virtuelles (WSL, Hyper-V, VPN...) sont ignorees.
        static List<IPAddress> LanAddresses()
        {
            var result = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                        || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var text = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
                    if (text.Contains("virtual") || text.Contains("hyper-v") || text.Contains("vethernet")
                        || text.Contains("wsl") || text.Contains("vmware") || text.Contains("virtualbox")
                        || text.Contains("loopback") || text.Contains("warp") || text.Contains("tailscale")
                        || text.Contains("zerotier") || text.Contains("bluetooth") || text.Contains("tap-"))
                        continue;

                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        var a = ua.Address;
                        if (a == null || a.AddressFamily != AddressFamily.InterNetwork) continue;
                        var b = a.GetAddressBytes();
                        if (b[0] == 127 || b[0] == 0 || (b[0] == 169 && b[1] == 254)) continue;
                        // reseaux prives uniquement (Wi-Fi/Ethernet de la maison) :
                        // 10/8, 172.16/12, 192.168/16. Les IP publiques des cartes
                        // VPN (Radmin 26.x...) ne servent pas au telephone.
                        bool priv = b[0] == 10
                            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                            || (b[0] == 192 && b[1] == 168);
                        if (!priv) continue;
                        bool seen = false;
                        foreach (var k in result) if (k.Equals(a)) { seen = true; break; }
                        if (!seen) result.Add(a);
                    }
                }
            }
            catch (Exception) { }
            return result;
        }

        static void StartListener(IPAddress ip, int port, bool info)
        {
            try
            {
                var listener = new TcpListener(ip, port);
                listener.Start();
                var entry = new Entry { Listener = listener, Info = info };
                lock (_lock) _entries.Add(entry);
                lock (_ips)
                {
                    var key = ip.ToString();
                    if (!_ips.Contains(key)) _ips.Add(key);
                }
                Task.Run(() => AcceptLoop(entry));
            }
            catch (Exception e)
            {
                FileLog.Write("[MOBILE] " + ip + ":" + port + " indisponible : " + e.Message);
            }
        }

        static async Task AcceptLoop(Entry entry)
        {
            while (_running && entry.Listener != null)
            {
                TcpClient client;
                try { client = await entry.Listener.AcceptTcpClientAsync(); }
                catch (Exception) { break; }
                var c = client;
                if (entry.Info) { var ignoredInfo = Task.Run(() => HandleInfoClient(c)); }
                else { var ignoredTls = Task.Run(() => HandleTlsClient(c)); }
            }
        }

        // ---------- TLS transparent (port 443) ----------

        static async Task HandleTlsClient(TcpClient client)
        {
            try
            {
                var sock = client.Client;
                var head = new byte[4096];
                int got = 0;
                var until = DateTime.UtcNow.AddMilliseconds(2500);
                while (DateTime.UtcNow < until)
                {
                    int n;
                    try { n = sock.Receive(head, 0, head.Length, SocketFlags.Peek); }
                    catch (SocketException) { n = -1; }
                    if (n > 0)
                    {
                        got = n;
                        if (got >= 5)
                        {
                            int recordLength = (head[3] << 8) | head[4];
                            if (got >= 5 + recordLength) break;
                        }
                    }
                    else if (n < 0) break;
                    await Task.Delay(20);
                }

                if (got < 5 || head[0] != 0x16) return;   // pas un ClientHello TLS
                var sni = ParseSni(head, got);
                if (string.IsNullOrEmpty(sni) || !HybridProxy.IsGameHostException(sni))
                {
                    FileLog.Write("[MOBILE] TLS refuse : " + (string.IsNullOrEmpty(sni) ? "(sans SNI)" : sni));
                    return;
                }

                var cert = HybridProxy.CertFor(sni);
                using (var ssl = new SslStream(client.GetStream(), false))
                {
                    await ssl.AuthenticateAsServerAsync(cert, false, SslProtocols.Tls12, false);
                    FileLog.Write("[MOBILE] " + sni + " -> serveur prive");
                    if (ShopRouter.HandlesHost(sni))
                    {
                        await ShopRouter.Serve(ssl, sni, HybridProxy.BackendPort(sni),
                            (h, p) => HybridProxy.ConnectSmart(h, p));
                    }
                    else
                    {
                        using (var backend = new TcpClient())
                        {
                            await backend.ConnectAsync(IPAddress.Loopback, HybridProxy.BackendPort(sni));
                            await HybridProxy.Pump2(ssl, backend.GetStream());
                        }
                    }
                }
            }
            catch (AuthenticationException) { }
            catch (IOException) { }
            catch (Exception e) { FileLog.Write("[MOBILE] TLS erreur : " + e.Message); }
            finally { try { client.Close(); } catch (Exception) { } }
        }

        // Nom d'hote demande par le client TLS (extension server_name du ClientHello).
        static string ParseSni(byte[] b, int len)
        {
            try
            {
                int p = 5;                                     // en-tete d'enregistrement TLS
                if (p + 4 > len || b[p] != 0x01) return null;  // handshake ClientHello
                p += 4;                                        // type + longueur (3 octets)
                p += 2 + 32;                                   // version + random
                if (p >= len) return null;
                p += 1 + b[p];                                 // session id
                if (p + 2 > len) return null;
                p += 2 + ((b[p] << 8) | b[p + 1]);             // suites de chiffrement
                if (p >= len) return null;
                p += 1 + b[p];                                 // compression
                if (p + 2 > len) return null;
                int extEnd = p + 2 + ((b[p] << 8) | b[p + 1]);
                p += 2;
                if (extEnd > len) extEnd = len;
                while (p + 4 <= extEnd)
                {
                    int type = (b[p] << 8) | b[p + 1];
                    int elen = (b[p + 2] << 8) | b[p + 3];
                    p += 4;
                    if (p + elen > extEnd) break;
                    if (type == 0)
                    {
                        int q = p + 2;                         // liste des noms
                        int end = p + elen;
                        while (q + 3 <= end)
                        {
                            int nameType = b[q];
                            int nlen = (b[q + 1] << 8) | b[q + 2];
                            q += 3;
                            if (q + nlen > end) break;
                            if (nameType == 0) return Encoding.ASCII.GetString(b, q, nlen);
                            q += nlen;
                        }
                    }
                    p += elen;
                }
            }
            catch (Exception) { }
            return null;
        }

        // ---------- HTTP d'information (port 8082) ----------

        static async Task HandleInfoClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 4000;
                    client.SendTimeout = 4000;
                    var ns = client.GetStream();
                    var buf = new byte[8192];
                    var acc = new MemoryStream();
                    while (acc.Length < 16384)
                    {
                        int r = await ns.ReadAsync(buf, 0, buf.Length);
                        if (r <= 0) break;
                        acc.Write(buf, 0, r);
                        var sofar = Encoding.ASCII.GetString(acc.ToArray());
                        if (sofar.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
                    }
                    var text = Encoding.ASCII.GetString(acc.ToArray());
                    int le = text.IndexOf("\r\n", StringComparison.Ordinal);
                    if (le < 0) return;
                    var parts = text.Substring(0, le).Split(' ');
                    if (parts.Length < 2) return;
                    var path = parts[1];
                    int q = path.IndexOf('?');
                    if (q >= 0) path = path.Substring(0, q);
                    path = path.ToLowerInvariant();

                    if (path == "/xhybrid/status")
                    {
                        var addrs = Addresses;
                        var sb = new StringBuilder();
                        sb.Append("{\"app\":\"X.HYBRID\",\"version\":\"").Append(AppInfo.Version)
                          .Append("\",\"service\":\"mobile-gateway\",\"server\":true,\"tlsPort\":").Append(TlsPort)
                          .Append(",\"infoPort\":").Append(InfoPort).Append(",\"addresses\":[");
                        for (int i = 0; i < addrs.Length; i++)
                        {
                            if (i > 0) sb.Append(',');
                            sb.Append('"').Append(addrs[i]).Append('"');
                        }
                        sb.Append("]}");
                        await SendHttp(ns, "200 OK", "application/json; charset=utf-8",
                            Encoding.UTF8.GetBytes(sb.ToString()));
                    }
                    else if (path == "/xhybrid/ca.cer")
                    {
                        HybridProxy.EnsureCa();
                        var bytes = File.ReadAllBytes(HybridProxy.CaCerPath);
                        await SendHttp(ns, "200 OK", "application/x-x509-ca-cert", bytes);
                    }
                    else
                    {
                        await SendHttp(ns, "404 Not Found", "text/plain; charset=utf-8",
                            Encoding.UTF8.GetBytes("X.HYBRID : ressource inconnue"));
                    }
                }
                catch (Exception e) { FileLog.Write("[MOBILE] infos : " + e.Message); }
            }
        }

        static async Task SendHttp(NetworkStream ns, string status, string contentType, byte[] body)
        {
            var head = "HTTP/1.1 " + status + "\r\n"
                + "Content-Type: " + contentType + "\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            await ns.WriteAsync(hb, 0, hb.Length);
            if (body.Length > 0) await ns.WriteAsync(body, 0, body.Length);
            await ns.FlushAsync();
        }

        // ---------- pare-feu Windows (connexions du telephone vers le PC) ----------

        static void EnsureFirewallRule()
        {
            try
            {
                var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                if (!principal.IsInRole(WindowsBuiltInRole.Administrator)) return;

                string exe = Process.GetCurrentProcess().MainModule.FileName;
                // On remplace toujours la regle : elle doit autoriser CE programme
                // (une regle d'une ancienne version ou d'un test bloquerait le telephone).
                RunHidden("netsh", "advfirewall firewall delete rule name=\"X.HYBRID Mobile\"");
                // public aussi : Windows classe souvent le Wi-Fi de la maison en "Public".
                int code = RunHidden("netsh", "advfirewall firewall add rule name=\"X.HYBRID Mobile\" dir=in action=allow program=\""
                    + exe + "\" enable=yes profile=private,domain,public");
                if (code == 0) FileLog.Write("[MOBILE] Regle pare-feu Windows ajoutee (reseau prive).");
                else FileLog.Write("[MOBILE] Regle pare-feu Windows non ajoutee (code " + code + ").");
            }
            catch (Exception) { }
        }

        static int RunHidden(string file, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(8000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch (Exception) { return -1; }
        }
    }
}
