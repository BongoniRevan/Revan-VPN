using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RevanVpn
{
    /// <summary>The one window: a big power button, what is happening, and how to connect. Same look as the phone app.</summary>
    sealed class MainForm : Form
    {
        static readonly Color OffBack = Color.FromArgb(0xE9, 0xEF, 0xEE), OffInk = Color.FromArgb(0x10, 0x20, 0x1F);
        static readonly Color OnBack = Color.FromArgb(0x0A, 0x6B, 0x50), OnInk = Color.White;
        static readonly Color WarnBack = Color.FromArgb(0xFF, 0xC4, 0x4D), WarnInk = Color.FromArgb(0x2B, 0x1D, 0x00);

        readonly Engine engine;
        readonly Store store;
        readonly Func<string> blocker;
        readonly PowerButton power = new PowerButton();
        readonly Label title = NewLabel(20, FontStyle.Bold), detail = NewLabel(10.5f, FontStyle.Regular), stats = NewLabel(10.5f, FontStyle.Regular);
        readonly Button paste = new Button(), file = new Button(), change = new Button();
        readonly Label modeLabel = NewLabel(10.5f, FontStyle.Bold);
        readonly ComboBox mode = new ComboBox();
        bool stopping;

        /// <param name="blocker">Returns why connecting can't work now, or null.</param>
        public MainForm(Engine engine, Store store, Func<string> blocker)
        {
            this.engine = engine;
            this.store = store;
            this.blocker = blocker;

            Text = "Revan VPN";
            Font = new Font("Segoe UI", 10);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(380, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { } // The default icon will do.

            power.SetBounds(115, 40, 150, 150);
            title.SetBounds(20, 210, 340, 44);
            detail.SetBounds(30, 256, 320, 84);
            stats.SetBounds(20, 344, 340, 28);
            paste.SetBounds(50, 360, 280, 46);
            file.SetBounds(50, 416, 280, 46);
            modeLabel.SetBounds(50, 398, 280, 24);
            mode.SetBounds(50, 424, 280, 30);
            change.SetBounds(50, 484, 280, 40);

            paste.Text = "&Paste setup";
            file.Text = "&Open file";
            change.Text = "Remove server";
            modeLabel.Text = "Connection type";
            modeLabel.TextAlign = ContentAlignment.MiddleLeft;
            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[] { "Automatic (recommended)", "Fast (UDP)", "Web (for strict Wi-Fi)" });
            mode.AccessibleName = "Connection type";
            mode.SelectedIndex = (int)store.Mode;
            Controls.AddRange(new Control[] { power, title, detail, stats, paste, file, modeLabel, mode, change });

            power.Click += (s, e) => Toggle();
            paste.Click += (s, e) => AddServer(Clipboard.GetText(), true);
            file.Click += (s, e) => OpenFile();
            change.Click += (s, e) => RemoveServer();
            mode.SelectedIndexChanged += (s, e) => store.Mode = (Mode)mode.SelectedIndex;
            engine.Changed = () => Later(Render);
            engine.Failed = message => Later(() => ShowProblem(message));
            Render();
        }

        static Label NewLabel(float size, FontStyle style)
        {
            return new Label { Font = new Font("Segoe UI", size, style), TextAlign = ContentAlignment.TopCenter, UseMnemonic = false };
        }

        void Later(Action action)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { } // The window is closing.
        }

        void Render()
        {
            var state = engine.State;
            bool empty = store.Setup == null;
            Color back = OffBack, ink = OffInk;
            if (empty)
            {
                Say("Add your server", "In the WireGuard app, select your tunnel and click Edit. Press Ctrl+A, then Ctrl+C, "
                    + "and click Cancel. Then click Paste setup here.");
            }
            else if (stopping)
            {
                Say("Disconnecting…", "");
            }
            else if (state == State.Off)
            {
                Say("Not connected", "Click the button to connect.");
            }
            else if (state == State.Connecting)
            {
                Say("Connecting…", engine.UsingWeb ? "Trying the web connection, for Wi-Fi that blocks VPNs."
                    : "Trying the fast connection.");
            }
            else if (state == State.On)
            {
                back = OnBack;
                ink = OnInk;
                Say("Connected", "Your internet goes through your server.\n"
                    + (engine.UsingWeb ? "Web connection: works where VPNs are blocked." : "Fast connection."));
            }
            else
            {
                back = WarnBack;
                ink = WarnInk;
                Say("Server not answering", "Your internet is paused while I keep trying. Click the button to disconnect, "
                    + "then try another network or check that the server is running.");
            }

            BackColor = back;
            title.ForeColor = detail.ForeColor = stats.ForeColor = modeLabel.ForeColor = ink;
            power.Set(ink, back, state == State.Off, state == State.Off ? "Connect" : "Disconnect");
            power.Visible = !empty;
            power.Enabled = !stopping;
            stats.Visible = state == State.On && !stopping;
            stats.Text = (DateTime.UtcNow - engine.ConnectedAt).ToString(@"h\:mm\:ss") + "     ↓ " + Amount(engine.Received)
                + "     ↑ " + Amount(engine.Sent);
            paste.Visible = file.Visible = empty;
            modeLabel.Visible = mode.Visible = change.Visible = !empty && state == State.Off && !stopping;
            Style(paste, true, ink, back);
            Style(file, false, ink, back);
            Style(change, false, ink, back);
        }

        void Say(string titleText, string detailText)
        {
            title.Text = titleText;
            detail.Text = detailText;
        }

        static void Style(Button button, bool filled, Color ink, Color back)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = ink;
            button.BackColor = filled ? ink : back;
            button.ForeColor = filled ? back : ink;
        }

        static string Amount(long bytes)
        {
            return bytes < 1000000 ? bytes / 1000 + " kB"
                : bytes < 1000000000 ? (bytes / 1e6).ToString("0.0") + " MB" : (bytes / 1e9).ToString("0.00") + " GB";
        }

        void Toggle()
        {
            if (engine.State != State.Off)
            {
                StopThen(Render);
                return;
            }
            var reason = blocker();
            if (reason != null)
                ShowProblem(reason);
            else
                engine.Connect(store.Setup, (Mode)mode.SelectedIndex);
        }

        /// <summary>Disconnecting takes a few seconds, so it doesn't run on the window's thread.</summary>
        void StopThen(Action next)
        {
            stopping = true;
            Render();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                engine.Disconnect();
                Later(() => { stopping = false; next(); });
            });
        }

        void AddServer(string text, bool fromClipboard)
        {
            try
            {
                Setup.Parse(text);
                store.Save(text);
                if (fromClipboard)
                    Clipboard.Clear(); // It held the private key.
                Render();
            }
            catch (FormatException e)
            {
                ShowProblem(e.Message + "\n\nIn the WireGuard app, select your tunnel, click Edit, press Ctrl+A and "
                    + "Ctrl+C, then come back and click Paste setup.");
            }
        }

        void OpenFile()
        {
            using (var dialog = new OpenFileDialog { Filter = "WireGuard setup (*.conf)|*.conf|All files|*.*" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                try { AddServer(File.ReadAllText(dialog.FileName), false); }
                catch (IOException e) { ShowProblem(e.Message); }
            }
        }

        void RemoveServer()
        {
            if (MessageBox.Show(this, "Remove your server from this app? You can paste its setup again later.", "Revan VPN",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
            {
                store.Save(null);
                Render();
            }
        }

        void ShowProblem(string message)
        {
            Render();
            MessageBox.Show(this, message, "That didn't work", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (engine != null)
                engine.Watched = WindowState != FormWindowState.Minimized;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (engine.State == State.Off && !stopping)
                return;
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                engine.Disconnect();
                return;
            }
            e.Cancel = true;
            if (!stopping && MessageBox.Show(this, "Closing this window turns the VPN off. To keep it on, minimize the window "
                    + "instead.\n\nTurn it off and close?", "Revan VPN", MessageBoxButtons.OKCancel) == DialogResult.OK)
                StopThen(Close);
        }
    }

    /// <summary>Filled when clicking it connects, outlined while the VPN is on.</summary>
    sealed class PowerButton : Button
    {
        Color ink, back;
        bool filled;

        public void Set(Color newInk, Color newBack, bool newFilled, string name)
        {
            ink = newInk;
            back = newBack;
            filled = newFilled;
            AccessibleName = name;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(back);
            float size = Math.Min(Width, Height), line = size / 60;
            var circle = new RectangleF(line * 2, line * 2, size - line * 4, size - line * 4);
            using (var brush = new SolidBrush(filled ? ink : back))
                g.FillEllipse(brush, circle);
            using (var pen = new Pen(ink, line))
                g.DrawEllipse(pen, circle);
            using (var pen = new Pen(filled ? back : ink, size / 17) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float middle = size / 2, radius = size * 0.19f;
                g.DrawArc(pen, middle - radius, middle - radius + size * 0.02f, radius * 2, radius * 2, -55, 290);
                g.DrawLine(pen, middle, size * 0.27f, middle, size * 0.47f);
            }
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(filled ? back : ink, line) { DashStyle = DashStyle.Dot })
                    g.DrawEllipse(pen, RectangleF.Inflate(circle, -line * 3, -line * 3));
        }
    }
}
