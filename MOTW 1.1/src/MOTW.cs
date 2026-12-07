// MOTW - Mark-of-the-Web viewer for Windows
// Written in C# 5 so it compiles with the csc.exe that ships with Windows (.NET Framework 4.x).
// Build: run build.cmd. Install context menu: run install.cmd (or "MOTW.exe --register").

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("MOTW")]
[assembly: AssemblyProduct("MOTW - Mark of the Web viewer")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Motw
{
    // ------------------------------------------------------------------ Win32
    static class Native
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint FILE_SHARE_ALL = 0x00000007; // read | write | delete
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        public const int ERROR_HANDLE_EOF = 38;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_STREAM_DATA
        {
            public long StreamSize;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
            public string cStreamName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstStreamW(string fileName, int infoLevel,
            out WIN32_FIND_STREAM_DATA data, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindNextStreamW(IntPtr handle, out WIN32_FIND_STREAM_DATA data);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindClose(IntPtr handle);

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        // Prefix long paths so the Win32 calls accept them.
        public static string Long(string path)
        {
            if (path.Length < 250 || path.StartsWith(@"\\?\")) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }
    }

    // ------------------------------------------------------------ MOTW model
    class MotwInfo
    {
        public string Path;
        public bool HasMotw;
        public int ZoneId = -1;            // -1 = not present / unparsable
        public string Raw;                 // raw Zone.Identifier text
        public List<KeyValuePair<string, string>> Fields = new List<KeyValuePair<string, string>>();
        public string Error;

        public string Get(string key)
        {
            foreach (KeyValuePair<string, string> kv in Fields)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }
    }

    static class MotwReader
    {
        public static string ZoneName(int zone)
        {
            switch (zone)
            {
                case 0: return "Local Machine";
                case 1: return "Local Intranet";
                case 2: return "Trusted Sites";
                case 3: return "Internet";
                case 4: return "Restricted Sites";
                default: return zone < 0 ? "Unknown" : "Custom zone";
            }
        }

        public static string ZoneShort(MotwInfo info)
        {
            if (info.Error != null) return "error";
            if (!info.HasMotw) return "";
            if (info.ZoneId < 0) return "MOTW (no zone)";
            return info.ZoneId + " - " + ZoneName(info.ZoneId);
        }

        public static MotwInfo Read(string path)
        {
            MotwInfo info = new MotwInfo();
            info.Path = path;
            bool isDir = Directory.Exists(path);
            SafeFileHandle h = Native.CreateFileW(Native.Long(path) + ":Zone.Identifier:$DATA",
                Native.GENERIC_READ, Native.FILE_SHARE_ALL, IntPtr.Zero, Native.OPEN_EXISTING,
                isDir ? Native.FILE_FLAG_BACKUP_SEMANTICS : 0, IntPtr.Zero);
            if (h.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                h.Dispose();
                // 2 = file not found (no stream), 3 = path not found, 123 = bad name (non-NTFS etc.)
                if (err != 2 && err != 3 && err != 123 && err != 1)
                    info.Error = new System.ComponentModel.Win32Exception(err).Message;
                return info;
            }
            try
            {
                using (FileStream fs = new FileStream(h, FileAccess.Read))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    info.Raw = sr.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                info.Error = ex.Message;
                return info;
            }

            info.HasMotw = true;
            foreach (string rawLine in info.Raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim().Trim('\0');
                if (line.Length == 0 || line.StartsWith("[") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                info.Fields.Add(new KeyValuePair<string, string>(key, val));
                int z;
                if (key.Equals("ZoneId", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out z))
                    info.ZoneId = z;
            }
            return info;
        }

        public static List<KeyValuePair<string, long>> Streams(string path)
        {
            List<KeyValuePair<string, long>> list = new List<KeyValuePair<string, long>>();
            Native.WIN32_FIND_STREAM_DATA d;
            IntPtr h = Native.FindFirstStreamW(Native.Long(path), 0, out d, 0);
            if (h == Native.INVALID_HANDLE_VALUE) return list;
            try
            {
                do { list.Add(new KeyValuePair<string, long>(d.cStreamName, d.StreamSize)); }
                while (Native.FindNextStreamW(h, out d));
            }
            finally { Native.FindClose(h); }
            return list;
        }

        public static string Size(long bytes)
        {
            string[] u = { "bytes", "KB", "MB", "GB", "TB" };
            double v = bytes; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return i == 0 ? bytes.ToString("N0") + " bytes" : v.ToString("0.##") + " " + u[i];
        }
    }

    // ---------------------------------------------------- context menu setup
    static class ShellIntegration
    {
        const string Label = "Display MOTW Info";
        static readonly string[] Keys = {
            @"Software\Classes\*\shell\MOTW",
            @"Software\Classes\Directory\shell\MOTW"
        };

        public static bool IsRegistered()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Keys[0] + @"\command"))
            {
                if (k == null) return false;
                string cmd = k.GetValue("") as string;
                return cmd != null && cmd.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public static void Register()
        {
            string exe = Application.ExecutablePath;
            foreach (string key in Keys)
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key))
                {
                    k.SetValue("MUIVerb", Label);
                    k.SetValue("Icon", "\"" + exe + "\",0");
                }
                using (RegistryKey c = Registry.CurrentUser.CreateSubKey(key + @"\command"))
                {
                    c.SetValue("", "\"" + exe + "\" \"%1\"");
                }
            }
        }

        public static void Unregister()
        {
            foreach (string key in Keys)
                Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    // ------------------------------------------------------------- list rows
    class Row
    {
        public string Path;
        public string Name;
        public bool IsDir;
        public bool IsParent;
        public long Size;
        public DateTime Modified;
        public MotwInfo Motw;
    }

    class RowComparer : IComparer
    {
        public int Column;
        public bool Asc = true;
        public int Compare(object x, object y)
        {
            Row a = (Row)((ListViewItem)x).Tag, b = (Row)((ListViewItem)y).Tag;
            if (a.IsParent) return -1;
            if (b.IsParent) return 1;
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            int r;
            switch (Column)
            {
                case 1: r = a.Motw.ZoneId.CompareTo(b.Motw.ZoneId);
                        if (r == 0) r = a.Motw.HasMotw.CompareTo(b.Motw.HasMotw); break;
                case 2: r = a.Size.CompareTo(b.Size); break;
                case 3: r = a.Modified.CompareTo(b.Modified); break;
                default: r = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); break;
            }
            if (r == 0 && Column != 0) r = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            return Asc ? r : -r;
        }
    }

    // ------------------------------------------------------------ main form
    class MainForm : Form
    {
        TextBox pathBox;
        ListView list;
        RichTextBox details;
        CheckBox hoverCheck;
        ToolStripStatusLabel status;
        ToolStripMenuItem registerItem;
        RowComparer comparer = new RowComparer();
        ListViewItem hoverItem;
        string currentDir;
        bool selectionPending;
        float scale = 1f;

        static readonly Color HoverBack = Color.FromArgb(229, 243, 255);
        static readonly Color MotwFore = Color.FromArgb(176, 72, 0);
        static readonly Color DirFore = Color.FromArgb(40, 70, 140);

        public MainForm(string startPath)
        {
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            Text = "MOTW - Mark of the Web viewer";
            Font = new Font("Segoe UI", 9f);
            Size = new Size(S(1180), S(720));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();

            string dir = null, select = null;
            if (!string.IsNullOrEmpty(startPath))
            {
                startPath = startPath.Trim('"');
                if (Directory.Exists(startPath)) dir = startPath;
                else if (File.Exists(startPath)) { dir = Path.GetDirectoryName(startPath); select = startPath; }
            }
            if (dir == null) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\Downloads";
            if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Navigate(dir, select);
        }

        int S(int px) { return (int)(px * scale); }

        void BuildUi()
        {
            // Menu
            MenuStrip menu = new MenuStrip();
            ToolStripMenuItem file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add("&Browse for folder...", null, delegate { Browse(); });
            file.DropDownItems.Add("&Refresh", null, delegate { Navigate(currentDir, null); });
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("E&xit", null, delegate { Close(); });
            ToolStripMenuItem tools = new ToolStripMenuItem("&Tools");
            registerItem = new ToolStripMenuItem("Add \"Display MOTW Info\" to Explorer right-click menu");
            registerItem.Click += delegate { ToggleRegistration(); };
            tools.DropDownItems.Add(registerItem);
            tools.DropDownItems.Add("&Copy details", null, delegate { if (details.TextLength > 0) Clipboard.SetText(details.Text); });
            tools.DropDownOpening += delegate { UpdateRegisterItem(); };
            ToolStripMenuItem help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add("&About MOTW", null, delegate { About(); });
            menu.Items.AddRange(new ToolStripItem[] { file, tools, help });

            // Path bar
            TableLayoutPanel bar = new TableLayoutPanel();
            bar.Dock = DockStyle.Top;
            bar.AutoSize = true;
            bar.Padding = new Padding(S(6), S(6), S(6), S(4));
            bar.ColumnCount = 5;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Button up = new Button(); up.Text = "Up"; up.AutoSize = true;
            up.Click += delegate { GoUp(); };
            pathBox = new TextBox(); pathBox.Dock = DockStyle.Fill; pathBox.Margin = new Padding(S(4), S(4), S(4), S(4));
            pathBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(pathBox.Text.Trim().Trim('"'), null); }
            };
            Button browse = new Button(); browse.Text = "Browse..."; browse.AutoSize = true;
            browse.Click += delegate { Browse(); };
            Button refresh = new Button(); refresh.Text = "Refresh"; refresh.AutoSize = true;
            refresh.Click += delegate { Navigate(currentDir, null); };
            hoverCheck = new CheckBox(); hoverCheck.Text = "Show info on hover"; hoverCheck.AutoSize = true;
            hoverCheck.Checked = true; hoverCheck.Anchor = AnchorStyles.Left; hoverCheck.Margin = new Padding(S(10), S(7), 0, 0);
            hoverCheck.CheckedChanged += delegate { ClearHover(); ShowSelection(); };
            bar.Controls.Add(up, 0, 0);
            bar.Controls.Add(pathBox, 1, 0);
            bar.Controls.Add(browse, 2, 0);
            bar.Controls.Add(refresh, 3, 0);
            bar.Controls.Add(hoverCheck, 4, 0);

            // File list (left)
            list = new ListView();
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = true;
            list.BorderStyle = BorderStyle.None;
            list.Columns.Add("Name", S(260));
            list.Columns.Add("Zone", S(130));
            list.Columns.Add("Size", S(80), HorizontalAlignment.Right);
            list.Columns.Add("Modified", S(130));
            list.ListViewItemSorter = comparer;
            list.SelectedIndexChanged += delegate { QueueSelection(); };
            list.MouseMove += OnListMouseMove;
            list.MouseLeave += delegate { ClearHover(); ShowSelection(); };
            list.DoubleClick += delegate { OpenFocused(); };
            list.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenFocused(); }
                else if (e.KeyCode == Keys.Back) { e.SuppressKeyPress = true; GoUp(); }
                else if (e.KeyCode == Keys.F5) { Navigate(currentDir, null); }
                else if (e.Control && e.KeyCode == Keys.A) { foreach (ListViewItem it in list.Items) it.Selected = true; }
            };
            list.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (comparer.Column == e.Column) comparer.Asc = !comparer.Asc;
                else { comparer.Column = e.Column; comparer.Asc = true; }
                list.Sort();
            };

            // Details (right)
            details = new RichTextBox();
            details.Dock = DockStyle.Fill;
            details.ReadOnly = true;
            details.BorderStyle = BorderStyle.None;
            details.BackColor = SystemColors.Window;
            details.Font = new Font("Consolas", 10f);
            details.WordWrap = true;
            details.DetectUrls = false;

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.BorderStyle = BorderStyle.Fixed3D;
            split.Panel1.Controls.Add(list);
            split.Panel2.Controls.Add(details);
            split.Panel2.Padding = new Padding(S(8));
            split.Panel2.BackColor = SystemColors.Window;

            StatusStrip strip = new StatusStrip();
            status = new ToolStripStatusLabel();
            status.Spring = true; status.TextAlign = ContentAlignment.MiddleLeft;
            strip.Items.Add(status);

            Controls.Add(split);
            Controls.Add(bar);
            Controls.Add(menu);
            Controls.Add(strip);
            MainMenuStrip = menu;

            Shown += delegate { split.SplitterDistance = (int)(split.Width * 0.5); };
        }

        // ---------------------------------------------------------- navigation
        void Browse()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Choose a folder to inspect for Mark-of-the-Web";
                dlg.SelectedPath = currentDir;
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) == DialogResult.OK) Navigate(dlg.SelectedPath, null);
            }
        }

        void GoUp()
        {
            if (currentDir == null) return;
            DirectoryInfo p = Directory.GetParent(currentDir);
            if (p != null) Navigate(p.FullName, currentDir);
        }

        void OpenFocused()
        {
            ListViewItem it = list.FocusedItem;
            if (it == null) return;
            Row r = (Row)it.Tag;
            if (r.IsParent) GoUp();
            else if (r.IsDir) Navigate(r.Path, null);
        }

        void Navigate(string dir, string select)
        {
            if (string.IsNullOrEmpty(dir)) return;
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(this, "Folder not found:\n" + dir, "MOTW", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                pathBox.Text = currentDir;
                return;
            }
            Cursor = Cursors.WaitCursor;
            hoverItem = null;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                DirectoryInfo di = new DirectoryInfo(dir);
                currentDir = di.FullName;
                pathBox.Text = currentDir;
                Text = "MOTW - " + currentDir;

                if (di.Parent != null)
                {
                    Row pr = new Row(); pr.Path = di.Parent.FullName; pr.Name = ".."; pr.IsDir = true; pr.IsParent = true;
                    pr.Motw = new MotwInfo();
                    list.Items.Add(MakeItem(pr));
                }

                FileSystemInfo[] entries;
                string readError = null;
                try { entries = di.GetFileSystemInfos(); }
                catch (Exception ex)
                {
                    entries = new FileSystemInfo[0];
                    readError = "Cannot read folder: " + ex.Message;
                }

                int files = 0, marked = 0;
                ListViewItem toSelect = null;
                foreach (FileSystemInfo fi in entries)
                {
                    Row r = new Row();
                    r.Path = fi.FullName; r.Name = fi.Name;
                    r.IsDir = (fi.Attributes & FileAttributes.Directory) != 0;
                    try { r.Modified = fi.LastWriteTime; } catch { }
                    if (!r.IsDir) { try { r.Size = ((FileInfo)fi).Length; } catch { } files++; }
                    r.Motw = MotwReader.Read(r.Path);
                    if (r.Motw.HasMotw) marked++;
                    ListViewItem it = MakeItem(r);
                    list.Items.Add(it);
                    if (select != null && string.Equals(r.Path, select, StringComparison.OrdinalIgnoreCase)) toSelect = it;
                }
                list.Sort();
                status.Text = readError ?? string.Format("{0} files, {1} folders   |   {2} item(s) carry Mark-of-the-Web",
                        files, entries.Length - files, marked);

                if (toSelect != null)
                {
                    toSelect.Selected = true;
                    toSelect.Focused = true;
                    toSelect.EnsureVisible();
                }
            }
            finally
            {
                list.EndUpdate();
                Cursor = Cursors.Default;
            }
            ShowSelection();
            list.Focus();
        }

        ListViewItem MakeItem(Row r)
        {
            ListViewItem it = new ListViewItem(r.IsParent ? ".. (up one level)" : (r.IsDir ? r.Name + "\\" : r.Name));
            it.Tag = r;
            it.SubItems.Add(r.IsParent ? "" : MotwReader.ZoneShort(r.Motw));
            it.SubItems.Add(r.IsDir ? "" : MotwReader.Size(r.Size));
            it.SubItems.Add(r.IsParent || r.Modified == DateTime.MinValue ? "" : r.Modified.ToString("g"));
            if (r.Motw.HasMotw) it.ForeColor = MotwFore;
            else if (r.IsDir) it.ForeColor = DirFore;
            return it;
        }

        // --------------------------------------------------- selection / hover
        void QueueSelection()
        {
            // SelectedIndexChanged fires once per item; coalesce into one update.
            if (selectionPending) return;
            selectionPending = true;
            BeginInvoke((MethodInvoker)delegate { selectionPending = false; ShowSelection(); });
        }

        void OnListMouseMove(object sender, MouseEventArgs e)
        {
            if (!hoverCheck.Checked) return;
            ListViewItem it = list.GetItemAt(e.X, e.Y);
            if (it == hoverItem) return;
            ClearHover();
            if (it == null) { ShowSelection(); return; }
            hoverItem = it;
            it.BackColor = HoverBack;
            Row r = (Row)it.Tag;
            ShowRows(new List<Row> { r }, true);
        }

        void ClearHover()
        {
            if (hoverItem != null && hoverItem.ListView != null) hoverItem.BackColor = list.BackColor;
            hoverItem = null;
        }

        void ShowSelection()
        {
            List<Row> rows = new List<Row>();
            foreach (ListViewItem it in list.SelectedItems)
            {
                Row r = (Row)it.Tag;
                if (!r.IsParent) rows.Add(r);
            }
            ShowRows(rows, false);
        }

        // ------------------------------------------------------- details pane
        void ShowRows(List<Row> rows, bool hovering)
        {
            details.SuspendLayout();
            details.Clear();
            if (rows.Count == 0)
            {
                Add("Select a file on the left", true, SystemColors.GrayText, 11f);
                Add("", false, null, 0);
                Add("Click a file (Ctrl/Shift-click for several) or hover over one to see its Mark-of-the-Web information.", false, SystemColors.GrayText, 0);
                details.ResumeLayout();
                return;
            }

            const int MaxShown = 25;
            if (rows.Count > 1)
            {
                int marked = 0;
                foreach (Row r in rows) if (r.Motw.HasMotw) marked++;
                Add(string.Format("{0} items selected - {1} with Mark-of-the-Web", rows.Count, marked), true, null, 11f);
                if (rows.Count > MaxShown) Add("(showing the first " + MaxShown + ")", false, SystemColors.GrayText, 0);
                Add("", false, null, 0);
            }

            for (int i = 0; i < rows.Count && i < MaxShown; i++)
            {
                if (i > 0) Add(new string('─', 60), false, SystemColors.GrayText, 0);
                WriteRow(rows[i], hovering && i == 0);
            }
            details.SelectionStart = 0;
            details.ScrollToCaret();
            details.ResumeLayout();
        }

        void WriteRow(Row r, bool hovering)
        {
            // Re-read so the pane always reflects the file as it is now.
            MotwInfo m = MotwReader.Read(r.Path);
            r.Motw = m;

            Add((r.IsDir ? "Folder:  " : "File:    ") + r.Name, true, null, 11f);
            if (hovering) Add("(hover preview)", false, SystemColors.GrayText, 0);
            Add("Path:    " + r.Path, false, SystemColors.GrayText, 0);
            if (!r.IsDir) Add("Size:    " + MotwReader.Size(r.Size), false, SystemColors.GrayText, 0);
            if (r.Modified != DateTime.MinValue) Add("Changed: " + r.Modified.ToString("F"), false, SystemColors.GrayText, 0);
            Add("", false, null, 0);

            if (m.Error != null)
            {
                Add("Could not read Zone.Identifier: " + m.Error, true, Color.Firebrick, 0);
            }
            else if (!m.HasMotw)
            {
                Add("No Mark-of-the-Web", true, Color.SeaGreen, 0);
                Add("This item has no Zone.Identifier stream.", false, null, 0);
            }
            else
            {
                Add("Mark-of-the-Web PRESENT", true, MotwFore, 0);
                Add("", false, null, 0);
                Field("ZoneId", m.ZoneId >= 0 ? m.ZoneId + "  (" + MotwReader.ZoneName(m.ZoneId) + ")" : "(not set)");
                string[] known = { "ReferrerUrl", "HostUrl", "HostIpAddress", "AppZoneId", "AppDefinedZoneId", "LastWriterPackageFamilyName" };
                foreach (string k in known)
                {
                    string v = m.Get(k);
                    if (v != null) Field(k, v);
                }
                foreach (KeyValuePair<string, string> kv in m.Fields)
                {
                    if (kv.Key.Equals("ZoneId", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Array.Exists(known, delegate(string k) { return k.Equals(kv.Key, StringComparison.OrdinalIgnoreCase); })) continue;
                    Field(kv.Key, kv.Value);
                }
                if (m.Get("ReferrerUrl") == null && m.Get("HostUrl") == null)
                    Add("No source URL recorded.", false, SystemColors.GrayText, 0);

                Add("", false, null, 0);
                Add("Raw Zone.Identifier stream:", true, null, 0);
                Add(m.Raw.TrimEnd('\r', '\n', '\0'), false, SystemColors.ControlDarkDark, 0);
            }

            List<KeyValuePair<string, long>> streams = MotwReader.Streams(r.Path);
            Add("", false, null, 0);
            Add("NTFS data streams:", true, null, 0);
            if (streams.Count == 0) Add("  (none reported)", false, SystemColors.GrayText, 0);
            foreach (KeyValuePair<string, long> s in streams)
            {
                string name = s.Key == "::$DATA" ? "::$DATA  (main content)" : s.Key;
                Add("  " + name + "   " + MotwReader.Size(s.Value), false,
                    s.Key.StartsWith(":Zone.Identifier", StringComparison.OrdinalIgnoreCase) ? MotwFore : (Color?)null, 0);
            }
            Add("", false, null, 0);
        }

        void Field(string key, string value)
        {
            details.SelectionFont = new Font(details.Font, FontStyle.Bold);
            details.SelectionColor = SystemColors.WindowText;
            details.AppendText(key.PadRight(15) + " ");
            details.SelectionFont = details.Font;
            details.SelectionColor = SystemColors.WindowText;
            details.AppendText(value + "\n");
        }

        void Add(string text, bool bold, Color? color, float size)
        {
            Font f = details.Font;
            if (bold || size > 0)
                f = new Font(size > 0 ? new Font(details.Font.FontFamily, size) : details.Font, bold ? FontStyle.Bold : FontStyle.Regular);
            details.SelectionFont = f;
            details.SelectionColor = color.HasValue ? color.Value : SystemColors.WindowText;
            details.AppendText(text + "\n");
        }

        // ------------------------------------------------------ registration
        void UpdateRegisterItem()
        {
            bool reg = false;
            try { reg = ShellIntegration.IsRegistered(); } catch { }
            registerItem.Text = reg
                ? "Remove \"Display MOTW Info\" from Explorer right-click menu"
                : "Add \"Display MOTW Info\" to Explorer right-click menu";
            registerItem.Tag = reg;
        }

        void ToggleRegistration()
        {
            try
            {
                if (registerItem.Tag is bool && (bool)registerItem.Tag)
                {
                    ShellIntegration.Unregister();
                    MessageBox.Show(this, "\"Display MOTW Info\" was removed from the Explorer right-click menu.", "MOTW");
                }
                else
                {
                    ShellIntegration.Register();
                    MessageBox.Show(this, "\"Display MOTW Info\" was added to the Explorer right-click menu for files and folders.\n\n" +
                        "On Windows 11 it appears under \"Show more options\" (or press Shift+F10).\n\n" +
                        "The menu points at this copy of MOTW.exe:\n" + Application.ExecutablePath, "MOTW");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update the registry:\n" + ex.Message, "MOTW", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void About()
        {
            MessageBox.Show(this,
                "MOTW 1.0\n\nShows the Mark-of-the-Web (the NTFS Zone.Identifier stream) that Windows adds to files " +
                "downloaded from the internet or extracted from downloaded archives.\n\n" +
                "Zones: 0 Local Machine, 1 Local Intranet, 2 Trusted Sites, 3 Internet, 4 Restricted Sites.\n\n" +
                "Command line:\n  MOTW.exe [file or folder]\n  MOTW.exe --register\n  MOTW.exe --unregister",
                "About MOTW", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    // --------------------------------------------------------------- entry
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0)
            {
                string a = args[0].ToLowerInvariant();
                if (a == "--register" || a == "/register")
                {
                    try { ShellIntegration.Register(); if (!Quiet(args)) MessageBox.Show("\"Display MOTW Info\" added to the Explorer right-click menu.", "MOTW"); return 0; }
                    catch (Exception ex) { MessageBox.Show("Registration failed:\n" + ex.Message, "MOTW"); return 1; }
                }
                if (a == "--unregister" || a == "/unregister")
                {
                    try { ShellIntegration.Unregister(); if (!Quiet(args)) MessageBox.Show("\"Display MOTW Info\" removed from the Explorer right-click menu.", "MOTW"); return 0; }
                    catch (Exception ex) { MessageBox.Show("Unregistration failed:\n" + ex.Message, "MOTW"); return 1; }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args.Length > 0 ? string.Join(" ", args) : null));
            return 0;
        }

        static bool Quiet(string[] args)
        {
            foreach (string s in args) if (s.Equals("--quiet", StringComparison.OrdinalIgnoreCase) || s == "/q") return true;
            return false;
        }
    }
}
