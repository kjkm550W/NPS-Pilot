using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NPS Pilot Setup")]
[assembly: AssemblyProduct("NPS Pilot")]
[assembly: AssemblyCompany("宇梦科技")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace NpsPilot.Setup
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SetupForm());
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "NpsPilotSetup.log"),
                        DateTime.Now + "\r\n" + ex);
                }
                catch { }
                MessageBox.Show(ex.ToString(), "NPS Pilot Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private const string AppName = "NPS Pilot";
        private const string AppVersion = "1.5.0";
        private const string PayloadResource = "payload.zip";
        private string _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NPS Pilot");
        private readonly TextBox _pathBox;
        private readonly Button _browse;
        private bool _upgrading;
        private readonly Label _status;
        private readonly ProgressBar _progress;
        private readonly Button _install;
        private readonly Button _cancel;
        private readonly CheckBox _desktop;
        private readonly CheckBox _startMenu;
        private readonly CheckBox _launch;
        private readonly Label _runtime;
        private bool _working;

        public SetupForm()
        {
            var installedDir = FindInstalledDirectory();
            if (!string.IsNullOrWhiteSpace(installedDir))
            {
                _installDir = installedDir;
                _upgrading = true;
            }

            Text = AppName + " 安装程序";
            ClientSize = new Size(640, 430);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(244, 247, 252);
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel header = new Panel();
            header.BackColor = Color.FromArgb(10, 19, 36);
            header.Dock = DockStyle.Top;
            header.Height = 104;
            Controls.Add(header);

            Label logo = new Label();
            logo.Text = "N";
            logo.Font = new Font("Segoe UI", 27f, FontStyle.Bold);
            logo.ForeColor = Color.White;
            logo.BackColor = Color.FromArgb(37, 99, 235);
            logo.TextAlign = ContentAlignment.MiddleCenter;
            logo.SetBounds(24, 24, 56, 56);
            header.Controls.Add(logo);

            Label title = new Label();
            title.Text = "NPS Pilot";
            title.Font = new Font("Microsoft YaHei UI", 19f, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.SetBounds(94, 22, 300, 34);
            header.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.Text = "Windows 内网穿透客户端  ·  宇梦科技  ·  v" + AppVersion;
            subtitle.Font = new Font("Microsoft YaHei UI", 9f);
            subtitle.ForeColor = Color.FromArgb(155, 180, 210);
            subtitle.SetBounds(96, 58, 420, 24);
            header.Controls.Add(subtitle);

            Label intro = new Label();
            intro.Text = _upgrading
                ? "检测到已安装的 NPS Pilot，将直接在原目录升级，安装位置保持不变。"
                : "选择安装位置，安装过程需要管理员权限。";
            intro.ForeColor = Color.FromArgb(59, 74, 99);
            intro.SetBounds(28, 122, 560, 24);
            Controls.Add(intro);

            Label pathLabel = new Label();
            pathLabel.Text = "安装位置";
            pathLabel.ForeColor = Color.FromArgb(100, 116, 139);
            pathLabel.SetBounds(28, 156, 80, 22);
            Controls.Add(pathLabel);

            _pathBox = new TextBox();
            _pathBox.Text = _installDir;
            _pathBox.BackColor = Color.White;
            _pathBox.SetBounds(28, 180, 470, 28);
            if (_upgrading) _pathBox.ReadOnly = true;
            Controls.Add(_pathBox);

            _browse = new Button();
            _browse.Text = "浏览…";
            _browse.SetBounds(506, 179, 106, 30);
            _browse.Enabled = !_upgrading;
            _browse.Click += BrowseInstallDir;
            Controls.Add(_browse);

            _runtime = new Label();
            _runtime.SetBounds(28, 218, 584, 24);
            Controls.Add(_runtime);

            _desktop = new CheckBox();
            _desktop.Text = "创建桌面快捷方式";
            _desktop.Checked = true;
            _desktop.SetBounds(28, 250, 190, 24);
            Controls.Add(_desktop);

            _startMenu = new CheckBox();
            _startMenu.Text = "创建开始菜单快捷方式";
            _startMenu.Checked = true;
            _startMenu.SetBounds(220, 250, 190, 24);
            Controls.Add(_startMenu);

            _launch = new CheckBox();
            _launch.Text = "安装完成后启动";
            _launch.Checked = true;
            _launch.SetBounds(410, 250, 170, 24);
            Controls.Add(_launch);

            _progress = new ProgressBar();
            _progress.SetBounds(28, 292, 584, 8);
            _progress.Style = ProgressBarStyle.Continuous;
            Controls.Add(_progress);

            _status = new Label();
            _status.Text = "准备就绪。";
            _status.ForeColor = Color.FromArgb(100, 116, 139);
            _status.SetBounds(28, 308, 584, 40);
            Controls.Add(_status);

            _install = new Button();
            _install.Text = "安装";
            _install.SetBounds(432, 366, 86, 34);
            _install.BackColor = Color.FromArgb(37, 99, 235);
            _install.ForeColor = Color.White;
            _install.FlatStyle = FlatStyle.Flat;
            _install.FlatAppearance.BorderSize = 0;
            _install.Click += InstallClick;
            Controls.Add(_install);

            _cancel = new Button();
            _cancel.Text = "取消";
            _cancel.SetBounds(526, 366, 86, 34);
            _cancel.Click += delegate { if (!_working) Close(); };
            Controls.Add(_cancel);

            UpdateRuntimeStatus();
        }

        private static string FindInstalledDirectory()
        {
            const string uninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NpsPilot";
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = baseKey.OpenSubKey(uninstallKey))
                    {
                        var value = key == null ? null : key.GetValue("InstallLocation") as string;
                        if (string.IsNullOrWhiteSpace(value)) continue;
                        var path = Path.GetFullPath(value);
                        if (Directory.Exists(path) && File.Exists(Path.Combine(path, "NpsPilot.exe")))
                            return path;
                    }
                }
                catch
                {
                    // Try the other registry view.
                }
            }
            return null;
        }

        private void BrowseInstallDir(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择 NPS Pilot 安装位置";
                dialog.SelectedPath = _pathBox.Text;
                dialog.ShowNewFolderButton = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    _pathBox.Text = dialog.SelectedPath;
            }
        }

        private void ApplyInstallDir()
        {
            var text = _pathBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("安装位置不能为空。");
            _installDir = Path.GetFullPath(text);
            var root = Path.GetPathRoot(_installDir);
            var normalizedRoot = root == null ? "" : root.TrimEnd('\\');
            if (string.Equals(normalizedRoot, _installDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("不能直接安装到磁盘根目录，请选择子文件夹。");
            _pathBox.Text = _installDir;
        }

        private bool HasDotNet8Desktop()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(root)) return false;
            return Directory.GetDirectories(root)
                .Select(Path.GetFileName)
                .Any(name => name != null && name.StartsWith("8.", StringComparison.Ordinal));
        }

        private void UpdateRuntimeStatus()
        {
            if (HasDotNet8Desktop())
            {
                _runtime.Text = "● 已检测到 .NET 8 Desktop Runtime";
                _runtime.ForeColor = Color.FromArgb(4, 120, 87);
            }
            else
            {
                _runtime.Text = "● 未检测到 .NET 8 Desktop Runtime（安装后需先安装，否则程序无法启动）";
                _runtime.ForeColor = Color.FromArgb(185, 28, 28);
            }
        }

        private void InstallClick(object sender, EventArgs e)
        {
            if (_working) return;
            try
            {
                ApplyInstallDir();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "安装位置无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!HasDotNet8Desktop())
            {
                DialogResult answer = MessageBox.Show(this,
                    "未检测到 .NET 8 Desktop Runtime。\nNPS Pilot 必须安装该运行时才能启动。\n\n是否现在打开微软官方下载页面？",
                    "缺少 .NET 8 Desktop Runtime", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes)
                    Process.Start("https://dotnet.microsoft.com/download/dotnet/8.0");
                return;
            }

            _working = true;
            _install.Enabled = false;
            _cancel.Enabled = false;
            _desktop.Enabled = false;
            _startMenu.Enabled = false;
            _launch.Enabled = false;
            _pathBox.Enabled = false;
            _progress.Value = 0;

            try
            {
                SetStatus("正在关闭已运行的客户端…", Color.FromArgb(100, 116, 139));
                KillProcess("NpsPilot");
                StopNpcService();
                KillProcess("npc");
                System.Threading.Thread.Sleep(500);

                if (Directory.Exists(_installDir))
                {
                    SetStatus("正在清理旧版本文件…", Color.FromArgb(100, 116, 139));
                    Directory.Delete(_installDir, true);
                }
                Directory.CreateDirectory(_installDir);

                SetStatus("正在释放应用文件…", Color.FromArgb(100, 116, 139));
                ExtractPayload();

                SetStatus("正在创建快捷方式…", Color.FromArgb(100, 116, 139));
                CreateShortcuts();

                SetStatus("正在注册卸载信息…", Color.FromArgb(100, 116, 139));
                WriteUninstaller();

                _progress.Value = 100;
                SetStatus("安装完成。", Color.FromArgb(4, 120, 87));
                if (_launch.Checked)
                    Process.Start(Path.Combine(_installDir, "NpsPilot.exe"));

                MessageBox.Show(this, "NPS Pilot 已安装完成。", "安装完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                _working = false;
                _install.Enabled = true;
                _cancel.Enabled = true;
                SetStatus("安装失败：" + ex.Message, Color.FromArgb(185, 28, 28));
                MessageBox.Show(this, "安装失败：\n" + ex.Message, "NPS Pilot 安装程序",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SetStatus(string text, Color color)
        {
            _status.Text = text;
            _status.ForeColor = color;
            Application.DoEvents();
        }

        private static void KillProcess(string name)
        {
            foreach (Process process in Process.GetProcessesByName(name))
            {
                try { process.Kill(); process.WaitForExit(3000); } catch { }
                finally { process.Dispose(); }
            }
        }

        private static void StopNpcService()
        {
            try
            {
                using (Process stop = Process.Start(new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = "stop Npc",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    if (stop != null) stop.WaitForExit(8000);
                }
                using (Process delete = Process.Start(new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = "delete Npc",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    if (delete != null) delete.WaitForExit(5000);
                }
            }
            catch { }
        }

        private void ExtractPayload()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource))
            {
                if (stream == null) throw new InvalidOperationException("安装包缺少应用数据。");
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    int total = Math.Max(1, archive.Entries.Count);
                    int current = 0;
                    string root = Path.GetFullPath(_installDir) + Path.DirectorySeparatorChar;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string target = Path.GetFullPath(Path.Combine(_installDir, entry.FullName));
                        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(target);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            entry.ExtractToFile(target, true);
                        }
                        current++;
                        _progress.Value = Math.Min(95, (int)(current * 95L / total));
                        if (current % 8 == 0) Application.DoEvents();
                    }
                }
            }
        }

        private void CreateShortcuts()
        {
            string exe = Path.Combine(_installDir, "NpsPilot.exe");
            if (_desktop.Checked)
                CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "NPS Pilot.lnk"), exe);
            if (_startMenu.Checked)
            {
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                CreateShortcut(Path.Combine(programs, "NPS Pilot.lnk"), exe);
            }
        }

        private void CreateShortcut(string path, string target)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { path });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut,
                    new object[] { _installDir });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut,
                    new object[] { target });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut,
                    new object[] { AppName });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            }
            finally
            {
                if (Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
            }
        }

        private void WriteUninstaller()
        {
            const string uninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NpsPilot";
            string uninstall = Path.Combine(_installDir, "uninstall.cmd");
            string powershellPath = _installDir.Replace("'", "''");
            string script =
                "@echo off\r\n" +
                "net session >nul 2>&1\r\n" +
                "if errorlevel 1 (\r\n" +
                "  powershell -NoProfile -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"\r\n" +
                "  exit /b\r\n" +
                ")\r\n" +
                "taskkill /IM NpsPilot.exe /F >nul 2>&1\r\n" +
                "taskkill /IM npc.exe /F >nul 2>&1\r\n" +
                "sc stop Npc >nul 2>&1\r\n" +
                "sc delete Npc >nul 2>&1\r\n" +
                "reg delete \"HKLM\\" + uninstallKey + "\" /f >nul 2>&1\r\n" +
                "del /f /q \"%PUBLIC%\\Desktop\\NPS Pilot.lnk\" >nul 2>&1\r\n" +
                "del /f /q \"%PROGRAMDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\NPS Pilot.lnk\" >nul 2>&1\r\n" +
                "cd /d \"%TEMP%\"\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -Command \"Start-Sleep -Seconds 1; Remove-Item -LiteralPath '" + powershellPath + "' -Recurse -Force -ErrorAction SilentlyContinue\"\r\n" +
                "exit /b 0\r\n";
            File.WriteAllText(uninstall, script, Encoding.Default);

            using (RegistryKey key = Registry.LocalMachine.CreateSubKey(uninstallKey))
            {
                if (key == null) throw new InvalidOperationException("无法写入卸载注册表。");
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", AppVersion);
                key.SetValue("Publisher", "宇梦科技");
                key.SetValue("InstallLocation", _installDir);
                key.SetValue("DisplayIcon", Path.Combine(_installDir, "NpsPilot.exe"));
                key.SetValue("UninstallString", "\"" + uninstall + "\"");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }
    }
}
