using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using Android.Runtime;

namespace XHybridMobile
{
    // VPN local sans root : seul le DNS de Fortnite passe dans le tunnel.
    // Pour les domaines de jeu (GameHosts), on repond l'adresse IP du PC ;
    // pour tous les autres, on relaie la requete au vrai DNS de la connexion.
    // Aucun trafic du jeu n'est dechiffre ni ralenti ici : le PC s'occupe du TLS.
    // Declare en entier dans AndroidManifest.xml (permission BIND_VPN_SERVICE,
    // intent-filter android.net.VpnService, type specialUse et propriete).
    [Register("com.xhybrid.mobile.VpnDnsService")]
    public class VpnDnsService : VpnService
    {
        public const string ActionStart = "com.xhybrid.mobile.action.START";
        public const string ActionStop = "com.xhybrid.mobile.action.STOP";
        public const string ExtraPcIp = "pcIp";

        public static volatile bool Running;
        public static volatile string LastError;

        const string VpnAddress = "10.111.222.1";
        const string DnsAddress = "10.111.222.2";
        const string ChannelId = "xhybrid_vpn";
        const int NotificationId = 4201;

        sealed class TunnelState
        {
            public ParcelFileDescriptor Tun;
            public int Fd;
            public volatile bool Stop;
            public volatile Java.Net.DatagramSocket Socket;
        }

        volatile TunnelState _tunnel;
        string _pcIp = MobileConfig.DefaultPcIp;

        public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
        {
            var action = intent?.Action;
            if (action == ActionStop)
            {
                StopTunnel();
                try { StopForeground(true); } catch (Exception) { }
                StopSelf();
                return StartCommandResult.NotSticky;
            }
            if (action != ActionStart)
            {
                StopSelf();
                return StartCommandResult.NotSticky;
            }

            var ip = intent.GetStringExtra(ExtraPcIp);
            var wanted = MobileConfig.IsValidIpv4(ip) ? ip.Trim() : MobileConfig.DefaultPcIp;
            bool changed = !string.Equals(wanted, _pcIp, StringComparison.Ordinal);
            _pcIp = wanted;

            try
            {
                // type "specialUse" declare dans AndroidManifest.xml : la forme a 2
                // arguments marche sur toutes les versions (Android 14+ lit le manifeste).
                StartForeground(NotificationId, BuildNotification());
            }
            catch (Exception e)
            {
                // sans service au premier plan, Android tue le processus au bout de
                // quelques secondes : on arrete proprement et on affiche la raison.
                LastError = "Notification du mode privé refusée : " + e.Message;
                StopSelf();
                return StartCommandResult.NotSticky;
            }

            // un seul tunnel suffit : l'adresse du PC est relue a chaque requete DNS.
            // si elle a change, on met juste la notification a jour.
            if (_tunnel == null) StartTunnel();
            else if (changed)
            {
                try { StartForeground(NotificationId, BuildNotification()); } catch (Exception) { }
            }
            return StartCommandResult.NotSticky;
        }

        bool IsFortniteInstalled()
        {
            try { PackageManager.GetPackageInfo(MobileConfig.FortnitePackage, 0); return true; }
            catch (Exception) { return false; }
        }

        void StartTunnel()
        {
            LastError = null;
            ParcelFileDescriptor tun = null;
            try
            {
                if (!IsFortniteInstalled())
                {
                    LastError = "Fortnite n'est pas installé sur ce téléphone.";
                    StopSelf();
                    return;
                }
                if (!MobileConfig.IsValidIpv4(_pcIp))
                {
                    LastError = "Adresse IP du PC invalide.";
                    StopSelf();
                    return;
                }

                var builder = new Builder(this);
                builder.SetSession("X.HYBRID");
                builder.AddAddress(VpnAddress, 32);
                builder.AddDnsServer(DnsAddress);
                builder.AddRoute(DnsAddress, 32);
                builder.AddAllowedApplication(MobileConfig.FortnitePackage);
                builder.SetBlocking(true);

                tun = builder.Establish();
                if (tun == null)
                {
                    LastError = "Android a refusé de créer le VPN (autorisation refusée ?).";
                    StopSelf();
                    return;
                }
                var state = new TunnelState { Tun = tun, Fd = tun.Fd };
                _tunnel = state;
                Running = true;
                new Thread(() => RunTunnel(state)) { IsBackground = true, Name = "xhybrid-dns" }.Start();
                tun = null; // le descripteur appartient maintenant au thread du tunnel
            }
            catch (Exception e)
            {
                if (tun != null) { try { tun.Close(); } catch (Exception) { } }
                LastError = "VPN : " + e.Message;
                StopTunnel();
                StopSelf();
            }
        }

