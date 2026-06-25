using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace TftDeck.Bridge
{
    /// <summary>
    /// Renders the non-photographic key images with System.Drawing: the big-number
    /// stat keys, the empty-slot icon, the bridge "no data" state, and the
    /// "unknown champion" placeholder. Keys are 144x144 (Stream Deck @2x).
    ///
    /// PRESENTATION ONLY — these draw raw values (gold/level/stage) or simple
    /// status glyphs. Nothing here ranks, recommends, or highlights a "buy".
    /// </summary>
    public static class KeyImages
    {
        private const int Size = 144;

        // ---- Custom background art (the user's icon pack in <plugin>\bg\) ----------
        private static readonly System.Collections.Generic.Dictionary<string, Image> _bgCache
            = new System.Collections.Generic.Dictionary<string, Image>();
        private static readonly object _bgLock = new object();

        /// <summary>Load a background image from <plugin>\bg\&lt;name&gt;.png, cached. Null if missing.</summary>
        private static Image LoadBg(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (_bgLock)
            {
                if (_bgCache.TryGetValue(name, out var img)) return img;
                Image loaded = null;
                try
                {
                    var path = Path.Combine(AppContext.BaseDirectory, "bg", name + ".png");
                    if (File.Exists(path))
                        using (var fs = File.OpenRead(path))
                            loaded = Image.FromStream(fs); // copy out so the file isn't locked
                }
                catch { loaded = null; }
                _bgCache[name] = loaded;
                return loaded;
            }
        }

        /// <summary>True if the named background art exists (so callers can choose it over drawn art).</summary>
        public static bool HasBg(string name) => LoadBg(name) != null;

        // ---- Raw asset data URIs (Stream Deck+ touchscreen feedback) -------------------
        // Dial touchscreen backgrounds are pushed dynamically via SetFeedbackAsync rather
        // than drawn, so they're just read once as raw bytes and base64-encoded -- no
        // GDI+ round-trip needed, the source PNGs are already the right size.
        private static readonly System.Collections.Generic.Dictionary<string, string> _rawDataUriCache
            = new System.Collections.Generic.Dictionary<string, string>();
        private static readonly object _rawLock = new object();

        /// <summary>Read &lt;plugin&gt;\bg\&lt;name&gt;@2x.png as a data: URI, cached. Null if missing.</summary>
        public static string RawBgDataUri(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (_rawLock)
            {
                if (_rawDataUriCache.TryGetValue(name, out var cached)) return cached;
                string uri = null;
                try
                {
                    var path = Path.Combine(AppContext.BaseDirectory, "bg", name + "@2x.png");
                    if (File.Exists(path))
                        uri = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(path));
                }
                catch { uri = null; }
                _rawDataUriCache[name] = uri;
                return uri;
            }
        }

        // ---- Champion art cache --------------------------------------------------------
        // Champion PNGs are large (512px) and immutable on disk. Re-decoding one on EVERY
        // render (e.g. when a key's glow toggles on pick-up) added a visible press lag, so
        // decode once and keep the Image around. Bounded so a long game can't grow it
        // without limit.
        private static readonly System.Collections.Generic.Dictionary<string, Image> _champCache
            = new System.Collections.Generic.Dictionary<string, Image>();
        private static readonly object _champLock = new object();

        /// <summary>Decode a champion PNG once and reuse it. Never dispose the result.</summary>
        private static Image LoadChamp(string pngPath)
        {
            if (string.IsNullOrEmpty(pngPath)) return null;
            lock (_champLock)
            {
                if (_champCache.TryGetValue(pngPath, out var img)) return img;
                Image loaded = null;
                try
                {
                    using (var fs = File.OpenRead(pngPath))
                        loaded = Image.FromStream(fs); // copy out so the file isn't locked
                }
                catch { loaded = null; }
                if (loaded != null)
                {
                    // Crude bound: a game cycles through far fewer than 48 unique champs on
                    // screen at once; if we somehow exceed it, drop everything and start over.
                    if (_champCache.Count >= 48)
                    {
                        foreach (var v in _champCache.Values) v?.Dispose();
                        _champCache.Clear();
                    }
                    _champCache[pngPath] = loaded;
                }
                return loaded;
            }
        }

        /// <summary>Return a background image straight up as a key (macro buttons, lock).</summary>
        public static string BgDataUri(string name)
        {
            var bg = LoadBg(name);
            if (bg == null) return null;
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.DrawImage(bg, new Rectangle(0, 0, Size, Size));
                return ToDataUri(bmp);
            }
        }

        /// <summary>An empty/inactive slot using its custom background art, with an
        /// optional small "no data" overlay for the disconnected state.</summary>
        public static string SlotBgDataUri(string name, bool noData)
        {
            var bg = LoadBg(name);
            if (bg == null) return null;
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.DrawImage(bg, new Rectangle(0, 0, Size, Size));
                if (noData)
                {
                    using (var dim = new SolidBrush(Color.FromArgb(120, 8, 10, 14)))
                        g.FillRectangle(dim, 0, 0, Size, Size);
                    using (var f = HeavyFont(15f))
                    using (var b = new SolidBrush(Color.FromArgb(170, 170, 180)))
                    using (var sf = Centered())
                        g.DrawString("no data", f, b, new RectangleF(0, Size - 30, Size, 24), sf);
                }
                return ToDataUri(bmp);
            }
        }

        // Preferred display font is Figtree Black; fall back to whatever bold,
        // heavy face is actually installed so the build never depends on a font.
        private static readonly string[] FontPreference =
        {
            "Figtree Black", "Figtree", "Arial Black", "Segoe UI Black", "Segoe UI Semibold", "Arial"
        };

        /// <summary>Big-number / short-text stat key (gold, stage, level, streak).</summary>
        public static string StatDataUri(string caption, string value, Color? valueColor = null)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                // Use the custom stat background art if present, else a flat fill.
                var statBg = LoadBg("statbg");
                if (statBg != null) g.DrawImage(statBg, new Rectangle(0, 0, Size, Size));
                else g.Clear(Color.FromArgb(20, 23, 28));

                // Caption (small, top).
                using (var capFont = HeavyFont(18f))
                using (var capBrush = new SolidBrush(Color.FromArgb(150, 160, 175)))
                using (var sf = Centered())
                {
                    g.DrawString(caption ?? "", capFont, capBrush,
                        new RectangleF(0, 10, Size, 28), sf);
                }

                // Value (big, centered). Auto-shrink to fit width.
                var text = string.IsNullOrEmpty(value) ? "–" : value;
                float fontSize = text.Length <= 3 ? 64f : (text.Length <= 5 ? 44f : 32f);
                using (var sf = Centered())
                using (var valBrush = new SolidBrush(valueColor ?? Color.White))
                {
                    Font valFont = HeavyFont(fontSize);
                    // Shrink until it fits horizontally.
                    while (fontSize > 14f && g.MeasureString(text, valFont).Width > Size - 12)
                    {
                        valFont.Dispose();
                        fontSize -= 4f;
                        valFont = HeavyFont(fontSize);
                    }
                    g.DrawString(text, valFont, valBrush,
                        new RectangleF(0, 34, Size, Size - 40), sf);
                    valFont.Dispose();
                }

                return ToDataUri(bmp);
            }
        }

        /// <summary>
        /// A macro/action button: a drawn glyph + label with an accent color, matching
        /// the plugin's other drawn keys. Used by Buy XP / Reroll / Lock / Sell / Planner.
        /// glyph: "chevron" | "refresh" | "lock" | "coin" | "planner".
        /// </summary>
        public static string MacroDataUri(string caption, string glyph, Color accent)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.Clear(Color.FromArgb(20, 23, 28));

                var frame = Rectangle.FromLTRB(10, 10, Size - 10, Size - 10);
                using (var fp = RoundedRect(frame, 16))
                using (var pen = new Pen(Color.FromArgb(70, accent), 3f))
                    g.DrawPath(pen, fp);

                float cx = Size / 2f, cy = 52f;
                switch (glyph)
                {
                    case "chevron": DrawChevrons(g, cx, cy, accent); break;
                    case "refresh": DrawRefresh(g, cx, cy, accent); break;
                    case "lock": DrawLock(g, cx, cy, accent); break;
                    case "coin": DrawCoin(g, cx, cy, accent); break;
                    case "planner": DrawPlanner(g, cx, cy, accent); break;
                    case "deploy": DrawDeploy(g, cx, cy, accent); break;
                }

                using (var f = HeavyFont(16f))
                using (var b = new SolidBrush(accent))
                using (var sf = Centered())
                    g.DrawString(caption ?? "", f, b, new RectangleF(0, Size - 40, Size, 32), sf);

                return ToDataUri(bmp);
            }
        }

        private static Pen RoundPen(Color c, float w) =>
            new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        private static void DrawChevrons(Graphics g, float cx, float cy, Color c)
        {
            using (var pen = RoundPen(c, 9f))
                for (int k = 0; k < 2; k++)
                {
                    float y = cy - 10 + k * 22;
                    g.DrawLines(pen, new[] { new PointF(cx - 24, y + 18), new PointF(cx, y), new PointF(cx + 24, y + 18) });
                }
        }

        private static void DrawRefresh(Graphics g, float cx, float cy, Color c)
        {
            const float r = 26f;
            using (var pen = RoundPen(c, 8f))
                g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, 55, 250);
            double ang = 305 * Math.PI / 180;
            float ax = cx + (float)(r * Math.Cos(ang)), ay = cy + (float)(r * Math.Sin(ang));
            using (var b = new SolidBrush(c))
                g.FillPolygon(b, new[] { new PointF(ax - 13, ay - 4), new PointF(ax + 7, ay - 11), new PointF(ax + 4, ay + 10) });
        }

        private static void DrawLock(Graphics g, float cx, float cy, Color c)
        {
            using (var pen = new Pen(c, 7f))
                g.DrawArc(pen, cx - 14, cy - 28, 28, 28, 180, 180); // shackle
            var body = new Rectangle((int)cx - 20, (int)cy - 6, 40, 32);
            using (var b = new SolidBrush(c))
            using (var p = RoundedRect(body, 7))
                g.FillPath(b, p);
            using (var bg = new SolidBrush(Color.FromArgb(20, 23, 28)))
                g.FillEllipse(bg, cx - 4, cy + 4, 8, 8); // keyhole
        }

        private static void DrawCoin(Graphics g, float cx, float cy, Color c)
        {
            using (var pen = new Pen(c, 6f))
                g.DrawEllipse(pen, cx - 24, cy - 24, 48, 48);
            using (var f = HeavyFont(30f))
            using (var b = new SolidBrush(c))
            using (var sf = Centered())
                g.DrawString("$", f, b, new RectangleF(cx - 24, cy - 25, 48, 50), sf);
        }

        private static void DrawDeploy(Graphics g, float cx, float cy, Color c)
        {
            using (var pen = RoundPen(c, 9f))
            {
                g.DrawLine(pen, cx, cy - 26, cx, cy + 6);                                   // stem
                g.DrawLines(pen, new[] { new PointF(cx - 16, cy - 8), new PointF(cx, cy + 8), new PointF(cx + 16, cy - 8) }); // arrowhead
                g.DrawLine(pen, cx - 22, cy + 24, cx + 22, cy + 24);                          // board baseline
            }
        }

        private static void DrawPlanner(Graphics g, float cx, float cy, Color c)
        {
            var board = new Rectangle((int)cx - 22, (int)cy - 24, 44, 50);
            using (var pen = new Pen(c, 5f))
            using (var p = RoundedRect(board, 7))
                g.DrawPath(pen, p);
            using (var b = new SolidBrush(c))
                g.FillRectangle(b, cx - 9, cy - 30, 18, 10); // clip
            using (var pen = RoundPen(c, 4f))
                for (int i = 0; i < 3; i++)
                {
                    float y = cy - 8 + i * 12;
                    g.DrawLine(pen, cx - 13, y, cx + 13, y);
                }
        }

        /// <summary>
        /// A Calibrate key: the matching SLOT art, recoloured with a "calibration" accent
        /// (shop=gold, bench=cyan, other=grey), plus the recorded coords (or "not set").
        /// So a Calibrate key for "Bench 1" shows the Bench 1 art tinted for calibration.
        /// </summary>
        public static string CalibrateDataUri(string slotName, (int x, int y)? coord)
        {
            var accent = CalAccent(slotName);
            var bgName = SlotBgName(slotName);
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                var img = LoadBg(bgName) ?? LoadBg("settings");
                if (img != null) g.DrawImage(img, new Rectangle(0, 0, Size, Size));
                else g.Clear(Color.FromArgb(18, 20, 26));

                // Slight recolour: a faint accent wash + an accent border = "calibrate".
                using (var wash = new SolidBrush(Color.FromArgb(46, accent)))
                    g.FillRectangle(wash, 0, 0, Size, Size);
                using (var fp = RoundedRect(Rectangle.FromLTRB(6, 6, Size - 6, Size - 6), 16))
                using (var pen = new Pen(accent, 4f))
                    g.DrawPath(pen, fp);

                using (var sf = Centered())
                {
                    using (var f = HeavyFont(14f))
                    using (var b = new SolidBrush(Color.White))
                        g.DrawString(slotName ?? "", f, b, new RectangleF(0, 6, Size, 22), sf);

                    var txt = coord.HasValue ? $"{coord.Value.x},{coord.Value.y}" : "not set";
                    using (var f = HeavyFont(14f))
                    using (var b = new SolidBrush(coord.HasValue ? accent : Color.FromArgb(210, 130, 130)))
                        g.DrawString(txt, f, b, new RectangleF(0, Size - 28, Size, 22), sf);
                }
                return ToDataUri(bmp);
            }
        }

        private static string SlotBgName(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return null;
            if (slot.StartsWith("Shop ", StringComparison.OrdinalIgnoreCase)) return "shop" + slot.Substring(5).Trim();
            if (slot.StartsWith("Bench ", StringComparison.OrdinalIgnoreCase)) return "bench" + slot.Substring(6).Trim();
            if (slot.Equals("Lock", StringComparison.OrdinalIgnoreCase)) return "lock_locked";
            if (slot.Equals("Team Planner", StringComparison.OrdinalIgnoreCase)) return "planner";
            if (slot.StartsWith("Tank ", StringComparison.OrdinalIgnoreCase)) return "tank" + slot.Substring(5).Trim();
            if (slot.StartsWith("Carry ", StringComparison.OrdinalIgnoreCase)) return "carry" + slot.Substring(6).Trim();
            var rowMatch = RowCalibrateRegex.Match(slot);
            if (rowMatch.Success) return $"row{rowMatch.Groups[1].Value}_icon@2x"; // the 144x144 dial icon variant
            return null;
        }

        private static readonly System.Text.RegularExpressions.Regex RowCalibrateRegex =
            new System.Text.RegularExpressions.Regex(@"^Row (\d+) (Left|Right)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static Color CalAccent(string slot)
        {
            if (slot != null)
            {
                if (slot.StartsWith("Shop", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(242, 200, 74);  // gold
                if (slot.StartsWith("Bench", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(63, 193, 201);  // cyan
                if (slot.Equals("Lock", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(242, 200, 74);       // gold (lock art)
                if (slot.Equals("Team Planner", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(63, 193, 201); // teal (planner art)
                if (slot.StartsWith("Tank", StringComparison.OrdinalIgnoreCase)) return TankAccent;   // amber (tank art)
                if (slot.StartsWith("Carry", StringComparison.OrdinalIgnoreCase)) return CarryAccent; // teal (carry art)
                if (RowCalibrateRegex.IsMatch(slot)) return RowAccent;                                 // sky blue (row dial art)
            }
            return Color.FromArgb(165, 173, 185);     // grey (anything else)
        }

        // ---- Bench->board deployment visuals --------------------------------------

        private static readonly Color TankAccent = Color.FromArgb(242, 170, 74);   // amber
        private static readonly Color CarryAccent = Color.FromArgb(63, 193, 201);  // teal
        private static readonly Color RowAccent = Color.FromArgb(90, 170, 230);    // sky blue (row dial art)

        /// <summary>
        /// A deploy-hex key: a 2x4 mini-board with the target hex lit (front=Tank row
        /// amber, back=Carry row teal) + a label, so each key reads as a board position.
        /// </summary>
        public static string DeployHexDataUri(bool tank, int col)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                DrawHexBoard(g, tank, col);
                return ToDataUri(bmp);
            }
        }

        private static void DrawHexBoard(Graphics g, bool tank, int col)
        {
            var accent = tank ? TankAccent : CarryAccent;
            float[] xs = { 33f, 59f, 85f, 111f };
            const float tankY = 40f, carryY = 70f, r = 12f;

            g.Clear(Color.FromArgb(20, 23, 28));

            foreach (var rowTank in new[] { true, false })
            {
                float y = rowTank ? tankY : carryY;
                var rowAccent = rowTank ? TankAccent : CarryAccent;
                for (int c = 1; c <= 4; c++)
                {
                    bool target = (rowTank == tank) && (c == col);
                    using (var hex = HexPath((int)xs[c - 1], (int)y, (int)r))
                    {
                        if (target)
                        {
                            using (var b = new SolidBrush(rowAccent)) g.FillPath(b, hex);
                            using (var pen = new Pen(Lighten(rowAccent, 0.4), 2f)) g.DrawPath(pen, hex);
                        }
                        else
                        {
                            using (var pen = new Pen(Color.FromArgb(90, 96, 106), 2f)) g.DrawPath(pen, hex);
                        }
                    }
                }
            }

            using (var f = HeavyFont(17f))
            using (var b = new SolidBrush(accent))
            using (var sf = Centered())
                g.DrawString((tank ? "TANK " : "CARRY ") + col, f, b,
                    new RectangleF(0, Size - 34, Size, 28), sf);
        }

        /// <summary>
        /// A deploy-hex KEY image: the custom "tankN"/"carryN" art if present, else the
        /// drawn mini-board, with a bright accent ring added when this hex is the current
        /// pick-up source (so picking a unit UP from the board gets the same visual
        /// confirmation bench pick-up does).
        /// </summary>
        public static string DeployHexKeyDataUri(bool tank, int col, bool selected)
        {
            var accent = tank ? TankAccent : CarryAccent;
            var bgName = (tank ? "tank" : "carry") + col;

            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                var bg = LoadBg(bgName);
                if (bg != null) g.DrawImage(bg, new Rectangle(0, 0, Size, Size));
                else DrawHexBoard(g, tank, col);

                if (selected)
                {
                    using (var wash = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                        g.FillRectangle(wash, 0, 0, Size, Size);
                    using (var fp = RoundedRect(Rectangle.FromLTRB(5, 5, Size - 5, Size - 5), 18))
                    using (var pen = new Pen(accent, 6f))
                        g.DrawPath(pen, fp);
                }

                return ToDataUri(bmp);
            }
        }

        /// <summary>Cancel / clear-selection key.</summary>
        public static string DeployCancelDataUri()
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.Clear(Color.FromArgb(20, 23, 28));
                var c = Color.FromArgb(220, 110, 110);
                using (var pen = RoundPen(c, 10f))
                {
                    g.DrawLine(pen, 50, 44, 94, 88);
                    g.DrawLine(pen, 94, 44, 50, 88);
                }
                using (var f = HeavyFont(16f))
                using (var b = new SolidBrush(c))
                using (var sf = Centered())
                    g.DrawString("CANCEL", f, b, new RectangleF(0, Size - 34, Size, 28), sf);
                return ToDataUri(bmp);
            }
        }

        /// <summary>Two-line prompt (e.g. the "Selected" key when nothing is picked).</summary>
        public static string DeployPromptDataUri(string line1, string line2)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.Clear(Color.FromArgb(20, 23, 28));
                using (var sf = Centered())
                using (var b = new SolidBrush(Color.FromArgb(160, 168, 182)))
                {
                    using (var f = HeavyFont(19f)) g.DrawString(line1 ?? "", f, b, new RectangleF(0, 44, Size, 28), sf);
                    using (var f = HeavyFont(19f)) g.DrawString(line2 ?? "", f, b, new RectangleF(0, 76, Size, 28), sf);
                }
                return ToDataUri(bmp);
            }
        }

        /// <summary>An empty / sold / shop-hidden slot.</summary>
        public static string EmptySlotDataUri(string caption)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                g.Clear(Color.FromArgb(16, 18, 22));
                using (var pen = new Pen(Color.FromArgb(60, 66, 74), 3f))
                {
                    g.DrawRectangle(pen, 14, 14, Size - 28, Size - 28);
                }
                using (var f = HeavyFont(20f))
                using (var b = new SolidBrush(Color.FromArgb(90, 98, 108)))
                using (var sf = Centered())
                {
                    g.DrawString("—", HeavyFont(40f), b, new RectangleF(0, 30, Size, 60), sf);
                    g.DrawString(caption ?? "", f, b, new RectangleF(0, Size - 38, Size, 28), sf);
                }
                return ToDataUri(bmp);
            }
        }

        /// <summary>
        /// Empty/inactive slot placeholder: a TFT-flavored card (gradient + a faint hex,
        /// the board motif) with the slot caption. No person/avatar — it just reads as an
        /// inactive slot. Shop slots get a subtly greener tint so they read as buy slots;
        /// bench slots keep the neutral slate. Used for empty slots and the no-data state.
        /// </summary>
        public static string ChampSlotDataUri(string caption, bool noData, bool shop = false)
        {
            // Shop = subtle green tint; bench = neutral slate.
            Color top = shop ? Color.FromArgb(26, 46, 38) : Color.FromArgb(30, 36, 50);
            Color bottom = shop ? Color.FromArgb(12, 22, 17) : Color.FromArgb(14, 16, 22);
            Color hexTint = shop ? Color.FromArgb(120, 180, 140) : Color.FromArgb(120, 140, 170);
            Color frameTint = shop ? Color.FromArgb(70, 110, 86) : Color.FromArgb(82, 88, 98);

            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                using (var bgBrush = new LinearGradientBrush(new Rectangle(0, 0, Size, Size), top, bottom, 90f))
                    g.FillRectangle(bgBrush, 0, 0, Size, Size);

                // Faint hex motif, centered — the "slot" focal element (no silhouette).
                using (var hexPen = new Pen(Color.FromArgb(noData ? 22 : 34, hexTint), 3f))
                using (var hex = HexPath(Size / 2f, Size / 2f - 6, 50f))
                    g.DrawPath(hexPen, hex);

                var frame = Rectangle.FromLTRB(16, 16, Size - 16, Size - 16);
                using (var fp = RoundedRect(frame, 18))
                using (var pen = new Pen(Color.FromArgb(noData ? 50 : 80, frameTint), 4f))
                    g.DrawPath(pen, fp);

                using (var sf = Centered())
                {
                    using (var f = HeavyFont(16f))
                    using (var cb = new SolidBrush(Color.FromArgb(noData ? 130 : 170, 165, 172, 185)))
                        g.DrawString(caption ?? "", f, cb, new RectangleF(0, Size - 34, Size, 26), sf);
                    if (noData)
                        using (var f = HeavyFont(13f))
                        using (var cb = new SolidBrush(Color.FromArgb(125, 125, 135)))
                            g.DrawString("no data", f, cb, new RectangleF(0, 8, Size, 20), sf);
                }
                return ToDataUri(bmp);
            }
        }

        /// <summary>Bridge disconnected / no live data (used by the stat keys). Draws on
        /// the custom stat background if present, so it isn't a black square.</summary>
        public static string NoDataDataUri(string caption)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                var statBg = LoadBg("statbg");
                if (statBg != null) g.DrawImage(statBg, new Rectangle(0, 0, Size, Size));
                else g.Clear(Color.FromArgb(18, 18, 20));

                using (var f = HeavyFont(15f))
                using (var capBrush = new SolidBrush(Color.FromArgb(150, 160, 175)))
                using (var dim = new SolidBrush(Color.FromArgb(130, 135, 145)))
                using (var sf = Centered())
                {
                    if (!string.IsNullOrEmpty(caption))
                        g.DrawString(caption, HeavyFont(18f), capBrush,
                            new RectangleF(0, 12, Size, 28), sf);
                    g.DrawString("no data", HeavyFont(22f), dim,
                        new RectangleF(0, 52, Size, 34), sf);
                }
                return ToDataUri(bmp);
            }
        }

        /// <summary>
        /// Champion art with a rarity-colored frame, plus two SHOP-only indicators that
        /// mirror native game state:
        ///   - cost (1..5) is a static champion property -> frame color;
        ///   - owned = you already hold this champion (board or bench) -> the frame's
        ///     glow PULSES (`pulse` is a 0..1 phase);
        ///   - upgradeStar = buying completes a combine the game itself shows -> a corner
        ///     star (2 = silver, 3 = gold). null = no star.
        /// Nothing here ranks, recommends, or knows the meta.
        ///
        /// TFT rarity colors: 1=grey, 2=green, 3=blue, 4=purple, 5=gold.
        /// </summary>
        public static string ChampionDataUri(string pngPath, int? cost,
            bool owned = false, int? upgradeStar = null, double pulse = 0, int unitStar = 0,
            string bgName = null)
        {
            var src = LoadChamp(pngPath); // cached; do NOT dispose
            if (src == null) return null;
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);

                // If a custom slot background exists, render the champion INSIDE its hex so
                // the whole key (frame, slot art) stays cohesive with the empty slots.
                var slotBg = bgName != null ? LoadBg(bgName) : null;
                if (slotBg != null)
                {
                    DrawChampionOnBg(g, src, slotBg, cost, owned, upgradeStar, pulse, unitStar);
                    return ToDataUri(bmp);
                }

                g.Clear(Color.FromArgb(16, 18, 22));

                var color = CostColor(cost);
                var glowColor = color ?? Color.FromArgb(210, 220, 235); // white-ish if unknown cost
                var frame = Rectangle.FromLTRB(16, 16, Size - 16, Size - 16);   // 112x112
                var artRect = Rectangle.FromLTRB(24, 24, Size - 24, Size - 24);  // 96x96, inside frame

                // Glow. Static-moderate normally; when OWNED it breathes BRIGHT + wide so
                // the shop/bench key clearly reads "you already have this".
                double breathe = owned ? (Math.Sin(pulse * 2.0 * Math.PI) + 1.0) / 2.0 : 0.0; // 0..1
                double peak = owned ? (135 + 120 * breathe) : (color.HasValue ? 80 : 0);
                if (peak > 0)
                {
                    int layers = owned ? 16 : 12;
                    float penW = owned ? 7f : 5f;
                    for (int i = layers; i >= 1; i--)
                    {
                        int alpha = (int)(peak * (1.0 - (double)i / (layers + 1)));
                        if (alpha <= 0) continue;
                        using (var path = RoundedRect(Rectangle.Inflate(frame, i, i), 18 + i))
                        using (var pen = new Pen(Color.FromArgb(Math.Min(255, alpha), glowColor), penW))
                            g.DrawPath(pen, path);
                    }
                }

                // Scaled-down art, clipped to a rounded rect so edges aren't cut off.
                using (var artPath = RoundedRect(artRect, 12))
                {
                    var saved = g.Save();
                    g.SetClip(artPath);
                    g.DrawImage(src, artRect);
                    g.Restore(saved);
                }

                // Frame: rarity color, brightened a touch while the owned glow breathes.
                var frameColor = color ?? Color.FromArgb(70, 76, 84);
                if (owned) frameColor = Lighten(frameColor, 0.25 + 0.4 * breathe);
                using (var framePath = RoundedRect(frame, 18))
                using (var pen = new Pen(frameColor, 6f))
                    g.DrawPath(pen, framePath);

                // Upgrade star (silver = 2, gold = 3) in the top-right corner.
                if (upgradeStar.HasValue) DrawUpgradeStar(g, upgradeStar.Value);

                // Current unit star level (bench keys): N small star pips, bottom-center.
                if (unitStar >= 1) DrawUnitStars(g, unitStar);

                return ToDataUri(bmp);
            }
        }

        // Champion art rendered INSIDE the slot background's hexagon, with the rarity
        // glow/frame and stars drawn as hexes so it matches the custom slot art.
        private static void DrawChampionOnBg(Graphics g, Image src, Image bg, int? cost,
            bool owned, int? upgradeStar, double pulse, int unitStar)
        {
            g.DrawImage(bg, new Rectangle(0, 0, Size, Size));

            float cx = Size / 2f, cy = Size / 2f - 2f, hexR = 52f;
            var color = CostColor(cost);
            var glowColor = color ?? Color.FromArgb(210, 220, 235);
            double breathe = owned ? (Math.Sin(pulse * 2.0 * Math.PI) + 1.0) / 2.0 : 0.0;

            // Champion art clipped to the hex, filling it.
            using (var hex = HexPath(cx, cy, hexR))
            {
                var saved = g.Save();
                g.SetClip(hex);
                float d = hexR * 2f;
                g.DrawImage(src, new RectangleF(cx - d / 2f, cy - d / 2f, d, d));
                g.Restore(saved);
            }

            // Owned glow (hex), pulsing while owned.
            double peak = owned ? (135 + 120 * breathe) : (color.HasValue ? 70 : 0);
            if (peak > 0)
            {
                int layers = owned ? 14 : 10;
                float penW = owned ? 6f : 4f;
                for (int i = layers; i >= 1; i--)
                {
                    int alpha = (int)(peak * (1.0 - (double)i / (layers + 1)));
                    if (alpha <= 0) continue;
                    using (var hp = HexPath(cx, cy, hexR + i))
                    using (var pen = new Pen(Color.FromArgb(Math.Min(255, alpha), glowColor), penW))
                        g.DrawPath(pen, hp);
                }
            }

            // Rarity frame (hex) when the cost is known, or a bright frame while owned.
            if (color.HasValue || owned)
            {
                var frameColor = color ?? Color.FromArgb(200, 210, 230);
                if (owned) frameColor = Lighten(frameColor, 0.25 + 0.4 * breathe);
                using (var hp = HexPath(cx, cy, hexR))
                using (var pen = new Pen(frameColor, 5f))
                    g.DrawPath(pen, hp);
            }

            if (upgradeStar.HasValue) DrawUpgradeStar(g, upgradeStar.Value);
            if (unitStar >= 1) DrawUnitStars(g, unitStar);
        }

        // Small star pips showing a unit's current star level (1/2/3), bottom-center.
        // 1-2 star = silver pips, 3-star = gold pips (matches TFT's coloring).
        private static void DrawUnitStars(Graphics g, int star)
        {
            star = Math.Max(1, Math.Min(3, star));
            var fill = star >= 3 ? Color.FromArgb(255, 210, 70) : Color.FromArgb(228, 232, 240);
            const float pip = 9f, gap = 4f;
            float totalW = star * (pip * 2) + (star - 1) * gap;
            float startX = (Size - totalW) / 2f + pip;
            float cy = Size - 16f;

            // dark plate behind the pips for legibility
            var plateRect = new Rectangle(
                (int)((Size - totalW) / 2f - 6), (int)(cy - pip - 4),
                (int)(totalW + 12), (int)(pip * 2 + 8));
            using (var plate = new SolidBrush(Color.FromArgb(170, 12, 14, 18)))
            using (var platePath = RoundedRect(plateRect, 8))
                g.FillPath(plate, platePath);

            using (var b = new SolidBrush(fill))
            using (var edge = new Pen(Color.FromArgb(160, 28, 28, 34), 1f))
            {
                for (int i = 0; i < star; i++)
                {
                    float cx = startX + i * (pip * 2 + gap);
                    using (var p = StarPath(cx, cy, pip, pip * 0.45f))
                    {
                        g.FillPath(b, p);
                        g.DrawPath(edge, p);
                    }
                }
            }
        }

        private static Color Lighten(Color c, double amt)
        {
            amt = Math.Max(0, Math.Min(1, amt));
            int L(int v) => (int)(v + (255 - v) * amt);
            return Color.FromArgb(c.A, L(c.R), L(c.G), L(c.B));
        }

        // A filled 5-point star with a dark backing disc, top-right corner.
        private static void DrawUpgradeStar(Graphics g, int star)
        {
            var fill = star >= 3
                ? Color.FromArgb(255, 210, 70)    // gold (3-star)
                : Color.FromArgb(225, 230, 240);  // silver (2-star)

            const int d = 48;
            int cx = Size - 6 - d / 2, cy = 6 + d / 2; // top-right
            using (var back = new SolidBrush(Color.FromArgb(205, 14, 16, 20)))
                g.FillEllipse(back, cx - d / 2, cy - d / 2, d, d);
            using (var ring = new Pen(Color.FromArgb(235, fill), 2f))
                g.DrawEllipse(ring, cx - d / 2, cy - d / 2, d, d);

            using (var path = StarPath(cx, cy, d * 0.36f, d * 0.16f))
            using (var b = new SolidBrush(fill))
            using (var edge = new Pen(Color.FromArgb(180, 30, 30, 36), 1.5f))
            {
                g.FillPath(b, path);
                g.DrawPath(edge, path);
            }
        }

        private static GraphicsPath HexPath(float cx, float cy, float r)
        {
            var p = new GraphicsPath();
            var pts = new System.Drawing.PointF[6];
            for (int i = 0; i < 6; i++)
            {
                double ang = -Math.PI / 2 + i * Math.PI / 3; // pointy-top hexagon
                pts[i] = new System.Drawing.PointF(
                    cx + (float)(r * Math.Cos(ang)), cy + (float)(r * Math.Sin(ang)));
            }
            p.AddPolygon(pts);
            return p;
        }

        private static GraphicsPath StarPath(float cx, float cy, float rOuter, float rInner)
        {
            var p = new GraphicsPath();
            var pts = new System.Drawing.PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2 + i * Math.PI / 5;
                float r = (i % 2 == 0) ? rOuter : rInner;
                pts[i] = new System.Drawing.PointF(
                    cx + (float)(r * Math.Cos(ang)),
                    cy + (float)(r * Math.Sin(ang)));
            }
            p.AddPolygon(pts);
            return p;
        }

        // Rounded-rectangle path helper (for the frame, glow, and art clip).
        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = Math.Max(1, radius) * 2;
            d = Math.Min(d, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static Color? CostColor(int? cost)
        {
            switch (cost)
            {
                case 1: return Color.FromArgb(154, 164, 177); // grey
                case 2: return Color.FromArgb(31, 196, 125);  // green
                case 3: return Color.FromArgb(47, 128, 237);  // blue
                case 4: return Color.FromArgb(177, 91, 216);  // purple
                case 5: return Color.FromArgb(242, 169, 59);  // gold
                default: return null;
            }
        }

        /// <summary>Write a labeled "unknown champion" placeholder PNG to disk.</summary>
        public static void SaveLabeledPlaceholder(string path, string label)
        {
            using (var bmp = new Bitmap(Size, Size))
            using (var g = Graphics.FromImage(bmp))
            {
                Setup(g);
                using (var bg = new LinearGradientBrush(
                    new Rectangle(0, 0, Size, Size),
                    Color.FromArgb(44, 50, 60), Color.FromArgb(26, 30, 38), 60f))
                {
                    g.FillRectangle(bg, 0, 0, Size, Size);
                }
                using (var sf = Centered())
                {
                    using (var qf = HeavyFont(56f))
                    using (var qb = new SolidBrush(Color.FromArgb(120, 130, 145)))
                        g.DrawString("?", qf, qb, new RectangleF(0, 8, Size, 70), sf);

                    var text = Trim(label, 10);
                    using (var lf = HeavyFont(18f))
                    using (var lb = new SolidBrush(Color.White))
                        g.DrawString(text, lf, lb, new RectangleF(4, Size - 44, Size - 8, 34), sf);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        // ---- helpers ----

        private static void Setup(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        }

        private static StringFormat Centered() => new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };

        private static Font HeavyFont(float size)
        {
            foreach (var name in FontPreference)
            {
                try
                {
                    var f = new Font(name, size, FontStyle.Bold, GraphicsUnit.Pixel);
                    // If the family wasn't found, GDI+ silently substitutes; that's fine.
                    return f;
                }
                catch { /* try next */ }
            }
            return new Font(FontFamily.GenericSansSerif, size, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max);
        }

        private static string ToDataUri(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            }
        }
    }
}
