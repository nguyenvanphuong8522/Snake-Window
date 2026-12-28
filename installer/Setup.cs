using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// Bộ cài chạy bằng .NET Framework có sẵn trong Windows nên bấm là chạy, không cần cài gì trước.
// Biên dịch bằng csc của Windows (C# 5), xem build.ps1.
//
// Tham số: /silent  không hiện cửa sổ        /nostart   cài xong không mở
//          /uninstall  gỡ cài đặt            /purge     gỡ kèm xoá dữ liệu nuôi
//          /dir= /desktop= /key=  đổi chỗ cài, chỗ đặt shortcut, tên khoá gỡ cài đặt (để thử nghiệm)
namespace SnakeSetup
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            var setup = new Installer();
            bool silent = false, uninstall = false, purge = false, start = true;
            foreach (string a in args)
            {
                if (Is(a, "/silent")) silent = true;
                else if (Is(a, "/uninstall")) uninstall = true;
                else if (Is(a, "/purge")) purge = true;
                else if (Is(a, "/nostart")) start = false;
                else if (Starts(a, "/dir=")) setup.Dir = Path.GetFullPath(a.Substring(5));
                else if (Starts(a, "/desktop=")) setup.Desktop = Path.GetFullPath(a.Substring(9));
                else if (Starts(a, "/key=")) setup.Key = a.Substring(5);
            }

            if (!Installer.HasProgram) uninstall = true; // Uninstall.exe không mang theo con rắn nên chỉ biết gỡ

            if (silent)
            {
                try
                {
                    if (uninstall) setup.Uninstall(purge);
                    else { setup.Install(); if (start) setup.Start(); }
                    return 0;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e.Message);
                    // App tự gọi bộ cài và đã bị đóng: không cài được thì mở lại bản đang có, đừng để con vật biến mất.
                    if (start && !uninstall) try { setup.Start(); } catch (Exception) { }
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new SetupForm(setup, uninstall, start);
            Application.Run(form);
            return form.Failed ? 1 : 0;
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static bool Starts(string a, string b) { return a.StartsWith(b, StringComparison.OrdinalIgnoreCase); }
    }

    sealed class Installer
    {
        const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
        static readonly string[] DataFiles = { "save.json", "save.json.bak", "save.old.json", "save.edited.json" };

        // Chỗ này không cần quyền admin, và con vật ghi được file lưu ngay cạnh exe.
        public string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\SnakeWindow");
        public string Desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public string Key = "SnakeWindow";

        string Exe { get { return Path.Combine(Dir, "Snake.exe"); } }
        string Uninstaller { get { return Path.Combine(Dir, "Uninstall.exe"); } }
        public const string AppName = "Nuôi rắn";
        string Shortcut { get { return Path.Combine(Desktop, AppName + ".lnk"); } }
        string OldShortcut { get { return Path.Combine(Desktop, "Snake Window.lnk"); } } // tên cho tới bản 1.5
        /// <summary>Bộ cài thì có con rắn nén bên trong, Uninstall.exe thì không.</summary>
        public static bool HasProgram { get { return Assembly.GetExecutingAssembly().GetManifestResourceInfo("Snake.exe.gz") != null; } }
        static string Self { get { return Assembly.GetExecutingAssembly().Location; } }

        public static string NewVersion { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        /// <summary>Phiên bản đang cài, null nếu chưa cài.</summary>
        public string OldVersion
        {
            get
            {
                if (!File.Exists(Exe)) return null;
                var v = FileVersionInfo.GetVersionInfo(Exe);
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
            }
        }

        public void Install()
        {
            Directory.CreateDirectory(Dir);

            // Giải nén trước khi đụng tới bản cũ: đĩa đầy hay file hỏng thì bản cũ vẫn còn nguyên.
            string fresh = Exe + ".new", old = Exe + ".old";
            try
            {
                using (var from = new GZipStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("Snake.exe.gz"), CompressionMode.Decompress))
                using (var to = File.Create(fresh)) from.CopyTo(to, 1 << 20);
            }
            catch { File.Delete(fresh); throw; } // đĩa đầy thì đừng để lại file dở

            string portable = CloseRunning();
            ImportData(portable);

            try
            {
                Retry(() => File.Delete(old));
                if (File.Exists(Exe)) Retry(() => File.Move(Exe, old));
                Retry(() => File.Move(fresh, Exe));
            }
            catch
            {
                File.Delete(fresh);
                if (File.Exists(old) && !File.Exists(Exe)) File.Move(old, Exe);
                throw;
            }
            Retry(() => File.Delete(old));

            Retry(() =>
            {
                using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("Uninstall.exe"))
                using (var to = File.Create(Uninstaller)) from.CopyTo(to);
            });
            Directory.CreateDirectory(Desktop);
            ShellLink.Create(Shortcut, Exe, Dir, "Con vật nuôi bò trên màn hình");
            ShellLink.Remove(OldShortcut);
            Register();
        }

        public void Start()
        {
            Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Dir, UseShellExecute = true });
        }

        public void Uninstall(bool purge)
        {
            CloseRunning();
            Retry(() => File.Delete(Exe));
            ShellLink.Remove(Shortcut);
            ShellLink.Remove(OldShortcut);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallRoot + Key, false);
            if (purge)
            {
                foreach (string f in DataFiles) File.Delete(Path.Combine(Dir, f));
                foreach (string f in Directory.GetFiles(Dir, "save.20*.json")) File.Delete(f); // những con đã cất đi khi đổi tài khoản
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Snake\Growth", true)) // xem Seal.cs
                    if (k != null) k.DeleteValue(Dir.TrimEnd('\\', '/').ToLowerInvariant(), false);
            }

            // File đang chạy không tự xoá được: nhờ cmd xoá sau khi thoát. rmdir chỉ xoá thư mục rỗng nên dữ liệu giữ lại vẫn an toàn.
            if (SamePath(Self, Uninstaller))
                Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 3 127.0.0.1 >nul & del \"" + Uninstaller + "\" & rmdir \"" + Dir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            else
            {
                File.Delete(Uninstaller);
                if (Directory.Exists(Dir) && Directory.GetFileSystemEntries(Dir).Length == 0) Directory.Delete(Dir);
            }
        }

        // ------------------------------------------------------------------ dữ liệu cũ

        /// <summary>Lần cài đầu tiên thì mang theo con vật từ bản chạy rời. Đã có dữ liệu ở chỗ cài thì không bao giờ ghi đè.</summary>
        void ImportData(string portable)
        {
            foreach (string f in DataFiles) if (File.Exists(Path.Combine(Dir, f))) return;
            foreach (string from in new[] { portable, Path.GetDirectoryName(Self) })
            {
                if (from == null || !HasData(from)) continue;
                foreach (string f in DataFiles)
                    if (File.Exists(Path.Combine(from, f))) File.Copy(Path.Combine(from, f), Path.Combine(Dir, f), false);
                return;
            }
        }

        static bool HasData(string dir)
        {
            try
            {
                string f = Path.Combine(dir, DataFiles[0]);
                return File.Exists(f) && File.ReadAllText(f).Contains("\"Hours\"");
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // ------------------------------------------------------------------ đóng bản đang chạy

        /// <summary>Đóng con vật đang chạy để nó kịp lưu. Trả về thư mục của bản chạy rời nếu có.</summary>
        string CloseRunning()
        {
            string portable = null;
            foreach (var p in Process.GetProcessesByName("Snake"))
                using (p)
                {
                    string path;
                    try { path = p.MainModule.FileName; }
                    catch (Exception) { continue; } // của người dùng khác, hoặc vừa thoát
                    // Chương trình khác cũng có thể tên Snake: chỉ nhận đúng bản đã cài hoặc bản rời có file lưu bên cạnh.
                    string dir = Path.GetDirectoryName(path);
                    bool installed = SamePath(path, Exe);
                    if (!installed && !HasData(dir)) continue;

                    int id = p.Id;
                    EnumWindows((h, l) =>
                    {
                        int owner;
                        GetWindowThreadProcessId(h, out owner);
                        var title = new StringBuilder(16);
                        if (owner == id && GetWindowText(h, title, 16) > 0 && title.ToString() == "Snake") PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
                        return true;
                    }, IntPtr.Zero);
                    if (!p.WaitForExit(8000)) { p.Kill(); p.WaitForExit(5000); } // nó vẫn tự lưu mỗi phút
                    if (!installed) portable = dir;
                }
            return portable;
        }

        /// <summary>Trình diệt virus hay giữ file thêm một lát sau khi chương trình thoát.</summary>
        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (IOException) { if (i == 20) throw; }
                catch (UnauthorizedAccessException) { if (i == 20) throw; }
                Thread.Sleep(250);
            }
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Hiện trong Settings > Apps để gỡ được như mọi chương trình khác.</summary>
        void Register()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallRoot + Key))
            {
                string remove = "\"" + Uninstaller + "\" /uninstall";
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", NewVersion);
                k.SetValue("Publisher", AppName);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", remove);
                k.SetValue("QuietUninstallString", remove + " /silent");
                k.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + new FileInfo(Uninstaller).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    }

    sealed class SetupForm : Form
    {
        readonly Installer _setup;
        readonly bool _uninstall, _start;
        readonly Label _text;
        readonly CheckBox _check;
        readonly Button _go, _cancel;
        readonly ProgressBar _bar;
        bool _busy, _done;
        public bool Failed;

        public SetupForm(Installer setup, bool uninstall, bool start)
        {
            _setup = setup;
            _uninstall = uninstall;
            _start = start;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.White;
            ClientSize = new Size(440, 218);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = (uninstall ? "Gỡ " : "Cài đặt ") + Installer.AppName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var picture = new PictureBox { Bounds = new Rectangle(20, 22, 64, 64), SizeMode = PictureBoxSizeMode.Zoom };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            using (var icon = new Icon(s, 64, 64)) picture.Image = icon.ToBitmap();
            var title = new Label { Bounds = new Rectangle(98, 18, 326, 30), Font = new Font("Segoe UI Semibold", 13f), Text = Installer.AppName + " " + Installer.NewVersion };
            _text = new Label { Bounds = new Rectangle(99, 50, 325, 64) };
            _check = new CheckBox { Bounds = new Rectangle(102, 118, 322, 24) };
            _bar = new ProgressBar { Bounds = new Rectangle(102, 122, 318, 14), Style = ProgressBarStyle.Marquee, Visible = false };

            var foot = new Panel { Bounds = new Rectangle(0, 162, 440, 56), BackColor = Color.FromArgb(243, 243, 243) };
            _go = new Button { Bounds = new Rectangle(218, 12, 102, 32), UseVisualStyleBackColor = true };
            _cancel = new Button { Bounds = new Rectangle(328, 12, 94, 32), Text = "Hủy", UseVisualStyleBackColor = true };
            foot.Controls.Add(_go);
            foot.Controls.Add(_cancel);
            Controls.AddRange(new Control[] { picture, title, _text, _check, _bar, foot });
            AcceptButton = _go;
            CancelButton = _cancel;
            _go.Click += Go;
            _cancel.Click += (s, e) => Close();

            string old = setup.OldVersion;
            if (uninstall)
            {
                title.Text = "Gỡ " + Installer.AppName;
                _text.Text = "Chương trình và shortcut trên desktop sẽ bị xóa.\nDữ liệu nuôi được giữ lại cho lần cài sau.";
                _check.Text = "Xóa luôn dữ liệu nuôi (tuổi, màu, số rắn)";
                _go.Text = "Gỡ cài đặt";
            }
            else
            {
                _text.Text = old == null
                    ? "Chưa có bản nào trên máy.\nBấm Cài đặt để cài và tạo shortcut trên desktop."
                    : "Đang có bản " + old + ". Bản cũ sẽ được gỡ và thay bằng bản " + Installer.NewVersion + ".\nCả đàn rắn vẫn giữ nguyên.";
                _check.Text = "Mở ngay sau khi cài";
                _check.Checked = start;
                _go.Text = old == null ? "Cài đặt" : "Cập nhật";
            }
            ResumeLayout(true);
        }

        async void Go(object sender, EventArgs e)
        {
            if (_done) { Close(); return; }
            bool check = _check.Checked;
            _busy = true;
            _go.Enabled = _cancel.Enabled = _check.Visible = false;
            _bar.Visible = true;
            _text.Text = _uninstall ? "Đang gỡ..." : "Đang cài đặt...";
            string error = null;
            try
            {
                await Task.Run(() => { if (_uninstall) _setup.Uninstall(check); else _setup.Install(); });
                if (!_uninstall && check) _setup.Start();
            }
            catch (Exception x) { error = x.Message; }

            _busy = false;
            _bar.Visible = false;
            _go.Enabled = _cancel.Enabled = true;
            Failed = error != null;
            if (Failed)
            {
                _text.Text = "Chưa làm được: " + error;
                _go.Text = "Thử lại";
                _check.Visible = true;
                return;
            }
            _done = true;
            _cancel.Visible = false;
            _go.Left = _cancel.Right - _go.Width;
            _go.Text = "Xong";
            _text.Text = !_uninstall ? "Đã cài xong. Shortcut \"" + Installer.AppName + "\" nằm trên desktop."
                : check ? "Đã gỡ xong, kể cả dữ liệu nuôi." : "Đã gỡ xong. Dữ liệu nuôi vẫn được giữ lại.";
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy) e.Cancel = true; // đang thay file thì không cho đóng giữa chừng
            base.OnFormClosing(e);
        }
    }

    /// <summary>Tạo shortcut qua IShellLinkW, vì WScript.Shell làm hỏng đường dẫn có dấu tiếng Việt.</summary>
    static class ShellLink
    {
        public static void Create(string path, string target, string folder, string description)
        {
            var link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(folder);
                link.SetDescription(description);
                link.SetIconLocation(target, 0);
                ((IPersistFile)link).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
            SHChangeNotify(0x2, 0x5, path, IntPtr.Zero); // để desktop hiện ngay
        }

        public static void Remove(string path)
        {
            if (!File.Exists(path)) return;
            File.Delete(path);
            SHChangeNotify(0x4, 0x5, path, IntPtr.Zero);
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern void SHChangeNotify(int e, int flags, string a, IntPtr b);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, int flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr window, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
