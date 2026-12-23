using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FNHybrid
{
    // Fiche d'un emplacement du casier affiche a droite ("Tenue actuelle").
    internal sealed class LoadoutChip
    {
        public string Label = "";
        public string Value = "";
        public Color Color = Theme.Dim2;
    }

    // Grande grille de cosmetiques (liste virtuelle : seules les cartes visibles
    // sont dessinees, le catalogue en contient plus de 11 000).
    internal sealed class SkinGrid : Control
    {
        const int Gap = 10;
        const int CardW = 134;
        const int CardH = 170;
        const int ImgH = 114;

        List<CosmeticItem> _items = new List<CosmeticItem>();
        readonly VScrollBar _bar = new VScrollBar();
        int _scroll;
        int _hover = -1;
        int _selected = -1;
        int _cols = 1;
        Font _nameFont, _typeFont, _initialFont;

        public Func<CosmeticItem, Image> ImageProvider;
        public Func<CosmeticItem, bool> IsEquipped;
        public event Action<CosmeticItem> SelectionChanged;
        public event Action<CosmeticItem> Activated;

        public SkinGrid()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg2;
            _nameFont = Theme.UI(8.1f);
            _typeFont = Theme.UI(7f);
            _initialFont = Theme.Brand(20f);

            _bar.Dock = DockStyle.Right;
            _bar.Width = 14;
            _bar.TabStop = false;
            _bar.ValueChanged += delegate
            {
                if (_scroll != _bar.Value) { _scroll = _bar.Value; Invalidate(); }
            };
            Controls.Add(_bar);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_nameFont != null) _nameFont.Dispose();
                if (_typeFont != null) _typeFont.Dispose();
                if (_initialFont != null) _initialFont.Dispose();
            }
            base.Dispose(disposing);
        }

        public CosmeticItem SelectedItem
        {
            get { return _selected >= 0 && _selected < _items.Count ? _items[_selected] : null; }
        }

        public void SetItems(List<CosmeticItem> items)
        {
            _items = items ?? new List<CosmeticItem>();
            _selected = -1;
            _hover = -1;
            _scroll = 0;
            if (_bar.Value != 0) _bar.Value = 0;
            UpdateScroll();
            Invalidate();
        }

        // selectionne un element sans declencher SelectionChanged
        public void Select(CosmeticItem item, bool scrollTo)
        {
            int idx = item == null ? -1 : _items.IndexOf(item);
            _selected = idx;
            if (scrollTo && idx >= 0)
            {
                int row = idx / Math.Max(1, _cols);
                int y = row * (CardH + Gap);
                int viewH = Math.Max(1, ClientSize.Height);
                if (y < _scroll) SetScroll(y);
                else if (y + CardH > _scroll + viewH) SetScroll(y + CardH - viewH + Gap);
            }
            Invalidate();
        }

        void SetScroll(int value)
        {
            int max = Math.Max(0, _bar.Maximum - _bar.LargeChange + 1);
            int v = Math.Max(0, Math.Min(max, value));
            _scroll = v;
            if (_bar.Enabled && _bar.Value != v) _bar.Value = v;
            Invalidate();
        }

        int ViewWidth { get { return Math.Max(1, ClientSize.Width - _bar.Width); } }

        void UpdateScroll()
        {
            int areaW = ViewWidth;
            _cols = Math.Max(1, (areaW - Gap) / (CardW + Gap));
            int rows = (_items.Count + _cols - 1) / _cols;
            int contentH = rows * (CardH + Gap) + Gap;
            int viewH = Math.Max(1, ClientSize.Height);
            int maxScroll = Math.Max(0, contentH - viewH);

            if (maxScroll <= 0)
            {
                _bar.Enabled = false;
                _bar.Minimum = 0;
                _bar.Maximum = 0;
                _bar.Value = 0;
                _scroll = 0;
                return;
            }
            _bar.Enabled = true;
            _bar.Minimum = 0;
            _bar.LargeChange = viewH;
            _bar.SmallChange = Math.Max(24, CardH / 2);
            _bar.Maximum = contentH - 1;
            if (_scroll > maxScroll) _scroll = maxScroll;
            int val = Math.Max(0, Math.Min(maxScroll, _scroll));
            if (_bar.Value != val) _bar.Value = val;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScroll();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!_bar.Enabled || e.Delta == 0) return;
            int steps = Math.Max(1, Math.Abs(e.Delta) / 120);
            SetScroll(_scroll - Math.Sign(e.Delta) * steps * (ImgH + 24));
        }

        int IndexAt(Point p)
        {
            if (_cols < 1 || p.X >= ClientSize.Width - _bar.Width) return -1;
            int areaW = ViewWidth;
            int used = _cols * CardW + (_cols - 1) * Gap;
            int offsetX = Math.Max(0, (areaW - used) / 2);
            int x = p.X - offsetX - Gap;
            if (x < 0) return -1;
            int col = x / (CardW + Gap);
            if (col >= _cols) return -1;
            if (x - col * (CardW + Gap) > CardW) return -1;
            int y = p.Y + _scroll - Gap;
            if (y < 0) return -1;
            int row = y / (CardH + Gap);
            if (y - row * (CardH + Gap) > CardH) return -1;
            int idx = row * _cols + col;
            return idx < _items.Count ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = IndexAt(e.Location);
            if (idx != _hover)
            {
                _hover = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = IndexAt(e.Location);
            if (idx < 0) return;
            if (idx != _selected)
            {
                _selected = idx;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(_items[idx]);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = IndexAt(e.Location);
            if (idx >= 0 && Activated != null) Activated(_items[idx]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_items.Count == 0)
            {
                using (var f = Theme.UI(9.5f))
                    Theme.Text(g, CosmeticCatalog.T("Aucun cosmétique trouvé.", "No cosmetic found."), f, Theme.Dim,
                        ClientRectangle, StringAlignment.Center, StringAlignment.Center, false);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int areaW = ViewWidth;
            int used = _cols * CardW + (_cols - 1) * Gap;
            int offsetX = Math.Max(0, (areaW - used) / 2);
            int rows = (_items.Count + _cols - 1) / _cols;
            int firstRow = Math.Max(0, _scroll / (CardH + Gap));
            int lastRow = Math.Min(rows - 1, (_scroll + ClientSize.Height) / (CardH + Gap));

            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int col = 0; col < _cols; col++)
                {
                    int idx = row * _cols + col;
                    if (idx >= _items.Count) break;
                    var r = new Rectangle(offsetX + Gap + col * (CardW + Gap),
                        Gap + row * (CardH + Gap) - _scroll, CardW, CardH);
                    if (r.Bottom < -2 || r.Top > ClientSize.Height + 2) continue;
                    DrawCard(g, r, _items[idx], idx == _selected, idx == _hover);
                }
            }
        }

        void DrawCard(Graphics g, Rectangle r, CosmeticItem item, bool selected, bool hover)
        {
            var rf = new RectangleF(r.X, r.Y, r.Width, r.Height);
            Color rarity = CosmeticCatalog.RarityColor(item.Rarity);
            using (var shape = Theme.Round(rf, 9f))
            {
                if (selected)
                {
                    using (var glow = new Pen(Color.FromArgb(70, Theme.Bright), 5f)) g.DrawPath(glow, shape);
                    using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2),
                        Color.FromArgb(19, 48, 92), Color.FromArgb(8, 19, 36), 90f))
                        g.FillPath(br, shape);
                }
                else
                {
                    using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2),
                        hover ? Color.FromArgb(14, 27, 46) : Color.FromArgb(11, 21, 36),
                        hover ? Color.FromArgb(8, 15, 26) : Color.FromArgb(6, 11, 19), 90f))
                        g.FillPath(br, shape);
                }
                using (var pen = new Pen(selected ? Color.FromArgb(255, Theme.Bright)
                    : hover ? Color.FromArgb(190, 30, 96, 166) : Color.FromArgb(170, 17, 48, 84),
                    selected ? 1.8f : 1f))
                    g.DrawPath(pen, shape);
            }

            // image
            var imgRect = new RectangleF(r.X + 9, r.Y + 8, r.Width - 18, ImgH);
            Image img = ImageProvider != null ? ImageProvider(item) : null;
            if (img != null)
            {
                float scale = Math.Min(imgRect.Width / img.Width, imgRect.Height / img.Height);
                if (scale > 1.25f) scale = 1.25f;
                float w = img.Width * scale, h = img.Height * scale;
                var dest = new RectangleF(imgRect.X + (imgRect.Width - w) / 2f, imgRect.Y + (imgRect.Height - h) / 2f, w, h);
                try { g.DrawImage(img, dest); } catch (Exception) { }
            }
            else
            {
                // placeholder : initiale du nom, teintee par la rarete
                float d = 54f;
                var circle = new RectangleF(imgRect.X + (imgRect.Width - d) / 2f, imgRect.Y + (imgRect.Height - d) / 2f, d, d);
                using (var br = new SolidBrush(Color.FromArgb(30, rarity)))
                    g.FillEllipse(br, circle);
                string initial = string.IsNullOrEmpty(item.Name) ? "?" : item.Name.Substring(0, 1).ToUpperInvariant();
                Theme.Text(g, initial, _initialFont, Color.FromArgb(200, rarity), circle, StringAlignment.Center, StringAlignment.Center, false);
            }

            // barre de rarete + nom + type
            using (var br = new SolidBrush(Color.FromArgb(220, rarity)))
                g.FillRectangle(br, r.X + 12, r.Y + ImgH + 12, r.Width - 24, 2.5f);
            Theme.Text(g, item.Name, _nameFont, Theme.Ink,
                new RectangleF(r.X + 7, r.Y + ImgH + 17, r.Width - 14, 20f),
                StringAlignment.Center, StringAlignment.Center, false);
            Theme.Text(g, CosmeticCatalog.CategoryLabel(item.TypeValue), _typeFont, Theme.Dim2,
                new RectangleF(r.X + 7, r.Y + ImgH + 36, r.Width - 14, 14f),
                StringAlignment.Center, StringAlignment.Center, false);

            // pastille "equipe"
            if (IsEquipped != null && IsEquipped(item))
            {
                var dot = new RectangleF(r.Right - 24, r.Y + 8, 17, 17);
                using (var br = new SolidBrush(Color.FromArgb(235, Theme.Green)))
                    g.FillEllipse(br, dot);
                Theme.Icon(g, "check", new RectangleF(dot.X + 3, dot.Y + 3, 11, 11), Color.FromArgb(6, 20, 14), 2.6f);
            }
        }
    }

    // Apercu du cosmetique selectionne (image "featured" en grand).
    internal sealed class SkinPreview : Control
    {
        CosmeticItem _item;
        Image _image;
        Font _initialFont;

        public SkinPreview()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            _initialFont = Theme.Brand(48f);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _initialFont != null) _initialFont.Dispose();
            base.Dispose(disposing);
        }

        public void SetItem(CosmeticItem item, Image image)
        {
            _item = item;
            _image = image;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var box = new Rectangle(0, 0, Math.Max(1, ClientSize.Width - 1), Math.Max(1, ClientSize.Height - 1));
            using (var shape = Theme.Round(new RectangleF(box.X, box.Y, box.Width, box.Height), 10f))
            {
                using (var br = new LinearGradientBrush(new RectangleF(box.X, box.Y - 1, box.Width, box.Height + 2),
                    Color.FromArgb(11, 23, 40), Color.FromArgb(5, 9, 16), 90f))
                    g.FillPath(br, shape);
                using (var pen = new Pen(Color.FromArgb(170, 24, 62, 108), 1f))
                    g.DrawPath(pen, shape);

                if (_item == null) return;
                var save = g.Save();
                using (var clip = new Region(shape)) g.SetClip(clip, CombineMode.Intersect);
                Color rarity = CosmeticCatalog.RarityColor(_item.Rarity);
                Theme.Glow(g, new RectangleF(box.Width * 0.15f, box.Height * 0.05f, box.Width * 0.7f, box.Height * 0.8f), rarity, 34);
                g.Restore(save);

                var area = new RectangleF(10, 8, box.Width - 20, box.Height - 16);
                if (_image != null)
                {
                    float scale = Math.Min(area.Width / _image.Width, area.Height / _image.Height);
                    float w = _image.Width * scale, h = _image.Height * scale;
                    try
                    {
                        g.DrawImage(_image, new RectangleF(area.X + (area.Width - w) / 2f, area.Y + (area.Height - h) / 2f, w, h));
                    }
                    catch (Exception) { }
                }
                else
                {
                    string initial = string.IsNullOrEmpty(_item.Name) ? "?" : _item.Name.Substring(0, 1).ToUpperInvariant();
                    Theme.Text(g, initial, _initialFont, Color.FromArgb(70, rarity), area, StringAlignment.Center, StringAlignment.Center, false);
                }
            }
        }
    }

    // "Tenue actuelle" : petites fiches (libelle + nom equipe), 2 colonnes.
    internal sealed class LoadoutView : Control
    {
        List<LoadoutChip> _chips = new List<LoadoutChip>();
        Font _labelFont, _valueFont;

        public LoadoutView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            _labelFont = Theme.UI(7f);
            _valueFont = Theme.UI(8.1f, FontStyle.Bold);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_labelFont != null) _labelFont.Dispose();
                if (_valueFont != null) _valueFont.Dispose();
            }
            base.Dispose(disposing);
        }

        public void SetChips(List<LoadoutChip> chips)
        {
            _chips = chips ?? new List<LoadoutChip>();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (_chips.Count == 0) return;

            int w = Math.Max(20, ClientSize.Width);
            int gap = 5;
            int chipW = (w - gap) / 2;
            int chipH = 32;
            for (int i = 0; i < _chips.Count; i++)
            {
                int col = i % 2, row = i / 2;
                int x = col * (chipW + gap), y = row * (chipH + gap);
                if (y > ClientSize.Height) break;
                var chip = _chips[i];
                var r = new RectangleF(x, y, chipW, chipH);
                using (var shape = Theme.Round(r, 7f))
                {
                    using (var br = new SolidBrush(Color.FromArgb(9, 17, 30))) g.FillPath(br, shape);
                    using (var pen = new Pen(Color.FromArgb(120, 20, 50, 88), 1f)) g.DrawPath(pen, shape);
                }
                using (var bar = new SolidBrush(Color.FromArgb(220, chip.Color)))
                    g.FillRectangle(bar, x + 1, y + 6, 3, chipH - 12);
                Theme.Text(g, chip.Label.ToUpperInvariant(), _labelFont, Theme.Dim2,
                    new RectangleF(x + 10, y + 2, chipW - 14, 11), StringAlignment.Near, StringAlignment.Center, false);
                Theme.Text(g, chip.Value, _valueFont, Theme.Ink,
                    new RectangleF(x + 10, y + 12, chipW - 14, 17), StringAlignment.Near, StringAlignment.Center, false);
                if (row * (chipH + gap) + chipH > ClientSize.Height) break;
            }
        }
    }

    // Fenetre "Casier des skins" : parcourir tout le catalogue Battle Royale et
    // equiper un outfit, un dos, une pioche, une emote... dans le casier du
    // serveur prive (profiles/athena.json), avec redemarrage du serveur.
    internal sealed class SkinStudioForm : Form
    {
        readonly string _serverDir;
        readonly AppConfig _config;
        readonly Action<string> _log;

        List<CosmeticItem> _all = new List<CosmeticItem>();
        readonly Dictionary<string, CosmeticItem> _byTemplate = new Dictionary<string, CosmeticItem>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _equipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _equippedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string _category = "";
        CosmeticItem _selected;
        bool _busy;
        bool _loading;

        TextBox _search;
        ComboBox _categoryBox;
        Label _countLabel;
        SkinGrid _grid;
        SkinPreview _preview;
        Label _nameLabel, _typeLabel, _rarityLabel, _slotLabel, _loadoutTitle;
        ComboBox _slotBox;
        Panel _slotRow;
        Button _equipButton, _refreshButton;
        Label _status;
        LoadoutView _loadoutView;
        System.Windows.Forms.Timer _searchTimer;

        readonly HashSet<string> _requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly SemaphoreSlim _imgGate = new SemaphoreSlim(6);

        static string T(string fr, string en)
        {
            return LauncherPrefs.Language_ == "en" ? en : fr;
        }

        public SkinStudioForm(string serverDir, AppConfig config, Action<string> log)
        {
            _serverDir = serverDir;
            _config = config;
            _log = log;
            try { ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 8); } catch (Exception) { }

            Text = T("X.HYBRID — Casier des skins", "X.HYBRID — Skin locker");
            BackColor = Theme.Window;
            ForeColor = Theme.Ink;
            Font = Theme.UI(9f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;

            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(1180, Math.Max(900, wa.Width - 40)), Math.Min(820, Math.Max(620, wa.Height - 60)));

            BuildUi();

            _searchTimer = new System.Windows.Forms.Timer();
            _searchTimer.Interval = 220;
            _searchTimer.Tick += delegate { _searchTimer.Stop(); ApplyFilter(); };

            Shown += delegate { BeginLoad(false); };
        }

        // ================= construction =================

        void BuildUi()
        {
            var header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 60;
            header.Paint += PaintHeader;
            var title = new Label();
            title.Text = "CASIER X.HYBRID";
            title.Font = Theme.Brand(16f);
            title.ForeColor = Theme.Ink;
            title.BackColor = Color.Transparent;
            title.AutoSize = true;
            title.Location = new Point(18, 9);
            var sub = new Label();
            sub.Text = T("Tous les skins, dos, pioches, emotes, wraps… équipables en un clic dans ton casier.",
                "Every outfit, back bling, pickaxe, emote, wrap… one-click equip in your locker.");
            sub.Font = Theme.UI(8.4f);
            sub.ForeColor = Theme.Dim;
            sub.BackColor = Color.Transparent;
            sub.AutoSize = true;
            sub.Location = new Point(20, 36);
            _refreshButton = MakeButton(T("Actualiser", "Refresh"), 112, 32);
            _refreshButton.Click += delegate { if (!_loading) BeginLoad(true); };
            header.Controls.Add(title);
            header.Controls.Add(sub);
            header.Controls.Add(_refreshButton);
            header.Resize += delegate
            {
                _refreshButton.Location = new Point(Math.Max(20, header.ClientSize.Width - _refreshButton.Width - 16), 14);
            };

            // ---- bas : statut ----
            var footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 34;
            footer.BackColor = Theme.Panel;
            footer.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (var pen = new Pen(Color.FromArgb(120, 20, 50, 88)))
                    pe.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(16, 0, 16, 0);
            _status.ForeColor = Theme.Dim;
            _status.BackColor = Color.Transparent;
            _status.AutoEllipsis = true;
            _status.Text = T("Préparation du casier…", "Preparing locker…");
            footer.Controls.Add(_status);

            // ---- droite : apercu + tenue actuelle ----
            var right = new Panel();
            right.Dock = DockStyle.Right;
            right.Width = 352;
            right.BackColor = Theme.Bg;
            right.Padding = new Padding(10, 10, 12, 10);

            _preview = new SkinPreview();
            _preview.Dock = DockStyle.Top;
            _preview.Height = 190;
            _preview.SetItem(null, null);

            _nameLabel = new Label();
            _nameLabel.Dock = DockStyle.Top;
            _nameLabel.Height = 30;
            _nameLabel.Font = Theme.UI(12.5f, FontStyle.Bold);
            _nameLabel.ForeColor = Theme.Ink;
            _nameLabel.BackColor = Theme.Bg;
            _nameLabel.TextAlign = ContentAlignment.MiddleLeft;
            _nameLabel.AutoEllipsis = true;
            _nameLabel.Text = T("Choisis un cosmétique", "Pick a cosmetic");

            _typeLabel = new Label();
            _typeLabel.Dock = DockStyle.Top;
            _typeLabel.Height = 18;
            _typeLabel.Font = Theme.UI(8.4f);
            _typeLabel.ForeColor = Theme.Dim;
            _typeLabel.BackColor = Theme.Bg;
            _typeLabel.TextAlign = ContentAlignment.MiddleLeft;
            _typeLabel.AutoEllipsis = true;

            _rarityLabel = new Label();
            _rarityLabel.Dock = DockStyle.Top;
            _rarityLabel.Height = 20;
            _rarityLabel.Font = Theme.UI(8.4f, FontStyle.Bold);
            _rarityLabel.ForeColor = Theme.Amber;
            _rarityLabel.BackColor = Theme.Bg;
            _rarityLabel.TextAlign = ContentAlignment.MiddleLeft;
            _rarityLabel.AutoEllipsis = true;

            _slotRow = new Panel();
            _slotRow.Dock = DockStyle.Top;
            _slotRow.Height = 34;
            _slotRow.BackColor = Theme.Bg;
            _slotRow.Visible = false;
            _slotLabel = new Label();
            _slotLabel.Text = T("Emplacement", "Slot");
            _slotLabel.Font = Theme.UI(8.4f);
            _slotLabel.ForeColor = Theme.Dim;
            _slotLabel.BackColor = Theme.Bg;
            _slotLabel.AutoSize = false;
            _slotLabel.TextAlign = ContentAlignment.MiddleLeft;
            _slotLabel.Bounds = new Rectangle(0, 4, 100, 26);
            _slotBox = new ComboBox();
            _slotBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _slotBox.FlatStyle = FlatStyle.Flat;
            _slotBox.BackColor = Theme.Field;
            _slotBox.ForeColor = Theme.Ink;
            _slotBox.Font = Theme.UI(8.6f);
            _slotBox.Bounds = new Rectangle(104, 5, 120, 24);
            _slotBox.SelectedIndexChanged += delegate
            {
                if (_busy || _selected == null || _selected.MaxSlots <= 1 || _slotBox.SelectedIndex < 0) return;
                _equipButton.Text = T("Équiper (emplacement ", "Equip (slot ") + (_slotBox.SelectedIndex + 1) + ")";
            };
            _slotRow.Controls.Add(_slotLabel);
            _slotRow.Controls.Add(_slotBox);

            _equipButton = MakeButton(T("Équiper", "Equip"), 160, 40);
            _equipButton.Dock = DockStyle.Top;
            _equipButton.Enabled = false;
            _equipButton.Click += delegate { DoEquip(); };

            var spacer = new Panel();
            spacer.Dock = DockStyle.Top;
            spacer.Height = 12;
            spacer.BackColor = Theme.Bg;

            _loadoutTitle = new Label();
            _loadoutTitle.Dock = DockStyle.Top;
            _loadoutTitle.Height = 22;
            _loadoutTitle.Font = Theme.UI(8.2f, FontStyle.Bold);
            _loadoutTitle.ForeColor = Color.FromArgb(128, 158, 194);
            _loadoutTitle.BackColor = Theme.Bg;
            _loadoutTitle.TextAlign = ContentAlignment.BottomLeft;
            _loadoutTitle.Text = T("TON CASIER ACTUEL", "YOUR CURRENT LOCKER");

            _loadoutView = new LoadoutView();
            _loadoutView.Dock = DockStyle.Fill;

            // ordre d'ajout inverse de l'ordre visuel (dock Top empile du bas vers le haut)
            right.Controls.Add(_loadoutView);
            right.Controls.Add(_loadoutTitle);
            right.Controls.Add(spacer);
            right.Controls.Add(_equipButton);
            right.Controls.Add(_slotRow);
            right.Controls.Add(_rarityLabel);
            right.Controls.Add(_typeLabel);
            right.Controls.Add(_nameLabel);
            right.Controls.Add(_preview);

            // ---- gauche : recherche + filtres + grille ----
            var left = new Panel();
            left.Dock = DockStyle.Fill;
            left.BackColor = Theme.Bg;
            left.Padding = new Padding(12, 10, 8, 10);

            var toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 42;
            toolbar.BackColor = Theme.Bg;

            var searchLbl = new Label();
            searchLbl.Text = T("Recherche", "Search");
            searchLbl.Font = Theme.UI(8.2f);
            searchLbl.ForeColor = Theme.Dim;
            searchLbl.BackColor = Theme.Bg;
            searchLbl.TextAlign = ContentAlignment.MiddleLeft;
            searchLbl.Bounds = new Rectangle(0, 8, 66, 26);

            _search = new TextBox();
            _search.BorderStyle = BorderStyle.FixedSingle;
            _search.BackColor = Theme.Field;
            _search.ForeColor = Theme.Ink;
            _search.Font = Theme.UI(9.2f);
            _search.Bounds = new Rectangle(68, 9, 250, 26);
            _search.TextChanged += delegate
            {
                if (_searchTimer == null) return;
                _searchTimer.Stop();
                _searchTimer.Start();
            };

            _categoryBox = new ComboBox();
            _categoryBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _categoryBox.FlatStyle = FlatStyle.Flat;
            _categoryBox.BackColor = Theme.Field;
            _categoryBox.ForeColor = Theme.Ink;
            _categoryBox.Font = Theme.UI(8.8f);
            _categoryBox.Bounds = new Rectangle(332, 9, 200, 26);
            _categoryBox.Items.Add(T("Tout le casier", "Whole locker"));
            foreach (var key in CosmeticCatalog.CategoryOrder) _categoryBox.Items.Add(CosmeticCatalog.CategoryLabel(key));
            _categoryBox.SelectedIndex = 0;
            _categoryBox.SelectedIndexChanged += delegate
            {
                _category = _categoryBox.SelectedIndex <= 0 ? "" : CosmeticCatalog.CategoryOrder[_categoryBox.SelectedIndex - 1];
                ApplyFilter();
            };

            _countLabel = new Label();
            _countLabel.Font = Theme.UI(8.2f);
            _countLabel.ForeColor = Theme.Dim;
            _countLabel.BackColor = Theme.Bg;
            _countLabel.TextAlign = ContentAlignment.MiddleRight;
            _countLabel.AutoEllipsis = true;

            toolbar.Controls.Add(searchLbl);
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(_categoryBox);
            toolbar.Controls.Add(_countLabel);
            toolbar.Resize += delegate
            {
                _countLabel.Bounds = new Rectangle(544, 8, Math.Max(40, toolbar.ClientSize.Width - 544 - 4), 26);
            };

            _grid = new SkinGrid();
            _grid.Dock = DockStyle.Fill;
            _grid.ImageProvider = delegate(CosmeticItem item)
            {
                string url = !string.IsNullOrEmpty(item.SmallIcon) ? item.SmallIcon : item.Featured;
                var img = CosmeticCatalog.TryGetImage(url);
                if (img == null) RequestImage(url);
                return img;
            };
            _grid.IsEquipped = delegate(CosmeticItem item) { return _equippedSet.Contains(item.TemplateId); };
            _grid.SelectionChanged += delegate(CosmeticItem item) { SelectItem(item, false); };
            _grid.Activated += delegate(CosmeticItem item) { SelectItem(item, false); DoEquip(); };

            left.Controls.Add(_grid);
            left.Controls.Add(toolbar);

            // ordre de dock : le Fill est ajoute en premier (traite en dernier)
            Controls.Add(left);
            Controls.Add(right);
            Controls.Add(footer);
            Controls.Add(header);
        }

        Button MakeButton(string text, int width, int height)
        {
            var b = new Button();
            b.Text = text;
            b.Width = width;
            b.Height = height;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(12, 42, 84);
            b.ForeColor = Theme.Ink;
            b.Font = Theme.UI(9.2f, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            b.TabStop = false;
            b.FlatAppearance.BorderColor = Color.FromArgb(70, 150, 235);
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(18, 62, 122);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(10, 34, 68);
            return b;
        }

        void PaintHeader(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var header = sender as Control;
            if (header == null) return;
            using (var br = new LinearGradientBrush(new Rectangle(0, -1, Math.Max(1, header.Width), header.Height + 2),
                Color.FromArgb(11, 23, 40), Color.FromArgb(5, 9, 16), 90f))
                g.FillRectangle(br, 0, 0, header.Width, header.Height);
            using (var pen = new Pen(Color.FromArgb(150, Theme.Bright), 1.4f))
                g.DrawLine(pen, 18, header.Height - 1, 150, header.Height - 1);
            using (var pen = new Pen(Color.FromArgb(80, 22, 56, 96), 1f))
                g.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ================= chargement =================

        void BeginLoad(bool force)
        {
            if (_loading) return;
            _loading = true;
            _refreshButton.Enabled = false;
            SetStatus(T("Chargement du catalogue de cosmétiques…", "Loading cosmetics catalogue…"));
            Task.Run(delegate
            {
                string error;
                var list = CosmeticCatalog.Load(force, delegate(string m) { Ui(delegate { SetStatus(m); }); }, out error);
                Ui(delegate
                {
                    _loading = false;
                    _refreshButton.Enabled = true;
                    if (force) { lock (_requested) _requested.Clear(); }   // reessaie les images qui avaient echoue
                    if (list == null)
                    {
                        SetStatus(T("Catalogue impossible à charger : ", "Could not load catalogue: ") + (error ?? "?"));
                        return;
                    }
                    _all = list;
                    _byTemplate.Clear();
                    foreach (var it in _all) _byTemplate[it.TemplateId] = it;
                    LoadEquipped();
                    ApplyFilter();
                    SetStatus(_all.Count + T(" cosmétiques prêts. Choisis un skin puis « Équiper ». Double-clic = équiper tout de suite.",
                        " cosmetics ready. Pick one, then Equip. Double-click equips right away."));
                });
            });
        }

        void LoadEquipped()
        {
            string err;
            var eq = LoadoutTools.ReadEquipped(_serverDir, out err);
            _equipped.Clear();
            _equippedSet.Clear();
            foreach (var kv in eq)
            {
                _equipped[kv.Key] = kv.Value;
                if (!string.IsNullOrEmpty(kv.Value)) _equippedSet.Add(kv.Value);
            }
        }

        void ApplyFilter()
        {
            if (_grid == null) return;
            string q = (_search.Text ?? "").Trim();
            var list = new List<CosmeticItem>();
            foreach (var it in _all)
            {
                if (_category.Length > 0 && it.TypeValue != _category) continue;
                if (q.Length > 0 && it.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && it.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Add(it);
            }
            _countLabel.Text = list.Count + T(" cosmétiques", " cosmetics");
            _grid.SetItems(list);

            CosmeticItem pick = null;
            if (_selected != null && list.Contains(_selected)) pick = _selected;
            else if (list.Count > 0) pick = list[0];
            SelectItem(pick, true);
        }

        void SelectItem(CosmeticItem item, bool scrollTo)
        {
            _selected = item;
            _grid.Select(item, scrollTo);
            if (item == null)
            {
                _preview.SetItem(null, null);
                UpdatePreview(-1, true);
                return;
            }
            string url = !string.IsNullOrEmpty(item.Featured) ? item.Featured : item.SmallIcon;
            var img = CosmeticCatalog.TryGetImage(url);
            if (img == null) RequestImage(url);
            _preview.SetItem(item, img);
            int def = DefaultSlotFor(item);
            UpdatePreview(def, true);
        }

        int DefaultSlotFor(CosmeticItem item)
        {
            if (item == null || item.MaxSlots <= 1) return 0;
            for (int i = 0; i < item.MaxSlots; i++)
                if (!_equipped.ContainsKey(item.SlotTemplateFor(i))) return i;
            return 0;
        }

        // defaultSlot < 0 : garde l'emplacement selectionne si possible
        void UpdatePreview(int defaultSlot, bool resetSlot)
        {
            var item = _selected;
            if (item == null)
            {
                _nameLabel.Text = T("Choisis un cosmétique", "Pick a cosmetic");
                _typeLabel.Text = "";
                _rarityLabel.Text = "";
                _equipButton.Text = T("Équiper", "Equip");
                _equipButton.Enabled = false;
                _slotRow.Visible = false;
                UpdateLoadoutView();
                return;
            }

            _nameLabel.Text = item.Name;
            _typeLabel.Text = CosmeticCatalog.CategoryLabel(item.TypeValue) +
                (item.TypeDisplay.Length > 0 ? " · " + item.TypeDisplay : "");
            _rarityLabel.Text = item.RarityDisplay;
            _rarityLabel.ForeColor = CosmeticCatalog.RarityColor(item.Rarity);

            _slotRow.Visible = item.MaxSlots > 1;
            if (item.MaxSlots > 1)
            {
                int wanted = defaultSlot;
                if (!resetSlot && _slotBox.SelectedIndex >= 0) wanted = _slotBox.SelectedIndex;
                if (wanted < 0 || wanted >= item.MaxSlots) wanted = 0;
                if (_slotBox.Items.Count != item.MaxSlots)
                {
                    _slotBox.Items.Clear();
                    for (int i = 0; i < item.MaxSlots; i++)
                        _slotBox.Items.Add(T("Emplacement ", "Slot ") + (i + 1));
                }
                if (_slotBox.SelectedIndex != wanted) _slotBox.SelectedIndex = wanted;
                _equipButton.Text = T("Équiper (emplacement ", "Equip (slot ") + (wanted + 1) + ")";
            }
            else
            {
                _equipButton.Text = T("Équiper", "Equip");
            }
            _equipButton.Enabled = !_busy;
            UpdateLoadoutView();
        }

        void UpdateLoadoutView()
        {
            var chips = new List<LoadoutChip>();
            AddChip(chips, "Outfit", "LoadoutSlot_Character");
            AddChip(chips, T("Dos", "Back Bling"), "LoadoutSlot_Backpack");
            AddChip(chips, T("Pioche", "Pickaxe"), "LoadoutSlot_Pickaxe");
            AddChip(chips, T("Planeur", "Glider"), "LoadoutSlot_Glider");
            AddChip(chips, T("Traînée", "Contrail"), "LoadoutSlot_Contrails");
            AddChip(chips, "Aura", "LoadoutSlot_Aura");
            AddChip(chips, T("Chaussures", "Kicks"), "LoadoutSlot_Shoes");
            AddChip(chips, T("Écran", "Loading"), "LoadoutSlot_LoadingScreen");
            AddChip(chips, T("Musique", "Music"), "LoadoutSlot_LobbyMusic");
            bool emoteSelected = _selected != null && _selected.TypeValue == "emote";
            bool wrapSelected = _selected != null && _selected.TypeValue == "wrap";
            if (emoteSelected)
            {
                for (int i = 0; i < 6; i++) AddChip(chips, "Emote " + (i + 1), "LoadoutSlot_Emote_" + i);
            }
            else
            {
                int count = 0;
                string first = null;
                for (int i = 0; i < 6; i++)
                {
                    string t;
                    if (_equipped.TryGetValue("CosmeticLoadoutSlotTemplate:LoadoutSlot_Emote_" + i, out t) && !string.IsNullOrEmpty(t))
                    {
                        count++;
                        if (first == null) first = t;
                    }
                }
                if (count > 0) chips.Add(MakeChip(count > 1 ? T("Emotes (" + count + ")", "Emotes (" + count + ")") : "Emote", first));
            }
            if (wrapSelected)
            {
                for (int i = 0; i < 7; i++) AddChip(chips, "Wrap " + (i + 1), "LoadoutSlot_Wrap_" + i);
            }
            else
            {
                int count = 0;
                string first = null;
                for (int i = 0; i < 7; i++)
                {
                    string t;
                    if (_equipped.TryGetValue("CosmeticLoadoutSlotTemplate:LoadoutSlot_Wrap_" + i, out t) && !string.IsNullOrEmpty(t))
                    {
                        count++;
                        if (first == null) first = t;
                    }
                }
                if (count > 0) chips.Add(MakeChip(count > 1 ? T("Wraps (" + count + ")", "Wraps (" + count + ")") : "Wrap", first));
            }
            _loadoutView.SetChips(chips);
        }

        LoadoutChip MakeChip(string label, string templateId)
        {
            var chip = new LoadoutChip();
            chip.Label = label;
            chip.Value = TitleOf(templateId);
            chip.Color = ColorOf(templateId);
            return chip;
        }

        string TitleOf(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return "—";
            CosmeticItem it;
            if (_byTemplate.TryGetValue(templateId, out it)) return it.Name;
            int c = templateId.IndexOf(':');
            return c >= 0 ? templateId.Substring(c + 1) : templateId;
        }

        Color ColorOf(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return Theme.Dim2;
            CosmeticItem it;
            if (_byTemplate.TryGetValue(templateId, out it)) return CosmeticCatalog.RarityColor(it.Rarity);
            return Theme.Bright;
        }

        void AddChip(List<LoadoutChip> chips, string label, string slotTemplateName)
        {
            var chip = new LoadoutChip();
            chip.Label = label;
            chip.Value = "—";
            string tid;
            if (_equipped.TryGetValue("CosmeticLoadoutSlotTemplate:" + slotTemplateName, out tid) && !string.IsNullOrEmpty(tid))
            {
                chip.Value = TitleOf(tid);
                chip.Color = ColorOf(tid);
            }
            chips.Add(chip);
        }

        // ================= images =================

        void RequestImage(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            lock (_requested)
            {
                if (_requested.Contains(url)) return;
                _requested.Add(url);
            }
            Task.Run(delegate
            {
                try
                {
                    _imgGate.Wait();
                    try { CosmeticCatalog.FetchImage(url); }
                    finally { _imgGate.Release(); }
                }
                catch (Exception) { }
                Ui(delegate
                {
                    if (_selected != null)
                    {
                        string u = !string.IsNullOrEmpty(_selected.Featured) ? _selected.Featured : _selected.SmallIcon;
                        if (string.Equals(u, url, StringComparison.OrdinalIgnoreCase))
                            _preview.SetItem(_selected, CosmeticCatalog.TryGetImage(url));
                    }
                    _grid.Invalidate();
                });
            });
        }

        // ================= equipement =================

        void DoEquip()
        {
            var item = _selected;
            if (item == null || _busy) return;
            int slotIndex = item.MaxSlots > 1 ? Math.Max(0, _slotBox.SelectedIndex) : 0;

            _busy = true;
            UpdatePreview(slotIndex, false);
            SetStatus(T("Enregistrement dans le casier…", "Saving to locker…"));

            Task.Run(delegate
            {
                // ServerManager.ApplyProfile : une seule opération sérialisée arrête le
                // serveur, écrit le profil, puis le relance depuis le même dossier —
                // même si l'écriture échoue (le serveur ne reste jamais arrêté).
                string error;
                string note = ServerManager.ApplyProfile(_serverDir, _config, _log, delegate
                {
                    string equipped;
                    return LoadoutTools.Equip(_serverDir, item, slotIndex, out equipped);
                }, out error);

                if (error == null && _log != null)
                    _log("Casier : " + item.Name + " équipé" + (item.MaxSlots > 1 ? " (emplacement " + (slotIndex + 1) + ")" : "") + ".");

                Ui(delegate
                {
                    _busy = false;
                    if (error != null)
                    {
                        SetStatus(T("Échec : ", "Failed: ") + error);
                        UpdatePreview(DefaultSlotFor(item), true);
                        return;
                    }
                    LoadEquipped();
                    _grid.Invalidate();
                    int def = DefaultSlotFor(item);
                    UpdatePreview(def, true);
                    if (def >= 0 && item.MaxSlots > 1 && _slotBox.SelectedIndex != def) _slotBox.SelectedIndex = def;
                    string slotTxt = item.MaxSlots > 1 ? T(" · emplacement ", " · slot ") + (slotIndex + 1) : "";
                    SetStatus("✓ " + item.Name + T(" équipé", " equipped") + slotTxt + note
                        + T(" — relance Fortnite pour le voir dans le lobby.", " — restart Fortnite to see it in the lobby."));
                });
            });
        }

        // ================= utilitaires =================

        void SetStatus(string text)
        {
            if (IsDisposed || _status == null) return;
            _status.Text = text ?? "";
        }

        void Ui(Action a)
        {
            if (IsDisposed) return;
            try
            {
                if (!IsHandleCreated) return;
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch (Exception) { }
        }
    }
}
