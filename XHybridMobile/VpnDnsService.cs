using System;
using System.Collections.Generic;
using System.Net;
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

        Thread _thread;
        ParcelFileDescriptor _tun;
        volatile bool _stop;
        string _pcIp = MobileConfig.DefaultPcIp;

        public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
        {
            var action = intent?.Action;
            if (action == ActionStop)
            {
                StopTunnel();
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

            if (_thread != null && changed) StopTunnel();
            if (_thread == null) StartTunnel();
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

                _tun = builder.Establish();
                if (_tun == null)
                {
                    LastError = "Android a refusé de créer le VPN (autorisation refusée ?).";
                    StopSelf();
                    return;
                }
                _stop = false;
                Running = true;
                _thread = new Thread(RunTunnel) { IsBackground = true, Name = "xhybrid-dns" };
                _thread.Start();
            }
            catch (Exception e)
            {
                LastError = "VPN : " + e.Message;
                StopTunnel();
                StopSelf();
            }
        }

        void RunTunnel()
        {
            var me = Thread.CurrentThread;
            try
            {
                var input = new Java.IO.FileInputStream(_tun.FileDescriptor);
                var output = new Java.IO.FileOutputStream(_tun.FileDescriptor);
                var buf = new byte[32768];
                while (!_stop)
                {
                    int n;
                    try { n = input.Read(buf); }
                    catch (Exception) { break; }
                    if (n <= 0) continue;
                    try
                    {
                        var reply = HandlePacket(buf, n);
                        if (reply != null) output.Write(reply);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            finally
            {
                // si un nouveau tunnel a remplace celui-ci, on ne touche pas a son etat
                if (ReferenceEquals(_thread, me))
                {
                    Running = false;
                    _thread = null;
                }
            }
        }

        byte[] HandlePacket(byte[] pkt, int len)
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
                    answer = ForwardUpstream(dns, dnsLength);
                }
            }
            else
            {
                answer = ForwardUpstream(dns, dnsLength);
            }

            if (answer == null) answer = DnsWire.BuildServFail(q);
            return DnsWire.BuildUdpReply(pkt, len, answer);
        }

        byte[] ForwardUpstream(byte[] query, int length)
        {
            foreach (var server in UpstreamServers())
            {
                try
                {
                    using (var sock = new Java.Net.DatagramSocket())
                    {
                        Protect(sock);
                        sock.SoTimeout = 2500;
                        var addr = Java.Net.InetAddress.GetByName(server);
                        var send = new Java.Net.DatagramPacket(query, length, addr, 53);
                        sock.Send(send);
                        var buf = new byte[4096];
                        var recv = new Java.Net.DatagramPacket(buf, buf.Length);
                        sock.Receive(recv);
                        int n = recv.Length;
                        if (n >= 12 && buf[0] == query[0] && buf[1] == query[1])
                        {
                            var res = new byte[n];
                            Array.Copy(buf, 0, res, 0, n);
                            return res;
                        }
                    }
                }
                catch (Exception) { }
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
            _stop = true;
            Running = false;
            try { if (_tun != null) _tun.Close(); } catch (Exception) { }
            _tun = null;
            _thread = null;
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
