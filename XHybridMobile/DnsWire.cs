using System;
using System.Net;
using System.Text;

namespace XHybridMobile
{
    // Lecture / ecriture de petits paquets DNS (questions A / AAAA) et
    // encapsulation dans un paquet IPv4/UDP. Aucune dependance Android :
    // ce fichier est aussi teste sur PC.
    public static class DnsWire
    {
        public class Question
        {
            public ushort Id;
            public string Name;
            public ushort Type;
            public ushort Class;
            public int End;        // index juste apres la question (debut des reponses)
            public byte[] Raw;     // paquet recu (copie)
        }

        public static bool TryParseQuery(byte[] packet, int length, out Question question)
        {
            question = null;
            if (packet == null || length < 12 || length > packet.Length) return false;
            int flags = (packet[2] << 8) | packet[3];
            if ((flags & 0x8000) != 0) return false;          // deja une reponse
            int qd = (packet[4] << 8) | packet[5];
            if (qd != 1) return false;

            int p = 12;
            var sb = new StringBuilder();
            while (true)
            {
                if (p >= length) return false;
                int len = packet[p++];
                if (len == 0) break;
                if ((len & 0xC0) != 0 || len > 63 || p + len > length) return false;
                if (sb.Length > 0) sb.Append('.');
                sb.Append(Encoding.ASCII.GetString(packet, p, len));
                p += len;
                if (sb.Length > 253) return false;
            }
            if (p + 4 > length) return false;

            var q = new Question();
            q.Id = (ushort)((packet[0] << 8) | packet[1]);
            q.Name = sb.ToString();
            q.Type = (ushort)((packet[p] << 8) | packet[p + 1]);
            q.Class = (ushort)((packet[p + 2] << 8) | packet[p + 3]);
            q.End = p + 4;
            q.Raw = new byte[length];
            Buffer.BlockCopy(packet, 0, q.Raw, 0, length);
            question = q;
            return true;
        }

        // Reponse avec une adresse IPv4 (enregistrement A).
        public static byte[] BuildA(Question q, IPAddress address, int ttl)
        {
            var ip = address.GetAddressBytes();
            if (ip.Length != 4) return BuildNoData(q);
            var resp = new byte[q.End + 16];
            Array.Copy(q.Raw, 0, resp, 0, q.End);
            resp[2] = (byte)(0x81 | (q.Raw[2] & 0x01));      // QR=1, RD copie
            resp[3] = 0x80;                                   // RA=1, RCODE=0
            resp[6] = 0x00; resp[7] = 0x01;                   // ANCOUNT = 1
            resp[8] = 0; resp[9] = 0; resp[10] = 0; resp[11] = 0;
            int p = q.End;
            resp[p++] = 0xC0; resp[p++] = 0x0C;               // pointeur vers le nom demande
            resp[p++] = 0x00; resp[p++] = 0x01;               // TYPE A
            resp[p++] = 0x00; resp[p++] = 0x01;               // CLASS IN
            resp[p++] = (byte)(ttl >> 24); resp[p++] = (byte)(ttl >> 16);
            resp[p++] = (byte)(ttl >> 8); resp[p++] = (byte)ttl;
            resp[p++] = 0x00; resp[p++] = 0x04;               // RDLENGTH
            Array.Copy(ip, 0, resp, p, 4);
            return resp;
        }

        // Reponse sans donnee (ex. AAAA pour un domaine redirige : pas d'IPv6).
        public static byte[] BuildNoData(Question q)
        {
            return BuildEmpty(q, 0);
        }

        public static byte[] BuildServFail(Question q)
        {
            return BuildEmpty(q, 2);
        }

        static byte[] BuildEmpty(Question q, int rcode)
        {
            var resp = new byte[q.End];
            Array.Copy(q.Raw, 0, resp, 0, q.End);
            resp[2] = (byte)(0x81 | (q.Raw[2] & 0x01));
            resp[3] = (byte)(0x80 | (rcode & 0x0F));
            resp[6] = 0; resp[7] = 0;
            resp[8] = 0; resp[9] = 0; resp[10] = 0; resp[11] = 0;
            return resp;
        }

        // Extrait la charge DNS d'un paquet IPv4/UDP recu du VPN (port 53).
        public static bool TryGetUdpDnsQuery(byte[] packet, int length, out int dnsOffset, out int dnsLength)
        {
            dnsOffset = 0;
            dnsLength = 0;
            if (packet == null || length < 28) return false;
            if ((packet[0] >> 4) != 4) return false;
            int ihl = (packet[0] & 0x0F) * 4;
            if (ihl < 20 || ihl + 8 > length) return false;
            if (packet[9] != 17) return false;                 // UDP
            int dstPort = (packet[ihl + 2] << 8) | packet[ihl + 3];
            if (dstPort != 53) return false;
            int udpLength = (packet[ihl + 4] << 8) | packet[ihl + 5];
            if (udpLength < 8 || ihl + udpLength > length) return false;
            dnsOffset = ihl + 8;
            dnsLength = udpLength - 8;
            return dnsLength >= 12;
        }

        // Construit le paquet IPv4/UDP de reponse (adresses et ports echanges).
        public static byte[] BuildUdpReply(byte[] request, int requestLength, byte[] payload)
        {
            if (request == null || requestLength < 28 || payload == null) return null;
            if ((request[0] >> 4) != 4) return null;
            int ihl = (request[0] & 0x0F) * 4;
            if (ihl < 20 || ihl + 8 > requestLength) return null;

            int udpLen = 8 + payload.Length;
            int total = ihl + udpLen;
            var pkt = new byte[total];
            pkt[0] = 0x45;
            pkt[2] = (byte)(total >> 8); pkt[3] = (byte)total;
            pkt[6] = 0x40;                                     // DF
            pkt[8] = 64;                                       // TTL
            pkt[9] = 17;                                       // UDP
            Array.Copy(request, 16, pkt, 12, 4);               // destination = source d'origine
            Array.Copy(request, 12, pkt, 16, 4);               // source = destination d'origine

            int sum = 0;
            for (int i = 0; i < ihl; i += 2) sum += (pkt[i] << 8) | pkt[i + 1];
            while ((sum >> 16) != 0) sum = (sum & 0xFFFF) + (sum >> 16);
            sum = ~sum & 0xFFFF;
            pkt[10] = (byte)(sum >> 8); pkt[11] = (byte)sum;

            Array.Copy(request, ihl + 2, pkt, ihl, 2);         // port source = 53
            Array.Copy(request, ihl, pkt, ihl + 2, 2);         // port destination = port client
            pkt[ihl + 4] = (byte)(udpLen >> 8); pkt[ihl + 5] = (byte)udpLen;
            pkt[ihl + 6] = 0; pkt[ihl + 7] = 0;                // checksum UDP facultatif en IPv4
            Array.Copy(payload, 0, pkt, ihl + 8, payload.Length);
            return pkt;
        }
    }
}
