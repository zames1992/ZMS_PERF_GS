using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("ZMS PERF-GS Setup")]
[assembly: AssemblyDescription("Windows installer for ZMS PERF-GS")]
[assembly: AssemblyProduct("ZMS PERF-GS")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace ZmsSetup
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupWindow());
        }
    }

    internal sealed class SetupWindow : Form
    {
        private readonly TextBox target = new TextBox();
        private readonly Button browse = new Button { Text = "Browse..." };
        private readonly Button action = new Button { Text = "Install" };
        private readonly Button cancel = new Button { Text = "Close" };
        private readonly Label status = new Label();
        private readonly ProgressBar bar = new ProgressBar { Maximum = 1000 };
        private CancellationTokenSource running;
        private string installed;
        private bool allowCancel;

        internal SetupWindow()
        {
            Text = "ZMS PERF-GS Setup";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(590, 359);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.White;
            var navy = Color.FromArgb(23, 49, 78);
            var teal = Color.FromArgb(25, 111, 119);
            var title = new Label { Text = "ZMS PERF-GS", ForeColor = navy,
                Font = new Font("Segoe UI", 23, FontStyle.Bold) };
            Place(title, 24, 14, 540, 50);
            Place(new Label { Text = "Install the photo-to-3D app and both reconstruction models.",
                ForeColor = navy }, 27, 66, 538, 25);
            Place(new Label { Text = "Installation folder", ForeColor = navy }, 27, 111, 530, 23);
            target.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "ZMS_PERF_GS");
            Place(target, 27, 138, 429, 28);
            Place(browse, 465, 136, 99, 32);
            Place(new Label { Text = "10.77 GB download. Allow 30 GB of free space on this drive.",
                ForeColor = navy }, 27, 177, 537, 28);
            status.Text = "Ready to install.";
            status.AutoEllipsis = true;
            Place(status, 27, 218, 537, 44);
            Place(bar, 27, 266, 537, 14);
            Place(cancel, 348, 303, 97, 35);
            Place(action, 454, 303, 110, 35);
            action.BackColor = teal;
            action.ForeColor = Color.White;
            action.FlatStyle = FlatStyle.Flat;
            AcceptButton = action;
            browse.Click += Browse;
            action.Click += Start;
            cancel.Click += delegate { if (running == null) Close(); else RequestCancel(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (running == null) return;
                e.Cancel = true;
                RequestCancel();
            };
        }

        private void Place(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(x, y, width, height);
            Controls.Add(control);
        }

        private void Browse(object sender, EventArgs e)
        {
            using (var picker = new FolderBrowserDialog { Description = "Choose a new or empty application folder." })
                if (picker.ShowDialog(this) == DialogResult.OK)
                    target.Text = picker.SelectedPath;
        }

        private void RequestCancel()
        {
            if (!allowCancel || running == null || running.IsCancellationRequested) return;
            running.Cancel();
            cancel.Enabled = false;
            status.Text = "Stopping. Downloads will be kept for the next attempt.";
        }

        private void SetCancellation(bool value)
        {
            allowCancel = value;
            cancel.Enabled = value && running != null && !running.IsCancellationRequested;
        }

        private async void Start(object sender, EventArgs e)
        {
            if (installed != null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(installed, "ZMS_PERF_GS.exe"))
                        { WorkingDirectory = installed, UseShellExecute = true });
                    Close();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
                return;
            }
            if (running != null) return;
            string folder;
            try { folder = Install.Destination(target.Text.Trim()); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); return; }
            var tokenSource = new CancellationTokenSource();
            running = tokenSource;
            action.Enabled = browse.Enabled = target.Enabled = false;
            cancel.Text = "Cancel";
            bar.Value = 0;
            SetCancellation(true);
            try
            {
                var ui = SynchronizationContext.Current;
                Action<string> message = s => ui.Post(_ => { if (!tokenSource.IsCancellationRequested) status.Text = s; }, null);
                Action<int> progress = n => ui.Post(_ => bar.Value = Math.Max(0, Math.Min(1000, n)), null);
                Action<bool> cancellation = v => ui.Send(_ => SetCancellation(v), null);
                await Task.Run(() => Install.Run(folder, message, progress, cancellation, tokenSource.Token));
                installed = folder;
                status.Text = "Installed. You can open ZMS PERF-GS now.";
                action.Text = "Open app";
                bar.Value = 1000;
            }
            catch (OperationCanceledException)
            {
                status.Text = "Stopped. Select Install to resume.";
            }
            catch (Exception ex)
            {
                status.Text = "Setup stopped. Select Install to retry.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                running = null;
                tokenSource.Dispose();
                cancel.Text = "Close";
                cancel.Enabled = action.Enabled = true;
                browse.Enabled = target.Enabled = installed == null;
            }
        }
    }
}
