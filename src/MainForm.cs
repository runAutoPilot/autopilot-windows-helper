using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AutoPilot.Helper
{
    /// <summary>Connect with a code, choose the programs, see what is going on.</summary>
    public sealed class MainForm : Form
    {
        const string StartKey = @"Software\Microsoft\Windows\CurrentVersion\Run", StartName = "AutoPilotHelper";
        readonly Settings settings;
        readonly Link link;
        readonly Worker worker;
        readonly WorkingBar bar;
        readonly NotifyIcon tray;
        readonly Panel connect = new() { Dock = DockStyle.Fill }, home = new() { Dock = DockStyle.Fill };
        readonly TextBox code = new() { Name = "code", AccessibleName = "Code", CharacterCasing = CharacterCasing.Upper, MaxLength = 12, Width = 220 };
        readonly Button connectButton = new() { Name = "connect", Text = "Connect", AutoSize = true, Padding = new Padding(14, 5, 14, 5) };
        readonly Label problem = Text("", Color.Firebrick), status = Text("");
        readonly CheckedListBox list = new() { Name = "programs", AccessibleName = "Programs AutoPilot may use", CheckOnClick = true, Width = 400, Height = 190, IntegralHeight = false };
        readonly CheckBox start = new() { Name = "start", Text = "Open when I sign in to Windows", AutoSize = true };
        CancellationTokenSource stop = new();
        volatile bool changed;
        bool filling, leaving;
        readonly bool quiet;

        public MainForm(Settings settings, Link link, bool quiet)
        {
            this.settings = settings;
            this.link = link;
            this.quiet = quiet;
            worker = new Worker(() => { lock (settings) return settings.Programs.ToList(); });
            bar = new WorkingBar(worker.Stop);
            Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            base.Text = "AutoPilot Helper";
            Icon = Drawn();
            ClientSize = new Size(440, 520);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            tray = new NotifyIcon { Icon = Icon, Text = "AutoPilot Helper", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
            tray.ContextMenuStrip.Items.Add("Open AutoPilot Helper", null, (_, _) => Reveal());
            tray.ContextMenuStrip.Items.Add("Show problem list", null, (_, _) => ShowNotes());
            tray.ContextMenuStrip.Items.Add("Close AutoPilot Helper", null, (_, _) => { leaving = true; Close(); });
            tray.DoubleClick += (_, _) => Reveal();
            worker.Failed += settings.Note;
            worker.Working += name => Ui(() => bar.Tell(name));

            connect.Controls.Add(Stack(
                Title("Connect this computer"),
                Text("In AutoPilot, open AI Studio, then Web tasks. Under \"Programs on your computer\", press \"Connect a computer\" and type the code here."),
                code, connectButton, problem,
                Text("AutoPilot sees and uses only the programs you choose here, and you can stop it at any time. It never reads passwords.", SystemColors.GrayText)));
            var leave = new Button { Name = "leave", Text = "Disconnect this computer", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
            var refresh = new Button { Name = "refresh", Text = "Look again", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
            home.Controls.Add(Stack(
                Title("Programs AutoPilot may use"),
                Text("Open a program first, then tick it. Browsers, Windows tools and password programs cannot be chosen."),
                list, refresh, status, start, leave));
            Controls.Add(connect);
            Controls.Add(home);
            AcceptButton = connectButton;

            connectButton.Click += async (_, _) => await Connect();
            refresh.Click += (_, _) => ShowPrograms();
            leave.Click += async (_, _) => await Disconnect();
            list.ItemCheck += (_, change) => { if (!filling) BeginInvoke(new Action(Choose)); };
            start.Checked = StartsWithWindows();
            start.CheckedChanged += (_, _) => StartWithWindows(start.Checked);
            // Created now, so that the work can show itself before the window was ever open.
            _ = Handle;
            _ = bar.Handle;
            link.Token = settings.Token;
            if (link.Token != null) Serve();
            Turn();
        }

        protected override void SetVisibleCore(bool visible)
        {
            // Started with Windows: only the sign next to the clock.
            base.SetVisibleCore(visible && !(quiet && link.Token != null && !shown));
            shown = true;
        }
        bool shown;

        void Reveal()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            ShowPrograms();
        }

        void ShowNotes()
        {
            if (System.IO.File.Exists(settings.NotesFile)) System.Diagnostics.Process.Start("notepad.exe", $"\"{settings.NotesFile}\"")?.Dispose();
            else MessageBox.Show("No problems so far.", "AutoPilot Helper");
        }

        void Turn()
        {
            bool connected = link.Token != null;
            connect.Visible = !connected;
            home.Visible = connected;
            if (connected) ShowPrograms();
        }

        async Task Connect()
        {
            connectButton.Enabled = false;
            problem.Text = "";
            try
            {
                settings.Company = await link.Connect(code.Text);
                lock (settings) { settings.Seal(link.Token); settings.Programs.Clear(); settings.Save(); }
                code.Text = "";
                Serve();
                Turn();
            }
            catch (InvalidOperationException cause) { problem.Text = cause.Message; code.Focus(); code.SelectAll(); }
            finally { connectButton.Enabled = true; }
        }

        void Serve()
        {
            stop = new CancellationTokenSource();
            CancellationToken token = stop.Token;
            changed = true;
            Tell(State.Connected);
            _ = Task.Run(() => link.Serve(worker, Changed, state => Ui(() => Tell(state)), token));
        }

        /// <summary>The list for the server after a change, otherwise null.</summary>
        object? Changed()
        {
            if (!changed) return null;
            changed = false;
            lock (settings) return settings.Programs.Select(program => new { key = program.Key, name = program.Name }).ToList();
        }

        void Tell(State state)
        {
            status.ForeColor = state == State.Connected ? SystemColors.ControlText : Color.Firebrick;
            status.Text = state switch
            {
                State.Connected => $"Connected to {settings.Company}. Keep this program open.",
                State.NotAllowed => "An owner has to allow computer tasks in AutoPilot first.",
                _ => "No connection to AutoPilot. Trying again.",
            };
            if (state == State.Removed) Forget("This computer was disconnected in AutoPilot.");
        }

        async Task Disconnect()
        {
            if (MessageBox.Show(this, "Disconnect this computer? Tasks saved for its programs are deleted in AutoPilot.", "AutoPilot Helper", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            string message = "This computer is disconnected.";
            try { await link.Leave(); }
            catch (Exception) { message = "This computer stopped. Remove it in AutoPilot too, because there is no connection now."; }
            Forget(message);
        }

        void Forget(string message)
        {
            stop.Cancel();
            worker.Stop();
            link.Token = null;
            lock (settings) { settings.Seal(null); settings.Programs.Clear(); settings.Save(); }
            problem.Text = message;
            Turn();
        }

        sealed class Entry
        {
            public ChosenProgram Program = null!;
            public override string ToString() => Program.Name;
        }

        void ShowPrograms()
        {
            filling = true;
            list.Items.Clear();
            List<ChosenProgram> chosen;
            lock (settings) chosen = settings.Programs.ToList();
            foreach (ChosenProgram program in chosen.Concat(Programs.Open().Where(open => chosen.All(entry => entry.Key != open.Key))).OrderBy(program => program.Name))
                list.Items.Add(new Entry { Program = program }, chosen.Contains(program));
            filling = false;
        }

        void Choose()
        {
            lock (settings)
            {
                settings.Programs = list.CheckedItems.Cast<Entry>().Select(entry => entry.Program).Take(20).ToList();
                settings.Save();
            }
            changed = true;
        }

        static bool StartsWithWindows()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartKey);
            return key?.GetValue(StartName) != null;
        }

        static void StartWithWindows(bool on)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(StartKey);
            if (on) key.SetValue(StartName, $"\"{Application.ExecutablePath}\" --quiet");
            else key.DeleteValue(StartName, false);
        }

        protected override void OnFormClosing(FormClosingEventArgs closing)
        {
            // Closing the window keeps the connection, as the sign next to the clock shows.
            if (closing.CloseReason == CloseReason.UserClosing && !leaving && link.Token != null)
            {
                closing.Cancel = true;
                Hide();
                tray.ShowBalloonTip(4000, "AutoPilot Helper", "Still connected. To close it, use the sign next to the clock.", ToolTipIcon.Info);
                return;
            }
            stop.Cancel();
            worker.Stop();
            tray.Visible = false;
            base.OnFormClosing(closing);
        }

        void Ui(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        static new Label Text(string text, Color? color = null) =>
            new() { UseMnemonic = false, Text = text, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = color ?? SystemColors.ControlText };

        static Label Title(string text) => new() { UseMnemonic = false, Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 15f) };

        static FlowLayoutPanel Stack(params Control[] parts)
        {
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18, 16, 18, 12) };
            foreach (Control part in parts) { part.Margin = new Padding(0, 0, 0, 12); stack.Controls.Add(part); }
            return stack;
        }

        static Icon Drawn()
        {
            using var picture = new Bitmap(32, 32);
            using (Graphics canvas = Graphics.FromImage(picture))
            {
                canvas.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var blue = new SolidBrush(Color.FromArgb(10, 92, 255));
                canvas.FillEllipse(blue, 1, 1, 30, 30);
                canvas.FillPolygon(Brushes.White, new[] { new Point(16, 7), new Point(24, 25), new Point(16, 20), new Point(8, 25) });
            }
            return Icon.FromHandle(picture.GetHicon());
        }
    }

    /// <summary>Always visible while AutoPilot works, with the stop button.</summary>
    public sealed class WorkingBar : Form
    {
        readonly Label words = new() { UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(10, 9, 10, 6), ForeColor = Color.White };

        public WorkingBar(Action stop)
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            Font = new Font("Segoe UI", 10f);
            base.Text = "AutoPilot is working";
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(10, 60, 170);
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var button = new Button { Name = "stop", Text = "Stop", AutoSize = true, BackColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 4, 8, 4) };
            button.Click += (_, _) => stop();
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            row.Controls.Add(words);
            row.Controls.Add(button);
            Controls.Add(row);
        }

        /// <summary>It must not take the keyboard from the program in use.</summary>
        protected override bool ShowWithoutActivation => true;

        public void Tell(string? program)
        {
            if (program == null) { Hide(); return; }
            words.Text = $"AutoPilot is using {program}";
            Show();
            Rectangle screen = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + 6);
        }
    }
}
