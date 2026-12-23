using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Net;
using Android.OS;
using Android.Security;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace XHybridMobile
{
    // X.HYBRID Mobile : compagnon Android du launcher PC.
    // Il ne modifie pas Fortnite : il redirige le DNS de Fortnite vers le PC
    // (VPN local), telecharge le certificat X.HYBRID et lance le jeu.
    [Activity(Name = "com.xhybrid.mobile.MainActivity",
              Label = "X.HYBRID Mobile",
              MainLauncher = true,
              Exported = true,
              Theme = "@style/AppTheme",
              WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateAlwaysHidden,
              ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
    public class MainActivity : Activity
    {
        const int RequestVpn = 1001;

        static readonly Color Bg = Color.ParseColor("#05080E");
        static readonly Color CardBg = Color.ParseColor("#0B1728");
        static readonly Color CardBorder = Color.ParseColor("#1E4A7A");
        static readonly Color Accent = Color.ParseColor("#2E9BFF");
        static readonly Color AccentBright = Color.ParseColor("#6CC8FF");
        static readonly Color Ink = Color.ParseColor("#EAF3FC");
        static readonly Color Dim = Color.ParseColor("#8FA9C4");
        static readonly Color Ok = Color.ParseColor("#35D07F");
        static readonly Color Warn = Color.ParseColor("#F5A623");
        static readonly Color Red = Color.ParseColor("#E5484D");
        static readonly Color FieldBg = Color.ParseColor("#071120");
        static readonly Color FieldBorder = Color.ParseColor("#245C96");
        static readonly Color BtnBg = Color.ParseColor("#123A6B");

        float _density;
        EditText _ipEdit;
        TextView _serverStatus;
        TextView _serverDot;
        TextView _vpnState;
        TextView _vpnButton;
        TextView _certState;
        TextView _certInstall;
        TextView _certDownload;
        bool _busy;
        bool _autoTested;

        int Dp(float v) { return (int)(v * _density + 0.5f); }

        // Android 15 (targetSdk 35) affiche l'appli bord a bord, sous la barre d'etat et
        // la barre de navigation : on ajoute ces marges au ScrollView pour que le titre
        // et le bas de page restent visibles.
        sealed class SystemBarInsets : Java.Lang.Object, View.IOnApplyWindowInsetsListener
        {
            readonly ScrollView _view;
            readonly int _l, _t, _r, _b;

            public SystemBarInsets(ScrollView view)
            {
                _view = view;
                _l = view.PaddingLeft; _t = view.PaddingTop; _r = view.PaddingRight; _b = view.PaddingBottom;
            }

            public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.Ime());
                _view.SetPadding(_l + bars.Left, _t + bars.Top, _r + bars.Right, _b + bars.Bottom);
                return insets;
            }
        }

        // ================= cycle de vie =================

        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            _density = Resources.DisplayMetrics.Density;

            try
            {
                Window.SetStatusBarColor(Bg);
                Window.SetNavigationBarColor(Bg);
            }
            catch (Exception) { }

            var root = new LinearLayout(this);
            root.Orientation = Orientation.Vertical;
            root.SetBackgroundColor(Bg);
            root.SetPadding(Dp(16), Dp(18), Dp(16), Dp(26));

            BuildHeader(root);
            BuildServerCard(root);
            BuildVpnCard(root);
            BuildCertCard(root);
            BuildLaunch(root);
            BuildFooter(root);

            var scroll = new ScrollView(this);
            scroll.SetBackgroundColor(Bg);
            scroll.FillViewport = true;
            scroll.AddView(root);
            if ((int)Build.VERSION.SdkInt >= 35)
            {
                scroll.SetOnApplyWindowInsetsListener(new SystemBarInsets(scroll));
            }
            SetContentView(scroll);

            // pas de clavier ouvert au lancement : il masquerait les boutons
            _ipEdit.ClearFocus();

            UpdateVpnUi();
            UpdateCertUi();
        }

        protected override void OnResume()
        {
            base.OnResume();
            UpdateVpnUi();
            UpdateCertUi();
            if (!_autoTested)
            {
                _autoTested = true;
                _ = TestServerAsync();
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            if (requestCode != RequestVpn) return;
            if (resultCode == Result.Ok)
            {
                var ip = ReadIp();
                if (ip != null) StartVpnService(ip);
            }
            else
            {
                Toast.MakeText(this, "Autorisation VPN refusée.", ToastLength.Short).Show();
            }
        }

        // ================= interface =================

        GradientDrawable Box(Color fill, Color stroke, float strokeDp, int radiusPx)
        {
            var g = new GradientDrawable();
            g.SetColor(fill);
            g.SetCornerRadius(radiusPx);
            if (strokeDp > 0f) g.SetStroke(Dp(strokeDp), stroke);
            return g;
        }

        Typeface Bold() { return Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold); }

        void BuildHeader(LinearLayout root)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);

            var title = new TextView(this);
            title.Text = "X.HYBRID";
            title.SetTextColor(AccentBright);
            title.SetTypeface(Typeface.Create("sans-serif-black", TypefaceStyle.Normal), TypefaceStyle.Bold);
            title.SetTextSize(ComplexUnitType.Sp, 30f);
            title.SetShadowLayer(Dp(8f), 0f, 0f, Color.Argb(140, 46, 155, 255));
            row.AddView(title);

            var badge = new TextView(this);
            badge.Text = "MOBILE";
            badge.SetTextColor(Color.ParseColor("#BFE3FF"));
            badge.SetTextSize(ComplexUnitType.Sp, 10f);
            badge.SetTypeface(Bold(), TypefaceStyle.Bold);
            badge.SetPadding(Dp(8), Dp(3), Dp(8), Dp(3));
            badge.Background = Box(Color.ParseColor("#12335C"), Color.ParseColor("#3C8FE0"), 1f, Dp(6));
            var blp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            blp.LeftMargin = Dp(10);
            row.AddView(badge, blp);
            root.AddView(row);

            var sub = new TextView(this);
            sub.Text = "Casier complet dans le lobby Fortnite · serveur privé sur ton PC";
            sub.SetTextColor(Dim);
            sub.SetTextSize(ComplexUnitType.Sp, 12.5f);
            var slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            slp.TopMargin = Dp(3);
            slp.BottomMargin = Dp(14);
            root.AddView(sub, slp);
        }

        LinearLayout Card(LinearLayout root, string title)
        {
            var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
            card.SetPadding(Dp(14), Dp(12), Dp(14), Dp(14));
            card.Background = Box(CardBg, CardBorder, 1.2f, Dp(14));

            var t = new TextView(this);
            t.Text = title;
            t.SetTextColor(AccentBright);
            t.SetTextSize(ComplexUnitType.Sp, 11.5f);
            t.SetTypeface(Bold(), TypefaceStyle.Bold);
            card.AddView(t);

            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.BottomMargin = Dp(12);
            root.AddView(card, lp);
            return card;
        }

        TextView Label(LinearLayout parent, string text, float sp, Color color, bool bold)
        {
            var v = new TextView(this);
            v.Text = text;
            v.SetTextColor(color);
            v.SetTextSize(ComplexUnitType.Sp, sp);
            if (bold) v.SetTypeface(Bold(), TypefaceStyle.Bold);
            parent.AddView(v);
            return v;
        }

        TextView Action(string text, Color fill, Color stroke, Color textColor, Action onClick, float sp)
        {
            var b = new TextView(this);
            b.Text = text;
            b.SetTextColor(textColor);
            b.SetTextSize(ComplexUnitType.Sp, sp);
            b.SetTypeface(Bold(), TypefaceStyle.Bold);
            b.Gravity = GravityFlags.Center;
            b.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));
            b.Background = Box(fill, stroke, 1.2f, Dp(10));
            b.Clickable = true;
            b.Focusable = true;
            b.Click += delegate { try { onClick(); } catch (Exception) { } };
            return b;
        }

        void BuildServerCard(LinearLayout root)
        {
            var card = Card(root, "SERVEUR PRIVÉ");
            Label(card, "Adresse IP du PC où tourne X.HYBRID (même Wi-Fi).", 12f, Dim, false);

            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            var rowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            rowLp.TopMargin = Dp(8);
            card.AddView(row, rowLp);

            _ipEdit = new EditText(this);
            _ipEdit.SetSingleLine(true);
            _ipEdit.Text = MobileConfig.PcIp;
            _ipEdit.SetTextColor(Ink);
            _ipEdit.SetHintTextColor(Dim);
            _ipEdit.Hint = "192.168.1.36";
            _ipEdit.SetTextSize(ComplexUnitType.Sp, 15f);
            _ipEdit.SetTypeface(Typeface.Monospace, TypefaceStyle.Normal);
            _ipEdit.SetPadding(Dp(10), Dp(10), Dp(10), Dp(10));
            _ipEdit.Background = Box(FieldBg, FieldBorder, 1.2f, Dp(10));
            _ipEdit.InputType = InputTypes.ClassText;
            _ipEdit.ImeOptions = ImeAction.Done;
            var editLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            row.AddView(_ipEdit, editLp);

            var test = Action("Tester", BtnBg, Accent, Ink, delegate
            {
                HideKeyboard();
                _ = TestServerAsync();
            }, 13f);
            var testLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent);
            testLp.LeftMargin = Dp(8);
            row.AddView(test, testLp);

            var stRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            var stLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            stLp.TopMargin = Dp(10);
            card.AddView(stRow, stLp);

            _serverDot = new TextView(this);
            _serverDot.Text = "●";
            _serverDot.SetTextColor(Dim);
            _serverDot.SetTextSize(ComplexUnitType.Sp, 12f);
            stRow.AddView(_serverDot);

            _serverStatus = new TextView(this);
            _serverStatus.Text = "Non testé";
            _serverStatus.SetTextColor(Dim);
            _serverStatus.SetTextSize(ComplexUnitType.Sp, 12f);
            var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            sLp.LeftMargin = Dp(6);
            stRow.AddView(_serverStatus, sLp);
        }

        void BuildVpnCard(LinearLayout root)
        {
            var card = Card(root, "MODE PRIVÉ (VPN DNS)");
            _vpnState = Label(card, "Inactif", 13f, Dim, true);

            var hint = Label(card,
                "Redirige les serveurs de jeu Fortnite vers le PC. Le PC doit être allumé, X.HYBRID lancé, et le certificat X.HYBRID installé (téléphone rooté).",
                12f, Dim, false);
            hint.SetPadding(0, Dp(6), 0, Dp(10));

            _vpnButton = Action("Activer le mode privé", BtnBg, Accent, Ink, delegate { ToggleVpn(); }, 13.5f);
            card.AddView(_vpnButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        void BuildCertCard(LinearLayout root)
        {
            var card = Card(root, "CERTIFICAT X.HYBRID");
            _certState = Label(card, "Pas encore téléchargé", 13f, Dim, true);

            var steps = Label(card,
                "1) Télécharge le certificat depuis le PC.  2) Installe-le en certificat CA.  3) Redémarre le téléphone si demandé.",
                12f, Dim, false);
            steps.SetPadding(0, Dp(6), 0, Dp(10));

            _certDownload = Action("Télécharger le certificat CA", Color.ParseColor("#0E2A4A"), CardBorder, Ink,
                delegate { _ = DownloadCaAsync(); }, 13f);
            var l1 = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            l1.BottomMargin = Dp(8);
            card.AddView(_certDownload, l1);

            _certInstall = Action("Installer le certificat", Color.ParseColor("#0E2A4A"), CardBorder, Ink,
                delegate { InstallCa(); }, 13f);
            var l2 = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            l2.BottomMargin = Dp(8);
            card.AddView(_certInstall, l2);

            var system = Action("Installer en certificat système (root)", Color.ParseColor("#0E2A4A"), CardBorder, Ink,
                delegate { _ = RootInstallAsync(); }, 13f);
            card.AddView(system, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        void BuildLaunch(LinearLayout root)
        {
            var launch = Action("LANCER FORTNITE", Accent, AccentBright, Color.ParseColor("#03101F"),
                delegate { LaunchFortnite(); }, 17f);
            launch.SetPadding(Dp(12), Dp(16), Dp(12), Dp(16));
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.TopMargin = Dp(2);
            lp.BottomMargin = Dp(12);
            root.AddView(launch, lp);

            var note = Label(root,
                "Le mode privé ne marche que si Fortnite accepte le certificat X.HYBRID (téléphone rooté, certificat système). Sans root, Android refuse : le lobby complet reste sur PC. En partie, le jeu repasse sur les vrais serveurs Epic (règle hybride anti-kick).",
                11.5f, Dim, false);
            note.SetPadding(Dp(2), 0, Dp(2), Dp(10));
        }

        void BuildFooter(LinearLayout root)
        {
            var guide = new TextView(this);
            guide.Text = "Guide de configuration";
            guide.SetTextColor(AccentBright);
            guide.SetTextSize(ComplexUnitType.Sp, 12f);
            guide.SetPadding(Dp(2), Dp(6), Dp(2), Dp(6));
            guide.Clickable = true;
            guide.Click += delegate { ShowGuide(); };
            root.AddView(guide);

            var foot = Label(root, "X.HYBRID Mobile · projet communautaire non affilié à Epic Games.", 10.5f, Dim, false);
            foot.SetPadding(Dp(2), Dp(2), Dp(2), 0);
        }

        // ================= actions =================

        string ReadIp()
        {
            var ip = (_ipEdit.Text ?? "").Trim();
            if (!MobileConfig.IsValidIpv4(ip))
            {
                Toast.MakeText(this, "Adresse IP invalide (exemple : 192.168.1.36)", ToastLength.Short).Show();
                _serverStatus.Text = "Adresse IP invalide";
                _serverStatus.SetTextColor(Red);
                _serverDot.SetTextColor(Red);
                return null;
            }
            MobileConfig.PcIp = ip;
            return ip;
        }

        void SetStatus(string text, Color color)
        {
            RunOnUiThread(delegate
            {
                if (_serverStatus == null) return;
                _serverStatus.Text = text;
                _serverStatus.SetTextColor(color);
                _serverDot.SetTextColor(color);
            });
        }

        static string JsonValue(string json, string key)
        {
            try
            {
                // tolere les espaces autour de ':' ("version": "2.4" ou "version":"2.4")
                var marker = "\"" + key + "\"";
                int i = json.IndexOf(marker, StringComparison.Ordinal);
                if (i < 0) return "";
                i += marker.Length;
                while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
                if (i >= json.Length || json[i] != ':') return "";
                i++;
                while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
                if (i >= json.Length || json[i] != '"') return "";
                i++;
                int j = json.IndexOf('"', i);
                return j > i ? json.Substring(i, j - i) : "";
            }
            catch (Exception) { return ""; }
        }

        async Task TestServerAsync()
        {
            if (_busy) return;
            var ip = ReadIp();
            if (ip == null) return;
            _busy = true;
            SetStatus("Test en cours…", Warn);
            bool online = false;
            string version = "";
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                {
                    var text = await http.GetStringAsync("http://" + ip + ":" + MobileConfig.InfoPort + "/xhybrid/status");
                    if (text.Contains("X.HYBRID") && text.Contains("mobile-gateway"))
                    {
                        online = true;
                        version = JsonValue(text, "version");
                    }
                }
            }
            catch (Exception) { }
            _busy = false;

            if (online) SetStatus("En ligne" + (version.Length > 0 ? " · X.HYBRID V" + version : "") + " · " + ip, Ok);
            else SetStatus("Injoignable — lance X.HYBRID sur le PC (" + ip + ")", Red);

            if (online && VpnDnsService.Running) StartVpnService(ip);
        }

        void HideKeyboard()
        {
            try
            {
                var imm = (InputMethodManager)GetSystemService(InputMethodService);
                if (imm != null && CurrentFocus != null) imm.HideSoftInputFromWindow(CurrentFocus.WindowToken, 0);
            }
            catch (Exception) { }
        }

        void ToggleVpn()
        {
            if (VpnDnsService.Running)
            {
                var stop = new Intent(this, typeof(VpnDnsService));
                stop.SetAction(VpnDnsService.ActionStop);
                try { StartService(stop); }
                catch (Exception e) { Toast.MakeText(this, "VPN : " + e.Message, ToastLength.Long).Show(); }
                // retour visuel immediat : un 2e appui pendant l'arret ne doit pas relancer le VPN
                ApplyVpnUi(false);
                var h = new Handler(Looper.MainLooper);
                h.PostDelayed(delegate { UpdateVpnUi(); }, 500);
                h.PostDelayed(delegate { UpdateVpnUi(); }, 1500);
                return;
            }

            var ip = ReadIp();
            if (ip == null) return;
            if (PackageManager.GetLaunchIntentForPackage(MobileConfig.FortnitePackage) == null)
            {
                ShowInfo("Fortnite introuvable", "Installe Fortnite sur ce téléphone (Epic Games Store ou Google Play), puis réessaie.");
                return;
            }

            var prepare = VpnService.Prepare(this);
            if (prepare != null)
            {
                StartActivityForResult(prepare, RequestVpn);
            }
            else
            {
                StartVpnService(ip);
            }
        }

        void StartVpnService(string ip)
        {
            var i = new Intent(this, typeof(VpnDnsService));
            i.SetAction(VpnDnsService.ActionStart);
            i.PutExtra(VpnDnsService.ExtraPcIp, ip);
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(i);
                else StartService(i);
            }
            catch (Exception e)
            {
                Toast.MakeText(this, "VPN : " + e.Message, ToastLength.Long).Show();
            }
            var handler = new Handler(Looper.MainLooper);
            handler.PostDelayed(delegate { UpdateVpnUi(); }, 700);
            handler.PostDelayed(delegate { UpdateVpnUi(); }, 1800);
        }

        void UpdateVpnUi()
        {
            bool run = VpnDnsService.Running;
            ApplyVpnUi(run);
            if (!run && !string.IsNullOrEmpty(VpnDnsService.LastError))
            {
                var err = VpnDnsService.LastError;
                VpnDnsService.LastError = null;
                if (_vpnState != null)
                {
                    _vpnState.Text = err;
                    _vpnState.SetTextColor(Red);
                }
                Toast.MakeText(this, err, ToastLength.Long).Show();
            }
        }

        void ApplyVpnUi(bool run)
        {
            if (_vpnState != null)
            {
                _vpnState.Text = run ? "Actif — Fortnite passe par le PC" : "Inactif";
                _vpnState.SetTextColor(run ? Ok : Dim);
            }
            if (_vpnButton != null)
            {
                _vpnButton.Text = run ? "Désactiver le mode privé" : "Activer le mode privé";
                _vpnButton.Background = run
                    ? Box(Color.ParseColor("#3A1418"), Red, 1.2f, Dp(10))
                    : Box(BtnBg, Accent, 1.2f, Dp(10));
            }
        }

        void LaunchFortnite()
        {
            var intent = PackageManager.GetLaunchIntentForPackage(MobileConfig.FortnitePackage);
            if (intent == null)
            {
                new AlertDialog.Builder(this)
                    .SetTitle("Fortnite introuvable")
                    .SetMessage("Installe Fortnite sur ce téléphone (Epic Games Store ou Google Play), puis relance X.HYBRID Mobile.")
                    .SetPositiveButton("Google Play", delegate
                    {
                        try
                        {
                            StartActivity(new Intent(Intent.ActionView,
                                Android.Net.Uri.Parse("market://details?id=" + MobileConfig.FortnitePackage)));
                        }
                        catch (Exception) { }
                    })
                    .SetNegativeButton("Fermer", delegate { })
                    .Show();
                return;
            }
            try
            {
                intent.AddFlags(ActivityFlags.NewTask);
                StartActivity(intent);
            }
            catch (Exception e)
            {
                Toast.MakeText(this, "Impossible de lancer Fortnite : " + e.Message, ToastLength.Long).Show();
            }
        }

        // ================= certificat =================

        string CaPath { get { return System.IO.Path.Combine(FilesDir.AbsolutePath, "FNHybridCA.cer"); } }
        string CaPemPath { get { return System.IO.Path.Combine(FilesDir.AbsolutePath, "FNHybridCA.pem"); } }

        void UpdateCertUi()
        {
            bool has = File.Exists(CaPath);
            if (_certState != null)
            {
                _certState.Text = has ? "Certificat présent sur le téléphone" : "Pas encore téléchargé";
                _certState.SetTextColor(has ? Ok : Dim);
            }
            if (_certInstall != null) _certInstall.Alpha = has ? 1f : 0.55f;
        }

        async Task DownloadCaAsync()
        {
            var ip = ReadIp();
            if (ip == null) return;
            if (_certDownload == null) return;
            _certDownload.Text = "Téléchargement…";
            _certDownload.Enabled = false;
            try
            {
                byte[] bytes;
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) })
                {
                    bytes = await http.GetByteArrayAsync("http://" + ip + ":" + MobileConfig.InfoPort + "/xhybrid/ca.cer");
                }
                if (bytes == null || bytes.Length < 200 || bytes[0] != 0x30)
                    throw new Exception("certificat invalide");
                using (var check = new X509Certificate2(bytes)) { }
                File.WriteAllBytes(CaPath, bytes);
                Toast.MakeText(this, "Certificat X.HYBRID téléchargé.", ToastLength.Short).Show();
            }
            catch (Exception)
            {
                Toast.MakeText(this, "Téléchargement impossible : vérifie l'IP et que X.HYBRID est lancé sur le PC.", ToastLength.Long).Show();
            }
            _certDownload.Enabled = true;
            _certDownload.Text = "Télécharger le certificat CA";
            UpdateCertUi();
        }

        void InstallCa()
        {
            if (!File.Exists(CaPath))
            {
                Toast.MakeText(this, "Télécharge d'abord le certificat.", ToastLength.Short).Show();
                return;
            }
            try
            {
                var cert = File.ReadAllBytes(CaPath);
                var intent = KeyChain.CreateInstallIntent();
                intent.PutExtra("CERT", cert);
                intent.PutExtra("NAME", "X.HYBRID");
                StartActivity(intent);
                Toast.MakeText(this, "Choisis « Certificat CA », puis « Installer quand même ».", ToastLength.Long).Show();
            }
            catch (Exception e)
            {
                ShowInfo("Installation du certificat",
                    "Ouvre : Paramètres → Sécurité → Chiffrement et identifiants → Installer un certificat → Certificat CA, puis choisis FNHybridCA.cer.\n\n(" + e.Message + ")");
            }
        }

        static string ToPem(byte[] der)
        {
            var sb = new StringBuilder();
            sb.Append("-----BEGIN CERTIFICATE-----\n");
            var b64 = Convert.ToBase64String(der);
            for (int i = 0; i < b64.Length; i += 64)
                sb.Append(b64, i, Math.Min(64, b64.Length - i)).Append('\n');
            sb.Append("-----END CERTIFICATE-----\n");
            return sb.ToString();
        }

        static string BuildRootScript(string pemPath, string hashName)
        {
            return "PEM='" + pemPath + "'\n"
                + "H='" + hashName + "'\n"
                + "if [ -d /data/adb/modules ]; then\n"
                + "  M=/data/adb/modules/xhybrid_ca\n"
                + "  mkdir -p \"$M/system/etc/security/cacerts\"\n"
                + "  cp \"$PEM\" \"$M/system/etc/security/cacerts/$H\" && chmod 644 \"$M/system/etc/security/cacerts/$H\"\n"
                + "  if [ -f \"$M/system/etc/security/cacerts/$H\" ]; then\n"
                + "    printf 'id=xhybrid_ca\\nname=X.HYBRID CA\\nversion=1.0\\nversionCode=1\\nauthor=X.HYBRID\\ndescription=Certificat X.HYBRID (mode prive)\\n' > \"$M/module.prop\"\n"
                + "    echo MAGISK_OK\n"
                + "  fi\n"
                + "fi\n"
                + "S=/system/etc/security/cacerts/$H\n"
                + "if [ -d /system/etc/security/cacerts ] && [ ! -f \"$S\" ]; then\n"
                + "  mount -o rw,remount /system 2>/dev/null || mount -o rw,remount / 2>/dev/null\n"
                + "  cp \"$PEM\" \"$S\" 2>/dev/null && chmod 644 \"$S\" && echo SYSTEM_OK\n"
                + "fi\n"
                + "exit 0\n";
        }

        static Tuple<int, string> RunSu(string command)
        {
            var sb = new StringBuilder();
            try
            {
                var pb = new Java.Lang.ProcessBuilder("su", "-c", command);
                pb.RedirectErrorStream(true);
                var proc = pb.Start();
                var reader = new Java.IO.BufferedReader(new Java.IO.InputStreamReader(proc.InputStream));
                string line;
                while ((line = reader.ReadLine()) != null) sb.AppendLine(line);
                proc.WaitFor();
                return Tuple.Create(proc.ExitValue(), sb.ToString());
            }
            catch (Exception e)
            {
                return Tuple.Create(-1, "su: " + e.Message);
            }
        }

        async Task RootInstallAsync()
        {
            if (!File.Exists(CaPath))
            {
                Toast.MakeText(this, "Télécharge d'abord le certificat.", ToastLength.Short).Show();
                return;
            }
            try
            {
                var der = File.ReadAllBytes(CaPath);
                File.WriteAllText(CaPemPath, ToPem(der));

                string hashName;
                using (var cert = new X509Certificate2(der))
                {
                    var subject = cert.SubjectName.RawData;
                    var h = MD5.HashData(subject);
                    uint v = (uint)(h[0] | (h[1] << 8) | (h[2] << 16) | (h[3] << 24));
                    hashName = v.ToString("x8") + ".0";
                }

                var scriptPath = System.IO.Path.Combine(FilesDir.AbsolutePath, "install_ca.sh");
                File.WriteAllText(scriptPath, BuildRootScript(CaPemPath, hashName));

                var result = await Task.Run(() => RunSu("sh '" + scriptPath + "'"));
                var output = result.Item2 ?? "";
                if (output.Contains("MAGISK_OK") || output.Contains("SYSTEM_OK"))
                {
                    var how = output.Contains("MAGISK_OK") ? "module Magisk" : "certificat système";
                    ShowInfo("Certificat système",
                        "Installé (" + how + ").\n\nRedémarre le téléphone, puis relance Fortnite. Si Fortnite a déjà été lancé, vide son cache avant de réessayer (Paramètres → Applications → Fortnite → Stockage → Vider le cache).");
                }
                else if (result.Item1 == -1 || string.IsNullOrEmpty(output))
                {
                    ShowInfo("Root indisponible",
                        "Aucun accès root (su) détecté sur ce téléphone.\n\nSans root, Android refuse les certificats ajoutés : le mode privé ne peut pas fonctionner.\n\n" + output);
                }
                else
                {
                    ShowInfo("Installation système",
                        "L'installation système n'a pas abouti.\n\nSolution conseillée : Magisk + module « MagiskTrustUserCerts » (ou équivalent), installe le certificat comme certificat utilisateur, puis redémarre.\n\nSortie :\n" + output);
                }
            }
            catch (Exception e)
            {
                ShowInfo("Installation système", "Échec : " + e.Message);
            }
        }

        // ================= aide =================

        void ShowInfo(string title, string message)
        {
            try
            {
                new AlertDialog.Builder(this)
                    .SetTitle(title)
                    .SetMessage(message)
                    .SetPositiveButton("OK", delegate { })
                    .Show();
            }
            catch (Exception) { }
        }

        void ShowGuide()
        {
            ShowInfo("Comment marcher sur Android",
                "1. Sur le PC : lance X.HYBRID (le serveur privé et la passerelle démarrent avec le mode privé).\n\n"
                + "2. Téléphone sur le même Wi-Fi. Dans l'app : mets l'IP du PC, puis « Tester ».\n\n"
                + "3. Télécharge le certificat X.HYBRID, puis installe-le en certificat CA.\n\n"
                + "4. IMPORTANT : Fortnite ignore les certificats ajoutés (« certificats utilisateur »). Il faut un téléphone rooté (Magisk) : utilise « Installer en certificat système (root) », puis redémarre.\n\n"
                + "5. Active « Mode privé », puis « Lancer Fortnite » et connecte-toi avec ton compte Epic.\n\n"
                + "Le lobby vient du serveur privé (toutes les tenues). En file d'attente et en partie, le jeu repasse sur les vrais serveurs Epic, sans les tenues non possédées : c'est la règle hybride anti-kick.\n\n"
                + "Sans root, le mode privé ne peut pas fonctionner sur Android : utilise X.HYBRID sur PC.");
        }
    }
}
