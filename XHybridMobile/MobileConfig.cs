using Android.App;
using Android.Content;

namespace XHybridMobile
{
    // Reglages partages par l'application (IP du PC, port de la passerelle).
    public static class MobileConfig
    {
        public const string FortnitePackage = "com.epicgames.fortnite";
        public const int InfoPort = 8082;
        public const string DefaultPcIp = "192.168.1.36";

        const string PrefsName = "xhybrid";
        const string KeyIp = "pc_ip";

        public static string PcIp
        {
            get
            {
                try
                {
                    var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
                    var ip = prefs.GetString(KeyIp, null);
                    return string.IsNullOrEmpty(ip) ? DefaultPcIp : ip;
                }
                catch (System.Exception) { return DefaultPcIp; }
            }
            set
            {
                try
                {
                    Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private)
                        .Edit().PutString(KeyIp, value ?? "").Apply();
                }
                catch (System.Exception) { }
            }
        }

        public static bool IsValidIpv4(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            var parts = s.Trim().Split('.');
            if (parts.Length != 4) return false;
            foreach (var p in parts)
            {
                if (p.Length == 0 || p.Length > 3) return false;
                int v;
                if (!int.TryParse(p, out v) || v < 0 || v > 255) return false;
            }
            return true;
        }
    }
}
