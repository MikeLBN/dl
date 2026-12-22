// dl.exe - windows laid out like Windows 11 Settings (a scrolling column of headings and cards, buttons at the bottom):
// the base for Setup, Settings, the shelf and the help.
// C# 5 only (built with the csc.exe that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Dl
{
    /// <summary>A card holding a row of checkboxes that wraps when narrow (the right-drag entries).</summary>
    public class ChecksCard : Card
    {
        public readonly FlowLayoutPanel Flow;
        public ChecksCard(string caption)
        {
            Margin = new Padding(0, 0, 0, 4);
            Padding = new Padding(16, 10, 16, 10);
            Flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Theme.Card, Margin = Padding.Empty, Padding = Padding.Empty };
            if (!string.IsNullOrEmpty(caption))
                Flow.Controls.Add(new Label { Text = caption, AutoSize = true, ForeColor = Theme.Muted, BackColor = Theme.Card, UseMnemonic = false, Margin = new Padding(0, 6, 14, 4) });
            Controls.Add(Flow);
        }
        public FluentCheck Add(string text, bool on)
        {
            var c = new FluentCheck(text, on) { AutoSize = true, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(0, 2, 18, 2) };
            Flow.Controls.Add(c);
            return c;
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Flow == null) return;
            int h = Flow.GetPreferredSize(new Size(Math.Max(50, Width - Padding.Horizontal), 0)).Height + Padding.Vertical;
            if (Height != h) Height = h;
        }
    }

    /// <summary>A card holding one row (a text box, maybe with a button) - one field high on any display scaling.</summary>
    public class FieldCard : Card
    {
        public FieldCard() { Margin = new Padding(0, 0, 0, 4); Padding = new Padding(16, 12, 16, 12); }
        void Fit() { Height = (int)(Font.Height * 2.0) + Padding.Vertical; }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnCreateControl() { base.OnCreateControl(); Fit(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified & ~BoundsSpecified.Height);
            Fit();
        }
    }

    /// <summary>Window laid out like Windows 11 Settings: a scrolling column of headings and cards, buttons at the bottom.</summary>
    public class CardsForm : ThemedForm
    {
        protected readonly FlowLayoutPanel List;
        protected readonly FlowLayoutPanel Buttons;
        protected readonly Panel Footer;

        public CardsForm(string title, Size size)
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.UI(9.75f);
            Text = title;
            ClientSize = size;
            MinimumSize = new Size(520, 420);
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Theme.MakeIcon();

            List = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(24, 8, 24, 16) };
            Theme.DarkControl(List);
            Footer = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(24, 12, 24, 16) };
            Buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            Footer.Controls.Add(Buttons);
            Controls.Add(List);
            Controls.Add(Footer);
            List.Resize += (s, e) => FitWidths();
            Load += (s, e) =>
            {
                if (Buttons.Controls.Count > 0) Footer.Height = Buttons.Controls[0].GetPreferredSize(Size.Empty).Height + Footer.Padding.Vertical;
                ApplyContentMinimum();
                FitWidths();
            };
            // don't open with a field's whole text selected
            Shown += (s, e) => Deselect(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            // room below the last card (a scrolling column leaves its bottom padding out of the scroll range)
            List.Controls.Add(new Panel { Height = List.Padding.Bottom, Width = 1, Margin = Padding.Empty, BackColor = List.BackColor });
            base.OnLoad(e);
            FitToScreen();
        }

        /// <summary>Never taller or wider than the screen minus the taskbar (at 150 % a 760 px window is 1140 px):
        /// the window shrinks and its card column scrolls, so the buttons and the last cards stay reachable.</summary>
        public void FitToScreen()
        {
            Control near = Owner ?? (Control)this;
            Rectangle work = Screen.FromControl(near).WorkingArea;
            Rectangle centerOn = Owner != null && StartPosition == FormStartPosition.CenterParent ? Owner.Bounds : work;
            Bounds = FitBounds(Bounds, work, centerOn);
        }

        /// <summary>Wide enough for everything in the footer side by side, and for the widest setting row (its title and its control).</summary>
        protected override Size ContentMinimum()
        {
            float k; using (var g = CreateGraphics()) k = g.DpiX / 96f;
            int foot = Footer.Padding.Horizontal + (int)(24 * k);
            foreach (Control c in Footer.Controls) if (c.Visible) foot += c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal;
            int card = 0;
            foreach (Control c in AllControls(List)) { var sc = c as SettingCard; if (sc != null) card = Math.Max(card, sc.MinimumWidth); }
            int column = card > 0 ? card + List.Padding.Horizontal + SystemInformation.VerticalScrollBarWidth : 0;
            return new Size(Math.Max(foot, column), 0);
        }

        static IEnumerable<Control> AllControls(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                yield return c;
                foreach (var x in AllControls(c)) yield return x;
            }
        }

        public static Rectangle FitBounds(Rectangle window, Rectangle work, Rectangle centerOn)
        {
            int w = Math.Min(window.Width, work.Width), h = Math.Min(window.Height, work.Height);
            int x = centerOn.X + (centerOn.Width - w) / 2, y = centerOn.Y + (centerOn.Height - h) / 2;
            x = Math.Max(work.Left, Math.Min(x, work.Right - w));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - h));
            return new Rectangle(x, y, w, h);
        }

        /// <summary>For tests: the card column, scrolled to the end, shows its last card completely.</summary>
        public bool LastCardVisibleAtEnd()
        {
            List.AutoScrollPosition = new Point(0, List.DisplayRectangle.Height);
            List.PerformLayout();
            Control last = null;
            foreach (Control c in List.Controls) if (c.Visible && c.Height > List.Padding.Bottom) last = c;
            return last == null || (last.Bottom <= List.ClientSize.Height && last.Top >= 0);
        }

        static void Deselect(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var t = c as FluentTextBox;
                if (t != null) { t.Box.SelectionStart = t.Box.TextLength; t.Box.SelectionLength = 0; }
                else Deselect(c);
            }
        }

        protected void FitWidths()
        {
            int w = Math.Max(200, List.ClientSize.Width - List.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
            Fit(List, w);
            OnFit(w);
        }

        /// <summary>Lets a window size its own parts to the column width.</summary>
        protected virtual void OnFit(int width) { }

        static void Fit(Control parent, int w)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Card || c is CommandCard) c.Width = w;
                else if (c is Label && ((Label)c).MaximumSize.Width > 0) c.MaximumSize = new Size(w, 0);
                else if (c is FlowLayoutPanel && c.Tag as string == "column") { c.Width = w; Fit(c, w); }
            }
        }

        protected Label Title(string text)
        {
            var l = new Label { Text = text, Font = Theme.Semi(17f), AutoSize = true, Margin = new Padding(0, 6, 0, 2), UseMnemonic = false };
            List.Controls.Add(l);
            return l;
        }

        /// <summary>Muted text that wraps at the column width.</summary>
        protected Label Note(string text, Control into = null)
        {
            var l = new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, UseMnemonic = false, MaximumSize = new Size(560, 0), Margin = new Padding(2, 2, 0, 4) };
            (into ?? List).Controls.Add(l);
            return l;
        }

        protected void Heading(string text)
        {
            List.Controls.Add(new Label { Text = text, Font = Theme.Semi(10.5f), AutoSize = true, Margin = new Padding(2, 18, 0, 8), UseMnemonic = false });
        }

        protected ToggleSwitch Row(string title, string desc, bool on)
        {
            var t = new ToggleSwitch("", on) { ShowLabel = false, AutoSize = true, Font = Font };
            List.Controls.Add(new SettingCard(title, desc, t));
            return t;
        }

        protected FluentButton AddButton(string text, bool accent)
        {
            var b = new FluentButton(text);
            if (Buttons.Controls.Count == 0) b.Margin = new Padding(0);
            if (accent) b.SetAccent(true, Theme.AccentColor);
            Buttons.Controls.Add(b);
            return b;
        }
    }
}
