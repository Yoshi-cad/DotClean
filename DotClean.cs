// DotClean - macOS が作る「._xxxx」ファイルを一括削除する Windows 用アプリ
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("DotClean")]
[assembly: AssemblyProduct("DotClean")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace DotClean
{
    public class Item
    {
        public string Path;     // \\?\ を付けない通常のパス
        public string Name;
        public string Folder;
        public long Size;
        public string Kind;
        public bool Genuine;    // 中身から macOS のファイルと確認できたもの
        public bool Checked;
    }

    public class ScanResult
    {
        public List<Item> Items = new List<Item>();
        public List<string> Errors = new List<string>();
        public int Folders;
    }

    public class DeleteResult
    {
        public int Deleted;
        public bool Aborted;
        public List<string> Failed = new List<string>();
    }

    /// <summary>画面を持たない検索・削除処理。260 文字を超えるパスも扱うため Win32 API を直接使う。</summary>
    public static class Core
    {
        const int DIRECTORY = 0x10, REPARSE = 0x400, READONLY = 0x1;
        const int MaxShellPath = 259;

        public static string Long(string p)
        {
            if (p.StartsWith(@"\\?\")) return p;
            if (p.StartsWith(@"\\")) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }

        static string Join(string dir, string name)
        {
            return dir.EndsWith("\\") ? dir + name : dir + "\\" + name;
        }

        public static bool Exists(string path)
        {
            return Native.GetFileAttributesW(Long(path)) != -1;
        }

        public static ScanResult Scan(IEnumerable<string> roots, bool dsStore, Func<bool> cancelled, Action<int, int> progress)
        {
            var result = new ScanResult();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            foreach (string r in roots) stack.Push(r);

            while (stack.Count > 0)
            {
                if (cancelled != null && cancelled()) break;
                string dir = stack.Pop();
                // 親フォルダーと子フォルダーを同時に指定されても二重に数えない
                if (!seen.Add(dir.TrimEnd('\\'))) continue;
                result.Folders++;
                if (progress != null && result.Folders % 100 == 0) progress(result.Folders, result.Items.Count);

                Native.WIN32_FIND_DATA d;
                IntPtr h = Native.FindFirstFileW(Long(Join(dir, "*")), out d);
                if (h == Native.INVALID)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != 2) result.Errors.Add(dir + "  (" + new Win32Exception(err).Message + ")");
                    continue;
                }
                try
                {
                    do
                    {
                        string name = d.cFileName;
                        if (name == "." || name == "..") continue;
                        string full = Join(dir, name);
                        // シンボリックリンクやジャンクションはたどらない・消さない (OneDrive のフォルダーは対象)
                        bool link = (d.dwFileAttributes & REPARSE) != 0 && (d.dwReserved0 & 0x20000000) != 0;
                        if (link) continue;
                        if ((d.dwFileAttributes & DIRECTORY) != 0)
                        {
                            if (name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
                                name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                            stack.Push(full);
                            continue;
                        }
                        bool dot = name.StartsWith("._", StringComparison.Ordinal);
                        bool ds = dsStore && name == ".DS_Store";
                        if (!dot && !ds) continue;

                        var it = new Item();
                        it.Path = full;
                        it.Name = name;
                        it.Folder = dir;
                        it.Size = ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                        it.Genuine = ds || IsAppleDouble(full);
                        it.Checked = it.Genuine;
                        it.Kind = ds ? "Finder の表示設定" : it.Genuine ? "macOS の付属情報" : "要確認";
                        result.Items.Add(it);
                    } while (Native.FindNextFileW(h, out d));
                    int e = Marshal.GetLastWin32Error();
                    if (e != 18) result.Errors.Add(dir + "  (" + new Win32Exception(e).Message + ")");
                }
                finally { Native.FindClose(h); }
            }
            result.Items.Sort(delegate(Item a, Item b)
            {
                return string.Compare(a.Path, b.Path, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        /// <summary>AppleDouble 形式の先頭 4 バイト (00 05 16 07) を確認する。</summary>
        static bool IsAppleDouble(string path)
        {
            using (SafeFileHandle h = Native.CreateFileW(Long(path), 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                var b = new byte[4];
                int n;
                return Native.ReadFile(h, b, 4, out n, IntPtr.Zero) && n == 4 &&
                       b[0] == 0 && b[1] == 5 && b[2] == 0x16 && b[3] == 7;
            }
        }

        /// <summary>そのパスのドライブでごみ箱が使えるか (USB メモリやネットワークには無い)。</summary>
        public static bool HasRecycleBin(string path)
        {
            if (path.StartsWith(@"\\")) return false;
            try { return new DriveInfo(path.Substring(0, 1)).DriveType == DriveType.Fixed; }
            catch (ArgumentException) { return false; }
        }

        public static DeleteResult Delete(IList<Item> items, bool recycle, IntPtr owner, Func<bool> cancelled, Action<int> progress)
        {
            var result = new DeleteResult();
            var batch = new List<string>();
            int done = 0;
            for (int i = 0; i <= items.Count; i++)
            {
                if (batch.Count > 0 && (i == items.Count || batch.Count >= 200))
                {
                    bool aborted = Recycle(batch, owner);
                    foreach (string p in batch)
                    {
                        if (!Exists(p)) result.Deleted++;
                        else if (!aborted) result.Failed.Add(p + "  (ごみ箱へ移動できませんでした)");
                    }
                    done += batch.Count;
                    batch.Clear();
                    if (progress != null) progress(done);
                    if (aborted) { result.Aborted = true; break; }
                }
                if (i == items.Count) break;
                if (cancelled != null && cancelled()) { result.Aborted = true; break; }

                string path = items[i].Path;
                if (recycle && HasRecycleBin(path))
                {
                    if (path.Length > MaxShellPath)
                    {
                        result.Failed.Add(path + "  (パスが長すぎてごみ箱に入れられません。「ごみ箱へ移動する」をオフにすると削除できます)");
                        done++;
                    }
                    else batch.Add(path);
                    continue;
                }
                string error = DeletePermanently(path);
                if (error == null) result.Deleted++;
                else result.Failed.Add(path + "  (" + error + ")");
                done++;
                if (progress != null && done % 100 == 0) progress(done);
            }
            return result;
        }

        static string DeletePermanently(string path)
        {
            string p = Long(path);
            int attr = Native.GetFileAttributesW(p);
            bool ro = attr != -1 && (attr & READONLY) != 0;
            if (ro) Native.SetFileAttributesW(p, attr & ~READONLY);
            if (Native.DeleteFileW(p)) return null;
            int err = Marshal.GetLastWin32Error();
            if (err == 2 || err == 3) return null;  // すでに無い
            if (ro) Native.SetFileAttributesW(p, attr);
            return new Win32Exception(err).Message;
        }

        /// <summary>まとめてごみ箱へ移動する。ユーザーが中止したら true。</summary>
        static bool Recycle(List<string> paths, IntPtr owner)
        {
            var op = new Native.SHFILEOPSTRUCT();
            op.hwnd = owner;
            op.wFunc = 3; // FO_DELETE
            op.pFrom = string.Join("\0", paths.ToArray()) + "\0\0";
            // SILENT | NOCONFIRMATION | ALLOWUNDO | NOERRORUI | WANTNUKEWARNING (完全削除になる場合は警告)
            op.fFlags = 0x4 | 0x10 | 0x40 | 0x400 | 0x4000;
            Native.SHFileOperationW(ref op);
            return op.fAnyOperationsAborted;
        }
    }

    static class Native
    {
        public static readonly IntPtr INVALID = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATA
        {
            public int dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime, ftLastAccessTime, ftLastWriteTime;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileW(string name, out WIN32_FIND_DATA data);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextFileW(IntPtr h, out WIN32_FIND_DATA data);
        [DllImport("kernel32")]
        public static extern bool FindClose(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
        [DllImport("kernel32", SetLastError = true)]
        public static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeleteFileW(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int GetFileAttributesW(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetFileAttributesW(string name, int attr);
        [DllImport("shell32", CharSet = CharSet.Unicode)]
        public static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);
    }

    public class MainForm : Form
    {
        readonly Label drop = new Label();
        readonly Button browse = new Button(), delete = new Button(), cancel = new Button();
        readonly CheckBox dsStore = new CheckBox(), recycle = new CheckBox();
        readonly DataGridView grid = new DataGridView();
        readonly Label status = new Label();
        List<string> roots = new List<string>();
        List<Item> items = new List<Item>();
        bool busy;
        volatile bool stop;

        public MainForm(string[] args)
        {
            Text = "DotClean - Mac の「._」ファイルを一括削除";
            SuspendLayout();    // 画面の拡大率に合わせた調整を、部品を並べ終えてから行う
            Font = new Font("Yu Gothic UI", 10f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(860, 600);
            MinimumSize = new Size(640, 420);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            using (Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("DotClean.ico")) Icon = new Icon(icon);

            drop.Text = "ここにフォルダーをドロップ (複数可)\nサブフォルダーの中もすべて調べます";
            drop.TextAlign = ContentAlignment.MiddleCenter;
            drop.Dock = DockStyle.Fill;
            drop.BorderStyle = BorderStyle.FixedSingle;
            drop.BackColor = Color.FromArgb(238, 244, 252);
            drop.AutoEllipsis = true;

            SetupButton(browse, "フォルダーを選択...");
            SetupButton(delete, "削除");
            SetupButton(cancel, "中止");
            delete.Enabled = cancel.Enabled = false;
            dsStore.Text = ".DS_Store も対象にする";
            recycle.Text = "ごみ箱へ移動する (オフ = 完全に削除)";
            recycle.Checked = true;
            dsStore.AutoSize = recycle.AutoSize = true;
            dsStore.Margin = recycle.Margin = new Padding(12, 10, 3, 3);

            var options = Flow();
            options.Controls.AddRange(new Control[] { browse, dsStore, recycle });
            var actions = Flow();
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Controls.AddRange(new Control[] { delete, cancel });

            SetupGrid();
            status.AutoSize = false;
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.Text = "フォルダーを指定してください。検索しただけでは何も削除されません。";

            var table = new TableLayoutPanel();
            table.Dock = DockStyle.Fill;
            table.Padding = new Padding(10);
            table.ColumnCount = 1;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(drop, 0, 0);
            table.Controls.Add(options, 0, 1);
            table.Controls.Add(grid, 0, 2);
            table.Controls.Add(status, 0, 3);
            table.Controls.Add(actions, 0, 4);
            Controls.Add(table);
            ResumeLayout(false);
            PerformLayout();

            DragEnter += delegate(object s, DragEventArgs e)
            {
                e.Effect = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                // ドロップ元のエクスプローラーを待たせないよう、いったん戻ってから始める
                BeginInvoke((Action)delegate { SetRoots(paths); });
            };
            browse.Click += delegate
            {
                using (var d = new FolderBrowserDialog())
                {
                    d.Description = "調べるフォルダーを選んでください";
                    d.ShowNewFolderButton = false;
                    if (roots.Count > 0) d.SelectedPath = roots[0];
                    if (d.ShowDialog(this) == DialogResult.OK) SetRoots(new[] { d.SelectedPath });
                }
            };
            dsStore.CheckedChanged += delegate { if (roots.Count > 0) StartScan(); };
            cancel.Click += delegate { stop = true; cancel.Enabled = false; };
            delete.Click += delegate { StartDelete(); };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (busy) { stop = true; e.Cancel = true; status.Text = "中止しています。終わったらもう一度閉じてください。"; }
            };
            Shown += delegate { if (args.Length > 0) SetRoots(args); };
        }

        static void SetupButton(Button b, string text)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(10, 3, 10, 3);
        }

        static FlowLayoutPanel Flow()
        {
            var f = new FlowLayoutPanel();
            f.Dock = DockStyle.Fill;
            f.AutoSize = true;
            return f;
        }

        void SetupGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.VirtualMode = true;    // 何万件でも軽く表示する
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = SystemColors.Window;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            var c = new DataGridViewCheckBoxColumn();
            c.HeaderText = "削除";
            c.FillWeight = 9;
            grid.Columns.Add(c);
            AddColumn("ファイル名", 28);
            AddColumn("フォルダー", 46);
            AddColumn("サイズ", 12);
            AddColumn("種類", 22);
            grid.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;

            grid.CellValueNeeded += delegate(object s, DataGridViewCellValueEventArgs e)
            {
                if (e.RowIndex >= items.Count) return;
                Item it = items[e.RowIndex];
                switch (e.ColumnIndex)
                {
                    case 0: e.Value = it.Checked; break;
                    case 1: e.Value = it.Name; break;
                    case 2: e.Value = it.Folder; break;
                    case 3: e.Value = SizeText(it.Size); break;
                    case 4: e.Value = it.Kind; break;
                }
            };
            grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (busy || e.ColumnIndex != 0 || e.Button != MouseButtons.Left) return;
                if (e.RowIndex < 0)
                {
                    // 見出しのクリックで全件を切り替える
                    bool on = items.Exists(delegate(Item i) { return !i.Checked; });
                    foreach (Item i in items) i.Checked = on;
                }
                else items[e.RowIndex].Checked = !items[e.RowIndex].Checked;
                ShowSelection();
            };
            grid.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (busy || e.KeyCode != Keys.Space || grid.CurrentCell == null) return;
                bool on = !items[grid.CurrentCell.RowIndex].Checked;
                foreach (DataGridViewRow r in grid.SelectedRows) items[r.Index].Checked = on;
                e.Handled = true;
                ShowSelection();
            };
        }

        void AddColumn(string title, float weight)
        {
            var c = new DataGridViewTextBoxColumn();
            c.HeaderText = title;
            c.FillWeight = weight;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c);
        }

        static string SizeText(long n)
        {
            return n < 1024 ? n + " B" : n < 1048576 ? (n / 1024.0).ToString("0.0") + " KB" : (n / 1048576.0).ToString("0.0") + " MB";
        }

        void SetRoots(IEnumerable<string> paths)
        {
            if (busy) return;
            var dirs = new List<string>();
            foreach (string p in paths)
            {
                // "D:\" を引用符付きで渡されたとき末尾に残る " を除く
                string q = p.Trim('"');
                if (Directory.Exists(q)) dirs.Add(Path.GetFullPath(q));
            }
            if (dirs.Count == 0)
            {
                MessageBox.Show(this, "フォルダーを指定してください。", "DotClean", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            roots = dirs;
            drop.Text = "対象: " + string.Join("\n", dirs.ToArray());
            StartScan();
        }

        void SetBusy(bool on)
        {
            busy = on;
            if (on) stop = false;
            browse.Enabled = dsStore.Enabled = recycle.Enabled = !on;
            cancel.Enabled = on;
            if (on) delete.Enabled = false;
            UseWaitCursor = on;
        }

        void SetItems(List<Item> list)
        {
            items = list;
            grid.RowCount = list.Count;
            grid.Invalidate();
        }

        void ShowSelection()
        {
            int n = 0, unsure = 0;
            long size = 0;
            foreach (Item i in items)
            {
                if (i.Checked) { n++; size += i.Size; }
                if (!i.Genuine) unsure++;
            }
            delete.Enabled = n > 0 && !busy;
            delete.Text = n > 0 ? n.ToString("N0") + " 件を削除" : "削除";
            status.Text = items.Count == 0 ? "対象のファイルはありません。" :
                items.Count.ToString("N0") + " 件見つかりました。削除対象は " + n.ToString("N0") + " 件 (" + SizeText(size) + ")。" +
                (unsure > 0 ? "「要確認」" + unsure.ToString("N0") + " 件は未選択です。" : "");
            grid.InvalidateColumn(0);
        }

        // 処理を別スレッド (シェル API のため STA) で動かし、終わったら画面のスレッドで done を呼ぶ
        void Run(Action work, Action done)
        {
            SetBusy(true);
            var t = new Thread((ThreadStart)delegate
            {
                Exception error = null;
                try { work(); }
                catch (Exception ex) { error = ex; }
                BeginInvoke((Action)delegate
                {
                    SetBusy(false);
                    if (error == null) done();
                    else
                    {
                        ShowSelection();
                        MessageBox.Show(this, error.Message, "DotClean", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        void Report(string text)
        {
            BeginInvoke((Action)delegate { if (busy && !stop) status.Text = text; });
        }

        void StartScan()
        {
            SetItems(new List<Item>());
            status.Text = "検索しています...";
            var targets = new List<string>(roots);
            bool ds = dsStore.Checked;
            ScanResult r = null;
            Run(delegate
            {
                r = Core.Scan(targets, ds, delegate { return stop; }, delegate(int f, int n)
                {
                    Report("検索しています... フォルダー " + f.ToString("N0") + " 個 / 見つかったファイル " + n.ToString("N0") + " 件");
                });
            }, delegate
            {
                SetItems(r.Items);
                ShowSelection();
                if (stop) status.Text = "検索を中止しました (途中までの結果です)。" + status.Text;
                if (r.Errors.Count > 0) ShowProblems("開けなかったフォルダーがあります。", r.Errors);
            });
        }

        void StartDelete()
        {
            var targets = items.FindAll(delegate(Item i) { return i.Checked; });
            if (targets.Count == 0) return;
            bool bin = recycle.Checked;
            int permanent = targets.FindAll(delegate(Item i) { return !bin || !Core.HasRecycleBin(i.Path); }).Count;
            string message = targets.Count.ToString("N0") + " 件のファイルを" + (permanent == targets.Count ? "完全に削除" : "ごみ箱へ移動") + "します。";
            if (permanent > 0)
                message += "\n\n" + (bin ? "ごみ箱を使えない場所 (USB メモリやネットワークなど) にあるため、" + permanent.ToString("N0") + " 件は完全に削除されます。\n" : "") + "完全に削除したファイルは元に戻せません。";
            message += "\n\n続けますか?";
            if (MessageBox.Show(this, message, "削除の確認", MessageBoxButtons.OKCancel,
                permanent > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;

            status.Text = "削除しています...";
            IntPtr owner = Handle;
            DeleteResult r = null;
            List<Item> rest = null;
            var before = items;
            Run(delegate
            {
                r = Core.Delete(targets, bin, owner, delegate { return stop; }, delegate(int n)
                {
                    Report("削除しています... " + n.ToString("N0") + " / " + targets.Count.ToString("N0"));
                });
                rest = before.FindAll(delegate(Item i) { return !i.Checked || Core.Exists(i.Path); });
            }, delegate
            {
                SetItems(rest);
                ShowSelection();
                status.Text = (r.Aborted ? "中止しました。" : "完了しました。") + r.Deleted.ToString("N0") + " 件を削除しました。" +
                    (rest.Count > 0 ? "残り " + rest.Count.ToString("N0") + " 件。" : "");
                if (r.Failed.Count > 0) ShowProblems("削除できなかったファイルがあります。", r.Failed);
            });
        }

        void ShowProblems(string title, List<string> lines)
        {
            var sb = new StringBuilder(title + " (" + lines.Count.ToString("N0") + " 件)\n\n");
            for (int i = 0; i < lines.Count && i < 10; i++) sb.Append(lines[i]).Append('\n');
            if (lines.Count > 10) sb.Append("ほか ").Append((lines.Count - 10).ToString("N0")).Append(" 件");
            MessageBox.Show(this, sb.ToString(), "DotClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args));
        }
    }
}
