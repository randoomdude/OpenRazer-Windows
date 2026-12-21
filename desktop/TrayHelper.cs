using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NagaDesk
{
    internal sealed class TrayHelper : IDisposable
    {
        private readonly NotifyIcon notifyIcon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem openItem;
        private readonly ToolStripMenuItem toggleScrollItem;
        private readonly ToolStripMenuItem exitItem;
        private readonly Icon trayIcon;
        private bool disposed;
        private bool balloonShown;

        internal event EventHandler OpenRequested;
        internal event EventHandler ToggleScrollRequested;
        internal event EventHandler ExitRequested;

        internal TrayHelper()
        {
            trayIcon = CreateWheelIcon();
            menu = new ContextMenuStrip();

            openItem = new ToolStripMenuItem("Open Naga Desk");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate
            {
                EventHandler handler = OpenRequested;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            };

            toggleScrollItem = new ToolStripMenuItem("Enable Staged Scroll");
            toggleScrollItem.Click += delegate
            {
                EventHandler handler = ToggleScrollRequested;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            };

            exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate
            {
                EventHandler handler = ExitRequested;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            };

            menu.Items.Add(openItem);
            menu.Items.Add(toggleScrollItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            notifyIcon = new NotifyIcon
            {
                Icon = trayIcon,
                Text = "Naga Desk",
                ContextMenuStrip = menu,
                Visible = false
            };
            notifyIcon.DoubleClick += delegate
            {
                EventHandler handler = OpenRequested;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            };
            UpdateStatus(false);
        }

        internal void Show(string tooltip, bool active)
        {
            Show(tooltip, active, false);
        }

        internal void Show(string tooltip, bool active, bool showBalloon)
        {
            if (disposed)
                return;
            UpdateStatus(active);
            if (!String.IsNullOrEmpty(tooltip))
                notifyIcon.Text = ClampTooltip(tooltip);
            notifyIcon.Visible = true;
            if (showBalloon && !balloonShown)
            {
                balloonShown = true;
                try
                {
                    notifyIcon.ShowBalloonTip(3000, "Naga Desk",
                        "Running in the system tray. Double-click the Naga Desk icon to reopen.",
                        ToolTipIcon.Info);
                }
                catch (Exception) { }
            }
        }

        internal void UpdateStatus(bool active)
        {
            if (disposed)
                return;
            toggleScrollItem.Checked = active;
            toggleScrollItem.Text = active ? "Pause Staged Scroll" : "Enable Staged Scroll";
            notifyIcon.Text = ClampTooltip(active
                ? "Naga Desk \u2014 Staged Scroll Active"
                : "Naga Desk \u2014 Staged Scroll Paused");
        }

        internal void Hide()
        {
            if (disposed)
                return;
            notifyIcon.Visible = false;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                notifyIcon.Visible = false;
                notifyIcon.ContextMenuStrip = null;
                notifyIcon.Dispose();
            }
            catch (Exception) { }
            try { menu.Dispose(); }
            catch (Exception) { }
            try
            {
                if (trayIcon != null)
                    trayIcon.Dispose();
            }
            catch (Exception) { }
        }

        private static string ClampTooltip(string text)
        {
            if (String.IsNullOrEmpty(text))
                return "Naga Desk";
            return text.Length <= 63 ? text : text.Substring(0, 63);
        }

        private static Icon CreateWheelIcon()
        {
            using (var bitmap = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Outer teal circle
                using (var bgBrush = new SolidBrush(Color.FromArgb(8, 126, 115)))
                {
                    g.FillEllipse(bgBrush, 1, 1, 14, 14);
                }

                // Subtle bright ring
                using (var ringPen = new Pen(Color.FromArgb(229, 244, 240), 1.25f))
                {
                    g.DrawEllipse(ringPen, 2.5f, 2.5f, 11f, 11f);
                }

                // Inner white scroll wheel capsule
                using (var wheelBrush = new SolidBrush(Color.White))
                {
                    g.FillRectangle(wheelBrush, 6.5f, 4f, 3f, 8f);
                }

                // Center detent tick lines
                using (var tickPen = new Pen(Color.FromArgb(8, 126, 115), 1f))
                {
                    g.DrawLine(tickPen, 6.5f, 6.5f, 9.5f, 6.5f);
                    g.DrawLine(tickPen, 6.5f, 9.5f, 9.5f, 9.5f);
                }

                IntPtr hIcon = bitmap.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
