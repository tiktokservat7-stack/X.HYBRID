using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace FNHybrid
{
    // Petit analyseur / ecrivain JSON. Le profil athena pese ~8 Mo : on garde les
    // nombres tels quels (texte brut) et l'ordre des cles pour ne rien abimer.
    internal static class MiniJson
    {
        internal sealed class Num
        {
            public readonly string Raw;
            public Num(string raw) { Raw = string.IsNullOrEmpty(raw) ? "0" : raw; }
        }

        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            return ParseValue(s, ref i);
        }

        public static string Stringify(object v)
        {
            var sb = new StringBuilder(1 << 20);
            Write(sb, v);
            return sb.ToString();
        }

        public static object Get(Dictionary<string, object> d, string key)
        {
            if (d == null || key == null) return null;
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(Dictionary<string, object> d, string key)
        {
            return Get(d, key) as string ?? "";
        }

        public static long ToLong(object v)
        {
            var n = v as Num;
            if (n != null)
            {
                long l;
                if (long.TryParse(n.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
                double dbl;
                if (double.TryParse(n.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dbl)) return (long)dbl;
                return 0;
            }
            if (v is string)
            {
                long l;
                return long.TryParse((string)v, NumberStyles.Integer, CultureInfo.InvariantCulture, out l) ? l : 0;
            }
            return 0;
        }

        public static Num MakeNum(long value)
        {
            return new Num(value.ToString(CultureInfo.InvariantCulture));
        }

        // ---------- lecture ----------

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                i++;
                while (true)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length) break;
                    if (s[i] == '}') { i++; break; }
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] != '"') { i++; continue; }
                    string key = ParseString(s, ref i);
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ':') i++;
                    d[key] = ParseValue(s, ref i);
                }
                return d;
            }
            if (c == '[')
            {
                var list = new List<object>();
                i++;
                while (true)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length) break;
                    if (s[i] == ']') { i++; break; }
                    if (s[i] == ',') { i++; continue; }
                    list.Add(ParseValue(s, ref i));
                }
                return list;
            }
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (c == 'f' && i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (c == 'n' && i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }

            int start = i;
            while (i < s.Length)
            {
                char n = s[i];
                if ((n >= '0' && n <= '9') || n == '-' || n == '+' || n == '.' || n == 'e' || n == 'E') i++;
                else break;
            }
            if (i == start) { i++; return null; }
            return new Num(s.Substring(start, i - start));
        }

        static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++; // guillemet ouvrant
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 <= s.Length)
                        {
                            int code;
                            if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                sb.Append((char)code);
                            i += 4;
                        }
                        break;
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString();
        }

        // ---------- ecriture ----------

        static void Write(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            var str = v as string;
            if (str != null) { WriteString(sb, str); return; }
            var num = v as Num;
            if (num != null) { sb.Append(num.Raw); return; }
            if (v is bool) { sb.Append(((bool)v) ? "true" : "false"); return; }
            if (v is int || v is long || v is double || v is float || v is decimal)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            var dict = v as Dictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    Write(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            var list = v as List<object>;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Write(sb, list[i]);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    internal sealed class CosmeticVariant
    {
        public string Channel;
        public string Active;
        public readonly List<string> Owned = new List<string>();
    }

    internal sealed class CosmeticItem
    {
        public string Id = "";
        public string Name = "";
        public string TypeValue = "";
        public string TypeDisplay = "";
        public string Rarity = "";
        public string RarityDisplay = "";
        public string SmallIcon = "";
        public string Featured = "";
        public string TemplateId = "";

        // emplacement dans le profil athena
        public string LoadoutKey = "";
        public string Schema = "";
        public string SlotTemplate = "";
        public int MaxSlots = 1;

        // ancien casier (compatibilite avec le client et les statistiques)
        public string LegacyCategory;   // Character, Backpack... (null si aucun)
        public string LegacyStat;       // favorite_character... (null si aucun)

        public readonly List<CosmeticVariant> Variants = new List<CosmeticVariant>();

        public string SlotTemplateFor(int index)
        {
            if (MaxSlots <= 1) return SlotTemplate;
            if (index < 0) index = 0;
            if (index >= MaxSlots) index = MaxSlots - 1;
            return SlotTemplate + index.ToString(CultureInfo.InvariantCulture);
        }
    }

    // Catalogue complet des cosmetiques Battle Royale (fortnite-api.com), mis en
    // cache dans %APPDATA%\FNHybrid\cosmetics_catalog.json.
    internal static class CosmeticCatalog
    {
        public const string SourceUrl = "https://fortnite-api.com/v2/cosmetics/br";
        public static readonly string[] CategoryOrder =
        {
            "outfit", "backpack", "pickaxe", "glider", "emote", "wrap",
            "contrail", "aura", "loadingscreen", "music", "shoe"
        };

        static string CachePath { get { return Path.Combine(AppConfig.GetDir(), "cosmetics_catalog.json"); } }
        static string CacheDir { get { return Path.Combine(AppConfig.GetDir(), "cache"); } }
        public static string ImageDir { get { return Path.Combine(CacheDir, "cosmetics"); } }

        public static string T(string fr, string en)
        {
            return LauncherPrefs.Language_ == "en" ? en : fr;
        }

        public static string CategoryLabel(string key)
        {
            switch (key)
            {
                case "outfit": return "Outfits";
                case "backpack": return T("Dos (backblings)", "Back Blings");
                case "pickaxe": return T("Pioches", "Pickaxes");
                case "glider": return T("Planeurs", "Gliders");
                case "emote": return "Emotes";
                case "wrap": return "Wraps";
                case "contrail": return T("Traînées", "Contrails");
                case "aura": return "Auras";
                case "loadingscreen": return T("Écrans de chargement", "Loading screens");
                case "music": return T("Musiques du lobby", "Lobby music");
                case "shoe": return T("Chaussures (Kicks)", "Kicks (shoes)");
            }
            return key ?? "";
        }

        public static Color RarityColor(string rarity)
        {
            switch ((rarity ?? "").ToLowerInvariant())
            {
                case "common": return Color.FromArgb(177, 178, 179);
                case "uncommon": return Color.FromArgb(79, 205, 97);
                case "rare": return Color.FromArgb(65, 160, 255);
                case "epic": return Color.FromArgb(192, 92, 255);
                case "legendary": return Color.FromArgb(255, 163, 60);
                case "mythic": return Color.FromArgb(243, 209, 109);
                case "marvel": return Color.FromArgb(237, 29, 36);
                case "dc": return Color.FromArgb(4, 115, 238);
                case "starwars": return Color.FromArgb(69, 156, 255);
                case "icon": return Color.FromArgb(0, 217, 255);
                case "gaminglegends": return Color.FromArgb(170, 92, 255);
                case "shadow": return Color.FromArgb(140, 140, 160);
                case "frozen": return Color.FromArgb(127, 214, 255);
                case "lava": return Color.FromArgb(255, 112, 50);
                case "slurp": return Color.FromArgb(0, 226, 195);
                case "dark": return Color.FromArgb(160, 110, 200);
            }
            return Color.FromArgb(255, 199, 84);
        }

        static bool MapType(string typeValue, out string loadoutKey, out string schema, out string slotTemplate,
            out int maxSlots, out string legacyCategory, out string legacyStat)
        {
            loadoutKey = ""; schema = ""; slotTemplate = ""; maxSlots = 1; legacyCategory = null; legacyStat = null;
            switch (typeValue)
            {
                case "outfit":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Character";
                    legacyCategory = "Character"; legacyStat = "favorite_character"; return true;
                case "backpack":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Backpack";
                    legacyCategory = "Backpack"; legacyStat = "favorite_backpack"; return true;
                case "pickaxe":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Pickaxe";
                    legacyCategory = "Pickaxe"; legacyStat = "favorite_pickaxe"; return true;
                case "glider":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Glider";
                    legacyCategory = "Glider"; legacyStat = "favorite_glider"; return true;
                case "contrail":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Contrails";
                    legacyCategory = "SkyDiveContrail"; legacyStat = "favorite_skydivecontrail"; return true;
                case "aura":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Aura"; return true;
                case "shoe":
                    loadoutKey = "lawin-characterloadout"; schema = "CosmeticLoadout:LoadoutSchema_Character";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Shoes"; return true;
                case "emote":
                    loadoutKey = "lawin-emotesloadout"; schema = "CosmeticLoadout:LoadoutSchema_Emotes";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Emote_"; maxSlots = 6;
                    legacyCategory = "Dance"; legacyStat = "favorite_dance"; return true;
                case "wrap":
                    loadoutKey = "lawin-wrapsloadout"; schema = "CosmeticLoadout:LoadoutSchema_Wraps";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_Wrap_"; maxSlots = 7;
                    legacyCategory = "ItemWrap"; legacyStat = "favorite_itemwraps"; return true;
                case "loadingscreen":
                    loadoutKey = "lawin-platformloadout"; schema = "CosmeticLoadout:LoadoutSchema_Platform";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_LoadingScreen";
                    legacyCategory = "LoadingScreen"; legacyStat = "favorite_loadingscreen"; return true;
                case "music":
                    loadoutKey = "lawin-platformloadout"; schema = "CosmeticLoadout:LoadoutSchema_Platform";
                    slotTemplate = "CosmeticLoadoutSlotTemplate:LoadoutSlot_LobbyMusic";
                    legacyCategory = "MusicPack"; legacyStat = "favorite_musicpack"; return true;
            }
            return false;
        }

        public static List<CosmeticItem> Load(bool forceDownload, Action<string> progress, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(AppConfig.GetDir());
                string cache = CachePath;
                bool haveCache = File.Exists(cache);
                bool old = !haveCache || (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)) > TimeSpan.FromHours(24);

                if (forceDownload || old)
                {
                    if (progress != null) progress(forceDownload
                        ? T("Téléchargement du catalogue…", "Downloading catalogue…")
                        : T("Mise à jour du catalogue…", "Updating catalogue…"));
                    try
                    {
                        var bytes = HttpGet(SourceUrl, 90000);
                        string probe = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200));
                        if (probe.IndexOf("\"data\"", StringComparison.Ordinal) < 0)
                            throw new Exception("réponse inattendue");
                        string tmp = cache + ".tmp";
                        File.WriteAllBytes(tmp, bytes);
                        File.Copy(tmp, cache, true);
                        try { File.Delete(tmp); } catch (Exception) { }
                        haveCache = true;
                    }
                    catch (Exception ex)
                    {
                        if (!haveCache) { error = ex.Message; return null; }
                    }
                }

                if (progress != null) progress(T("Lecture du catalogue…", "Reading catalogue…"));
                string text = File.ReadAllText(cache, Encoding.UTF8);
                var root = MiniJson.Parse(text) as Dictionary<string, object>;
                var data = MiniJson.Get(root, "data") as List<object>;
                if (data == null) { error = T("Catalogue illisible.", "Catalogue unreadable."); return null; }

                var result = new List<CosmeticItem>(data.Count);
                foreach (var raw in data)
                {
                    var item = BuildItem(raw as Dictionary<string, object>);
                    if (item != null) result.Add(item);
                }
                result.Sort(delegate(CosmeticItem a, CosmeticItem b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
                return result;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        static CosmeticItem BuildItem(Dictionary<string, object> c)
        {
            if (c == null) return null;
            var type = MiniJson.Get(c, "type") as Dictionary<string, object>;
            string typeValue = MiniJson.Str(type, "value").ToLowerInvariant();
            string backend = MiniJson.Str(type, "backendValue");
            string id = MiniJson.Str(c, "id");
            if (typeValue.Length == 0 || backend.Length == 0 || id.Length == 0) return null;

            string loadoutKey, schema, slotTemplate, legacyCategory, legacyStat;
            int maxSlots;
            if (!MapType(typeValue, out loadoutKey, out schema, out slotTemplate, out maxSlots, out legacyCategory, out legacyStat))
                return null;

            var item = new CosmeticItem();
            item.Id = id;
            item.Name = MiniJson.Str(c, "name").Trim();
            // certains objets non sortis (NPC, brouillons) ont un nom vide ou "null"
            if (item.Name.Length == 0 || item.Name.Equals("null", StringComparison.OrdinalIgnoreCase))
                item.Name = id.Replace('_', ' ');
            item.TypeValue = typeValue;
            item.TypeDisplay = MiniJson.Str(type, "displayValue");
            var rarity = MiniJson.Get(c, "rarity") as Dictionary<string, object>;
            item.Rarity = MiniJson.Str(rarity, "value").ToLowerInvariant();
            item.RarityDisplay = MiniJson.Str(rarity, "displayValue");
            var images = MiniJson.Get(c, "images") as Dictionary<string, object>;
            item.SmallIcon = MiniJson.Str(images, "smallIcon");
            item.Featured = MiniJson.Str(images, "featured");
            if (item.Featured.Length == 0) item.Featured = MiniJson.Str(images, "icon");
            item.TemplateId = backend + ":" + id;
            item.LoadoutKey = loadoutKey;
            item.Schema = schema;
            item.SlotTemplate = slotTemplate;
            item.MaxSlots = maxSlots;
            item.LegacyCategory = legacyCategory;
            item.LegacyStat = legacyStat;

            var variants = MiniJson.Get(c, "variants") as List<object>;
            if (variants != null)
            {
                foreach (var raw in variants)
                {
                    var v = raw as Dictionary<string, object>;
                    if (v == null) continue;
                    string channel = MiniJson.Str(v, "channel");
                    var options = MiniJson.Get(v, "options") as List<object>;
                    if (channel.Length == 0 || options == null) continue;
                    var info = new CosmeticVariant();
                    info.Channel = channel;
                    foreach (var ro in options)
                    {
                        var o = ro as Dictionary<string, object>;
                        string tag = MiniJson.Str(o, "tag");
                        if (tag.Length > 0) info.Owned.Add(tag);
                    }
                    if (info.Owned.Count == 0) continue;
                    info.Active = info.Owned[0];
                    item.Variants.Add(info);
                }
            }
            return item;
        }

        // ---------- images (cache memoire + disque) ----------

        static readonly object _imgLock = new object();
        static readonly Dictionary<string, Image> _imgMem = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        public static Image TryGetImage(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            lock (_imgLock)
            {
                Image img;
                if (_imgMem.TryGetValue(url, out img)) return img;
            }
            return null;
        }

        static string ImageFile(string url)
        {
            string name = url;
            int p = name.IndexOf("/cosmetics/br/", StringComparison.OrdinalIgnoreCase);
            if (p >= 0) name = name.Substring(p + "/cosmetics/br/".Length);
            else name = name.Substring(name.LastIndexOf('/') + 1);
            var sb = new StringBuilder();
            foreach (char c in name)
                sb.Append((char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') ? c : '_');
            return Path.Combine(ImageDir, sb.ToString());
        }

        // Telecharge (ou lit sur le disque) l'image puis la garde en memoire.
        public static Image FetchImage(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var cached = TryGetImage(url);
            if (cached != null) return cached;

            Image img = null;
            try
            {
                Directory.CreateDirectory(ImageDir);
                string file = ImageFile(url);
                byte[] bytes = null;
                if (File.Exists(file)) bytes = File.ReadAllBytes(file);
                if (bytes == null || bytes.Length == 0)
                {
                    bytes = HttpGet(url, 20000);
                    if (bytes != null && bytes.Length > 0)
                    {
                        try { File.WriteAllBytes(file, bytes); } catch (Exception) { }
                    }
                }
                if (bytes != null && bytes.Length > 0)
                {
                    using (var ms = new MemoryStream(bytes))
                    using (var tmp = Image.FromStream(ms))
                        img = new Bitmap(tmp);
                }
            }
            catch (Exception) { img = null; }

            lock (_imgLock) { _imgMem[url] = img; }
            return img;
        }

        public static byte[] HttpGet(string url, int timeoutMs)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception) { }
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "X.HYBRID";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            try { req.Proxy = null; } catch (Exception) { }
            using (var resp = req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[32768];
                int n;
                while ((n = stream.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return ms.ToArray();
            }
        }
    }

    // Lecture et modification du casier dans profiles/athena.json (format v4 du
    // serveur : items "lawin-*-loadout" dont attributes.slots contient les
    // emplacements equipes). L'ancien casier (locker_slots_data / favorite_*)
    // est garde aligne pour les clients qui le lisent encore.
    internal static class LoadoutTools
    {
        static readonly string[] LoadoutKeys =
        {
            "lawin-characterloadout", "lawin-emotesloadout", "lawin-platformloadout",
            "lawin-wrapsloadout", "lawin-loadout"
        };

        public static string AthenaPath(string serverDir)
        {
            return Path.Combine(serverDir, "profiles", "athena.json");
        }

        // emplacement (slot_template en minuscules) -> templateId equipe
        public static Dictionary<string, string> ReadEquipped(string serverDir, out string error)
        {
            error = null;
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = AthenaPath(serverDir);
                if (!File.Exists(path)) { error = "athena.json introuvable."; return result; }
                var root = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                var items = MiniJson.Get(root, "items") as Dictionary<string, object>;
                if (items == null) { error = "profil athena illisible."; return result; }

                foreach (var wanted in LoadoutKeys)
                {
                    var item = FindItem(items, wanted);
                    if (item == null) continue;
                    var attrs = MiniJson.Get(item, "attributes") as Dictionary<string, object>;
                    var slots = MiniJson.Get(attrs, "slots") as List<object>;
                    if (slots == null) continue;
                    foreach (var raw in slots)
                    {
                        var slot = raw as Dictionary<string, object>;
                        string st = MiniJson.Str(slot, "slot_template");
                        string eq = MiniJson.Str(slot, "equipped_item");
                        if (st.Length > 0 && eq.Length > 0) result[st] = eq;
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            return result;
        }

        static Dictionary<string, object> FindItem(Dictionary<string, object> items, string key)
        {
            object direct;
            if (items.TryGetValue(key, out direct))
            {
                var d = direct as Dictionary<string, object>;
                if (d != null) return d;
            }
            foreach (var kv in items)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    var d = kv.Value as Dictionary<string, object>;
                    if (d != null) return d;
                }
            }
            return null;
        }

        // Equipe un cosmetique. Retourne null en cas de succes, sinon le message d'erreur.
        public static string Equip(string serverDir, CosmeticItem item, int slotIndex, out string equippedTemplate)
        {
            equippedTemplate = null;
            if (item == null) return "Aucun cosmétique sélectionné.";
            try
            {
                string path = AthenaPath(serverDir);
                if (!File.Exists(path)) return "athena.json introuvable.";
                if (slotIndex < 0) slotIndex = 0;
                if (slotIndex >= item.MaxSlots) slotIndex = item.MaxSlots - 1;

                var root = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                var items = MiniJson.Get(root, "items") as Dictionary<string, object>;
                var stats = MiniJson.Get(root, "stats") as Dictionary<string, object>;
                var statsAttrs = MiniJson.Get(stats, "attributes") as Dictionary<string, object>;
                if (root == null || items == null) return "Profil athéna illisible.";

                string slotTemplate = item.SlotTemplateFor(slotIndex);

                // 1. l'objet doit exister dans le profil (sinon on l'ajoute, comme la synchro)
                if (FindItem(items, item.TemplateId) == null)
                {
                    var variantsList = new List<object>();
                    foreach (var v in item.Variants)
                    {
                        var vd = new Dictionary<string, object>();
                        vd["channel"] = v.Channel;
                        vd["active"] = v.Active;
                        var owned = new List<object>();
                        foreach (var tag in v.Owned) owned.Add(tag);
                        vd["owned"] = owned;
                        variantsList.Add(vd);
                    }
                    var attrs = new Dictionary<string, object>();
                    attrs["max_level_bonus"] = MiniJson.MakeNum(0);
                    attrs["level"] = MiniJson.MakeNum(1);
                    attrs["item_seen"] = true;
                    attrs["xp"] = MiniJson.MakeNum(0);
                    attrs["variants"] = variantsList;
                    attrs["favorite"] = false;
                    var entry = new Dictionary<string, object>();
                    entry["templateId"] = item.TemplateId;
                    entry["attributes"] = attrs;
                    entry["quantity"] = MiniJson.MakeNum(1);
                    items[item.TemplateId] = entry;
                }

                // 2. casier v4 : item "lawin-*-loadout" -> attributes.slots
                var loadout = FindItem(items, item.LoadoutKey);
                if (loadout == null)
                {
                    loadout = new Dictionary<string, object>();
                    loadout["templateId"] = item.Schema;
                    var la = new Dictionary<string, object>();
                    la["slots"] = new List<object>();
                    loadout["attributes"] = la;
                    loadout["quantity"] = MiniJson.MakeNum(1);
                    items[item.LoadoutKey] = loadout;

                    var presets = MiniJson.Get(statsAttrs, "loadout_presets") as Dictionary<string, object>;
                    if (presets == null && statsAttrs != null)
                    {
                        presets = new Dictionary<string, object>();
                        statsAttrs["loadout_presets"] = presets;
                    }
                    if (presets != null && !presets.ContainsKey(item.Schema))
                    {
                        var p0 = new Dictionary<string, object>();
                        p0["0"] = item.LoadoutKey;
                        presets[item.Schema] = p0;
                    }
                }
                var loadoutAttrs = MiniJson.Get(loadout, "attributes") as Dictionary<string, object>;
                if (loadoutAttrs == null) { loadoutAttrs = new Dictionary<string, object>(); loadout["attributes"] = loadoutAttrs; }
                var slots = MiniJson.Get(loadoutAttrs, "slots") as List<object>;
                if (slots == null) { slots = new List<object>(); loadoutAttrs["slots"] = slots; }

                Dictionary<string, object> target = null;
                foreach (var raw in slots)
                {
                    var slot = raw as Dictionary<string, object>;
                    if (slot == null) continue;
                    if (string.Equals(MiniJson.Str(slot, "slot_template"), slotTemplate, StringComparison.OrdinalIgnoreCase))
                    {
                        target = slot;
                        break;
                    }
                }
                if (target == null)
                {
                    target = new Dictionary<string, object>();
                    target["slot_template"] = slotTemplate;
                    slots.Add(target);
                }
                target["equipped_item"] = item.TemplateId;

                // 3. ancien casier + statistiques favorite_*
                if (statsAttrs != null)
                {
                    if (!string.IsNullOrEmpty(item.LegacyStat))
                    {
                        if (item.MaxSlots > 1)
                        {
                            var arr = MiniJson.Get(statsAttrs, item.LegacyStat) as List<object>;
                            if (arr == null)
                            {
                                arr = new List<object>();
                                statsAttrs[item.LegacyStat] = arr;
                            }
                            while (arr.Count <= slotIndex) arr.Add("");
                            arr[slotIndex] = item.TemplateId;
                        }
                        else
                        {
                            statsAttrs[item.LegacyStat] = item.TemplateId;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(item.LegacyCategory))
                {
                    var legacy = FindItem(items, "lawin-loadout");
                    var legacyAttrs = MiniJson.Get(legacy, "attributes") as Dictionary<string, object>;
                    var legacyData = MiniJson.Get(legacyAttrs, "locker_slots_data") as Dictionary<string, object>;
                    var legacySlots = MiniJson.Get(legacyData, "slots") as Dictionary<string, object>;
                    var legacySlot = MiniJson.Get(legacySlots, item.LegacyCategory) as Dictionary<string, object>;
                    var legacyItems = MiniJson.Get(legacySlot, "items") as List<object>;
                    if (legacyItems != null)
                    {
                        int index = item.MaxSlots > 1 ? slotIndex : 0;
                        while (legacyItems.Count <= index) legacyItems.Add("");
                        legacyItems[index] = item.TemplateId;
                    }
                }

                // 4. revisions + sauvegarde
                long rvn = MiniJson.ToLong(MiniJson.Get(root, "rvn")) + 1;
                long cmd = MiniJson.ToLong(MiniJson.Get(root, "commandRevision")) + 1;
                root["rvn"] = MiniJson.MakeNum(rvn);
                root["commandRevision"] = MiniJson.MakeNum(cmd);
                root["updated"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

                try
                {
                    string backup = path + ".xhybrid.bak";
                    if (!File.Exists(backup)) File.Copy(path, backup, true);
                }
                catch (Exception) { }

                string tmp = path + ".skinstudio.tmp";
                File.WriteAllText(tmp, MiniJson.Stringify(root), new UTF8Encoding(false));
                File.Copy(tmp, path, true);
                try { File.Delete(tmp); } catch (Exception) { }

                equippedTemplate = item.TemplateId;
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
