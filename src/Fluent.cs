// dl.exe - Windows 11 (Fluent) style controls, drawn by dl so they look the same on Windows 10 and 11,
// in light and dark mode: button, toggle switch, checkbox, dropdown (+ menu), option card, settings card.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Dl
{
    static class Fluent
    {
        // control colours (Windows 11 light / dark)
        public static Color Fill { get { return Theme.Dark ? Color.FromArgb(0x37, 0x37, 0x37) : Color.FromArgb(0xFD, 0xFD, 0xFD); } }
        public static Color FillHover { get { return Theme.Dark ? Color.FromArgb(0x3D, 0x3D, 0x3D) : Color.FromArgb(0xF6, 0xF6, 0xF6); } }
        public static Color FillPressed { get { return Theme.Dark ? Color.FromArgb(0x30, 0x30, 0x30) : Color.FromArgb(0xF0, 0xF0, 0xF0); } }
        public static Color Stroke { get { return Theme.Dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0xD5, 0xD5, 0xD5); } }
        public static Color StrokeStrong { get { return Theme.Dark ? Color.FromArgb(0x9A, 0x9A, 0x9A) : Color.FromArgb(0x86, 0x86, 0x86); } }
        public static Color Disabled { get { return Theme.Dark ? Color.FromArgb(0x78, 0x78, 0x78) : Color.FromArgb(0xA0, 0xA0, 0xA0); } }
        public static Color Hover(Color c) { return Theme.Dark ? ControlPaint.Dark(c, 0.08f) : ControlPaint.Light(c, 0.15f); }
        public static Color Pressed(Color c) { return Theme.Dark ? ControlPaint.Dark(c, 0.18f) : ControlPaint.Dark(c, 0.08f); }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            using (var p = Theme.Rounded(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void DrawRound(Graphics g, Color c, RectangleF r, float radius, float width)
        {
            using (var p = Theme.Rounded(r, radius)) using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }
        public static float Scale(Graphics g) { return g.DpiX / 96f; }

        public static void FocusRing(Graphics g, Control c, float radius)
        {
            float k = Scale(g);
            DrawRound(g, Theme.Text, new RectangleF(1f * k, 1f * k, c.Width - 2.5f * k, c.Height - 2.5f * k), radius + 1, 1.5f * k);
        }
    }

    /// <summary>Windows 11 button. Accent = filled with the accent colour (the main action).</summary>
    public class FluentButton : Button
    {
        bool hover, pressed;
        bool accent;
        Color accentColor = Theme.AccentColor;

        public FluentButton(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Default;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(8, 0, 0, 0);
            UseMnemonic = false;
        }

        public void SetAccent(bool on, Color color) { accent = on; accentColor = color; Invalidate(); }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text, Font);
            int h = (int)(Font.Height * 2.0);
            return new Size(Math.Max(t.Width + Font.Height * 2, Font.Height * 6), h);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g), rad = 4 * k;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill, text;
            if (!Enabled) { fill = accent ? Fluent.Disabled : Fluent.Fill; text = accent ? Theme.Card : Fluent.Disabled; }
            else if (accent) { fill = pressed ? Fluent.Pressed(accentColor) : hover ? Fluent.Hover(accentColor) : accentColor; text = Theme.OnAccent; }
            else { fill = pressed ? Fluent.FillPressed : hover ? Fluent.FillHover : Fluent.Fill; text = pressed ? Theme.Muted : Theme.Text; }
            Fluent.FillRound(g, fill, r, rad);
            if (!accent) Fluent.DrawRound(g, Fluent.Stroke, r, rad, 1f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) Fluent.FocusRing(g, this, rad);
        }
    }

    /// <summary>Windows 11 toggle switch with its label on the right.</summary>
    public class ToggleSwitch : Control
    {
        bool on, hover;
        public Color Accent = Theme.AccentColor;
        public event EventHandler CheckedChanged;
        public bool ShowLabel = true;

        public ToggleSwitch(string text, bool value)
        {
            Text = text; on = value;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }

        // Windows 11 toggle: 40 x 20 track, 12 px knob (14 on hover), scaled with the display - not with the font
        float K { get { using (var g = CreateGraphics()) return g.DpiX / 96f; } }
        const float TrackW = 40, TrackH = 20, Gap = 12;

        public override Size GetPreferredSize(Size proposed)
        {
            float k = K;
            int w = (int)Math.Ceiling(TrackW * k) + 2;
            if (ShowLabel && Text.Length > 0) w += (int)(Gap * k) + TextRenderer.MeasureText(Text, Font).Width + 2;
            return new Size(w, Math.Max((int)Math.Ceiling(TrackH * k) + 4, Font.Height + 4));
        }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (AutoSize) Size = GetPreferredSize(Size.Empty); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (AutoSize) Size = GetPreferredSize(Size.Empty); }
        protected override void OnCreateControl() { base.OnCreateControl(); if (AutoSize) Size = GetPreferredSize(Size.Empty); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            float w = TrackW * k, h = TrackH * k, y = (float)Math.Round((Height - h) / 2f);
            var track = new RectangleF(1, y, w, h);
            float knob = (hover && Enabled ? 14 : 12) * k;
            float ky = y + (h - knob) / 2f;
            if (on)
            {
                Fluent.FillRound(g, Enabled ? (hover ? Fluent.Hover(Accent) : Accent) : Fluent.Disabled, track, h / 2f);
                using (var b = new SolidBrush(Theme.OnAccent)) g.FillEllipse(b, track.Right - 4 * k - knob + (hover ? k : 0), ky, knob, knob);
            }
            else
            {
                Fluent.FillRound(g, hover ? Fluent.FillHover : Fluent.Fill, track, h / 2f);
                Fluent.DrawRound(g, Enabled ? Fluent.StrokeStrong : Fluent.Disabled, track, h / 2f, k);
                using (var b = new SolidBrush(Enabled ? Theme.Muted : Fluent.Disabled)) g.FillEllipse(b, track.X + 4 * k - (hover ? k : 0), ky, knob, knob);
            }
            if (Focused && ShowFocusCues) Fluent.DrawRound(g, Theme.Text, new RectangleF(track.X - 2 * k + 1, y - 2 * k, w + 4 * k - 2, h + 4 * k), h / 2f + 2 * k, 1.5f * k);
            if (ShowLabel && Text.Length > 0)
            {
                int x = (int)(1 + w + Gap * k);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), Enabled ? Theme.Text : Fluent.Disabled,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>Windows 11 checkbox (rounded square, accent fill with a white tick).</summary>
    public class FluentCheck : Control
    {
        bool on, hover;
        public Color Accent = Theme.AccentColor;
        public event EventHandler CheckedChanged;

        public FluentCheck(string text, bool value)
        {
            Text = text; on = value;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        public override Size GetPreferredSize(Size proposed)
        {
            int box = (int)(Font.Height * 1.1);
            return new Size(box + Font.Height / 2 + TextRenderer.MeasureText(Text, Font).Width + 4, box + 6);
        }
        protected override void OnCreateControl() { base.OnCreateControl(); if (AutoSize) Size = GetPreferredSize(Size.Empty); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float box = (float)Math.Round(Font.Height * 1.1), y = (Height - box) / 2f, k = Fluent.Scale(g);
            var r = new RectangleF(1, y, box - 1, box - 1);
            if (on)
            {
                Fluent.FillRound(g, !Enabled ? Fluent.Disabled : hover ? Fluent.Hover(Accent) : Accent, r, 4 * k);
                using (var pen = new Pen(Theme.OnAccent, 1.6f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(r.X + box * 0.24f, y + box * 0.52f), new PointF(r.X + box * 0.42f, y + box * 0.70f), new PointF(r.X + box * 0.76f, y + box * 0.32f) });
            }
            else
            {
                Fluent.FillRound(g, hover ? Fluent.FillHover : Fluent.Fill, r, 4 * k);
                Fluent.DrawRound(g, Enabled ? Fluent.StrokeStrong : Fluent.Disabled, r, 4 * k, 1f);
            }
            if (Focused && ShowFocusCues) Fluent.DrawRound(g, Theme.Text, new RectangleF(0, y - 1, box + 1, box + 1), 5 * k, 1.2f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(box + Font.Height / 2), 0, Width - (int)box, Height), Enabled ? Theme.Text : Fluent.Disabled,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Menu colours for light / dark (used by the dropdown).</summary>
    public class FluentMenuRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Fluent.Stroke)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Fluent.FillRound(g, Fluent.FillHover, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Theme.Text;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            Fluent.FillRound(g, Theme.AccentColor, new RectangleF(r.X + 2, r.Y + r.Height * 0.25f, 3, r.Height * 0.5f), 1.5f);
        }
    }

    /// <summary>Windows 11 dropdown: shows the choice and a chevron; opens a menu with the options.</summary>
    public class FluentDropdown : Control
    {
        string[] items;
        int index;
        bool hover;
        public event EventHandler SelectedIndexChanged;

        public FluentDropdown(string[] items, int selected)
        {
            this.items = items;
            index = Math.Max(0, Math.Min(items.Length - 1, selected));
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }
        /// <summary>New choices, without raising SelectedIndexChanged.</summary>
        public void SetItems(string[] newItems, int selected)
        {
            items = newItems;
            index = Math.Max(0, Math.Min(items.Length - 1, selected));
            Invalidate();
        }
        public int Count { get { return items.Length; } }
        public string SelectedText { get { return items.Length > 0 ? items[index] : ""; } }

        public int SelectedIndex
        {
            get { return index; }
            set { if (value == index || value < 0 || value >= items.Length) return; index = value; Invalidate(); var h = SelectedIndexChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        public override Size GetPreferredSize(Size proposed)
        {
            int w = 0;
            foreach (var s in items) w = Math.Max(w, TextRenderer.MeasureText(s, Font).Width);
            return new Size(w + Font.Height * 3, (int)(Font.Height * 2.0));
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.F4) { Open(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { SelectedIndex = Math.Min(items.Length - 1, index + 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { SelectedIndex = Math.Max(0, index - 1); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnClick(EventArgs e) { Focus(); Open(); base.OnClick(e); }

        void Open()
        {
            var menu = new ContextMenuStrip { Renderer = new FluentMenuRenderer(), Font = Font, ShowImageMargin = true, BackColor = Theme.Card, ForeColor = Theme.Text };
            for (int i = 0; i < items.Length; i++)
            {
                int n = i;
                var mi = new ToolStripMenuItem(items[i]) { Checked = i == index, Padding = new Padding(0, 4, 0, 4) };
                mi.Click += (s, e) => SelectedIndex = n;
                menu.Items.Add(mi);
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, new Point(0, Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Fluent.FillRound(g, hover ? Fluent.FillHover : Fluent.Fill, r, 4 * k);
            Fluent.DrawRound(g, Fluent.Stroke, r, 4 * k, 1f);
            int pad = (int)(11 * k);
            TextRenderer.DrawText(g, items[index], Font, new Rectangle(pad, 0, Width - pad * 3, Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            float cx = Width - pad - 4 * k, cy = Height / 2f;
            using (var pen = new Pen(Theme.Muted, 1.3f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - 4 * k, cy - 2 * k), new PointF(cx, cy + 2 * k), new PointF(cx + 4 * k, cy - 2 * k) });
            if (Focused && ShowFocusCues) Fluent.FocusRing(g, this, 4 * k);
        }
    }

    /// <summary>Big clickable option (title + note + chevron), like the choices in Windows' own dialogs.</summary>
    public class OptionCard : Control
    {
        readonly string title, note;
        bool hover, pressed;
        public OptionCard(string title, string note)
        {
            this.title = title; this.note = note;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Height = 60;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Fluent.FillRound(g, pressed ? Fluent.FillPressed : hover ? Fluent.FillHover : Theme.Card, r, 6 * k);
            Fluent.DrawRound(g, Theme.CardBorder, r, 6 * k, 1f);
            int pad = (int)(16 * k);
            using (var f = Theme.Semi(Font.SizeInPoints))
                TextRenderer.DrawText(g, title, f, new Rectangle(pad, 0, Width - pad * 3, Height / 2 - (int)(1 * k)), Theme.Text,
                    TextFormatFlags.Bottom | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            using (var f = Theme.UI(Font.SizeInPoints * 0.88f))
                TextRenderer.DrawText(g, note, f, new Rectangle(pad, Height / 2 + (int)(3 * k), Width - pad * 3, Height / 2 - (int)(3 * k)), Theme.Muted,
                    TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            float cx = Width - pad, cy = Height / 2f;
            using (var pen = new Pen(Theme.Muted, 1.3f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - 2 * k, cy - 4 * k), new PointF(cx + 2 * k, cy), new PointF(cx - 2 * k, cy + 4 * k) });
            if (Focused && ShowFocusCues) Fluent.FocusRing(g, this, 6 * k);
        }
    }

    /// <summary>One row of the Settings window: title and description on the left (centred vertically as a block),
    /// a control on the right (centred too).</summary>
    public class SettingCard : Card
    {
        readonly Label title, desc;
        readonly Control control;

        public SettingCard(string titleText, string description, Control control)
        {
            this.control = control;
            Margin = new Padding(0, 0, 0, 4);
            title = new Label { Text = titleText, AutoSize = true, UseMnemonic = false, BackColor = Theme.Card, ForeColor = Theme.Text, Padding = Padding.Empty, Margin = Padding.Empty };
            Controls.Add(title);
            if (!string.IsNullOrEmpty(description))
            {
                desc = new Label { Text = description, AutoSize = true, UseMnemonic = false, BackColor = Theme.Card, ForeColor = Theme.Muted, Font = Theme.UI(8.25f), Padding = Padding.Empty, Margin = Padding.Empty };
                Controls.Add(desc);
            }
            control.BackColor = Theme.Card;
            Controls.Add(control);
            control.SizeChanged += (s, e) => PerformLayout();
            UpdateHeight();
        }

        int Sc(int px) { using (var g = CreateGraphics()) return (int)Math.Round(px * g.DpiX / 96f); }

        void UpdateHeight()
        {
            int text = title.PreferredHeight + (desc != null ? desc.PreferredHeight + Sc(1) : 0);
            Height = Math.Max(Math.Max(text, control.Height) + Sc(24), Sc(desc != null ? 68 : 56));
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateHeight(); }

        /// <summary>The width that shows the whole title next to the control.</summary>
        public int MinimumWidth
        {
            get { return Sc(16) * 2 + Sc(12) + TextRenderer.MeasureText(title.Text, title.Font).Width + control.Width; }
        }

        // the height is already worked out in real pixels for this display: Windows' scaling for 125 % / 150 % / 175 %
        // must not grow it a second time (it would push the cards below the window's end)
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
            UpdateHeight();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (title == null) return;
            int pad = Sc(16);
            control.Location = new Point(Width - pad - control.Width, (Height - control.Height) / 2);
            int th = title.PreferredHeight, dh = desc != null ? desc.PreferredHeight : 0, gap = desc != null ? Sc(1) : 0;
            int y = (Height - (th + gap + dh)) / 2;
            int maxW = Math.Max(10, control.Left - pad - Sc(12));
            title.AutoSize = false; title.Bounds = new Rectangle(pad, y, maxW, th); title.AutoEllipsis = true;
            if (desc != null) { desc.AutoSize = false; desc.Bounds = new Rectangle(pad, y + th + gap, maxW, dh); desc.AutoEllipsis = true; }
        }
    }

    /// <summary>Windows 11 text box: rounded field, accent line at the bottom while it has focus.</summary>
    public class FluentTextBox : Control
    {
        public readonly TextBox Box;
        public FluentTextBox(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box = new TextBox { BorderStyle = BorderStyle.None, Text = text ?? "", BackColor = Fluent.Fill, ForeColor = Theme.Text };
            Controls.Add(Box);
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Box.TextChanged += (s, e) => OnTextChanged(e);
        }
        public override string Text { get { return Box != null ? Box.Text : base.Text; } set { if (Box != null) Box.Text = value; else base.Text = value; } }
        public override Size GetPreferredSize(Size proposed) { return new Size(Font.Height * 16, (int)(Font.Height * 2.0)); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Box.Font = Font; PerformLayout(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Box.Enabled = Enabled; Box.BackColor = Enabled ? Fluent.Fill : Theme.Card; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Box.Focus(); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Font.Height / 2 + 2;
            Box.Bounds = new Rectangle(pad, (Height - Box.PreferredHeight) / 2, Math.Max(10, Width - pad * 2), Box.PreferredHeight);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Back);
            float k = Fluent.Scale(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Fluent.FillRound(g, Enabled ? Fluent.Fill : Theme.Card, r, 4 * k);
            Fluent.DrawRound(g, Fluent.Stroke, r, 4 * k, 1f);
            if (Box.Focused)
            {
                g.SmoothingMode = SmoothingMode.None;
                using (var b = new SolidBrush(Theme.AccentColor)) g.FillRectangle(b, 4 * k, Height - 2 * k - 1, Width - 8 * k, 2 * k);
            }
        }
    }
}