        void RunTunnel(TunnelState state)
        {
            try
            {
                var input = new Java.IO.FileInputStream(state.Tun.FileDescriptor);
                var output = new Java.IO.FileOutputStream(state.Tun.FileDescriptor);
                var buf = new byte[32768];
                // Attend des donnees avec poll() et un delai court : un Read() bloque
                // ne se reveille pas quand on ferme le descripteur depuis un autre thread,
                // le thread resterait bloque et garderait l'interface VPN ouverte.
                while (!state.Stop)
                {
                    int ready = WaitReadable(state);
                    if (ready < 0) break;
                    if (ready == 0) continue;
                    int n;
                    try { n = input.Read(buf); }
                    catch (Exception) { break; }
                    if (n <= 0) continue;
                    try
                    {
                        var reply = HandlePacket(state, buf, n);
                        if (reply != null) output.Write(reply);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            finally
            {
                // Ferme le descripteur depuis ce thread une fois la lecture terminee :
                // Android detruit alors l'interface VPN (tun) et libere le service.
                try { state.Tun.Close(); } catch (Exception) { }
                if (ReferenceEquals(_tunnel, state))
                {
                    Running = false;
                    _tunnel = null;
                }
            }
        }

        const short PollIn = 0x0001;
        const short PollErr = 0x0008;
        const short PollHup = 0x0010;
        const short PollNval = 0x0020;

        [StructLayout(LayoutKind.Sequential)]
        struct PollFd
        {
            public int Fd;
            public short Events;
            public short Revents;
        }

        [DllImport("libc", EntryPoint = "poll", SetLastError = true)]
        static extern int Poll(ref PollFd fds, nuint nfds, int timeoutMs);

        // 1 = donnees a lire, 0 = delai ecoule (on verifie Stop), -1 = arret ou tunnel mort
        static int WaitReadable(TunnelState state)
        {
            var p = new PollFd { Fd = state.Fd, Events = PollIn };
            while (!state.Stop)
            {
                p.Revents = 0;
                int r = Poll(ref p, 1, 400);
                if (r > 0)
                {
                    if ((p.Revents & PollIn) != 0) return 1;
                    // erreur, fin de flux ou descripteur invalide : inutile de continuer
                    if ((p.Revents & (PollErr | PollHup | PollNval)) != 0) return -1;
                }
            }
            return -1;
        }

        byte[] HandlePacket(TunnelState state, byte[] pkt, int len)
        {
            int dnsOffset, dnsLength;
            if (!DnsWire.TryGetUdpDnsQuery(pkt, len, out dnsOffset, out dnsLength)) return null;
            var dns = new byte[dnsLength];
            Array.Copy(pkt, dnsOffset, dns, 0, dnsLength);

            DnsWire.Question q;
            if (!DnsWire.TryParseQuery(dns, dnsLength, out q)) return null;

            byte[] answer;
            if (GameHosts.Matches(q.Name))
            {
                if (q.Type == 1 && q.Class == 1)
                {
                    IPAddress pc;
                    if (!IPAddress.TryParse(_pcIp, out pc)) return null;
                    answer = DnsWire.BuildA(q, pc, 60);
                }
                else if (q.Type == 28 || q.Class != 1)
                {
                    answer = DnsWire.BuildNoData(q);
                }
                else
                {
                    answer = ForwardUpstream(state, dns, dnsLength);
                }
            }
            else
            {
                answer = ForwardUpstream(state, dns, dnsLength);
            }

            if (answer == null) answer = DnsWire.BuildServFail(q);
            return DnsWire.BuildUdpReply(pkt, len, answer);
        }

        byte[] ForwardUpstream(TunnelState state, byte[] query, int length)
        {
            foreach (var server in UpstreamServers())
            {
                if (state.Stop) return null;
                Java.Net.DatagramSocket sock = null;
                try
                {
                    sock = new Java.Net.DatagramSocket();
                    // publie le socket pour que StopTunnel() puisse le fermer et debloquer Receive()
                    state.Socket = sock;
                    if (state.Stop) return null;
                    Protect(sock);
                    sock.SoTimeout = 2500;
                    var addr = Java.Net.InetAddress.GetByName(server);
                    var send = new Java.Net.DatagramPacket(query, length, addr, 53);
                    sock.Send(send);
                    var buf = new byte[4096];
                    var recv = new Java.Net.DatagramPacket(buf, buf.Length);
                    sock.Receive(recv);
                    int n = recv.Length;
                    // La reponse est ecrite dans le tableau Java du DatagramPacket :
                    // le tableau "buf" manage reste vide. Il faut lire recv.Data.
                    var data = recv.GetData();
                    if (data != null && n >= 12 && n <= data.Length
                        && data[0] == query[0] && data[1] == query[1])
                    {
                        var res = new byte[n];
                        Array.Copy(data, 0, res, 0, n);
                        return res;
                    }
                }
                catch (Exception) { }
                finally
                {
                    if (sock != null)
                    {
                        if (ReferenceEquals(state.Socket, sock)) state.Socket = null;
                        try { sock.Close(); } catch (Exception) { }
                    }
                }
            }
            return null;
        }

        // DNS de la vraie connexion (on ignore le reseau VPN lui-meme, sinon boucle).
        List<string> UpstreamServers()
        {
            var list = new List<string>();
            try
            {
                var cm = (ConnectivityManager)GetSystemService(ConnectivityService);
                if (cm != null)
                {
                    foreach (var net in cm.GetAllNetworks())
                    {
                        var caps = cm.GetNetworkCapabilities(net);
                        if (caps == null) continue;
                        if (!caps.HasCapability(NetCapability.Internet)) continue;
                        if (caps.HasTransport(TransportType.Vpn)) continue;
                        var lp = cm.GetLinkProperties(net);
                        if (lp == null || lp.DnsServers == null) continue;
                        foreach (var dns in lp.DnsServers)
                        {
                            var s = dns.HostAddress;
                            if (!string.IsNullOrEmpty(s) && s.IndexOf(':') < 0 && !list.Contains(s)) list.Add(s);
                        }
                    }
                }
            }
            catch (Exception) { }
            if (list.Count == 0)
            {
                list.Add("1.1.1.1");
                list.Add("8.8.8.8");
            }
            return list;
        }

        void StopTunnel()
        {
            Running = false;
            var state = _tunnel;
            _tunnel = null;
            if (state == null) return;
            // Le thread du tunnel voit le drapeau au prochain poll (400 ms au plus).
            // S'il attend une reponse DNS (Receive), on ferme le socket pour le debloquer
            // tout de suite : il sort de la boucle et ferme lui-meme le descripteur tun.
            state.Stop = true;
            var sock = state.Socket;
            if (sock != null) { try { sock.Close(); } catch (Exception) { } }
        }

        public override void OnRevoke()
        {
            StopTunnel();
            StopSelf();
            base.OnRevoke();
        }

        public override void OnDestroy()
        {
            StopTunnel();
            try { StopForeground(true); } catch (Exception) { }
            base.OnDestroy();
        }

        Notification BuildNotification()
        {
            var nm = (NotificationManager)GetSystemService(NotificationService);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                var ch = new NotificationChannel(ChannelId, "Mode privé X.HYBRID", NotificationImportance.Low);
                ch.Description = "Redirige le DNS de Fortnite vers le PC X.HYBRID";
                nm.CreateNotificationChannel(ch);
            }

            var open = new Intent(this, typeof(MainActivity));
            open.AddFlags(ActivityFlags.SingleTop);
            var pi = PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.Immutable);

            Notification.Builder b = Build.VERSION.SdkInt >= BuildVersionCodes.O
                ? new Notification.Builder(this, ChannelId)
                : new Notification.Builder(this);
            b.SetContentTitle("X.HYBRID · mode privé actif");
            b.SetContentText("Fortnite → serveur privé " + _pcIp);
            b.SetSmallIcon(Resource.Mipmap.ic_launcher);
            b.SetOngoing(true);
            b.SetContentIntent(pi);
            return b.Build();
        }
    }
}
