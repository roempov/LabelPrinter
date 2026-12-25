using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WindowsLabelPrinter
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal sealed class Settings
    {
        public string Printer = "";
        public bool Bold = true;
        public int Gap = 5;
        public int Feed = 4;
        public int Darkness = 20;
        public bool DriverMode = false;

        private static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LabelPrinter", "settings.txt"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int split = line.IndexOf('=');
                    if (split < 0) continue;
                    string key = line.Substring(0, split), value = line.Substring(split + 1);
                    int number;
                    if (key == "printer") s.Printer = value;
                    else if (key == "bold") s.Bold = value == "1";
                    else if (key == "driver") s.DriverMode = value == "1";
                    else if (Int32.TryParse(value, out number))
                    {
                        if (key == "gap") s.Gap = Math.Max(0, Math.Min(15, number));
                        if (key == "feed") s.Feed = Math.Max(0, Math.Min(15, number));
                        if (key == "darkness") s.Darkness = Math.Max(0, Math.Min(100, number));
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new string[] {
                    "printer=" + Printer, "bold=" + (Bold ? "1" : "0"), "gap=" + Gap,
                    "feed=" + Feed, "darkness=" + Darkness, "driver=" + (DriverMode ? "1" : "0")
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class LabelRenderer
    {
        public const int Width = 384;
        public const int DotsPerMm = 8;
        public const int TailMm = 8;

        public static Bitmap Render(string text, bool bold, int darkness, int gap, bool last)
        {
            using (FontFamily family = new FontFamily("Segoe UI"))
            using (StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone())
            using (GraphicsPath path = new GraphicsPath())
            {
                RectangleF bounds;
                float size = 245;
                while (true)
                {
                    path.Reset();
                    path.AddString(text, family, (int)(bold ? FontStyle.Bold : FontStyle.Regular), size, PointF.Empty, format);
                    bounds = path.GetBounds();
                    if (bounds.Width <= Width - 20 || size <= 36) break;
                    size = Math.Max(36, size - 2);
                }
                int gapDots = gap * DotsPerMm;
                int top = gapDots / 2;
                int bottom = last ? TailMm * DotsPerMm : gapDots - top;
                int height = Math.Max(1, (int)Math.Ceiling(bounds.Height) + top + bottom);
                Bitmap bitmap = new Bitmap(Width, height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bitmap))
                using (Matrix move = new Matrix())
                {
                    g.Clear(Color.White);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    move.Translate((Width - bounds.Width) / 2 - bounds.Left, top - bounds.Top);
                    path.Transform(move);
                    g.FillPath(Brushes.Black, path);
                }
                AdjustCoverage(bitmap, (int)Math.Floor((darkness - 50) / 10.0 + 0.5));
                return bitmap;
            }
        }

        private static void AdjustCoverage(Bitmap bitmap, int signedRadius)
        {
            int width = bitmap.Width, height = bitmap.Height;
            byte[] source = new byte[width * height];
            Rectangle rect = new Rectangle(0, 0, width, height);
            BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int[] row = new int[width];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, width);
                    for (int x = 0; x < width; x++)
                    {
                        int pixel = row[x];
                        int luminance = (((pixel >> 16) & 255) * 299 + ((pixel >> 8) & 255) * 587 + (pixel & 255) * 114) / 1000;
                        source[y * width + x] = (byte)(luminance < 160 ? 1 : 0);
                    }
                }
                if (signedRadius != 0)
                {
                    int radius = Math.Abs(signedRadius);
                    source = CoverAxis(CoverAxis(source, width, height, radius, signedRadius > 0, true), width, height, radius, signedRadius > 0, false);
                }
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++) row[x] = source[y * width + x] != 0 ? unchecked((int)0xff000000) : unchecked((int)0xffffffff);
                    Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), width);
                }
            }
            finally { bitmap.UnlockBits(data); }
        }

        private static byte[] CoverAxis(byte[] source, int width, int height, int radius, bool thicken, bool horizontal)
        {
            byte[] dest = new byte[source.Length];
            int span = horizontal ? width : height, lines = horizontal ? height : width;
            int required = radius * 2 + 1;
            for (int line = 0; line < lines; line++)
            {
                int count = 0;
                for (int i = 0; i <= Math.Min(span - 1, radius); i++) count += source[Index(width, line, i, horizontal)];
                for (int i = 0; i < span; i++)
                {
                    if (thicken ? count > 0 : count == required) dest[Index(width, line, i, horizontal)] = 1;
                    int remove = i - radius, add = i + radius + 1;
                    if (remove >= 0) count -= source[Index(width, line, remove, horizontal)];
                    if (add < span) count += source[Index(width, line, add, horizontal)];
                }
            }
            return dest;
        }

        private static int Index(int width, int line, int i, bool horizontal)
        {
            return horizontal ? line * width + i : i * width + line;
        }

        public static void WriteRaster(Stream stream, Bitmap bitmap)
        {
            int height = bitmap.Height, bytesPerRow = Width / 8;
            stream.WriteByte(0x1d); stream.WriteByte(0x76); stream.WriteByte(0x30); stream.WriteByte(0);
            stream.WriteByte((byte)bytesPerRow); stream.WriteByte((byte)(bytesPerRow >> 8));
            stream.WriteByte((byte)height); stream.WriteByte((byte)(height >> 8));
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, Width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int[] row = new int[Width];
                byte[] packed = new byte[bytesPerRow];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, Width);
                    Array.Clear(packed, 0, packed.Length);
                    for (int x = 0; x < Width; x++) if ((row[x] & 255) == 0) packed[x / 8] |= (byte)(0x80 >> (x % 8));
                    stream.Write(packed, 0, packed.Length);
                }
            }
            finally { bitmap.UnlockBits(data); }
        }
    }

    internal static class RawPrinter
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class DocumentInfo
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string DocumentName;
            [MarshalAs(UnmanagedType.LPWStr)] public string OutputFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string DataType;
        }
        [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool ClosePrinter(IntPtr handle);
        [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern int StartDocPrinter(IntPtr handle, int level, [In] DocumentInfo info);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool StartPagePrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool EndPagePrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool EndDocPrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool AbortPrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool WritePrinter(IntPtr handle, IntPtr buffer, int count, out int written);

        public static int Send(string printer, byte[] bytes, Func<bool> canceled)
        {
            IntPtr handle;
            if (!OpenPrinter(printer, out handle, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            bool started = false;
            GCHandle pinned = new GCHandle();
            try
            {
                DocumentInfo info = new DocumentInfo();
                info.DocumentName = "Thermal label print"; info.DataType = "RAW";
                int job = StartDocPrinter(handle, 1, info);
                if (job == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                started = true;
                if (!StartPagePrinter(handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
                pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                int offset = 0;
                while (offset < bytes.Length)
                {
                    if (canceled()) throw new OperationCanceledException();
                    int written;
                    if (!WritePrinter(handle, IntPtr.Add(pinned.AddrOfPinnedObject(), offset), Math.Min(32768, bytes.Length - offset), out written) || written <= 0)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    offset += written;
                }
                if (canceled()) throw new OperationCanceledException();
                if (!EndPagePrinter(handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!EndDocPrinter(handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
                started = false;
                return job;
            }
            finally
            {
                if (pinned.IsAllocated) pinned.Free();
                if (started) AbortPrinter(handle);
                ClosePrinter(handle);
            }
        }
    }

    internal sealed class PreviewSurface : Panel
    {
        public readonly List<Bitmap> Labels = new List<Bitmap>();
        public int Total;
        public PreviewSurface() { DoubleBuffered = true; BackColor = Color.FromArgb(237, 238, 231); }

        public void ClearLabels()
        {
            foreach (Bitmap b in Labels) b.Dispose();
            Labels.Clear(); Total = 0; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Labels.Count == 0)
            {
                using (Font font = new Font("Segoe UI", 11))
                using (Brush brush = new SolidBrush(Color.FromArgb(113, 126, 116)))
                using (StringFormat format = new StringFormat())
                {
                    format.Alignment = StringAlignment.Center; format.LineAlignment = StringAlignment.Center;
                    g.DrawString("Your labels will appear here", font, brush, ClientRectangle, format);
                }
                return;
            }
            float width = Math.Min(ClientSize.Width * .78f, 310);
            float scale = width / LabelRenderer.Width;
            float totalHeight = 0;
            foreach (Bitmap b in Labels) totalHeight += b.Height * scale + 2;
            float x = (ClientSize.Width - width) / 2, y = Math.Max(14, (ClientSize.Height - totalHeight) / 2);
            foreach (Bitmap b in Labels)
            {
                float h = b.Height * scale;
                if (y + h > ClientSize.Height - 8) break;
                g.FillRectangle(Brushes.White, x, y, width, h);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(b, x, y, width, h);
                y += h + 2;
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(31, 42, 38);
        private static readonly Color Muted = Color.FromArgb(100, 113, 105);
        private static readonly Color Green = Color.FromArgb(29, 107, 85);
        private readonly Settings settings = Settings.Load();
        private readonly ComboBox printers = new ComboBox();
        private readonly ComboBox mode = new ComboBox();
        private readonly TextBox input = new TextBox();
        private readonly CheckBox bold = new CheckBox();
        private readonly TrackBar gap = new TrackBar();
        private readonly TrackBar feed = new TrackBar();
        private readonly TrackBar darkness = new TrackBar();
        private readonly Label gapValue = new Label();
        private readonly Label feedValue = new Label();
        private readonly Label darknessValue = new Label();
        private readonly Label status = new Label();
        private readonly Label modeHelp = new Label();
        private readonly Label count = new Label();
        private readonly Button print = new Button();
        private readonly Button feedButton = new Button();
        private readonly PreviewSurface preview = new PreviewSurface();
        private volatile bool cancel;
        private bool busy;
        private bool loading = true;

        public MainForm()
        {
            Text = "Label Printer"; StartPosition = FormStartPosition.CenterScreen;
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10); ForeColor = Ink; BackColor = Color.FromArgb(246, 244, 239);
            AutoScaleMode = AutoScaleMode.Dpi; MinimumSize = new Size(820, 600); Size = new Size(1060, 740);
            BuildUi();
            LoadControls();
            loading = false;
            UpdatePreview();
        }

        private void BuildUi()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            Controls.Add(root);
            Panel header = new Panel(); header.Dock = DockStyle.Fill; header.Padding = new Padding(22, 8, 0, 0);
            Label title = new Label(); title.Text = "Label Printer"; title.Font = new Font("Segoe UI", 21, FontStyle.Bold);
            title.AutoSize = true; title.Location = new Point(22, 12); header.Controls.Add(title);
            Label subtitle = new Label(); subtitle.Text = "58 MM THERMAL PRINTER"; subtitle.Font = new Font("Segoe UI", 8, FontStyle.Bold);
            subtitle.ForeColor = Green; subtitle.AutoSize = true; subtitle.Location = new Point(24, 48); header.Controls.Add(subtitle);
            root.Controls.Add(header, 0, 0);

            TableLayoutPanel body = new TableLayoutPanel(); body.Dock = DockStyle.Fill; body.Padding = new Padding(20, 0, 20, 0);
            body.ColumnCount = 2; body.RowCount = 1;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            root.Controls.Add(body, 0, 1);
            Panel left = new Panel(); left.Dock = DockStyle.Fill; left.BackColor = Color.White; left.Padding = new Padding(18);
            left.Margin = new Padding(0, 0, 9, 0); left.AutoScroll = true; body.Controls.Add(left, 0, 0);
            TableLayoutPanel form = new TableLayoutPanel(); form.Dock = DockStyle.Top; form.AutoSize = true;
            form.ColumnCount = 1; form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); left.Controls.Add(form);
            AddRow(form, Heading("Print settings"), 36);
            AddRow(form, SmallLabel("Windows printer"), 21);
            printers.DropDownStyle = ComboBoxStyle.DropDownList; printers.Dock = DockStyle.Fill;
            AddRow(form, printers, 33);
            Button refresh = MakeButton("Refresh printers", false); refresh.Click += delegate { RefreshPrinters(); };
            refresh.Dock = DockStyle.Left; refresh.Width = 130; AddRow(form, refresh, 34);
            AddRow(form, SmallLabel("Print method"), 24);
            mode.DropDownStyle = ComboBoxStyle.DropDownList; mode.Dock = DockStyle.Fill;
            mode.Items.Add("ESC/POS through Windows queue"); mode.Items.Add("Windows printer driver"); AddRow(form, mode, 32);
            modeHelp.ForeColor = Muted; modeHelp.Font = new Font("Segoe UI", 8); modeHelp.Dock = DockStyle.Fill;
            AddRow(form, modeHelp, 34);
            AddRow(form, SmallLabel("Labels"), 22);
            input.CharacterCasing = CharacterCasing.Upper; input.MaxLength = 250; input.Dock = DockStyle.Fill;
            input.Font = new Font("Segoe UI", 14, FontStyle.Bold); AddRow(form, input, 34);
            AddRow(form, SmallLabel("Separate labels with spaces, up to 8 characters each."), 24);
            bold.Text = "Bold text"; bold.Dock = DockStyle.Fill; bold.ForeColor = Ink; AddRow(form, bold, 32);
            AddSlider(form, "Gap between labels", gap, gapValue, 15);
            AddSlider(form, "Manual feed length", feed, feedValue, 15);
            AddSlider(form, "Text darkness", darkness, darknessValue, 100);
            TableLayoutPanel actions = new TableLayoutPanel(); actions.Dock = DockStyle.Fill; actions.ColumnCount = 2;
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            feedButton.Text = "Feed paper"; StyleButton(feedButton, false); print.Text = "Print labels"; StyleButton(print, true);
            actions.Controls.Add(feedButton, 0, 0); actions.Controls.Add(print, 1, 0); AddRow(form, actions, 48);

            Panel right = new Panel(); right.Dock = DockStyle.Fill; right.BackColor = Color.White; right.Padding = new Padding(18);
            right.Margin = new Padding(9, 0, 0, 0); body.Controls.Add(right, 1, 0);
            TableLayoutPanel previewLayout = new TableLayoutPanel(); previewLayout.Dock = DockStyle.Fill; previewLayout.ColumnCount = 1;
            previewLayout.RowCount = 4; previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); right.Controls.Add(previewLayout);
            previewLayout.Controls.Add(Heading("Live preview"), 0, 0); preview.Dock = DockStyle.Fill; previewLayout.Controls.Add(preview, 0, 1);
            count.TextAlign = ContentAlignment.MiddleCenter; count.ForeColor = Green; count.Dock = DockStyle.Fill; previewLayout.Controls.Add(count, 0, 2);
            previewLayout.Controls.Add(SmallLabel("Centered on 58 mm paper · 8 mm final tail"), 0, 3);
            status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleCenter; status.ForeColor = Muted;
            status.Font = new Font("Segoe UI", 9); root.Controls.Add(status, 0, 2);

            input.TextChanged += delegate { if (!loading) UpdatePreview(); };
            bold.CheckedChanged += delegate { if (!loading) { if (bold.Checked) darkness.Value = 20; UpdateSettings(); UpdatePreview(); } };
            gap.ValueChanged += delegate { if (!loading) { UpdateSettings(); UpdatePreview(); } };
            feed.ValueChanged += delegate { if (!loading) UpdateSettings(); };
            darkness.ValueChanged += delegate { if (!loading) { UpdateSettings(); UpdatePreview(); } };
            printers.SelectedIndexChanged += delegate { if (!loading) UpdateSettings(); };
            mode.SelectedIndexChanged += delegate { if (!loading) UpdateSettings(); };
            print.Click += delegate { if (busy) cancel = true; else StartJob(false); };
            feedButton.Click += delegate { StartJob(true); };
        }

        private static Label Heading(string text)
        {
            Label l = new Label(); l.Text = text; l.Font = new Font("Segoe UI", 15, FontStyle.Bold); l.Dock = DockStyle.Fill; return l;
        }
        private static Label SmallLabel(string text)
        {
            Label l = new Label(); l.Text = text; l.Font = new Font("Segoe UI", 9); l.ForeColor = Muted;
            l.Dock = DockStyle.Fill; l.TextAlign = ContentAlignment.MiddleLeft; return l;
        }
        private static Button MakeButton(string text, bool primary)
        {
            Button b = new Button(); b.Text = text; StyleButton(b, primary); return b;
        }
        private static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat; b.BackColor = primary ? Green : Color.FromArgb(241, 245, 241);
            b.ForeColor = primary ? Color.White : Ink; b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Segoe UI", 10, FontStyle.Bold); b.Dock = DockStyle.Fill; b.Margin = new Padding(2);
        }
        private static void AddRow(TableLayoutPanel table, Control control, int height)
        {
            int row = table.RowCount; table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height)); table.Controls.Add(control, 0, row);
        }
        private static void AddSlider(TableLayoutPanel table, string title, TrackBar slider, Label value, int maximum)
        {
            TableLayoutPanel heading = new TableLayoutPanel(); heading.Dock = DockStyle.Fill; heading.ColumnCount = 2;
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 75)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            heading.Controls.Add(SmallLabel(title), 0, 0); value.Dock = DockStyle.Fill; value.TextAlign = ContentAlignment.MiddleRight;
            value.ForeColor = Green; value.Font = new Font("Segoe UI", 9, FontStyle.Bold); heading.Controls.Add(value, 1, 0);
            AddRow(table, heading, 24);
            slider.Minimum = 0; slider.Maximum = maximum; slider.TickStyle = TickStyle.None; slider.AutoSize = false; slider.Dock = DockStyle.Fill;
            AddRow(table, slider, 29);
        }

        private void LoadControls()
        {
            bold.Checked = settings.Bold; gap.Value = settings.Gap; feed.Value = settings.Feed; darkness.Value = settings.Darkness;
            mode.SelectedIndex = settings.DriverMode ? 1 : 0;
            RefreshPrinters(); UpdateValues();
        }

        private void RefreshPrinters()
        {
            string preferred = printers.SelectedItem as string ?? settings.Printer;
            bool previous = loading; loading = true;
            try
            {
                printers.Items.Clear();
                foreach (string name in PrinterSettings.InstalledPrinters) printers.Items.Add(name);
                int index = printers.Items.IndexOf(preferred);
                if (index < 0)
                {
                    string defaultName = new PrinterSettings().PrinterName;
                    index = printers.Items.IndexOf(defaultName);
                }
                if (index < 0 && printers.Items.Count > 0) index = 0;
                if (index >= 0) printers.SelectedIndex = index;
            }
            catch (Exception ex) { status.Text = "Could not list printers: " + ex.Message; }
            finally { loading = previous; }
            if (!loading) UpdateSettings();
        }

        private void UpdateValues()
        {
            gapValue.Text = gap.Value + " mm"; feedValue.Text = feed.Value + " mm"; darknessValue.Text = darkness.Value + "%";
            darkness.Enabled = bold.Checked;
            modeHelp.Text = mode.SelectedIndex == 1 ? "Opens the Windows print dialog. Use 58 mm paper in printer preferences." : "Sends ESC/POS directly to the selected Windows print queue.";
        }
        private void UpdateSettings()
        {
            UpdateValues(); settings.Bold = bold.Checked; settings.Gap = gap.Value; settings.Feed = feed.Value;
            settings.Darkness = darkness.Value; settings.DriverMode = mode.SelectedIndex == 1;
            settings.Printer = printers.SelectedItem as string ?? ""; settings.Save();
        }

        private static string[] Parse(string text)
        {
            string[] labels = text.Trim().ToUpperInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (labels.Length == 0) return null;
            foreach (string label in labels)
            {
                if (label.Length > 8) return null;
                foreach (char c in label) if (!(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9')) return null;
            }
            return labels;
        }

        private void UpdatePreview()
        {
            preview.ClearLabels();
            string[] labels = Parse(input.Text);
            if (labels == null) { count.Text = "0 labels"; status.Text = String.IsNullOrWhiteSpace(input.Text) ? "Enter labels to see a preview." : "Use 1 to 8 letters or digits per label."; return; }
            count.Text = labels.Length + (labels.Length == 1 ? " label" : " labels");
            for (int i = 0; i < Math.Min(4, labels.Length); i++)
                preview.Labels.Add(LabelRenderer.Render(labels[i], bold.Checked, bold.Checked ? darkness.Value : 50, gap.Value, i == labels.Length - 1));
            preview.Total = labels.Length; preview.Invalidate(); status.Text = "Ready to print.";
        }

        private void StartJob(bool feedOnly)
        {
            if (busy) return;
            string printerName = printers.SelectedItem as string;
            if (String.IsNullOrEmpty(printerName)) { status.Text = "Install and select a Windows printer first."; return; }
            string[] labels = feedOnly ? new string[0] : Parse(input.Text);
            if (labels == null) { status.Text = "Enter labels using 1 to 8 letters or digits each."; input.Focus(); return; }
            if (feedOnly && feed.Value == 0) { status.Text = "Set the feed length above 0 mm first."; return; }
            bool useBold = bold.Checked, driver = mode.SelectedIndex == 1;
            int ink = useBold ? darkness.Value : 50, spacing = gap.Value, feedMm = feed.Value;
            List<Bitmap> images = new List<Bitmap>();
            try
            {
                if (!feedOnly)
                    for (int i = 0; i < labels.Length; i++) images.Add(LabelRenderer.Render(labels[i], useBold, ink, spacing, i == labels.Length - 1));
            }
            catch (Exception ex) { foreach (Bitmap b in images) b.Dispose(); status.Text = "Could not prepare labels: " + ex.Message; return; }

            PrintDocument document = null;
            if (driver)
            {
                try
                {
                    document = CreateDriverDocument(printerName, images, feedOnly, feedMm, delegate { return cancel; });
                    using (PrintDialog dialog = new PrintDialog())
                    {
                        dialog.Document = document; dialog.AllowSomePages = false; dialog.AllowSelection = false;
                        dialog.UseEXDialog = true;
                        if (dialog.ShowDialog(this) != DialogResult.OK)
                        { document.Dispose(); foreach (Bitmap b in images) b.Dispose(); status.Text = "Print dialog canceled."; return; }
                    }
                    settings.Printer = document.PrinterSettings.PrinterName; settings.Save();
                    bool previousLoading = loading; loading = true;
                    int selected = printers.Items.IndexOf(settings.Printer);
                    if (selected >= 0) printers.SelectedIndex = selected;
                    loading = previousLoading;
                }
                catch (Exception ex) { if (document != null) document.Dispose(); foreach (Bitmap b in images) b.Dispose(); status.Text = "Printer setup failed: " + ex.Message; return; }
            }
            cancel = false; SetBusy(true); status.Text = "Preparing print job…";
            PrintDocument jobDocument = document;
            Thread worker = new Thread(delegate()
            {
                string result;
                try
                {
                    if (driver)
                    {
                        if (cancel) throw new OperationCanceledException();
                        jobDocument.Print();
                        result = cancel ? "Print stopped. Check the Windows printer queue for partial output." : "Sent to the Windows printer queue.";
                    }
                    else
                    {
                        using (MemoryStream bytes = new MemoryStream())
                        {
                            if (feedOnly)
                            {
                                bytes.WriteByte(0x1b); bytes.WriteByte(0x4a); bytes.WriteByte((byte)(feedMm * LabelRenderer.DotsPerMm));
                            }
                            else foreach (Bitmap b in images)
                            {
                                if (cancel) throw new OperationCanceledException();
                                byte[] prefix = { 0x1b, 0x40, 0x1b, 0x61, 0x01 };
                                bytes.Write(prefix, 0, prefix.Length); LabelRenderer.WriteRaster(bytes, b);
                            }
                            int jobId = RawPrinter.Send(printerName, bytes.ToArray(), delegate { return cancel; });
                            result = "Queued successfully (job " + jobId + "). Check the printer output.";
                        }
                    }
                }
                catch (OperationCanceledException) { result = "Job stopped. Check the Windows printer queue for partial output."; }
                catch (Exception ex) { result = "Print failed: " + ex.Message; }
                finally { if (jobDocument != null) jobDocument.Dispose(); foreach (Bitmap b in images) b.Dispose(); }
                if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate
                {
                    SetBusy(false); status.Text = result;
                });
            });
            worker.IsBackground = true; worker.SetApartmentState(ApartmentState.STA); worker.Start();
        }

        private static PrintDocument CreateDriverDocument(string printer, List<Bitmap> images, bool feedOnly, int feedMm, Func<bool> canceled)
        {
            PrintDocument doc = new PrintDocument(); doc.PrinterSettings.PrinterName = printer;
            doc.DocumentName = feedOnly ? "Thermal paper feed" : "Thermal labels"; doc.PrintController = new StandardPrintController();
            doc.OriginAtMargins = false; doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            int rows = feedOnly ? feedMm * LabelRenderer.DotsPerMm : 0;
            if (!feedOnly) foreach (Bitmap b in images) rows += b.Height;
            float lengthMm = rows / (float)LabelRenderer.DotsPerMm;
            doc.DefaultPageSettings.PaperSize = new PaperSize("58 mm roll", (int)Math.Round(58 / 25.4 * 100), Math.Max(1, Math.Min(32767, (int)Math.Ceiling(lengthMm / 25.4 * 100))));
            int index = 0, rowOffset = 0;
            doc.PrintPage += delegate(object sender, PrintPageEventArgs e)
            {
                if (canceled()) { e.Cancel = true; return; }
                float pageWidth = e.PageBounds.Width * .254f;
                RectangleF area = e.PageSettings.PrintableArea;
                float availableMm = area.Height * .254f;
                if (pageWidth < 45 || pageWidth > 65) throw new InvalidOperationException("Select a 58 mm paper size in printer preferences.");
                if (feedOnly)
                {
                    if (e.PageBounds.Height * .254f > feedMm + 4) throw new InvalidOperationException("The driver did not accept the feed length. Use ESC/POS mode for precise feed.");
                    e.HasMorePages = false; return;
                }
                int capacity = (int)Math.Floor(availableMm * LabelRenderer.DotsPerMm);
                if (capacity < 1) throw new InvalidOperationException("The printer has no printable height.");
                Graphics g = e.Graphics; GraphicsState saved = g.Save();
                try
                {
                    g.PageUnit = GraphicsUnit.Millimeter;
                    g.TranslateTransform(-e.PageSettings.HardMarginX * .254f, -e.PageSettings.HardMarginY * .254f);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                    float widthMm = Math.Min(48, area.Width * .254f);
                    float x = Math.Max(area.Left * .254f, (pageWidth - widthMm) / 2);
                    float y = area.Top * .254f;
                    int remaining = capacity, used = 0;
                    while (index < images.Count && remaining > 0)
                    {
                        if (canceled()) { e.Cancel = true; return; }
                        Bitmap b = images[index]; int left = b.Height - rowOffset;
                        if (used > 0 && rowOffset == 0 && left <= capacity && left > remaining) break;
                        int take = Math.Min(left, remaining);
                        g.DrawImage(b, new RectangleF(x, y, widthMm, take / (float)LabelRenderer.DotsPerMm), new RectangleF(0, rowOffset, b.Width, take), GraphicsUnit.Pixel);
                        y += take / (float)LabelRenderer.DotsPerMm; used += take; remaining -= take; rowOffset += take;
                        if (rowOffset == b.Height) { index++; rowOffset = 0; }
                    }
                    e.HasMorePages = index < images.Count;
                }
                finally { g.Restore(saved); }
            };
            return doc;
        }

        private void SetBusy(bool value)
        {
            busy = value; print.Text = value ? "Cancel job" : "Print labels";
            feedButton.Enabled = !value; printers.Enabled = !value; mode.Enabled = !value;
            input.Enabled = !value; bold.Enabled = !value; gap.Enabled = !value; feed.Enabled = !value;
            darkness.Enabled = !value && bold.Checked;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy) cancel = true;
            preview.ClearLabels();
            base.OnFormClosing(e);
        }
    }
}
