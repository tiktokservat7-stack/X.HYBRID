using System;

namespace XHybridMobile
{
    // Memes domaines que le proxy du PC (HybridProxy.cs) : seuls ceux-la sont
    // envoyes vers le serveur prive. Tout le reste (compte Epic, vrais serveurs
    // de partie...) garde la vraie adresse DNS.
    public static class GameHosts
    {
        public static bool Matches(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            var h = host.TrimEnd('.').ToLowerInvariant();
            return h.Contains("fngw")
                || h.Contains("fortnitecontent")
                || h.Contains("fortnite-public-service")
                || h.StartsWith("prm-dialogue-public-api")
                || h.Contains("matchmaker")
                || h.StartsWith("mm.") || h.StartsWith("mm-")
                || h.StartsWith("ws.mm")
                || h.Contains("lawinserver");
        }
    }
}
