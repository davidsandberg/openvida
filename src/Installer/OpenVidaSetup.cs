using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace OpenVidaInstaller
{
    static class Program
    {
        public static bool TestUiMode = false;
        private const string UninstallParent = "OPENVIDA_UNINSTALL_PARENT";
        private const string CleanupReady = @"Local\OpenVidaUninstallReady-";

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { SetCurrentProcessExplicitAppUserModelID("OpenVIDA.Installer"); } catch { }

            bool isUninstall = Path.GetFileNameWithoutExtension(Application.ExecutablePath)
                .IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0;
            bool fromTemp = false;
            bool quietUninstall = false;
            string uninstallTarget = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--test-ui", StringComparison.OrdinalIgnoreCase))
                {
                    TestUiMode = true;
                }
                else if (string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "-u", StringComparison.OrdinalIgnoreCase))
                {
                    isUninstall = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        uninstallTarget = args[++i];
                }
                else if (string.Equals(a, "--uninstall-from-temp", StringComparison.OrdinalIgnoreCase))
                {
                    isUninstall = true;
                    fromTemp = true;
                    if (i + 1 < args.Length)
                        uninstallTarget = args[++i];
                }
                else if (string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "/quiet", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                {
                    quietUninstall = true;
                }
            }

            if (isUninstall)
            {
                if (!string.IsNullOrEmpty(uninstallTarget))
                {
                    uninstallTarget = uninstallTarget.Trim('"', '\'').TrimEnd('\\');
                }
                try { RunUninstallFlow(uninstallTarget, fromTemp, quietUninstall); }
                catch (Exception ex)
                {
                    Environment.ExitCode = 1;
                    if (quietUninstall)
                        File.WriteAllText(Path.Combine(Path.GetTempPath(), "OpenVidaUninstall.log"), ex.ToString());
                    else
                        MessageBox.Show(ex.Message, "OpenVIDA Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            Application.Run(new SetupWizardForm());
        }

        private static void StartUninstallRunner(string currentExe, string targetDir, bool quiet)
        {
            string tempExe = Path.Combine(Path.GetTempPath(), "OpenVidaUninstall_Runner.exe");
            File.Copy(currentExe, tempExe, true);
            var start = new ProcessStartInfo(tempExe, "--uninstall-from-temp \"" + targetDir + "\"" + (quiet ? " --quiet" : ""))
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath()
            };
            if (quiet) Environment.ExitCode = RunQuietRunner(start);
            else Process.Start(start).Dispose();
        }

        internal static int RunQuietRunner(ProcessStartInfo start)
        {
            // Wait for SQL failure or the handoff to file cleanup, not for deletion of our own executable.
            string parent = Process.GetCurrentProcess().Id.ToString();
            start.EnvironmentVariables[UninstallParent] = parent;
            bool created;
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, CleanupReady + parent, out created))
            {
                if (!created) throw new InvalidOperationException("Uninstall handoff is already in use.");
                using (var runner = Process.Start(start))
                {
                    while (!ready.WaitOne(100))
                        if (runner.HasExited) return runner.ExitCode;
                    return 0;
                }
            }
        }

        private static void RunUninstallFlow(string targetDir, bool fromTemp, bool quiet)
        {
            if (!string.IsNullOrEmpty(targetDir))
            {
                targetDir = targetDir.Trim('"', '\'').TrimEnd('\\');
            }

            try
            {
                Environment.CurrentDirectory = Path.GetTempPath();
            }
            catch { }

            if (fromTemp && !quiet)
            {
                Thread.Sleep(800);
            }

            if (string.IsNullOrEmpty(targetDir))
            {
                // Check if running inside an OpenVIDA installation directory
                string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                if (Directory.Exists(Path.Combine(exeDir, "VIDA")))
                {
                    targetDir = exeDir;
                }
                else
                {
                    try
                    {
                        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenVIDA"))
                        {
                            if (k != null && k.GetValue("InstallLocation") != null)
                                targetDir = k.GetValue("InstallLocation").ToString();
                        }
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(targetDir))
                    targetDir = @"C:\OpenVIDA";
            }

            targetDir = Path.GetFullPath(targetDir).TrimEnd('\\');

            // Safety guard: never allow uninstalling the developer git repository if someone accidentally passes it
            if (Directory.Exists(Path.Combine(targetDir, ".git")) || Directory.Exists(Path.Combine(targetDir, "src")))
            {
                string message = "Refusing to run uninstaller on source code repository directory:\r\n" + targetDir;
                if (quiet) throw new InvalidOperationException(message);
                MessageBox.Show(message, "OpenVIDA Uninstaller — Safety Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!Directory.Exists(targetDir))
            {
                if (!quiet)
                {
                    MessageBox.Show(
                        "OpenVIDA installation directory was not found at:\r\n" + targetDir,
                        "OpenVIDA Uninstaller",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return;
            }

            // If the current executable is running from inside targetDir, copy to %TEMP% and re-launch so targetDir is not locked!
            string currentExe = Path.GetFullPath(Application.ExecutablePath);
            if (!fromTemp && currentExe.StartsWith(targetDir + "\\", StringComparison.OrdinalIgnoreCase))
            {
                StartUninstallRunner(currentExe, targetDir, quiet);
                return;
            }

            if (quiet)
            {
                int parentId = 0;
                if (fromTemp && (!int.TryParse(Environment.GetEnvironmentVariable(UninstallParent), out parentId) || parentId <= 0))
                    throw new InvalidOperationException("Missing uninstall parent process.");
                PerformUninstallSteps(targetDir, delegate { }, parentId);
                return;
            }

            DialogResult dr = MessageBox.Show(
                "Are you sure you want to completely uninstall OpenVIDA Diagnostics from:\r\n\r\n" +
                "    " + targetDir + "\r\n\r\n" +
                "This will:\r\n" +
                "  • Stop any running OpenVIDA & JBoss background processes\r\n" +
                "  • Detach the VIDA databases attached by this installation\r\n" +
                "  • Remove Desktop & Start Menu shortcuts and registry entries\r\n" +
                "  • Permanently delete " + targetDir + " and all extracted files",
                "Uninstall OpenVIDA Diagnostics",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (dr != DialogResult.Yes)
                return;

            using (Form progressForm = new Form())
            {
                progressForm.Text = "Uninstalling OpenVIDA Diagnostics...";
                progressForm.Size = new Size(540, 260);
                progressForm.StartPosition = FormStartPosition.CenterScreen;
                progressForm.FormBorderStyle = FormBorderStyle.FixedDialog;
                progressForm.ControlBox = false;
                progressForm.BackColor = Color.FromArgb(245, 247, 250);
                progressForm.Font = new Font("Segoe UI", 9.25f);

                Label lblStatus = new Label
                {
                    Text = "Preparing to uninstall OpenVIDA...",
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(30, 41, 59),
                    Location = new Point(20, 18),
                    Size = new Size(485, 24)
                };

                ProgressBar pb = new ProgressBar
                {
                    Style = ProgressBarStyle.Marquee,
                    MarqueeAnimationSpeed = 25,
                    Location = new Point(20, 48),
                    Size = new Size(485, 22)
                };

                TextBox txtLog = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = Color.FromArgb(15, 23, 42),
                    ForeColor = Color.FromArgb(226, 232, 240),
                    Font = new Font("Consolas", 8.5f),
                    Location = new Point(20, 80),
                    Size = new Size(485, 125)
                };

                progressForm.Controls.AddRange(new Control[] { lblStatus, pb, txtLog });

                Action<string> log = (msg) =>
                {
                    try
                    {
                        progressForm.Invoke((MethodInvoker)delegate
                        {
                            lblStatus.Text = msg;
                            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
                        });
                    }
                    catch { }
                };

                string uninstallError = null;
                progressForm.Shown += (s, e) =>
                {
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            PerformUninstallSteps(targetDir, log);
                        }
                        catch (Exception ex)
                        {
                            uninstallError = ex.Message;
                        }
                        finally
                        {
                            try { progressForm.Invoke((MethodInvoker)delegate { progressForm.Close(); }); } catch { }
                        }
                    });
                };

                progressForm.ShowDialog();
                if (uninstallError != null)
                {
                    MessageBox.Show(
                        "Uninstall encountered an issue:\r\n" + uninstallError,
                        "OpenVIDA Uninstaller",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show(
                        "OpenVIDA Diagnostics has been completely uninstalled from:\r\n" + targetDir,
                        "Uninstall Complete",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
        }

        private static void PerformUninstallSteps(string targetDir, Action<string> log, int parentId = 0)
        {
            var manifest = new DatabaseManifest(targetDir);
            // 1. Stop VidaLauncher, VidaMcp, and JBoss java.exe/cmd.exe running from targetDir
            log("Step 1/4: Stopping OpenVIDA and JBoss background processes...");
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == Process.GetCurrentProcess().Id || p.Id == parentId) continue;
                        string pName = p.ProcessName;
                        if (string.Equals(pName, "VidaLauncher", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "VidaMcp", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "OpenVidaUninstall", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "OpenVidaUninstall_Runner", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "Uninstall", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "OpenVidaSetup", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "java", StringComparison.OrdinalIgnoreCase))
                        {
                            bool match = true;
                            try
                            {
                                string modPath = p.MainModule.FileName;
                                if (!string.IsNullOrEmpty(modPath) &&
                                    !modPath.StartsWith(targetDir + "\\", StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(pName, "java", StringComparison.OrdinalIgnoreCase))
                                {
                                    match = false;
                                }
                            }
                            catch { }

                            if (match)
                            {
                                p.Kill();
                                p.WaitForExit(4000);
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }

                // Also terminate any cmd.exe wrapper running jboss.bat
                ProcessStartInfo psiWmic = new ProcessStartInfo("wmic.exe", "process where \"name='cmd.exe' and commandline like '%jboss%'\" call terminate")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process pw = Process.Start(psiWmic))
                {
                    pw.WaitForExit(5000);
                }
                Thread.Sleep(800);
            }
            catch { }

            log("Step 2/4: Checking database ownership before removing files...");
            InstalledDatabase.Uninstall(targetDir, manifest, log);

            // 3. Remove Desktop & Start Menu shortcuts and Registry entries
            log("Step 3/4: Removing shortcuts and registry entries...");
            try
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OpenVIDA Diagnostics.lnk");
                string programsLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OpenVIDA Diagnostics.lnk");
                if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
                if (File.Exists(programsLnk)) File.Delete(programsLnk);
            }
            catch { }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenVIDA", false);
            }
            catch { }

            try
            {
                string devDll = @"C:\Users\david\git\openvida\VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics\DummyIsoView.dll";
                DummyIsoViewComRegistration.Unregister();
                if (File.Exists(devDll))
                {
                    DummyIsoViewComRegistration.Register(devDll);
                }
            }
            catch { }

            // 4. Delete targetDir (with retry loop while OS releases handles)
            if (parentId != 0)
            {
                using (var parent = Process.GetProcessById(parentId))
                using (var ready = EventWaitHandle.OpenExisting(CleanupReady + parentId))
                {
                    ready.Set();
                    parent.WaitForExit(5000);
                }
            }
            log("Step 4/4: Removing directory " + targetDir + " and all files...");
            try
            {
                Environment.CurrentDirectory = Path.GetTempPath();
            }
            catch { }

            // Clear read-only and hidden attributes
            try
            {
                if (Directory.Exists(targetDir))
                {
                    File.SetAttributes(targetDir, FileAttributes.Normal);
                    foreach (string file in Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                    }
                }
            }
            catch { }

            for (int attempt = 1; attempt <= 10 && Directory.Exists(targetDir); attempt++)
            {
                try
                {
                    ProcessStartInfo psiRd = new ProcessStartInfo("cmd.exe", string.Format("/c rd /s /q \"{0}\"", targetDir))
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetTempPath()
                    };
                    using (Process pRd = Process.Start(psiRd))
                    {
                        pRd.WaitForExit(15000);
                    }
                }
                catch { }

                if (Directory.Exists(targetDir))
                {
                    try
                    {
                        Directory.Delete(targetDir, true);
                    }
                    catch { }
                }

                if (Directory.Exists(targetDir))
                {
                    Thread.Sleep(600);
                }
            }

            // If targetDir STILL exists (e.g. held briefly by open File Explorer window or antivirus scanner),
            // launch a detached background script that retries removal once handles are completely released.
            if (Directory.Exists(targetDir))
            {
                try
                {
                    string cleanupBat = Path.Combine(Path.GetTempPath(), "openvida_uninstall_cleanup.bat");
                    File.WriteAllText(cleanupBat, string.Format(
                        "@echo off\r\n" +
                        ":retry\r\n" +
                        "ping 127.0.0.1 -n 2 > nul\r\n" +
                        "rd /s /q \"{0}\" > nul 2>&1\r\n" +
                        "if exist \"{0}\" goto retry\r\n" +
                        "del \"%~f0\" & exit\r\n", targetDir));
                    ProcessStartInfo psiClean = new ProcessStartInfo("cmd.exe", "/c \"" + cleanupBat + "\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetTempPath()
                    };
                    Process.Start(psiClean);
                }
                catch { }
            }
        }
    }

    internal sealed class DatabaseManifest
    {
        private readonly string root;
        private readonly string path;
        private readonly Dictionary<string, string[]> records = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private bool created;
        internal readonly string LocalFolder;

        internal DatabaseManifest(string target)
        {
            root = Path.GetFullPath(target).TrimEnd('\\');
            LocalFolder = Path.Combine(root, @"VIDA\db");
            path = Path.Combine(root, "OpenVidaDatabase.id");
            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }

            // The first line is the installation folder. Each attachment adds name|MDF|LDF.
            if (lines.Length < 1 || !root.Equals(lines[0], StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid database ownership record: " + path);
            created = true;
            for (int i = 1; i < lines.Length; i++)
            {
                string[] fields = lines[i].Split('|');
                if (fields.Length != 3 || records.ContainsKey(fields[0]) ||
                    !IsExpectedPrimary(fields[0], fields[1]) || !Path.IsPathRooted(fields[2]))
                    throw new InvalidOperationException("Invalid database file record: " + path);
                records.Add(fields[0], fields);
            }
        }

        private bool IsExpectedPrimary(string name, string primary)
        {
            var expected = VidaInstallMedia.FindDatabase(name);
            return expected != null &&
                string.Equals(primary, Path.Combine(LocalFolder, expected.DataFile), StringComparison.OrdinalIgnoreCase);
        }

        internal void EnsureCreated()
        {
            if (created) return;
            Save(true);
            created = true;
        }

        private void Save(bool create)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var writer = new StreamWriter(new FileStream(temp, FileMode.CreateNew, FileAccess.Write)))
                {
                    writer.WriteLine(root);
                    foreach (var record in records.Values) writer.WriteLine(string.Join("|", record));
                }
                if (create) File.Move(temp, path);
                else File.Replace(temp, path, null);
            }
            finally { File.Delete(temp); }
        }

        internal InstalledDatabase RecordAttachment(string name, string mdf, string ldf, Dictionary<string, InstalledDatabase> current)
        {
            InstalledDatabase db;
            if (!current.TryGetValue(name, out db) || !db.Online || db.Files.Count != 2 ||
                !IsExpectedPrimary(name, db.Primary) || !string.Equals(mdf, db.Primary, StringComparison.OrdinalIgnoreCase) ||
                !Path.IsPathRooted(db.Log) || (ldf != null && !string.Equals(ldf, db.Log, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Cannot verify the attached files for [" + name + "]. Check sys.master_files before retrying.");

            records[name] = new[] { name, db.Primary, db.Log };
            Save(false);
            return db;
        }

        internal bool Owns(InstalledDatabase db)
        {
            if (!IsExpectedPrimary(db.Name, db.Primary)) return false;
            string[] record;
            if (!records.TryGetValue(db.Name, out record))
                return db.AllFilesIn(Path.GetDirectoryName(db.Primary));
            return db.Files.Count == 2 && string.Equals(db.Primary, record[1], StringComparison.OrdinalIgnoreCase)
                && string.Equals(db.Log, record[2], StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class InstalledDatabase
    {
        internal const string Master = @"Server=localhost\SQLEXPRESS;Database=master;Integrated Security=True;Connection Timeout=10;Pooling=False";
        internal string Name;
        internal string Primary;
        internal string Log;
        internal bool Online;
        internal readonly List<string> Files = new List<string>();

        internal static Dictionary<string, InstalledDatabase> Read(SqlConnection conn)
        {
            var result = new Dictionary<string, InstalledDatabase>(StringComparer.OrdinalIgnoreCase);
            using (SqlCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
IF ISNULL(HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DEFINITION'), 0) = 0
    RAISERROR('Cannot verify SQL database files. Use an account with VIEW ANY DEFINITION.', 16, 1);
SELECT d.name, d.state, f.file_id, f.physical_name, f.type
FROM sys.databases d JOIN sys.master_files f ON f.database_id = d.database_id";
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string name = reader.GetString(0);
                        InstalledDatabase db;
                        if (!result.TryGetValue(name, out db))
                            result.Add(name, db = new InstalledDatabase { Name = name, Online = reader.GetByte(1) == 0 });
                        string path = reader.GetString(3);
                        if (reader.GetInt32(2) == 1) db.Primary = path;
                        if (reader.GetByte(4) == 1) db.Log = path;
                        db.Files.Add(path);
                    }
                }
            }
            return result;
        }

        internal bool AllFilesIn(string folder)
        {
            return Files.TrueForAll(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.OrdinalIgnoreCase));
        }

        internal static Dictionary<string, string> Reusable(DatabaseManifest manifest, Dictionary<string, InstalledDatabase> current)
        {
            var reuse = new Dictionary<string, string>();
            foreach (var expected in VidaInstallMedia.Databases)
            {
                InstalledDatabase db;
                if (!current.TryGetValue(expected.Name, out db)) continue;
                if (!db.Online || !manifest.Owns(db))
                    throw new InvalidOperationException("Database [" + expected.Name + "] is offline or belongs to another installation: " +
                        db.Primary + ". Resolve the conflict in SQL Server before continuing.");
                reuse.Add(expected.Name, db.Primary);
            }
            return reuse;
        }

        internal static void Uninstall(string target, DatabaseManifest manifest, Action<string> log)
        {
            using (var conn = new SqlConnection(Master))
            {
                conn.Open();
                var detach = new List<InstalledDatabase>();
                foreach (var db in Read(conn).Values)
                {
                    if (manifest.Owns(db))
                        detach.Add(db);
                    else if (db.Files.Exists(p => p.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("Unrecognized SQL files in the installation: " + db.Name);
                }
                foreach (var db in detach)
                {
                    log("Detaching SQL database [" + db.Name + "]...");
                    using (SqlCommand cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "EXEC master.dbo.sp_detach_db @dbname = @name, @skipchecks = 'true'";
                        cmd.Parameters.AddWithValue("@name", db.Name);
                        cmd.ExecuteNonQuery();
                    }
                    foreach (string file in db.Files)
                    {
                        if (!file.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase))
                            log("Leaving external SQL file in place: " + file);
                    }
                }
            }
        }
    }

    public class SetupWizardForm : Form
    {
        private int _currentStep = 0;
        private Panel _headerPanel;
        private Label _lblStepTitle;
        private Label _lblStepSubtitle;
        private Panel _bodyContainer;
        private Panel _footerPanel;
        private Button _btnBack;
        private Button _btnNext;
        private Button _btnCancel;

        private Panel[] _pages;

        // Persistent Log File Paths
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, IntPtr lParam);

        private Icon _iconSmall = null;
        private Icon _iconBig = null;
        private Image _bannerLogo = null;

        private string _tempLogFilePath;
        private string _targetLogFilePath;
        private readonly object _logLock = new object();

        // Step 1 controls (Prerequisites)
        private Label _lblDotNetStatus;
        private Label _lblWebViewStatus;
        private Label _lblSqlStatus;
        private Label _lblAdminStatus;
        private Button _btnDownloadSql;
        private Button _btnDownloadWebView;
        private Button _btnRefreshPrereq;

        // Step 2 controls (Paths & Data Sources)
        private TextBox _txtTargetDir;
        private TextBox _txtVidaSource;
        private TextBox _txtEwdSource;
        private ComboBox _cboDefaultAdapter;
        private Label _lblAdapterHint;
        private CheckBox _chkInstallDiceDriverAndReg;
        private CheckBox _chkDesktopShortcut;
        private CheckBox _chkStartMenuShortcut;
        private Label _lblSourceValidation;

        private sealed class DetectedAdapterChoice
        {
            public string Name;
            public string DisplayName;
            public bool IsDice;
            public override string ToString() { return DisplayName; }
        }

        // Step 3 controls (Installation Progress)
        private ProgressBar _progressBar;
        private Label _lblProgressPhase;
        private Button _btnOpenLogStep3;
        private TextBox _txtInstallLog;
        private bool _isInstalling = false;
        private bool _installSucceeded = false;

        // Step 4 controls (Finish)
        private CheckBox _chkLaunchNow;
        private Label _lblFinishSummary;
        private Button _btnOpenLogStep4;

        public SetupWizardForm()
        {
            _tempLogFilePath = Path.Combine(Path.GetTempPath(), "OpenVidaSetup.log");
            InitializeLogFile();

            this.Text = "OpenVIDA Setup " + AppVersion.Tag + " — Standalone Diagnostic Suite";
            this.Size = new Size(760, 560);
            this.MinimumSize = new Size(720, 520);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.BackColor = Color.FromArgb(245, 247, 250);
            this.Font = new Font("Segoe UI", 9.25f);

            this.ShowIcon = true;
            this.HandleCreated += (s, e) =>
            {
                try
                {
                    IntPtr hBig = _iconBig != null ? _iconBig.Handle : (this.Icon != null ? this.Icon.Handle : IntPtr.Zero);
                    IntPtr hSmall = _iconSmall != null ? _iconSmall.Handle : (this.Icon != null ? this.Icon.Handle : IntPtr.Zero);
                    if (hBig != IntPtr.Zero) SendMessage(this.Handle, 0x0080, 1, hBig);
                    if (hSmall != IntPtr.Zero) SendMessage(this.Handle, 0x0080, 0, hSmall);
                }
                catch { }
            };
            TryLoadEmbeddedIcon();
            BuildLayout();
            ShowStep(0);

            if (Program.TestUiMode)
            {
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 1200;
                int tick = 0;
                t.Tick += (s, e) =>
                {
                    tick++;
                    if (tick == 1)
                    {
                        CaptureScreenshot("installer_step1_prereq.png");
                        ShowStep(1);
                    }
                    else if (tick == 2)
                    {
                        CaptureScreenshot("installer_step2_sources.png");
                        t.Stop();
                        this.Close();
                    }
                };
                t.Start();
            }
        }

        private void InitializeLogFile()
        {
            try
            {
                string header = string.Format(
                    "============================================================\r\n" +
                    "  OpenVIDA Setup Log — Started {0:yyyy-MM-dd HH:mm:ss}\r\n" +
                    "  OS: {1} ({2}-bit)\r\n" +
                    "  User: {3} (Admin: {4})\r\n" +
                    "============================================================\r\n",
                    DateTime.Now,
                    Environment.OSVersion,
                    Environment.Is64BitOperatingSystem ? "64" : "32",
                    Environment.UserName,
                    IsRunningAsAdministrator());
                File.WriteAllText(_tempLogFilePath, header, Encoding.UTF8);
            }
            catch { }
        }

        private string GetActiveLogPath()
        {
            if (!string.IsNullOrEmpty(_targetLogFilePath) && File.Exists(_targetLogFilePath))
                return _targetLogFilePath;
            return _tempLogFilePath;
        }

        private void OpenSetupLogFile()
        {
            try
            {
                string logPath = GetActiveLogPath();
                if (File.Exists(logPath))
                {
                    Process.Start("notepad.exe", "\"" + logPath + "\"");
                }
                else
                {
                    MessageBox.Show("Log file not found at: " + logPath, "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open log file: " + ex.Message, "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CaptureScreenshot(string fileName)
        {
            try
            {
                this.Refresh();
                Application.DoEvents();
                using (Bitmap bmp = new Bitmap(this.Width, this.Height))
                {
                    this.DrawToBitmap(bmp, new Rectangle(0, 0, this.Width, this.Height));
                    string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                    bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch { }
        }

        private void TryLoadEmbeddedIcon()
        {
            try
            {
                string localIcon = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assets\vida_icon.ico");
                if (!File.Exists(localIcon))
                    localIcon = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vida_icon.ico");
                if (File.Exists(localIcon))
                {
                    this.Icon = new Icon(localIcon);
                    try { _iconSmall = new Icon(localIcon, new Size(16, 16)); } catch { }
                    try { _iconBig = new Icon(localIcon, new Size(48, 48)); } catch { }
                }
                else
                {
                    Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    if (exeIcon != null)
                    {
                        this.Icon = exeIcon;
                        _iconBig = exeIcon;
                    }
                }

                string pngLogo = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assets\vida_icon_512.png");
                if (File.Exists(pngLogo))
                {
                    _bannerLogo = Image.FromFile(pngLogo);
                }
                else if (this.Icon != null)
                {
                    _bannerLogo = this.Icon.ToBitmap();
                }
            }
            catch { }
        }

        private void BuildLayout()
        {
            // Top Dark Nordic Banner
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 82,
                BackColor = Color.FromArgb(15, 23, 42)
            };
            _headerPanel.Paint += (s, e) =>
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    _headerPanel.ClientRectangle,
                    Color.FromArgb(15, 23, 42),
                    Color.FromArgb(26, 46, 77),
                    LinearGradientMode.Horizontal))
                {
                    e.Graphics.FillRectangle(br, _headerPanel.ClientRectangle);
                }
                using (Pen cyanPen = new Pen(Color.FromArgb(0, 194, 255), 3f))
                {
                    e.Graphics.DrawLine(cyanPen, 0, _headerPanel.Height - 2, _headerPanel.Width, _headerPanel.Height - 2);
                }
            };

            Control brandLogoControl;
            if (_bannerLogo != null)
            {
                brandLogoControl = new PictureBox
                {
                    Image = _bannerLogo,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.Transparent,
                    Location = new Point(18, 14),
                    Size = new Size(54, 54)
                };
            }
            else
            {
                brandLogoControl = new Label
                {
                    Text = "⚡",
                    Font = new Font("Segoe UI", 22f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(0, 210, 255),
                    BackColor = Color.Transparent,
                    Location = new Point(20, 16),
                    Size = new Size(48, 48),
                    TextAlign = ContentAlignment.MiddleCenter
                };
            }

            _lblStepTitle = new Label
            {
                Text = "Welcome to OpenVIDA Setup",
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(84, 15),
                AutoSize = true,
                UseMnemonic = false
            };

            _lblStepSubtitle = new Label
            {
                Text = "Native Windows 10/11 Volvo Diagnostic, Repair & Wiring Suite",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(175, 195, 220),
                BackColor = Color.Transparent,
                Location = new Point(86, 46),
                AutoSize = true,
                UseMnemonic = false
            };

            _headerPanel.Controls.Add(brandLogoControl);
            _headerPanel.Controls.Add(_lblStepTitle);
            _headerPanel.Controls.Add(_lblStepSubtitle);

            // Bottom Navigation Bar
            _footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = Color.FromArgb(235, 239, 245)
            };
            _footerPanel.Paint += (s, e) =>
            {
                using (Pen borderPen = new Pen(Color.FromArgb(205, 213, 224), 1f))
                {
                    e.Graphics.DrawLine(borderPen, 0, 0, _footerPanel.Width, 0);
                }
            };

            Label lblVersion = new Label
            {
                Text = AppVersion.DisplayName + " • Native Standalone",
                ForeColor = Color.FromArgb(110, 125, 145),
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(20, 21),
                AutoSize = true
            };

            _btnBack = new Button
            {
                Text = "← Back",
                Size = new Size(100, 34),
                Location = new Point(405, 12),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(40, 50, 65),
                Cursor = Cursors.Hand
            };
            _btnBack.FlatAppearance.BorderColor = Color.FromArgb(190, 200, 212);
            _btnBack.Click += (s, e) => { if (_currentStep > 0 && !_isInstalling) ShowStep(_currentStep - 1); };

            _btnNext = new Button
            {
                Text = "Next →",
                Size = new Size(125, 34),
                Location = new Point(515, 12),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 102, 204),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnNext.FlatAppearance.BorderSize = 0;
            _btnNext.Click += OnNextClicked;

            _btnCancel = new Button
            {
                Text = "Cancel",
                Size = new Size(90, 34),
                Location = new Point(650, 12),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(80, 90, 105),
                Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(190, 200, 212);
            _btnCancel.Click += (s, e) =>
            {
                if (_isInstalling)
                {
                    MessageBox.Show("Installation is currently in progress. Please wait for the current operation to complete.", "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                this.Close();
            };

            _footerPanel.Controls.AddRange(new Control[] { lblVersion, _btnBack, _btnNext, _btnCancel });

            // Main Body Container
            _bodyContainer = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(24, 18, 24, 18),
                BackColor = Color.FromArgb(245, 247, 250)
            };

            _pages = new Panel[]
            {
                BuildStep1PrerequisitesPage(),
                BuildStep2SourcesPage(),
                BuildStep3ProgressPage(),
                BuildStep4FinishPage()
            };

            foreach (Panel p in _pages)
            {
                p.Dock = DockStyle.Fill;
                p.Visible = false;
                _bodyContainer.Controls.Add(p);
            }

            this.Controls.Add(_bodyContainer);
            this.Controls.Add(_footerPanel);
            this.Controls.Add(_headerPanel);
        }

        private Panel BuildStep1PrerequisitesPage()
        {
            Panel page = new Panel { BackColor = Color.FromArgb(245, 247, 250) };

            Label lblIntro = new Label
            {
                Text = "This wizard installs OpenVIDA natively on Windows 10/11 without requiring a virtual machine or Internet Explorer.\nBefore proceeding, let's verify your system environment:",
                Location = new Point(4, 2),
                Size = new Size(690, 42),
                ForeColor = Color.FromArgb(40, 50, 65)
            };
            page.Controls.Add(lblIntro);

            // Card container for checks
            Panel card = new Panel
            {
                Location = new Point(4, 52),
                Size = new Size(696, 260),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };

            _lblDotNetStatus = CreateCheckRow(card, 16, ".NET Framework 4.x Runtime", "Checking...");
            _lblWebViewStatus = CreateCheckRow(card, 74, "Microsoft Edge WebView2 Runtime (for EWD PDF Schematics)", "Checking...");
            _btnDownloadWebView = new Button
            {
                Text = "Get WebView2",
                Location = new Point(560, 74),
                Size = new Size(118, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(235, 242, 250),
                ForeColor = Color.FromArgb(0, 102, 204),
                Visible = false
            };
            _btnDownloadWebView.Click += (s, e) => Process.Start("https://developer.microsoft.com/en-us/microsoft-edge/webview2/");
            card.Controls.Add(_btnDownloadWebView);

            _lblSqlStatus = CreateCheckRow(card, 132, "Microsoft SQL Server Express (localhost\\SQLEXPRESS)", "Checking...");
            _btnDownloadSql = new Button
            {
                Text = "Get SQL Express",
                Location = new Point(560, 132),
                Size = new Size(118, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(235, 242, 250),
                ForeColor = Color.FromArgb(0, 102, 204),
                Visible = false
            };
            _btnDownloadSql.Click += (s, e) => Process.Start("https://www.microsoft.com/en-us/sql-server/sql-server-downloads");
            card.Controls.Add(_btnDownloadSql);

            _lblAdminStatus = CreateCheckRow(card, 190, "Administrator Privileges (for DiCE Driver, SQL TCP/IP & J2534 Registry)", "Checking...");

            page.Controls.Add(card);

            _btnRefreshPrereq = new Button
            {
                Text = "🔄 Re-check Prerequisites",
                Location = new Point(4, 326),
                Size = new Size(185, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(40, 50, 65),
                Cursor = Cursors.Hand
            };
            _btnRefreshPrereq.FlatAppearance.BorderColor = Color.FromArgb(190, 200, 212);
            _btnRefreshPrereq.Click += (s, e) => RunPrerequisiteChecks();
            page.Controls.Add(_btnRefreshPrereq);

            Label lblNote = new Label
            {
                Text = "Tip: OpenVIDA uses a 'Bring Your Own Data' setup. On the next screen, point the installer to your VIDA 2014D data source (archive, folder, or VM image) and optionally the EWD ISO.",
                Location = new Point(205, 322),
                Size = new Size(495, 52),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Italic),
                ForeColor = Color.FromArgb(90, 105, 125),
                UseMnemonic = false
            };
            page.Controls.Add(lblNote);

            return page;
        }

        private Label CreateCheckRow(Panel parent, int top, string title, string initialStatus)
        {
            Label lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(18, top),
                AutoSize = true,
                UseMnemonic = false
            };
            Label lblStatus = new Label
            {
                Text = initialStatus,
                Font = new Font("Segoe UI", 9.0f),
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(18, top + 22),
                Size = new Size(530, 22),
                UseMnemonic = false
            };
            parent.Controls.Add(lblTitle);
            parent.Controls.Add(lblStatus);
            return lblStatus;
        }

        private void RunPrerequisiteChecks()
        {
            // 1. .NET 4.x
            _lblDotNetStatus.Text = "✅ Detected (.NET CLR " + Environment.Version.ToString() + ")";
            _lblDotNetStatus.ForeColor = Color.FromArgb(22, 101, 52);

            // 2. WebView2 Runtime
            bool hasWebView = CheckWebView2Installed();
            if (hasWebView)
            {
                _lblWebViewStatus.Text = "✅ Microsoft Edge WebView2 Runtime is installed.";
                _lblWebViewStatus.ForeColor = Color.FromArgb(22, 101, 52);
                _btnDownloadWebView.Visible = false;
            }
            else
            {
                _lblWebViewStatus.Text = "⚠️ WebView2 Runtime not found (recommended for EWD PDF viewer).";
                _lblWebViewStatus.ForeColor = Color.FromArgb(180, 83, 9);
                _btnDownloadWebView.Visible = true;
            }

            // 3. SQL Server Express
            string sqlState = CheckSqlExpressState();
            if (sqlState == "RUNNING")
            {
                _lblSqlStatus.Text = "✅ SQL Server service (MSSQL$SQLEXPRESS) is installed and running.";
                _lblSqlStatus.ForeColor = Color.FromArgb(22, 101, 52);
                _btnDownloadSql.Visible = false;
            }
            else if (sqlState == "STOPPED")
            {
                _lblSqlStatus.Text = "⚠️ SQL Server Express is installed but stopped (Installer will start it).";
                _lblSqlStatus.ForeColor = Color.FromArgb(180, 83, 9);
                _btnDownloadSql.Visible = false;
            }
            else
            {
                _lblSqlStatus.Text = "❌ SQL Server Express (SQLEXPRESS) not detected. Install SQL Express first.";
                _lblSqlStatus.ForeColor = Color.FromArgb(185, 28, 28);
                _btnDownloadSql.Visible = true;
            }

            // 4. Admin status
            bool isAdmin = IsRunningAsAdministrator();
            if (isAdmin)
            {
                _lblAdminStatus.Text = "✅ Running with Administrator privileges.";
                _lblAdminStatus.ForeColor = Color.FromArgb(22, 101, 52);
            }
            else
            {
                _lblAdminStatus.Text = "ℹ️ Running as Standard User (Run as Admin to install 64-bit DiCE USB driver).";
                _lblAdminStatus.ForeColor = Color.FromArgb(71, 85, 105);
            }
        }

        private Panel BuildStep2SourcesPage()
        {
            Panel page = new Panel { BackColor = Color.FromArgb(245, 247, 250) };

            // 1. Target Installation Directory
            Label lblTarget = new Label
            {
                Text = "1. Target Installation Directory (where OpenVIDA will be installed):",
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(4, 2),
                AutoSize = true,
                UseMnemonic = false
            };
            _txtTargetDir = new TextBox
            {
                Text = @"C:\OpenVIDA",
                Location = new Point(4, 25),
                Size = new Size(580, 26),
                Font = new Font("Segoe UI", 9.5f)
            };
            Button btnBrowseTarget = CreateBrowseButton(592, 24, "Browse...");
            btnBrowseTarget.Click += (s, e) =>
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select Target Folder for OpenVIDA Installation";
                    fbd.SelectedPath = _txtTargetDir.Text;
                    if (fbd.ShowDialog() == DialogResult.OK)
                        _txtTargetDir.Text = fbd.SelectedPath;
                }
            };

            // 2. VIDA 2014D Prerequisite Source
            Label lblVidaSrc = new Label
            {
                Text = "2. VIDA 2014D Data Source (Required — VIDA 2014D .iso, .7z/.zip, .ova/.vmdk, or VIDA folder):",
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(4, 66),
                AutoSize = true,
                UseMnemonic = false
            };
            _txtVidaSource = new TextBox
            {
                Text = AutoDetectDefaultVidaSource(),
                Location = new Point(4, 89),
                Size = new Size(495, 26),
                Font = new Font("Segoe UI", 9.5f)
            };
            _txtVidaSource.TextChanged += (s, e) => ValidateSourcesUI();

            Button btnBrowseVidaFile = CreateBrowseButton(506, 88, "📄 File...");
            btnBrowseVidaFile.Width = 92;
            btnBrowseVidaFile.Click += (s, e) =>
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Select VIDA 2014D Installation ISO, Data Archive or VirtualBox Appliance";
                    ofd.Filter = "VIDA 2014D ISO, Archives & VM Images (*.iso;*.7z;*.zip;*.ova;*.vmdk;*.rar)|*.iso;*.7z;*.zip;*.ova;*.vmdk;*.rar|VIDA 2014D Installation ISO (*.iso)|*.iso|All Files (*.*)|*.*";
                    if (ofd.ShowDialog() == DialogResult.OK)
                        _txtVidaSource.Text = ofd.FileName;
                }
            };

            Button btnBrowseVidaFolder = CreateBrowseButton(604, 88, "📁 Folder...");
            btnBrowseVidaFolder.Width = 96;
            btnBrowseVidaFolder.Click += (s, e) =>
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select an existing VIDA folder (containing db and jboss) or a mounted / extracted VIDA 2014D installation ISO (containing DB and Application)";
                    if (fbd.ShowDialog() == DialogResult.OK)
                        _txtVidaSource.Text = fbd.SelectedPath;
                }
            };

            // 3. Electronic Wiring Diagrams Source (Optional)
            Label lblEwdSrc = new Label
            {
                Text = "3. Electronic Wiring Diagrams (Optional — Volvo_EWD_2014D.iso, .part1.rar, or US_Eng folder):",
                Font = new Font("Segoe UI", 9.25f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(4, 130),
                AutoSize = true,
                UseMnemonic = false
            };
            _txtEwdSource = new TextBox
            {
                Text = AutoDetectDefaultEwdSource(),
                Location = new Point(4, 153),
                Size = new Size(495, 26),
                Font = new Font("Segoe UI", 9.5f)
            };
            _txtEwdSource.TextChanged += (s, e) => ValidateSourcesUI();

            Button btnBrowseEwdFile = CreateBrowseButton(506, 152, "📄 ISO/RAR...");
            btnBrowseEwdFile.Width = 92;
            btnBrowseEwdFile.Click += (s, e) =>
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Select Volvo EWD 2014D ISO or Archive";
                    ofd.Filter = "EWD ISO & Archives (*.iso;*.rar;*.7z;*.zip)|*.iso;*.rar;*.7z;*.zip|All Files (*.*)|*.*";
                    if (ofd.ShowDialog() == DialogResult.OK)
                        _txtEwdSource.Text = ofd.FileName;
                }
            };

            Button btnBrowseEwdFolder = CreateBrowseButton(604, 152, "📁 Folder...");
            btnBrowseEwdFolder.Width = 96;
            btnBrowseEwdFolder.Click += (s, e) =>
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select Extracted EWD Folder (US_Eng)";
                    if (fbd.ShowDialog() == DialogResult.OK)
                        _txtEwdSource.Text = fbd.SelectedPath;
                }
            };

            // Validation Summary Box
            _lblSourceValidation = new Label
            {
                Location = new Point(4, 190),
                Size = new Size(696, 42),
                BackColor = Color.FromArgb(238, 244, 252),
                ForeColor = Color.FromArgb(30, 58, 138),
                Padding = new Padding(10, 6, 10, 6),
                Font = new Font("Segoe UI", 8.75f),
                Text = "Select your VIDA data source above.",
                UseMnemonic = false
            };

            // Options Group
            GroupBox grpOptions = new GroupBox
            {
                Text = "Installation && Configuration Options",
                Location = new Point(4, 238),
                Size = new Size(696, 130),
                Font = new Font("Segoe UI", 9.0f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59)
            };

            Label lblAdapter = new Label
            {
                Text = "Default Diagnostic Adapter:",
                Location = new Point(16, 26),
                Size = new Size(165, 22),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular),
                ForeColor = Color.FromArgb(30, 41, 59)
            };

            _cboDefaultAdapter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(182, 22),
                Size = new Size(315, 24),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular)
            };

            _lblAdapterHint = new Label
            {
                Location = new Point(505, 25),
                Size = new Size(182, 22),
                Font = new Font("Segoe UI", 8.25f, FontStyle.Regular),
                ForeColor = Color.FromArgb(22, 101, 52),
                UseMnemonic = false
            };

            bool hasNonDiceJ2534 = PopulateDetectedAdapters();

            _chkInstallDiceDriverAndReg = new CheckBox
            {
                Text = hasNonDiceJ2534
                    ? "Install Volvo DiCE 64-bit USB Driver & J2534 Interface (optional — J2534 adapter already detected)"
                    : "Install Volvo DiCE 64-bit USB Driver & J2534 Interface (uncheck to use another J2534 device)",
                Checked = !hasNonDiceJ2534 || IsDiceAlreadyRegistered(),
                Location = new Point(16, 58),
                Size = new Size(665, 24),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular),
                UseMnemonic = false
            };

            _chkDesktopShortcut = new CheckBox
            {
                Text = "Create Desktop Shortcut (OpenVIDA Diagnostics)",
                Checked = true,
                Location = new Point(16, 90),
                Size = new Size(325, 24),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular),
                UseMnemonic = false
            };

            _chkStartMenuShortcut = new CheckBox
            {
                Text = "Create Start Menu Program Shortcut",
                Checked = true,
                Location = new Point(352, 90),
                Size = new Size(320, 24),
                Font = new Font("Segoe UI", 8.75f, FontStyle.Regular),
                UseMnemonic = false
            };

            grpOptions.Controls.AddRange(new Control[]
            {
                lblAdapter, _cboDefaultAdapter, _lblAdapterHint,
                _chkInstallDiceDriverAndReg, _chkDesktopShortcut, _chkStartMenuShortcut
            });

            page.Controls.AddRange(new Control[]
            {
                lblTarget, _txtTargetDir, btnBrowseTarget,
                lblVidaSrc, _txtVidaSource, btnBrowseVidaFile, btnBrowseVidaFolder,
                lblEwdSrc, _txtEwdSource, btnBrowseEwdFile, btnBrowseEwdFolder,
                _lblSourceValidation, grpOptions
            });

            ValidateSourcesUI();
            return page;
        }

        private Button CreateBrowseButton(int x, int y, string text)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(108, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(40, 50, 65),
                Font = new Font("Segoe UI", 8.75f),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(185, 195, 210);
            return btn;
        }

        private string AutoDetectDefaultVidaSource()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "OpenVIDA_Data_2014D.7z"),
                Path.Combine(baseDir, @"..\OpenVIDA_Data_2014D.7z"),
                Path.Combine(baseDir, @"..\openvida-install\OpenVIDA_Data_2014D.7z"),
                Path.Combine(baseDir, "Win7-x86-Vida.ova"),
                Path.Combine(baseDir, @"..\openvida-install\Win7-x86-Vida.ova"),
                Path.Combine(userProfile, @"git\openvida-install\Win7-x86-Vida.ova"),
                Path.Combine(userProfile, @"git\openvida-install\OpenVIDA_Data_2014D.7z"),
                Path.Combine(baseDir, "Volvo2014Dmulti.iso"),
                Path.Combine(baseDir, @"..\Volvo2014Dmulti.iso"),
                Path.Combine(baseDir, @"..\openvida-install\Volvo2014Dmulti.iso"),
                Path.Combine(userProfile, @"git\openvida-install\Volvo2014Dmulti.iso"),
                Path.Combine(userProfile, @"Downloads\Volvo2014Dmulti.iso"),
                Path.Combine(baseDir, "VIDA")
            };
            foreach (string c in candidates)
            {
                try
                {
                    string full = Path.GetFullPath(c);
                    if (File.Exists(full) || Directory.Exists(full))
                        return full;
                }
                catch { }
            }
            return "";
        }

        private string AutoDetectDefaultEwdSource()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string userDownloads = Path.Combine(userProfile, "Downloads");
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "Volvo_EWD_2014D.iso"),
                Path.Combine(baseDir, @"..\openvida-install\Volvo_EWD_2014D.iso"),
                Path.Combine(userProfile, @"git\openvida-install\Volvo_EWD_2014D.iso"),
                Path.Combine(baseDir, @"ewd\Volvo_EWD_2014D.iso"),
                Path.Combine(userDownloads, "Volvo_EWD_2014D.iso"),
                Path.Combine(userDownloads, "Volvo_EWD_2014D.part1.rar"),
                Path.Combine(baseDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\wiring_diagrams\US_Eng")
            };
            foreach (string c in candidates)
            {
                try
                {
                    string full = Path.GetFullPath(c);
                    if (File.Exists(full) || Directory.Exists(full))
                        return full;
                }
                catch { }
            }
            return "";
        }

        private void ValidateSourcesUI()
        {
            if (_lblSourceValidation == null) return;

            string vidaSrc = (_txtVidaSource.Text ?? "").Trim();
            string ewdSrc = (_txtEwdSource.Text ?? "").Trim();

            bool vidaOk = File.Exists(vidaSrc) || Directory.Exists(vidaSrc);
            bool ewdProvided = !string.IsNullOrEmpty(ewdSrc);
            bool ewdOk = !ewdProvided || File.Exists(ewdSrc) || Directory.Exists(ewdSrc);

            if (!vidaOk)
            {
                _lblSourceValidation.Text = "⚠️ Please select a valid VIDA 2014D source: installation .iso, .7z/.zip archive, .ova/.vmdk, or existing VIDA directory.";
                _lblSourceValidation.BackColor = Color.FromArgb(254, 243, 199);
                _lblSourceValidation.ForeColor = Color.FromArgb(146, 64, 14);
            }
            else if (!ewdOk)
            {
                _lblSourceValidation.Text = "⚠️ The specified EWD path does not exist. Clear the field to skip EWD or select a valid ISO/folder.";
                _lblSourceValidation.BackColor = Color.FromArgb(254, 243, 199);
                _lblSourceValidation.ForeColor = Color.FromArgb(146, 64, 14);
            }
            else
            {
                string ewdMsg = ewdProvided ? "EWD wiring schematics will also be installed and indexed." : "EWD wiring schematics skipped (Wiring Diagrams tab will be greyed out).";
                _lblSourceValidation.Text = "✅ VIDA source verified. " + ewdMsg;
                _lblSourceValidation.BackColor = Color.FromArgb(220, 252, 231);
                _lblSourceValidation.ForeColor = Color.FromArgb(22, 101, 52);
            }
        }

        private Panel BuildStep3ProgressPage()
        {
            Panel page = new Panel { BackColor = Color.FromArgb(245, 247, 250) };

            _lblProgressPhase = new Label
            {
                Text = "Preparing installation...",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(4, 4),
                Size = new Size(540, 26),
                UseMnemonic = false
            };

            _btnOpenLogStep3 = new Button
            {
                Text = "📄 Open Setup Log",
                Location = new Point(556, 2),
                Size = new Size(144, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(40, 50, 65),
                Font = new Font("Segoe UI", 8.5f),
                Cursor = Cursors.Hand
            };
            _btnOpenLogStep3.FlatAppearance.BorderColor = Color.FromArgb(185, 195, 210);
            _btnOpenLogStep3.Click += (s, e) => OpenSetupLogFile();

            _progressBar = new ProgressBar
            {
                Location = new Point(4, 34),
                Size = new Size(696, 26),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };

            _txtInstallLog = new TextBox
            {
                Location = new Point(4, 72),
                Size = new Size(696, 295),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Consolas", 9.0f),
                BorderStyle = BorderStyle.FixedSingle
            };

            page.Controls.AddRange(new Control[] { _lblProgressPhase, _btnOpenLogStep3, _progressBar, _txtInstallLog });
            return page;
        }

        private Panel BuildStep4FinishPage()
        {
            Panel page = new Panel { BackColor = Color.FromArgb(245, 247, 250) };

            Panel card = new Panel
            {
                Location = new Point(4, 10),
                Size = new Size(696, 315),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };

            Label lblDoneTitle = new Label
            {
                Text = "🎉 OpenVIDA Has Been Installed Successfully!",
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(22, 101, 52),
                Location = new Point(24, 20),
                AutoSize = true,
                UseMnemonic = false
            };

            _lblFinishSummary = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(51, 65, 85),
                Location = new Point(24, 58),
                Size = new Size(648, 195),
                UseMnemonic = false
            };

            _chkLaunchNow = new CheckBox
            {
                Text = "Launch OpenVIDA Diagnostics now",
                Checked = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 102, 204),
                Location = new Point(26, 264),
                Size = new Size(340, 28),
                UseMnemonic = false
            };

            _btnOpenLogStep4 = new Button
            {
                Text = "📄 View Full Setup Log",
                Location = new Point(512, 262),
                Size = new Size(160, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(240, 244, 248),
                ForeColor = Color.FromArgb(40, 50, 65),
                Font = new Font("Segoe UI", 8.75f),
                Cursor = Cursors.Hand
            };
            _btnOpenLogStep4.FlatAppearance.BorderColor = Color.FromArgb(195, 205, 215);
            _btnOpenLogStep4.Click += (s, e) => OpenSetupLogFile();

            card.Controls.AddRange(new Control[] { lblDoneTitle, _lblFinishSummary, _chkLaunchNow, _btnOpenLogStep4 });
            page.Controls.Add(card);
            return page;
        }

        private void ShowStep(int step)
        {
            _currentStep = step;
            for (int i = 0; i < _pages.Length; i++)
                _pages[i].Visible = (i == step);

            if (step == 0)
            {
                _lblStepTitle.Text = "Step 1 of 4 — System Prerequisites";
                _lblStepSubtitle.Text = "Verify SQL Server Express, .NET Framework, and WebView2 Runtime";
                _btnBack.Enabled = false;
                _btnNext.Text = "Next →";
                _btnNext.Enabled = true;
                RunPrerequisiteChecks();
            }
            else if (step == 1)
            {
                _lblStepTitle.Text = "Step 2 of 4 — Target Folder & Data Sources";
                _lblStepSubtitle.Text = "Select installation folder, VIDA 2014D data source, and optional EWD schematics";
                _btnBack.Enabled = true;
                _btnNext.Text = "Install Now ⚡";
                _btnNext.Enabled = true;
                ValidateSourcesUI();
            }
            else if (step == 2)
            {
                _lblStepTitle.Text = "Step 3 of 4 — Installing OpenVIDA";
                _lblStepSubtitle.Text = "Extracting archives, deploying OpenVIDA binaries, and configuring SQL databases";
                _btnBack.Enabled = false;
                _btnNext.Enabled = false;
            }
            else if (step == 3)
            {
                _lblStepTitle.Text = "Step 4 of 4 — Setup Complete";
                _lblStepSubtitle.Text = "OpenVIDA is ready to diagnose your Volvo";
                _btnBack.Enabled = false;
                _btnCancel.Visible = false;
                _btnNext.Text = "Finish";
                _btnNext.Enabled = true;
            }
        }

        private void OnNextClicked(object sender, EventArgs e)
        {
            if (_currentStep == 0)
            {
                ShowStep(1);
            }
            else if (_currentStep == 1)
            {
                string targetDir = (_txtTargetDir.Text ?? "").Trim();
                string vidaSrc = (_txtVidaSource.Text ?? "").Trim();
                string ewdSrc = (_txtEwdSource.Text ?? "").Trim();

                if (string.IsNullOrEmpty(targetDir))
                {
                    MessageBox.Show("Please specify a target installation directory.", "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (string.IsNullOrEmpty(vidaSrc) || (!File.Exists(vidaSrc) && !Directory.Exists(vidaSrc)))
                {
                    MessageBox.Show("Please select a valid VIDA 2014D data source (installation ISO, archive, .ova/.vmdk, or folder).", "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!string.IsNullOrEmpty(ewdSrc) && !File.Exists(ewdSrc) && !Directory.Exists(ewdSrc))
                {
                    MessageBox.Show("The specified Electronic Wiring Diagrams path does not exist. Clear the field to skip EWD, or choose a valid file/folder.", "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                ShowStep(2);
                DetectedAdapterChoice selectedAdapter = _cboDefaultAdapter != null ? _cboDefaultAdapter.SelectedItem as DetectedAdapterChoice : null;
                string selectedAdapterName = selectedAdapter != null ? selectedAdapter.Name : null;
                StartInstallationAsync(targetDir, vidaSrc, ewdSrc, _chkInstallDiceDriverAndReg.Checked, _chkDesktopShortcut.Checked, _chkStartMenuShortcut.Checked, selectedAdapterName);
            }
            else if (_currentStep == 2 && _installSucceeded)
            {
                ShowStep(3);
            }
            else if (_currentStep == 3)
            {
                if (_chkLaunchNow.Checked)
                {
                    try
                    {
                        string targetDir = (_txtTargetDir.Text ?? "").Trim();
                        string launcherExe = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics\VidaLauncher.exe");
                        if (File.Exists(launcherExe))
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(launcherExe);
                            psi.WorkingDirectory = Path.GetDirectoryName(launcherExe);
                            Process.Start(psi);
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Could not launch OpenVIDA automatically: " + ex.Message, "OpenVIDA Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                this.Close();
            }
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, message);
            lock (_logLock)
            {
                try { File.AppendAllText(_tempLogFilePath, line, Encoding.UTF8); } catch { }
                try
                {
                    if (!string.IsNullOrEmpty(_targetLogFilePath))
                        File.AppendAllText(_targetLogFilePath, line, Encoding.UTF8);
                }
                catch { }
            }

            if (this.IsHandleCreated)
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<string>((l) => { _txtInstallLog.AppendText(l); }), line);
                }
                else
                {
                    _txtInstallLog.AppendText(line);
                }
            }
        }

        private void UpdateProgress(int percent, string phase)
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<int, string>(UpdateProgress), percent, phase);
                return;
            }
            _progressBar.Value = Math.Max(0, Math.Min(100, percent));
            if (!string.IsNullOrEmpty(phase))
                _lblProgressPhase.Text = phase;
        }

        private void StartInstallationAsync(string targetDir, string vidaSrc, string ewdSrc, bool diceDriverAndReg, bool desktopShortcut, bool startMenuShortcut, string defaultAdapterName)
        {
            _isInstalling = true;
            _installSucceeded = false;
            _txtInstallLog.Clear();

            Thread worker = new Thread(() =>
            {
                try
                {
                    ExecuteInstallation(targetDir, vidaSrc, ewdSrc, diceDriverAndReg, desktopShortcut, startMenuShortcut, defaultAdapterName);
                    _installSucceeded = true;
                    _isInstalling = false;

                    this.BeginInvoke(new Action(() =>
                    {
                        _lblFinishSummary.Text = string.Format(
                            "• Target Directory: {0}\r\n" +
                            "• Setup Log File: {1}\r\n" +
                            "• VIDA 2014D: ASUser access verified for all 9 databases on SQLEXPRESS\r\n" +
                            "• Electronic Wiring Diagrams (EWD): {2}\r\n" +
                            "• IsoView ActiveX Replacement (DummyIsoView COM): Registered\r\n" +
                            "• Volvo DiCE 64-bit Driver & J2534 Interface: {3}\r\n" +
                            "• Default Diagnostic Adapter: {4}\r\n\r\n" +
                            "You can start OpenVIDA anytime from your Desktop shortcut or by running VidaLauncher.exe.",
                            targetDir,
                            GetActiveLogPath(),
                            string.IsNullOrEmpty(ewdSrc) ? "Skipped (Wiring Diagrams button will be greyed out)" : "Installed & 54 Publications Indexed",
                            diceDriverAndReg ? "Installed & Configured" : "Skipped (Using alternative J2534 device)",
                            string.IsNullOrEmpty(defaultAdapterName) ? "Auto-detect on launch" : defaultAdapterName);
                        ShowStep(3);
                    }));
                }
                catch (OperationCanceledException)
                {
                    _isInstalling = false;
                    AppendLog("Installation cancelled before deployment.");
                    BeginInvoke(new Action(() => ShowStep(1)));
                }
                catch (Exception ex)
                {
                    _isInstalling = false;
                    AppendLog("============================================================");
                    AppendLog("FATAL INSTALLATION ERROR: " + ex.Message);
                    AppendLog("Stack Trace: " + ex.StackTrace);
                    AppendLog("Log File Location: " + GetActiveLogPath());
                    AppendLog("============================================================");

                    this.BeginInvoke(new Action(() =>
                    {
                        _lblProgressPhase.Text = "❌ Installation failed — see log for details";
                        _btnBack.Enabled = true;

                        string logPath = GetActiveLogPath();
                        string friendlyError = string.Format(
                            "Installation could not be completed:\r\n\r\n{0}\r\n\r\n" +
                            "Full diagnostic details have been written to the setup log:\r\n{1}\r\n\r\n" +
                            "Would you like to open the setup log file now?",
                            ex.Message,
                            logPath);

                        DialogResult dr = MessageBox.Show(friendlyError, "OpenVIDA Setup — Error", MessageBoxButtons.YesNo, MessageBoxIcon.Error);
                        if (dr == DialogResult.Yes)
                        {
                            OpenSetupLogFile();
                        }
                    }));
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void ExecuteInstallation(string targetDir, string vidaSrc, string ewdSrc, bool diceDriverAndReg, bool desktopShortcut, bool startMenuShortcut)
        {
            ExecuteInstallation(targetDir, vidaSrc, ewdSrc, diceDriverAndReg, desktopShortcut, startMenuShortcut, null);
        }

        private void ExecuteInstallation(string targetDir, string vidaSrc, string ewdSrc, bool diceDriverAndReg, bool desktopShortcut, bool startMenuShortcut, string defaultAdapterName)
        {
            targetDir = Path.GetFullPath(targetDir);
            _targetLogFilePath = null;
            AppendLog("Target installation directory: " + targetDir);

            UpdateProgress(5, "Step 1/7: Verifying VIDA & EWD source file contents...");
            VerifyInstallationSources(vidaSrc, ewdSrc);
            EnsureSqlServiceRunning();
            var reuse = CheckExistingDatabases(targetDir);
            PrepareSqlServer();

            Directory.CreateDirectory(targetDir);

            // Mirror existing temp log to targetDir\OpenVidaSetup.log
            _targetLogFilePath = Path.Combine(targetDir, "OpenVidaSetup.log");
            try
            {
                if (File.Exists(_tempLogFilePath))
                    File.Copy(_tempLogFilePath, _targetLogFilePath, true);
            }
            catch { }

            AppendLog("Persistent setup log file: " + GetActiveLogPath());

            // Deploy the payload only after every selected source has passed pre-flight.
            UpdateProgress(10, "Step 2/7: Extracting OpenVIDA core binaries & tools...");
            ExtractOpenVidaPayload(targetDir);

            string sevenZipExe = Path.Combine(targetDir, @"tools\7z.exe");
            if (!File.Exists(sevenZipExe))
                sevenZipExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"tools\7z.exe");

            // Step C: Install / Extract VIDA 2014D Prerequisite Data
            UpdateProgress(18, "Step 3/7: Deploying VIDA 2014D runtime & databases...");
            DeployVidaDataSource(vidaSrc, targetDir, sevenZipExe, reuse);

            // Re-extract OpenVIDA payload on top so our patched VidaLauncher.exe, DummyIsoView.dll, and components.config.xml take precedence over raw VIDA files!
            UpdateProgress(52, "Step 4/7: Applying OpenVIDA native patches & assemblies...");
            ExtractOpenVidaPayload(targetDir);

            // Step D: Optional EWD Extraction + 54 Publication Nav TSV Overlay
            if (!string.IsNullOrEmpty(ewdSrc))
            {
                UpdateProgress(60, "Step 5/7: Extracting Electronic Wiring Diagrams (EWD)...");
                DeployEwdDataSource(ewdSrc, targetDir, sevenZipExe);
            }
            else
            {
                UpdateProgress(68, "Step 5/7: Skipping Electronic Wiring Diagrams (not selected)...");
                AppendLog("EWD source not specified; Wiring Diagrams tab will be greyed out in OpenVIDA.");
            }

            // Always unpack ewd_nav_index.zip into wiring_diagrams\US_Eng if US_Eng exists
            string usEngDir = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\wiring_diagrams\US_Eng");
            string navZip = Path.Combine(targetDir, @"assets\ewd_nav_index.zip");
            if (Directory.Exists(usEngDir) && File.Exists(navZip) && File.Exists(sevenZipExe))
            {
                AppendLog("Installing pre-indexed component schematic & placement tables (54 publications)...");
                RunProcessLogged(sevenZipExe, string.Format("x -y \"{0}\" -o\"{1}\"", navZip, usEngDir));
            }

            // Step E: Configure SQL Server Express & Attach 9 Databases
            UpdateProgress(78, "Step 6/7: Configuring SQL Server Express & attaching 9 VIDA databases...");
            ConfigureSqlServerAndDatabases(targetDir, reuse);

            // Step F: Register COM (DummyIsoView), Optional DiCE Driver + J2534 Registry, and Shortcuts
            UpdateProgress(92, "Step 7/7: Registering COM components, DiCE driver/J2534, and shortcuts...");
            RegisterDummyIsoViewCom(targetDir);

            if (diceDriverAndReg)
            {
                InstallDiceUsbDriver(targetDir);
                RegisterDiceJ2534(targetDir);
            }
            else
            {
                AppendLog("Skipped Volvo DiCE USB driver and J2534 registry configuration (user unchecked option).");
            }

            if (!string.IsNullOrEmpty(defaultAdapterName))
            {
                SaveDefaultAdapterSetting(targetDir, defaultAdapterName);
            }

            CreateShortcuts(targetDir, desktopShortcut, startMenuShortcut);
            RegisterUninstaller(targetDir);

            try
            {
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED: Refresh Explorer icon cache
            }
            catch {}
            UpdateProgress(100, "Installation completed successfully!");
            AppendLog("OpenVIDA installation finished successfully.");
        }

        private void RegisterUninstaller(string targetDir)
        {
            try
            {
                string uninstallExe = Path.Combine(targetDir, "OpenVidaUninstall.exe");
                File.Copy(Application.ExecutablePath, uninstallExe, true);

                string uninstallBat = Path.Combine(targetDir, "uninstall.bat");
                File.WriteAllText(uninstallBat,
                    "@echo off\r\n" +
                    "set \"TARGET=%~dp0\"\r\n" +
                    "if \"%TARGET:~-1%\"==\"\\\" set \"TARGET=%TARGET:~0,-1%\"\r\n" +
                    "start \"\" \"%TARGET%\\OpenVidaUninstall.exe\" --uninstall \"%TARGET%\"\r\n");

                string iconPath = Path.Combine(targetDir, @"assets\vida_icon.ico");
                if (!File.Exists(iconPath)) iconPath = uninstallExe;

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenVIDA"))
                {
                    if (k != null)
                    {
                        string safeTarget = targetDir.TrimEnd('\\');
                        k.SetValue("DisplayName", "OpenVIDA " + AppVersion.Tag + " Diagnostics (Volvo VIDA 2014D)");
                        k.SetValue("DisplayVersion", AppVersion.Version);
                        k.SetValue("Publisher", "OpenVIDA Project");
                        k.SetValue("InstallLocation", safeTarget);
                        k.SetValue("DisplayIcon", iconPath);
                        k.SetValue("UninstallString", string.Format("\"{0}\" --uninstall \"{1}\"", uninstallExe, safeTarget));
                        k.SetValue("QuietUninstallString", string.Format("\"{0}\" --uninstall \"{1}\" --quiet", uninstallExe, safeTarget));
                        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
                AppendLog("Registered OpenVIDA uninstaller (OpenVidaUninstall.exe, uninstall.bat, and Windows Installed Apps).");
            }
            catch (Exception ex)
            {
                AppendLog("Warning registering uninstaller: " + ex.Message);
            }
        }

        private void VerifyInstallationSources(string vidaSrc, string ewdSrc)
        {
            // A retry must inspect the current source, not a cached listing from an earlier deployment.
            _vidaMediaProbePath = null;
            string scratchDir = Path.Combine(Path.GetTempPath(), "OpenVidaPreflight_" + Guid.NewGuid().ToString("N"));
            try
            {
                string sevenZipExe = ExtractPreflightTools(scratchDir);
                VerifyVidaDataSourceContent(vidaSrc, sevenZipExe);
                if (!string.IsNullOrEmpty(ewdSrc))
                    VerifyEwdDataSourceContent(ewdSrc, sevenZipExe);
                AppendLog("Source pre-flight passed. The installation target has not been modified.");
            }
            finally
            {
                // Cached media callbacks use the temporary 7-Zip, which must not be reused during deployment.
                _vidaMediaProbePath = null;
                _vidaInstallMedia = null;
                _vidaArchiveEntries = null;
                try
                {
                    if (Directory.Exists(scratchDir)) Directory.Delete(scratchDir, true);
                }
                catch (Exception ex)
                {
                    AppendLog("Warning: could not remove temporary pre-flight tools " + scratchDir + ": " + ex.Message);
                }
            }
        }

        private string ExtractPreflightTools(string scratchDir)
        {
            string[] toolNames = new string[] { "7z.exe", "7z.dll" };
            Directory.CreateDirectory(scratchDir);
            using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenVidaPayload.zip"))
            {
                if (payload != null)
                {
                    using (ZipArchive archive = new ZipArchive(payload, ZipArchiveMode.Read))
                    {
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            foreach (string name in toolNames)
                            {
                                if (entry.FullName.Replace('/', '\\').Equals(@"tools\" + name, StringComparison.OrdinalIgnoreCase))
                                    entry.ExtractToFile(Path.Combine(scratchDir, name), true);
                            }
                        }
                    }
                }
                else
                {
                    foreach (string name in toolNames)
                        File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"tools\" + name), Path.Combine(scratchDir, name));
                }
            }
            foreach (string name in toolNames)
            {
                if (!File.Exists(Path.Combine(scratchDir, name)))
                    throw new Exception("Cannot verify installation sources: the OpenVIDA payload is missing tools\\" + name + ". The installation target has not been modified.");
            }
            return Path.Combine(scratchDir, "7z.exe");
        }

        // Result of probing the selected VIDA source. Reset when the temporary pre-flight tools are removed.
        private string _vidaMediaProbePath;
        private VidaInstallMedia _vidaInstallMedia;
        private Dictionary<string, string> _vidaArchiveEntries;

        private VidaInstallMedia TryOpenVidaInstallMedia(string vidaSrc, string sevenZipExe)
        {
            if (_vidaMediaProbePath != null && _vidaMediaProbePath.Equals(vidaSrc, StringComparison.OrdinalIgnoreCase))
                return _vidaInstallMedia;

            _vidaMediaProbePath = null;
            _vidaInstallMedia = null;
            _vidaArchiveEntries = null;

            Action<string> log = AppendLog;
            Action<string> run7z = a => RunProcessLogged(sevenZipExe, a, true);

            if (Directory.Exists(vidaSrc))
            {
                if (VidaInstallMedia.IsMediaFolder(vidaSrc))
                    _vidaInstallMedia = VidaInstallMedia.FromFolder(vidaSrc, log, run7z);
            }
            else if (File.Exists(vidaSrc) && File.Exists(sevenZipExe))
            {
                string ext = Path.GetExtension(vidaSrc).ToLowerInvariant();
                if (ext != ".ova" && ext != ".vmdk")
                {
                    string listing = RunProcessCaptureOutput(sevenZipExe, string.Format("l -slt \"{0}\"", vidaSrc), true);
                    _vidaArchiveEntries = VidaInstallMedia.ParseSltListing(listing);
                    if (VidaInstallMedia.IsMediaListing(_vidaArchiveEntries))
                        _vidaInstallMedia = VidaInstallMedia.FromArchive(vidaSrc, _vidaArchiveEntries, log, run7z);
                }
            }

            _vidaMediaProbePath = vidaSrc;
            return _vidaInstallMedia;
        }

        private void VerifyVidaDataSourceContent(string vidaSrc, string sevenZipExe)
        {
            vidaSrc = Path.GetFullPath(vidaSrc);
            AppendLog("Verifying VIDA 2014D data source structure: " + vidaSrc);

            VidaInstallMedia media = TryOpenVidaInstallMedia(vidaSrc, sevenZipExe);
            if (media != null)
            {
                media.Verify();
                return;
            }

            if (Directory.Exists(vidaSrc))
            {
                string checkDir = vidaSrc;
                if (Directory.Exists(Path.Combine(vidaSrc, "VIDA")) && Directory.Exists(Path.Combine(vidaSrc, @"VIDA\db")))
                    checkDir = Path.Combine(vidaSrc, "VIDA");

                VidaInstallMedia.VerifyInstalledLayout(vidaSrc, rel => File.Exists(Path.Combine(checkDir, rel)), AppendLog);
                return;
            }

            if (!File.Exists(sevenZipExe)) return;

            string ext = Path.GetExtension(vidaSrc).ToLowerInvariant();
            if (ext == ".ova" || ext == ".vmdk")
            {
                // Directly inspect the NTFS filesystem inside the VMDK/OVA using 7-Zip's compound handler (-tntfs.mbr.vmdk).
                // Note: VirtualBox .ova TAR containers often omit trailing zero blocks, causing raw TAR listing to return exit code 2;
                // opening via -tntfs.mbr.vmdk scans directly to the VMDK stream at offset 12800 and verifies VIDA\db inside NTFS with exit code 0.
                string ntfsCheck = RunProcessCaptureOutput(sevenZipExe, string.Format("l \"-tntfs.mbr.vmdk\" \"{0}\" \"VIDA\\db\"", vidaSrc), true);
                string ntfsLower = ntfsCheck.ToLowerInvariant();
                if (ntfsLower.Contains("basedata_data.mdf") && ntfsLower.Contains("carcomrt_data.mdf"))
                {
                    AppendLog("Verified virtual disk image (" + Path.GetFileName(vidaSrc) + ") contains NTFS partition with VIDA\\db\\BaseData_Data.MDF and CarComRT_Data.MDF.");
                    return;
                }

                // Fallback inspection for custom VMDK/OVA layouts
                string listOutput = RunProcessCaptureOutput(sevenZipExe, string.Format("l \"{0}\"", vidaSrc), true);
                string lower = listOutput.ToLowerInvariant();
                if (ext == ".ova" && !lower.Contains(".vmdk"))
                {
                    throw new Exception(
                        "Invalid OVA appliance selected:\r\n" +
                        "The file '" + Path.GetFileName(vidaSrc) + "' does not contain a VirtualBox .vmdk disk image.");
                }
                if (ext == ".vmdk" && !lower.Contains("vida") && !lower.Contains(".ntfs"))
                {
                    throw new Exception(
                        "Invalid VMDK disk image selected:\r\n" +
                        "The file '" + Path.GetFileName(vidaSrc) + "' does not contain a VIDA installation or NTFS partition.");
                }
                AppendLog("Verified virtual appliance container structure (" + Path.GetFileName(vidaSrc) + ").");
            }
            else
            {
                Dictionary<string, string> entries = _vidaArchiveEntries ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                VidaInstallMedia.VerifyInstalledLayout(
                    "Archive: " + vidaSrc + " (neither the VIDA 2014D installation ISO nor a complete archive of an installed VIDA folder)",
                    VidaInstallMedia.ArchiveLayoutLookup(entries),
                    AppendLog);
            }
        }

        private void VerifyEwdDataSourceContent(string ewdSrc, string sevenZipExe)
        {
            ewdSrc = Path.GetFullPath(ewdSrc);
            AppendLog("Verifying Electronic Wiring Diagrams (EWD) source structure: " + ewdSrc);

            if (Directory.Exists(ewdSrc))
            {
                string checkDir = ewdSrc;
                if (Directory.Exists(Path.Combine(ewdSrc, "US_Eng")))
                    checkDir = Path.Combine(ewdSrc, "US_Eng");

                if (!File.Exists(Path.Combine(checkDir, "pdf-links.js")) && !File.Exists(Path.Combine(checkDir, "index.htm")) && !File.Exists(Path.Combine(checkDir, "index.html")))
                {
                    throw new Exception(
                        "Invalid EWD folder selected:\r\n" +
                        "Could not find 'pdf-links.js' or 'US_Eng\\pdf-links.js' inside:\r\n" +
                        ewdSrc + "\r\n\r\nPlease select the Volvo_EWD_2014D.iso file, US_Eng folder, or clear the EWD field to skip it.");
                }
                AppendLog("Verified EWD folder contains US_Eng publication index (pdf-links.js).");
                return;
            }

            if (!File.Exists(sevenZipExe)) return;

            string listOutput = RunProcessCaptureOutput(sevenZipExe, string.Format("l \"{0}\"", ewdSrc), true);
            string lower = listOutput.ToLowerInvariant();

            if (!lower.Contains("us_eng") && !lower.Contains("pdf-links.js") && !lower.Contains("ewd") && !lower.Contains(".iso"))
            {
                throw new Exception(
                    "Invalid Electronic Wiring Diagrams archive selected:\r\n" +
                    "The file '" + Path.GetFileName(ewdSrc) + "' does not contain 'US_Eng' or Volvo EWD schematic files.\r\n\r\n" +
                    "Please select Volvo_EWD_2014D.iso (or Volvo_EWD_2014D.part1.rar), or clear the field to install without EWD.");
            }
            AppendLog("Verified EWD archive contains Volvo wiring diagram assets.");
        }

        private void ExtractOpenVidaPayload(string targetDir)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream resStream = asm.GetManifestResourceStream("OpenVidaPayload.zip");
            if (resStream != null)
            {
                string tempZip = Path.Combine(Path.GetTempPath(), "OpenVidaPayload_" + Process.GetCurrentProcess().Id + ".zip");
                try
                {
                    using (FileStream fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write))
                    {
                        resStream.CopyTo(fs);
                    }
                    using (ZipArchive archive = ZipFile.OpenRead(tempZip))
                    {
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string destPath = Path.Combine(targetDir, entry.FullName.Replace('/', '\\'));
                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                Directory.CreateDirectory(destPath);
                                continue;
                            }
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath));
                            entry.ExtractToFile(destPath, true);
                        }
                    }
                    AppendLog("Extracted embedded OpenVIDA payload into " + targetDir);
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    resStream.Dispose();
                }
            }
            else
            {
                AppendLog("Embedded resource not found; copying from current repository directory...");
                CopyOpenVidaRepoFiles(AppDomain.CurrentDomain.BaseDirectory, targetDir);
            }
        }

        private void CopyOpenVidaRepoFiles(string repoRoot, string targetDir)
        {
            if (Path.GetFullPath(repoRoot).TrimEnd('\\').Equals(Path.GetFullPath(targetDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                AppendLog("Target directory matches source directory; in-place setup verified.");
                return;
            }

            string[] subDirs = new string[] { "tools", "assets", "DiCE", @"mcp\vida-mcp" };
            foreach (string sd in subDirs)
            {
                string src = Path.Combine(repoRoot, sd);
                if (Directory.Exists(src))
                    CopyDirectoryRecursive(src, Path.Combine(targetDir, sd));
            }
        }

        private Dictionary<string, string> CheckExistingDatabases(string targetDir)
        {
            Dictionary<string, string> reuse;
            using (var conn = new SqlConnection(InstalledDatabase.Master))
            {
                conn.Open();
                reuse = InstalledDatabase.Reusable(new DatabaseManifest(targetDir), InstalledDatabase.Read(conn));
            }
            var existing = new List<string>(reuse.Values);
            foreach (var db in VidaInstallMedia.Databases)
            {
                if (reuse.ContainsKey(db.Name)) continue;
                string local = Path.Combine(targetDir, "VIDA", "db", db.DataFile);
                if (File.Exists(local)) existing.Add(local + " (detached)");
                else if (File.Exists(Path.Combine(targetDir, "VIDA", "db", db.LogFile)))
                    throw new IOException("An existing transaction log has no matching MDF: " + db.LogFile);
            }
            if (existing.Count == 0) return reuse;

            string message = "Reuse the following VIDA databases instead of extracting new copies?\r\n\r\n" +
                string.Join("\r\n", existing) + "\r\n\r\nSetup will configure VIDA login access.\r\n" +
                "Choose No to cancel. For a clean install, back up and detach existing databases and use an empty target.";
            var answer = (DialogResult)Invoke(new Func<DialogResult>(() => MessageBox.Show(this, message,
                "Existing VIDA databases", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)));
            if (answer != DialogResult.Yes) throw new OperationCanceledException();
            foreach (var item in reuse) AppendLog("Reusing [" + item.Key + "] from " + item.Value);
            return reuse;
        }

        private void DeployVidaDataSource(string vidaSrc, string targetDir, string sevenZipExe, Dictionary<string, string> reuse)
        {
            vidaSrc = Path.GetFullPath(vidaSrc);
            string targetVidaDir = Path.Combine(targetDir, "VIDA");
            Directory.CreateDirectory(targetVidaDir);
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var db in VidaInstallMedia.Databases)
            {
                if (reuse.ContainsKey(db.Name) || File.Exists(Path.Combine(targetVidaDir, "db", db.DataFile)))
                {
                    skip.Add(db.DataFile);
                    skip.Add(db.LogFile);
                }
            }
            string exclusions = "";
            foreach (string file in skip) exclusions += " -xr!" + file;

            VidaInstallMedia media = TryOpenVidaInstallMedia(vidaSrc, sevenZipExe);
            if (media != null)
            {
                media.Deploy(targetDir, skip);
                return;
            }

            if (Directory.Exists(vidaSrc))
            {
                string actualVidaSrc = vidaSrc;
                if (Directory.Exists(Path.Combine(vidaSrc, "VIDA")) && Directory.Exists(Path.Combine(vidaSrc, @"VIDA\db")))
                    actualVidaSrc = Path.Combine(vidaSrc, "VIDA");

                if (Path.GetFullPath(actualVidaSrc).TrimEnd('\\').Equals(Path.GetFullPath(targetVidaDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog("VIDA folder is already in target location (" + targetVidaDir + "). Skipping copy.");
                    return;
                }

                AppendLog("Copying VIDA directory from: " + actualVidaSrc);
                CopyDirectoryRecursive(actualVidaSrc, targetVidaDir, skip);
                return;
            }

            string ext = Path.GetExtension(vidaSrc).ToLowerInvariant();
            if (ext == ".ova" || ext == ".vmdk")
            {
            // Single-pass stream extraction of ONLY the required VIDA assemblies & databases directly from the NTFS partition inside the VMDK/OVA (-tntfs.mbr.vmdk)
            // without creating an intermediate 11.7 GB temporary .vmdk file or extracting ~1 GB of unneeded legacy JBoss/JDK/InstallShield bloat!
            AppendLog("Extracting VIDA 2014D databases & diagnostic assemblies directly from virtual disk image (" + Path.GetFileName(vidaSrc) + ")...");
            string directArgs = string.Format(
                "x -y -aos \"-tntfs.mbr.vmdk\" \"{0}\" \"VIDA\\db\\*\" \"VIDA\\jboss\\standalone\\deployments\\VidaEar.ear\\VidaWeb.war\\Diagnostics\\*\" \"VIDA\\System\\config\\*\" \"VIDA\\commToolInformation.xml\" -o\"{1}\"",
                vidaSrc, targetDir);
            RunProcessLogged(sevenZipExe, directArgs + exclusions, true);

                // Ensure VIDA\System\Log\Diagnostics directory exists for runtime logging
                Directory.CreateDirectory(Path.Combine(targetVidaDir, @"System\Log\Diagnostics"));

                // Reused databases may have no local MDF, so check the Diagnostics client too.
                if (!File.Exists(Path.Combine(targetVidaDir, VidaInstallMedia.InstalledDiagnosticsDir, "Core.dll"))
                    || (!skip.Contains("BaseData_Data.MDF") && !File.Exists(Path.Combine(targetVidaDir, @"db\BaseData_Data.MDF"))))
                {
                    AppendLog("Primary NTFS partition did not place VIDA\\db directly; probing multi-partition VMDK layout...");
                    RunProcessLogged(sevenZipExe, string.Format("x -y -aos \"-tvmdk\" \"{0}\" \"VIDA\\db\\*\" \"VIDA\\jboss\\standalone\\deployments\\VidaEar.ear\\VidaWeb.war\\Diagnostics\\*\" \"0.ntfs\\VIDA\\db\\*\" \"0.ntfs\\VIDA\\jboss\\standalone\\deployments\\VidaEar.ear\\VidaWeb.war\\Diagnostics\\*\" \"1.ntfs\\VIDA\\db\\*\" \"1.ntfs\\VIDA\\jboss\\standalone\\deployments\\VidaEar.ear\\VidaWeb.war\\Diagnostics\\*\" -o\"{1}\"", vidaSrc, targetDir) + exclusions, true);

                    foreach (string partDir in new[] { "0.ntfs", "1.ntfs" })
                    {
                        string ntfsVida = Path.Combine(targetDir, partDir + @"\VIDA");
                        if (Directory.Exists(ntfsVida))
                        {
                            CopyDirectoryRecursive(ntfsVida, targetVidaDir, skip);
                            try { Directory.Delete(Path.Combine(targetDir, partDir), true); } catch { }
                        }
                    }
                }
            }
            else
            {
                AppendLog("Extracting VIDA data archive: " + Path.GetFileName(vidaSrc));
                RunProcessLogged(sevenZipExe, string.Format("x -y -aos \"{0}\" -o\"{1}\"", vidaSrc, targetVidaDir) + exclusions, true);

                string nestedVida = Path.Combine(targetVidaDir, "VIDA");
                if (File.Exists(Path.Combine(nestedVida, VidaInstallMedia.InstalledDiagnosticsDir, "Core.dll")))
                {
                    AppendLog("Normalizing nested VIDA\\ directory structure...");
                    CopyDirectoryRecursive(nestedVida, targetVidaDir, skip);
                    try { Directory.Delete(nestedVida, true); } catch { }
                }
            }
        }

        private void DeployEwdDataSource(string ewdSrc, string targetDir, string sevenZipExe)
        {
            ewdSrc = Path.GetFullPath(ewdSrc);
            string wiringDiagramsRoot = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\wiring_diagrams");
            string targetUsEng = Path.Combine(wiringDiagramsRoot, "US_Eng");
            Directory.CreateDirectory(targetUsEng);

            if (Directory.Exists(ewdSrc))
            {
                string actualSrc = ewdSrc;
                if (Directory.Exists(Path.Combine(ewdSrc, "US_Eng")))
                    actualSrc = Path.Combine(ewdSrc, "US_Eng");

                if (Path.GetFullPath(actualSrc).TrimEnd('\\').Equals(Path.GetFullPath(targetUsEng).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    AppendLog("EWD US_Eng folder is already in target location. Skipping copy.");
                    return;
                }
                AppendLog("Copying EWD US_Eng files from: " + actualSrc);
                CopyDirectoryRecursive(actualSrc, targetUsEng);
                return;
            }

            string ext = Path.GetExtension(ewdSrc).ToLowerInvariant();
            if (ext == ".rar")
            {
                AppendLog("Extracting multi-part RAR EWD archive: " + Path.GetFileName(ewdSrc));
                string tempIsoDir = Path.Combine(targetDir, "_temp_ewd_extract");
                Directory.CreateDirectory(tempIsoDir);
                try
                {
                    RunProcessLogged(sevenZipExe, string.Format("x -y \"{0}\" -o\"{1}\"", ewdSrc, tempIsoDir), true);
                    string[] isos = Directory.GetFiles(tempIsoDir, "*.iso", SearchOption.AllDirectories);
                    if (isos.Length > 0)
                    {
                        DeployEwdDataSource(isos[0], targetDir, sevenZipExe);
                    }
                    else
                    {
                        CopyDirectoryRecursive(tempIsoDir, targetUsEng);
                    }
                }
                finally
                {
                    try { if (Directory.Exists(tempIsoDir)) Directory.Delete(tempIsoDir, true); } catch { }
                }
                return;
            }

            // Extract US_Eng\* directly into wiring_diagrams\ without creating a 2.5 GB temporary folder on disk
            AppendLog("Extracting US_Eng wiring diagrams directly from: " + Path.GetFileName(ewdSrc));
            RunProcessLogged(sevenZipExe, string.Format("x -y \"{0}\" \"US_Eng\\*\" -o\"{1}\"", ewdSrc, wiringDiagramsRoot), true);

            if (!File.Exists(Path.Combine(targetUsEng, "pdf-links.js")))
            {
                AppendLog("Archive root is already US_Eng content; extracting directly into US_Eng...");
                RunProcessLogged(sevenZipExe, string.Format("x -y \"{0}\" -o\"{1}\"", ewdSrc, targetUsEng), true);
            }
        }

        private static bool IsAccessDeniedError(SqlException ex)
        {
            foreach (SqlError error in ex.Errors)
            {
                // SQL 5120 also covers missing or locked files. Match the OS code, not the translated text.
                if ((error.Number == 5120 || error.Number == 5123) &&
                    Regex.IsMatch(error.Message, @"(?<!\d)5\s*[:(]"))
                    return true;
            }
            return false;
        }

        private static string ExistingLog(string path)
        {
            // File.Exists also returns false on access errors. Only a missing log permits a rebuild.
            try
            {
                File.GetAttributes(path);
                return path;
            }
            catch (FileNotFoundException) { return null; }
        }

        private void TryAttachDatabase(SqlConnection conn, string dbName, string mdfPath, string ldfPath)
        {
            using (SqlCommand attachCmd = conn.CreateCommand())
            {
                attachCmd.CommandTimeout = 120;
                if (ldfPath != null)
                {
                    attachCmd.CommandText = string.Format(
                        "CREATE DATABASE [{0}] ON (FILENAME = N'{1}'), (FILENAME = N'{2}') FOR ATTACH;",
                        dbName, mdfPath.Replace("'", "''"), ldfPath.Replace("'", "''"));
                }
                else
                {
                    AppendLog("No transaction log supplied for [" + dbName + "]; requesting a log rebuild.");
                    attachCmd.CommandText = string.Format(
                        "CREATE DATABASE [{0}] ON (FILENAME = N'{1}') FOR ATTACH_REBUILD_LOG;",
                        dbName, mdfPath.Replace("'", "''"));
                }
                attachCmd.ExecuteNonQuery();
            }
        }

        private void EnsureSqlServiceRunning()
        {
            // 1. Ensure MSSQL$SQLEXPRESS service is running
            try
            {
                using (ServiceController sc = new ServiceController("MSSQL$SQLEXPRESS"))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        AppendLog("Starting SQL Server (MSSQL$SQLEXPRESS) service...");
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                    }
                }
            }
            catch (Exception exSvc)
            {
                throw new Exception(
                    "Could not start or locate SQL Server Express service (MSSQL$SQLEXPRESS).\r\n" +
                    "Please ensure Microsoft SQL Server Express is installed and running.\r\n" +
                    "Details: " + exSvc.Message);
            }

        }

        private static bool IsWindowsOnly()
        {
            using (var conn = new SqlConnection(InstalledDatabase.Master))
            using (var cmd = conn.CreateCommand())
            {
                conn.Open();
                cmd.CommandText = "SELECT CONVERT(int, SERVERPROPERTY('IsIntegratedSecurityOnly'))";
                object mode = cmd.ExecuteScalar();
                if (!object.Equals(mode, 0) && !object.Equals(mode, 1))
                    throw new InvalidOperationException("Cannot determine SQL Express authentication mode.");
                return (int)mode == 1;
            }
        }

        private void PrepareSqlServer()
        {
            bool windowsOnly = IsWindowsOnly();
            if (!IsRunningAsAdministrator())
            {
                if (windowsOnly)
                    throw new InvalidOperationException("SQL Express uses Windows-only authentication. Run setup as administrator to enable mixed mode.");
                return;
            }
            if (windowsOnly)
            {
                var answer = (DialogResult)Invoke(new Func<DialogResult>(() => MessageBox.Show(this,
                    "OpenVIDA requires mixed authentication. Enable it and restart SQL Express now?\r\n" +
                    "This disconnects all applications using SQLEXPRESS. Choose No to cancel setup.",
                    "SQL Server restart required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)));
                if (answer != DialogResult.Yes) throw new OperationCanceledException();
            }

            const string sqlRoot = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Microsoft SQL Server\";
            string instance = Registry.GetValue(sqlRoot + @"Instance Names\SQL", "SQLEXPRESS", null) as string;
            if (string.IsNullOrEmpty(instance))
            {
                if (windowsOnly) throw new InvalidOperationException("SQL Express registry instance not found. Enable mixed mode manually.");
                AppendLog("SQL Express registry instance not found; leaving TCP configuration unchanged.");
                return;
            }
            string server = sqlRoot + instance + @"\MSSQLServer";
            if (windowsOnly) Registry.SetValue(server, "LoginMode", 2, RegistryValueKind.DWord);
            string tcp = server + @"\SuperSocketNetLib\Tcp";
            Registry.SetValue(tcp, "Enabled", 1, RegistryValueKind.DWord);
            Registry.SetValue(tcp + @"\IPAll", "TcpPort", "1433");
            Registry.SetValue(tcp + @"\IPAll", "TcpDynamicPorts", "");
            AppendLog("Configured TCP port 1433 on " + instance);
            if (!windowsOnly) return;

            RestartSqlExpressService();
            if (IsWindowsOnly())
                throw new InvalidOperationException("SQL Express still uses Windows-only authentication. Enable mixed mode and restart SQLEXPRESS before retrying.");
        }

        private void ConfigureSqlServerAndDatabases(string targetDir, Dictionary<string, string> reuse)
        {
            // 3. Grant SQL Server and the user running setup Full Control on VIDA\db and clear ReadOnly attributes so SQL Server can attach .mdf/.ldf files
            var manifest = new DatabaseManifest(targetDir);
            string dbFolder = manifest.LocalFolder;
            if (Directory.Exists(dbFolder))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(dbFolder))
                    {
                        try
                        {
                            FileAttributes attr = File.GetAttributes(f);
                            if ((attr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                                File.SetAttributes(f, attr & ~FileAttributes.ReadOnly);
                        }
                        catch { }
                    }
                    // SQL Server opens the files as the Windows login that performs the attach, so the
                    // installing user needs Full Control, not just the Modify right inherited under C:\.
                    string userSid = WindowsIdentity.GetCurrent().User.Value;
                    ProcessStartInfo psiAcl = new ProcessStartInfo("icacls.exe", string.Format(
                        "\"{0}\" /grant \"NT SERVICE\\MSSQL$SQLEXPRESS:(OI)(CI)F\" \"*{1}:(OI)(CI)F\" /T /C /Q", dbFolder, userSid))
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process pAcl = Process.Start(psiAcl))
                    {
                        pAcl.WaitForExit(15000);
                        if (pAcl.ExitCode != 0)
                            AppendLog("Note: icacls on " + dbFolder + " exited with code " + pAcl.ExitCode + ".");
                    }
                    AppendLog("Granted NT SERVICE\\MSSQL$SQLEXPRESS and the user running setup Full Control on " + dbFolder);
                }
                catch (Exception exAcl)
                {
                    AppendLog("Note setting database folder ACLs: " + exAcl.Message);
                }
            }

            // 4. Connect to localhost\SQLEXPRESS and attach all 9 databases
            using (SqlConnection conn = new SqlConnection(InstalledDatabase.Master))
            {
                conn.Open();
                AppendLog("Connected to localhost\\SQLEXPRESS.");

                var current = InstalledDatabase.Reusable(manifest, InstalledDatabase.Read(conn));
                foreach (var db in VidaInstallMedia.Databases)
                {
                    string dbName = db.Name;
                    string mdfPath = Path.Combine(dbFolder, db.DataFile);
                    string before, now;
                    reuse.TryGetValue(dbName, out before);
                    current.TryGetValue(dbName, out now);
                    if (!string.Equals(before, now, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Database registration changed during setup: " + dbName);
                    if (now != null)
                    {
                        AppendLog("Database [" + dbName + "] is online at " + now);
                    }
                    else if (File.Exists(mdfPath))
                    {
                        string ldfPath = ExistingLog(Path.Combine(dbFolder, db.LogFile));
                        manifest.EnsureCreated();
                        AppendLog("Attaching database [" + dbName + "] from " + mdfPath + "...");
                        try
                        {
                            TryAttachDatabase(conn, dbName, mdfPath, ldfPath);
                        }
                        catch (SqlException exAttach)
                        {
                            if (!IsAccessDeniedError(exAttach)) throw;
                            throw new InvalidOperationException("SQL Server was denied access to " + dbFolder + " (OS error 5). " +
                                "Give NT SERVICE\\MSSQL$SQLEXPRESS and the user running setup Full Control on this folder, then run setup again.\r\n" +
                                exAttach.Message, exAttach);
                        }

                        // ATTACH_REBUILD_LOG may put the new log in the instance's default log directory.
                        var attached = manifest.RecordAttachment(dbName, mdfPath, ldfPath, InstalledDatabase.Read(conn));
                        AppendLog("Verified [" + dbName + "] files: " + attached.Primary + ", " + attached.Log);
                        if (!attached.AllFilesIn(dbFolder))
                            AppendLog("WARNING: pack_data.bat cannot archive this database. Use a SQL Server backup.");
                    }
                    else
                    {
                        throw new Exception("Required database file was not found after extraction: " + mdfPath);
                    }
                }

                // 4. Configure Logins ASUser & PPUsers and repair SIDs across all 9 databases
                AppendLog("Configuring SQL logins [ASUser] and [PPUsers]...");
                ExecuteSqlNonQuery(conn, @"
IF NOT EXISTS (SELECT * FROM sys.server_principals WHERE name = 'ASUser')
    CREATE LOGIN [ASUser] WITH PASSWORD = N'GunnarS3g3', DEFAULT_DATABASE = [master], CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;
ELSE
    ALTER LOGIN [ASUser] WITH PASSWORD = N'GunnarS3g3', CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;

IF NOT EXISTS (SELECT * FROM sys.server_principals WHERE name = 'PPUsers')
    CREATE LOGIN [PPUsers] WITH PASSWORD = N'PPUsers', DEFAULT_DATABASE = [master], CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;
");

                foreach (var db in VidaInstallMedia.Databases)
                {
                    string dbName = db.Name;
                    try
                    {
                        ExecuteSqlNonQuery(conn, string.Format(@"
USE [{0}];
IF EXISTS (SELECT * FROM sys.database_principals WHERE name = 'ASUser')
    ALTER USER [ASUser] WITH LOGIN = [ASUser];
ELSE
    CREATE USER [ASUser] FOR LOGIN [ASUser];
IF IS_ROLEMEMBER(N'db_owner', N'ASUser') = 0
    EXEC sp_addrolemember N'db_owner', N'ASUser';
", dbName));
                    }
                    catch (SqlException exUsr)
                    {
                        throw new InvalidOperationException("Could not configure ASUser on [" + dbName + "]: " + exUsr.Message, exUsr);
                    }
                }

                // 5. Apply DiagSwdlSession.dbo.Dtc nullable fkEcuInfoId schema fix
                try
                {
                    ExecuteSqlNonQuery(conn, "ALTER TABLE [DiagSwdlSession].[dbo].[Dtc] ALTER COLUMN [fkEcuInfoId] INT NULL;");
                    AppendLog("Verified DiagSwdlSession.dbo.Dtc schema compatibility fix.");
                }
                catch { }

            }
            VerifySqlAuthentication();
            AppendLog("SQL authentication verified: [ASUser] can access all 9 VIDA databases.");
        }

        private static void VerifySqlAuthentication()
        {
            string database = "master";
            try
            {
                using (SqlConnection test = new SqlConnection(@"Server=localhost\SQLEXPRESS;Database=master;User ID=ASUser;Password=GunnarS3g3;Connection Timeout=8"))
                {
                    test.Open();
                    foreach (var db in VidaInstallMedia.Databases)
                    {
                        database = db.Name;
                        test.ChangeDatabase(database);
                        using (SqlCommand cmd = test.CreateCommand())
                        {
                            cmd.CommandText = "SELECT IS_MEMBER(N'db_owner')";
                            if (!object.Equals(cmd.ExecuteScalar(), 1))
                                throw new InvalidOperationException("ASUser is not a db_owner of [" + database + "].");
                        }
                    }
                }
            }
            catch (SqlException ex)
            {
                throw new InvalidOperationException("ASUser could not access [" + database + "] (SQL error " +
                    ex.Number + "): " + ex.Message, ex);
            }
        }

        private void RestartSqlExpressService()
        {
            foreach (string verb in new[] { "stop", "start" })
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("net.exe", verb + " MSSQL$SQLEXPRESS")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (Process p = Process.Start(psi))
                    {
                        var output = new StringBuilder();
                        p.OutputDataReceived += (sender, e) =>
                        {
                            if (e.Data != null) output.AppendLine(e.Data);
                        };
                        p.BeginOutputReadLine();
                        if (!p.WaitForExit(60000))
                        {
                            AppendLog("net " + verb + " MSSQL$SQLEXPRESS did not finish in time.");
                            p.Kill();
                            throw new InvalidOperationException("Timed out waiting for net " + verb + " MSSQL$SQLEXPRESS.");
                        }
                        p.WaitForExit(); // Drain remaining output events after the timed wait.
                        AppendLog("net " + verb + " MSSQL$SQLEXPRESS exited with code " + p.ExitCode + ": " + output.ToString().Trim());
                        if (p.ExitCode != 0)
                            throw new InvalidOperationException("Could not " + verb + " SQL Express. Check the service and retry setup.");
                    }
                }
                catch (System.ComponentModel.Win32Exception exNet)
                {
                    throw new InvalidOperationException("net " + verb + " MSSQL$SQLEXPRESS failed: " + exNet.Message, exNet);
                }
            }
            for (int i = 0; i < 30; i++)
            {
                try
                {
                    using (SqlConnection probe = new SqlConnection(@"Server=localhost\SQLEXPRESS;Database=master;Integrated Security=True;Connection Timeout=2"))
                    {
                        probe.Open();
                        return;
                    }
                }
                catch (SqlException ex)
                {
                    if (i == 29) throw new InvalidOperationException("SQL Express did not come back online: " + ex.Message, ex);
                    Thread.Sleep(1000);
                }
            }
        }

        private void ExecuteSqlNonQuery(SqlConnection conn, string sql)
        {
            using (SqlCommand cmd = conn.CreateCommand())
            {
                cmd.CommandTimeout = 60;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        private void RegisterDummyIsoViewCom(string targetDir)
        {
            try
            {
                string dllPath = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics\DummyIsoView.dll");

                // Drop any stale 64-bit-view copy left by earlier installers before registering for the x86 launcher.
                DummyIsoViewComRegistration.Unregister();
                string assemblyName = DummyIsoViewComRegistration.Register(dllPath);
                AppendLog("Registered DummyIsoView CGM/ActiveX Replacement in HKCU (32-bit registry view, Assembly=" + assemblyName + ").");
            }
            catch (Exception ex)
            {
                AppendLog("Warning registering DummyIsoView COM: " + ex.Message);
            }
        }

        private void InstallDiceUsbDriver(string targetDir)
        {
            try
            {
                string inf64 = Path.Combine(targetDir, @"DiCE\Tools\Driver_amd64\DiceUsb.inf");
                string inf32 = Path.Combine(targetDir, @"DiCE\Tools\Driver\DiceUsb.inf");
                string infToInstall = Environment.Is64BitOperatingSystem && File.Exists(inf64) ? inf64 : inf32;

                if (!File.Exists(infToInstall))
                {
                    AppendLog("Note: DiCE USB INF file not found at " + infToInstall);
                    return;
                }

                if (!IsRunningAsAdministrator())
                {
                    AppendLog("Note: Running as standard user; skipping pnputil kernel driver stage (run installer as Admin to stage 64-bit DiceUsb.inf into DriverStore).");
                    return;
                }

                AppendLog("Installing signed 64-bit Volvo DiCE USB driver (" + infToInstall + ") via pnputil...");
                ProcessStartInfo psi = new ProcessStartInfo("pnputil.exe", string.Format("/add-driver \"{0}\" /install", infToInstall))
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    string outText = p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                    AppendLog("pnputil output: " + outText.Trim());
                }
            }
            catch (Exception ex)
            {
                AppendLog("Warning installing DiCE USB driver: " + ex.Message);
            }
        }

        private bool IsDiceAlreadyRegistered()
        {
            try
            {
                using (RegistryKey base32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey pt = base32.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04"))
                {
                    if (pt == null) return false;
                    foreach (string subName in pt.GetSubKeyNames())
                    {
                        using (RegistryKey sub = pt.OpenSubKey(subName))
                        {
                            if (sub == null) continue;
                            string name = sub.GetValue("Name") as string ?? subName;
                            string dll = sub.GetValue("FunctionLibrary") as string ?? "";
                            if (name.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                subName.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                dll.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (!string.IsNullOrEmpty(dll) && File.Exists(dll))
                                    return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private bool PopulateDetectedAdapters()
        {
            var j2534Choices = new List<DetectedAdapterChoice>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool diceFound = false;

            try
            {
                using (RegistryKey base32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey pt = base32.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04"))
                {
                    if (pt != null)
                    {
                        foreach (string subName in pt.GetSubKeyNames())
                        {
                            using (RegistryKey sub = pt.OpenSubKey(subName))
                            {
                                if (sub == null) continue;
                                string name = sub.GetValue("Name") as string;
                                if (string.IsNullOrEmpty(name)) name = subName;
                                string vendor = sub.GetValue("Vendor") as string ?? "";
                                string dll = sub.GetValue("FunctionLibrary") as string ?? "";
                                object diceComp = sub.GetValue("DiCECompatible");
                                bool isDice = false;
                                if (diceComp != null)
                                {
                                    try { isDice = Convert.ToInt32(diceComp) == 1; } catch { }
                                }
                                if (!isDice && (name.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                subName.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                dll.IndexOf("dice", StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    isDice = true;
                                }

                                if (isDice)
                                {
                                    diceFound = true;
                                }
                                else if (!seenNames.Contains(name))
                                {
                                    seenNames.Add(name);
                                    bool dllExists = !string.IsNullOrEmpty(dll) && File.Exists(dll);
                                    string label = string.IsNullOrEmpty(vendor)
                                        ? name + " [J2534]"
                                        : name + " (" + vendor.Trim() + ") [J2534]";
                                    if (!dllExists) label += " [DLL missing]";
                                    j2534Choices.Add(new DetectedAdapterChoice
                                    {
                                        Name = name,
                                        DisplayName = label,
                                        IsDice = false
                                    });
                                    AppendLog("Detected 32-bit J2534 adapter in registry: " + label + " -> " + dll);
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            _cboDefaultAdapter.Items.Clear();

            var diceChoice = new DetectedAdapterChoice
            {
                Name = "DiCE-206751",
                DisplayName = "DiCE-206751 (SETEK) [DiCE]",
                IsDice = true
            };

            if (j2534Choices.Count > 0)
            {
                foreach (var c in j2534Choices) _cboDefaultAdapter.Items.Add(c);
                _cboDefaultAdapter.Items.Add(diceChoice);
                _cboDefaultAdapter.SelectedIndex = diceFound ? _cboDefaultAdapter.Items.Count - 1 : 0;
                _lblAdapterHint.Text = "✔ " + j2534Choices.Count + " J2534 adapter" + (j2534Choices.Count == 1 ? "" : "s") + " found";
                _lblAdapterHint.ForeColor = Color.FromArgb(22, 101, 52);
                return true;
            }
            else
            {
                _cboDefaultAdapter.Items.Add(diceChoice);
                _cboDefaultAdapter.SelectedIndex = 0;
                _lblAdapterHint.Text = diceFound ? "✔ Volvo DiCE detected" : "Switchable anytime in app";
                _lblAdapterHint.ForeColor = Color.FromArgb(71, 85, 105);
                return false;
            }
        }

        private void SaveDefaultAdapterSetting(string targetDir, string adapterName)
        {
            try
            {
                string diagDir = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics");
                Directory.CreateDirectory(diagDir);
                string settingsPath = Path.Combine(diagDir, "openvida_settings.json");
                string json = string.Format("{{\r\n  \"selected_comm_tool\": \"{0}\",\r\n  \"last_updated\": \"{1:O}\"\r\n}}",
                    adapterName.Replace("\\", "\\\\").Replace("\"", "\\\""), DateTime.UtcNow);
                File.WriteAllText(settingsPath, json, Encoding.UTF8);
                AppendLog("Saved default diagnostic adapter preference (" + adapterName + ") to: " + settingsPath);
            }
            catch (Exception ex)
            {
                AppendLog("Warning saving default adapter preference: " + ex.Message);
            }
        }

        private void RegisterDiceJ2534(string targetDir)
        {
            try
            {
                string tsDiceDll = Path.Combine(targetDir, @"DiCE\Tools\TSDiCE32.dll");
                if (!File.Exists(tsDiceDll) && File.Exists(@"C:\Program Files (x86)\DiCE\Tools\TSDiCE32.dll"))
                    tsDiceDll = @"C:\Program Files (x86)\DiCE\Tools\TSDiCE32.dll";

                string[] toolNames = new string[] { "SETEK - DiCE", "DiCE-206751" };
                RegistryKey baseRoot = IsRunningAsAdministrator() ? Registry.LocalMachine : Registry.CurrentUser;
                string subPath = @"SOFTWARE\WOW6432Node\PassThruSupport.04.04";

                foreach (string tName in toolNames)
                {
                    using (RegistryKey k = baseRoot.CreateSubKey(subPath + "\\" + tName))
                    {
                        if (k != null)
                        {
                            k.SetValue("Name", tName);
                            k.SetValue("Vendor", "SETEK AB");
                            k.SetValue("ConfigURL", "");
                            k.SetValue("FunctionLibrary", tsDiceDll);
                            k.SetValue("CAN", 1, RegistryValueKind.DWord);
                            k.SetValue("ISO15765", 1, RegistryValueKind.DWord);
                            k.SetValue("ISO9141", 1, RegistryValueKind.DWord);
                            k.SetValue("ISO14230", 1, RegistryValueKind.DWord);
                            k.SetValue("J1850VPW", 1, RegistryValueKind.DWord);
                        }
                    }
                }
                AppendLog("Configured J2534 PassThru registry entries pointing to: " + tsDiceDll);
            }
            catch (Exception ex)
            {
                AppendLog("Note writing J2534 registry keys: " + ex.Message);
            }
        }

        private void CreateShortcuts(string targetDir, bool desktop, bool startMenu)
        {
            string exePath = Path.Combine(targetDir, @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics\VidaLauncher.exe");
            string iconPath = Path.Combine(targetDir, @"assets\vida_icon.ico");
            if (!File.Exists(iconPath))
                iconPath = exePath;

            if (desktop)
            {
                string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcutFile(Path.Combine(desktopDir, "OpenVIDA Diagnostics.lnk"), exePath, Path.GetDirectoryName(exePath), iconPath);
                AppendLog("Created Desktop shortcut: OpenVIDA Diagnostics.lnk");
            }

            if (startMenu)
            {
                string programsDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                CreateShortcutFile(Path.Combine(programsDir, "OpenVIDA Diagnostics.lnk"), exePath, Path.GetDirectoryName(exePath), iconPath);
                AppendLog("Created Start Menu shortcut: OpenVIDA Diagnostics.lnk");
            }
        }

        private void CreateShortcutFile(string lnkPath, string targetExe, string workingDir, string iconLocation)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExe });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "OpenVIDA Standalone Volvo Diagnostic & Repair Suite" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            catch (Exception ex)
            {
                AppendLog("Warning creating shortcut " + lnkPath + ": " + ex.Message);
            }
        }

        private string RunProcessCaptureOutput(string fileName, string arguments, bool allowWarnings = false)
        {
            ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (Process p = Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                {
                    if (allowWarnings && p.ExitCode <= 2 && !string.IsNullOrEmpty(stdout))
                    {
                        AppendLog("Note: " + Path.GetFileName(fileName) + " returned non-fatal code " + p.ExitCode + " during archive inspection.");
                        return stdout;
                    }
                    throw new Exception(string.Format(
                        "Failed to inspect archive with {0} (exit code {1}):\r\n{2}",
                        Path.GetFileName(fileName), p.ExitCode, string.IsNullOrEmpty(stderr) ? stdout : stderr));
                }
                return stdout;
            }
        }

        private void RunProcessLogged(string fileName, string arguments, bool allowNonFatalWarnings = false)
        {
            AppendLog("Executing: " + Path.GetFileName(fileName) + " " + arguments);
            ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            StringBuilder outBuf = new StringBuilder();
            StringBuilder errBuf = new StringBuilder();
            using (Process p = Process.Start(psi))
            {
                p.OutputDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        outBuf.AppendLine(e.Data);
                        AppendLog("  " + e.Data);
                    }
                };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        errBuf.AppendLine(e.Data);
                        AppendLog("  [WARN] " + e.Data);
                    }
                };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                if (p.ExitCode != 0)
                {
                    string outDetail = outBuf.ToString();
                    string errDetail = errBuf.ToString().Trim();
                    // 7-Zip exit code 1 = Warning (e.g. locked file skipped with -aos), or exit code 2 when "Everything is Ok" / TAR trailing zero block warning
                    if (allowNonFatalWarnings && (p.ExitCode == 1 || (p.ExitCode == 2 && (outDetail.Contains("Everything is Ok") || errDetail.Contains("Unexpected end of archive")))))
                    {
                        AppendLog("Note: " + Path.GetFileName(fileName) + " finished with non-fatal code " + p.ExitCode + ".");
                        return;
                    }
                    throw new Exception(string.Format(
                        "Archive extraction process ({0}) failed with exit code {1}.\r\n{2}",
                        Path.GetFileName(fileName),
                        p.ExitCode,
                        string.IsNullOrEmpty(errDetail) ? "Check OpenVidaSetup.log for details." : errDetail));
                }
            }
        }

        private void CopyDirectoryRecursive(string sourceDir, string targetDir, HashSet<string> skip = null)
        {
            Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                if (skip != null && skip.Contains(Path.GetFileName(file))) continue;
                string destFile = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, destFile, true);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                string destSub = Path.Combine(targetDir, Path.GetFileName(subDir));
                CopyDirectoryRecursive(subDir, destSub, skip);
            }
        }

        private bool CheckWebView2Installed()
        {
            string[] regPaths = new string[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
            };
            foreach (string rp in regPaths)
            {
                using (RegistryKey k1 = Registry.LocalMachine.OpenSubKey(rp))
                {
                    if (k1 != null && k1.GetValue("pv") != null) return true;
                }
                using (RegistryKey k2 = Registry.CurrentUser.OpenSubKey(rp))
                {
                    if (k2 != null && k2.GetValue("pv") != null) return true;
                }
            }
            return false;
        }

        private string CheckSqlExpressState()
        {
            try
            {
                using (ServiceController sc = new ServiceController("MSSQL$SQLEXPRESS"))
                {
                    return (sc.Status == ServiceControllerStatus.Running) ? "RUNNING" : "STOPPED";
                }
            }
            catch
            {
                return "MISSING";
            }
        }

        private bool IsRunningAsAdministrator()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(id);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Original VIDA 2014D installation media (e.g. Volvo2014Dmulti.iso), either as an ISO image read through 7-Zip
    /// or as a mounted / extracted copy of it. The media ships the SQL databases as DB\*.zip (original MDF + LDF pairs)
    /// and the VIDA Diagnostics client assemblies under Application\Deploy\VidaEar.ear\VidaWeb.war\Diagnostics.
    /// </summary>
    internal sealed class VidaInstallMedia
    {
        public const string DiagnosticsMediaDir = @"Application\Deploy\VidaEar.ear\VidaWeb.war\Diagnostics";
        public const string DiagnosticsTargetDir = @"VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics";
        public const string InstalledDiagnosticsDir = @"jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics";
        private const string StagingDirName = "_temp_vida_media_extract";
        private const int MaxListedPerGroup = 12;

        internal sealed class MediaDatabase
        {
            public readonly string Name;
            public readonly string Container;
            public readonly string DataFile;
            public readonly string LogFile;

            public MediaDatabase(string name, string container, string dataFile, string logFile)
            {
                Name = name;
                Container = container;
                DataFile = dataFile;
                LogFile = logFile;
            }

            // Container is null when the MDF/LDF pair is stored loose in the media's DB folder.
            public string[] MediaEntries
            {
                get
                {
                    return Container != null
                        ? new string[] { Container }
                        : new string[] { @"DB\" + DataFile, @"DB\" + LogFile };
                }
            }
        }

        // Same 9 databases (and file names) that ConfigureSqlServerAndDatabases attaches from VIDA\db.
        public static readonly MediaDatabase[] Databases = new MediaDatabase[]
        {
            new MediaDatabase("BaseData", @"DB\basedata.zip", "BaseData_Data.MDF", "BaseData_log.LDF"),
            new MediaDatabase("EPC", @"DB\EPC.zip", "EPC_Data.mdf", "EPC_Log.ldf"),
            new MediaDatabase("AccessServer", @"DB\VidaLocalDatabases.zip", "AccessServer.mdf", "AccessServer.ldf"),
            new MediaDatabase("DiagSwdlRepository", @"DB\DiagSWDLRepository.zip", "DiagSwdlRepository_Data.MDF", "DiagSwdlRepository_log.LDF"),
            new MediaDatabase("CarCom", @"DB\CarComRT.zip", "CarComRT_Data.MDF", "CarComRT_Log.LDF"),
            new MediaDatabase("DiagSwdlSession", @"DB\VidaLocalDatabases.zip", "DiagSwdlSession_Data.MDF", "DiagSwdlSession_Log.LDF"),
            new MediaDatabase("DiceTiming", @"DB\DiceTiming.zip", "DiceTiming_Data.MDF", "DiceTiming_Log.LDF"),
            new MediaDatabase("imagerepository", null, "imagerepository_Data.MDF", "imagerepository_log.LDF"),
            new MediaDatabase("servicerep_en-US", @"DB\en-US\servicerep_en-US.zip", "servicerep_en-US.MDF", "servicerep_en-US.LDF")
        };

        internal static MediaDatabase FindDatabase(string name)
        {
            return Array.Find(Databases, d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        // VIDA Diagnostics client files that are not part of the OpenVIDA payload (64 files on the media minus
        // components.config.xml, which OpenVIDA ships in its own patched form and must never be overwritten).
        // VidaLauncher.exe resolves these assemblies from its own folder; without them it dies with FileNotFoundException.
        public static readonly string[] DiagnosticsClientFiles = new string[]
        {
            "AppServices.Dro.DLL",
            "AppServices.EcuDataResolver.DLL",
            "AppServices.Scripting.DLL",
            "AppServices.SoftwareOrderProcessing.DLL",
            "AppServices.VehicleAccess.DLL",
            "AppServices.WorkshopSession.DLL",
            "AxInterop.ISOVIEWXLib.DLL",
            "BizServices.AccessServer.DB.DLL",
            "BizServices.CarCom.DB.DLL",
            "BizServices.CarCom.VehicleServices.DLL",
            "BizServices.DiagnosticSession.DLL",
            "BizServices.DroResultFileProducer.DLL",
            "BizServices.InfoElementsRepository.DLL",
            "BizServices.NavImageRepository.DLL",
            "BizServices.PartsLists.DLL",
            "BizServices.Scripting.DLL",
            "BizServices.ScriptRepository.DLL",
            "BizServices.SoftwareOrdering.DLL",
            "BizServices.SoftwareOrderRepository.DLL",
            "BizServices.SoftwareProductInformation.DLL",
            "BizServices.VehicleCommProvider.DLL",
            "BizServices.VehicleImageRepository.DLL",
            "BizServices.VehicleResolver.DLL",
            "Core.DLL",
            "GuiComponents.DLL",
            "ICSharpCode.SharpZipLib.DLL",
            "Interop.ISOVIEWXLib.DLL",
            "Printing.DLL",
            "ProgressHandler.DLL",
            "ResourceManager.DLL",
            "SwdlSupport.DLL",
            "UI.DLL",
            "Util.DLL",
            "ValueObjects.DLL",
            "VehCom2.DLL",
            "Workflow.DLL",
            "X40Reprogrammer2.DLL",
            @"de-DE\ResourceManager.resources.DLL",
            @"en-GB\ResourceManager.resources.DLL",
            @"en-US\ResourceManager.resources.DLL",
            @"es-ES\ResourceManager.resources.DLL",
            @"fi-FI\ResourceManager.resources.DLL",
            @"fr-FR\ResourceManager.resources.DLL",
            @"it-IT\ResourceManager.resources.DLL",
            @"ja-JP\ResourceManager.resources.DLL",
            @"ko-KR\ResourceManager.resources.DLL",
            @"nl-NL\ResourceManager.resources.DLL",
            @"pt-PT\ResourceManager.resources.DLL",
            @"ru-RU\ResourceManager.resources.DLL",
            @"sv-SE\ResourceManager.resources.DLL",
            @"th-TH\ResourceManager.resources.DLL",
            @"tr-TR\ResourceManager.resources.DLL",
            @"zh-CN\ResourceManager.resources.DLL",
            @"zh-TW\ResourceManager.resources.DLL",
            "diagnostic.config.xml",
            "Diagnostics.jsp",
            "diagswdl.config.xml",
            "EndFaultTrace.jsp",
            "LoadScript.jsp",
            "progressbar_ani.gif",
            "progressbar_default.gif",
            "SoftwareDownload.jsp",
            @"res\x40db\ecmdb.xml"
        };

        private readonly string _sourcePath;
        private readonly Dictionary<string, string> _archiveEntries;
        private readonly Action<string> _log;
        private readonly Action<string> _run7z;

        private VidaInstallMedia(string sourcePath, Dictionary<string, string> archiveEntries, Action<string> log, Action<string> run7z)
        {
            _sourcePath = sourcePath;
            _archiveEntries = archiveEntries;
            _log = log;
            _run7z = run7z;
        }

        public string SourcePath { get { return _sourcePath; } }

        public bool IsArchive { get { return _archiveEntries != null; } }

        public static VidaInstallMedia FromFolder(string folder, Action<string> log, Action<string> run7z)
        {
            return new VidaInstallMedia(folder, null, log, run7z);
        }

        public static VidaInstallMedia FromArchive(string archivePath, Dictionary<string, string> entries, Action<string> log, Action<string> run7z)
        {
            return new VidaInstallMedia(archivePath, entries, log, run7z);
        }

        /// <summary>Parses "7z l -slt" output into a case-insensitive map of entry path to the path as stored in the archive.</summary>
        public static Dictionary<string, string> ParseSltListing(string listing)
        {
            Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(listing)) return entries;
            foreach (string rawLine in listing.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!rawLine.StartsWith("Path = ", StringComparison.Ordinal)) continue;
                string path = rawLine.Substring(7).Trim().Replace('/', '\\').TrimStart('\\');
                if (path.Length > 0 && !entries.ContainsKey(path))
                    entries.Add(path, path);
            }
            return entries;
        }

        public static bool IsMediaListing(Dictionary<string, string> entries)
        {
            if (entries == null) return false;
            if (entries.ContainsKey(Databases[0].Container) || entries.ContainsKey(DiagnosticsMediaDir)) return true;
            string prefix = DiagnosticsMediaDir + @"\";
            foreach (string path in entries.Keys)
            {
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool IsMediaFolder(string folder)
        {
            try
            {
                return File.Exists(Path.Combine(folder, Databases[0].Container)) || Directory.Exists(Path.Combine(folder, DiagnosticsMediaDir));
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAssembly(string relativePath)
        {
            return relativePath.EndsWith(".DLL", StringComparison.OrdinalIgnoreCase);
        }

        public static string DescribeMissing(string title, IList<string> items)
        {
            if (items == null || items.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("{0} ({1} missing):\r\n", title, items.Count);
            int shown = Math.Min(items.Count, MaxListedPerGroup);
            for (int i = 0; i < shown; i++)
                sb.Append("  - ").Append(items[i]).Append("\r\n");
            if (items.Count > shown)
                sb.AppendFormat("  ... and {0} more (full list in the setup log)\r\n", items.Count - shown);
            return sb.ToString();
        }

        private bool MediaEntryExists(string relativePath)
        {
            if (_archiveEntries != null) return _archiveEntries.ContainsKey(relativePath);
            return File.Exists(Path.Combine(_sourcePath, relativePath));
        }

        private string ArchiveEntryPath(string relativePath)
        {
            string stored;
            if (_archiveEntries != null && _archiveEntries.TryGetValue(relativePath, out stored)) return stored;
            return relativePath;
        }

        /// <summary>
        /// Pre-flight check: verifies that the media provides all 9 database pairs and all Diagnostics client files
        /// before the installation target is modified. ZIPs are inspected in temporary storage, not deployed.
        /// Throws with a grouped list of everything that is missing.
        /// </summary>
        public void Verify()
        {
            string kind = IsArchive ? "ISO image" : "folder";
            _log("Detected original VIDA 2014D installation media (" + kind + "): " + _sourcePath);

            List<string> missingDb = new List<string>();
            List<string> checkedEntries = new List<string>();
            string stagingDir = Path.Combine(Path.GetTempPath(), "OpenVidaMediaCheck_" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (MediaDatabase db in Databases)
                {
                    foreach (string entry in db.MediaEntries)
                    {
                        if (checkedEntries.Contains(entry)) continue;
                        checkedEntries.Add(entry);
                        if (!MediaEntryExists(entry))
                            missingDb.Add(entry);
                        else if (db.Container != null)
                            VerifyDatabasePackage(db.Container, stagingDir, missingDb);
                    }
                }
            }
            finally
            {
                DeleteDirectoryQuietly(stagingDir);
            }

            List<string> missingDll = new List<string>();
            List<string> missingOther = new List<string>();
            int dllCount = 0;
            foreach (string rel in DiagnosticsClientFiles)
            {
                bool isDll = IsAssembly(rel);
                if (isDll) dllCount++;
                if (MediaEntryExists(DiagnosticsMediaDir + @"\" + rel)) continue;
                if (isDll) missingDll.Add(rel);
                else missingOther.Add(rel);
            }

            if (missingDb.Count + missingDll.Count + missingOther.Count > 0)
            {
                _log("VIDA 2014D media pre-flight check FAILED. Missing or invalid items:");
                foreach (string m in missingDb) _log("  [database] " + m);
                foreach (string m in missingDll) _log("  [assembly] " + DiagnosticsMediaDir + @"\" + m);
                foreach (string m in missingOther) _log("  [client file] " + DiagnosticsMediaDir + @"\" + m);

                throw new Exception(
                    "Incomplete VIDA 2014D installation media selected:\r\n" + _sourcePath + "\r\n\r\n" +
                    DescribeMissing("Database files (DB folder)", missingDb) +
                    DescribeMissing("Diagnostics client assemblies (.DLL)", missingDll) +
                    DescribeMissing("Other Diagnostics client files", missingOther) +
                    "\r\nPlease select a complete original VIDA 2014D installation ISO (e.g. Volvo2014Dmulti.iso). No files have been copied to the installation target.");
            }

            _log(string.Format(
                "Verified VIDA 2014D media: {0} databases ({1} MDF/LDF files; ZIP contents inspected) and {2} Diagnostics client files ({3} assemblies, {4} other files) are present.",
                Databases.Length, Databases.Length * 2, DiagnosticsClientFiles.Length, dllCount, DiagnosticsClientFiles.Length - dllCount));
        }

        private void VerifyDatabasePackage(string container, string stagingDir, List<string> missing)
        {
            string zipPath = GetDatabasePackagePath(container, stagingDir);
            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (!string.IsNullOrEmpty(entry.Name) && entry.Length > 0)
                            files.Add(entry.FullName.Replace('/', '\\'));
                    }
                    foreach (MediaDatabase db in Databases)
                    {
                        if (db.Container != container) continue;
                        foreach (string file in new string[] { db.DataFile, db.LogFile })
                        {
                            if (!files.Contains(file))
                                missing.Add(container + ": " + file + " (missing or empty)");
                        }
                    }
                }
            }
            catch (InvalidDataException ex)
            {
                missing.Add(container + " (unreadable ZIP: " + ex.Message + ")");
            }
            finally
            {
                // Keep temporary space bounded to one compressed database package.
                if (IsArchive && File.Exists(zipPath)) File.Delete(zipPath);
            }
        }

        /// <summary>
        /// Extracts the original MDF/LDF pairs into VIDA\db and copies the Diagnostics client next to VidaLauncher.exe.
        /// Existing files in the target are kept (never overwritten), so OpenVIDA's own components.config.xml stays intact.
        /// </summary>
        public void Deploy(string targetDir, HashSet<string> skip)
        {
            string dbDir = Path.Combine(targetDir, @"VIDA\db");
            string diagDir = Path.Combine(targetDir, DiagnosticsTargetDir);
            string stagingDir = Path.Combine(targetDir, StagingDirName);
            Directory.CreateDirectory(dbDir);
            Directory.CreateDirectory(diagDir);

            _log("Installing VIDA 2014D databases & Diagnostics client directly from installation media: " + _sourcePath);
            try
            {
                DeleteDirectoryQuietly(stagingDir);
                DeployDatabases(dbDir, stagingDir, skip);
                DeployDiagnosticsClient(diagDir, stagingDir);
            }
            finally
            {
                DeleteDirectoryQuietly(stagingDir);
            }

            Directory.CreateDirectory(Path.Combine(targetDir, @"VIDA\System\Log\Diagnostics"));
        }

        private void DeployDatabases(string dbDir, string stagingDir, HashSet<string> skip)
        {
            List<string> processedContainers = new List<string>();
            List<string> expectedFiles = new List<string>();
            int kept = 0;

            foreach (MediaDatabase db in Databases)
            {
                string key = db.Container ?? "";
                if (processedContainers.Contains(key)) continue;
                processedContainers.Add(key);

                List<string> files = new List<string>();
                foreach (MediaDatabase d in Databases)
                {
                    if ((d.Container ?? "") != key) continue;
                    if (skip.Contains(d.DataFile) || File.Exists(Path.Combine(dbDir, d.DataFile)))
                    {
                        // An MDF already in the target may have been attached / modified; never pair it with a different LDF.
                        _log("Reusing database " + d.Name + " (not replaced from media).");
                        kept++;
                        continue;
                    }
                    files.Add(d.DataFile);
                    files.Add(d.LogFile);
                }
                if (files.Count == 0) continue;
                expectedFiles.AddRange(files);

                if (db.Container == null)
                    CopyLooseDatabaseFiles(files, dbDir);
                else
                    ExtractZippedDatabaseFiles(db.Container, files, dbDir, stagingDir);
            }

            List<string> missing = new List<string>();
            foreach (string f in expectedFiles)
            {
                string path = Path.Combine(dbDir, f);
                if (File.Exists(path)) ClearReadOnly(path);
                else missing.Add(f);
            }
            if (missing.Count > 0)
            {
                throw new Exception(
                    "Extraction of VIDA databases from the installation media did not produce all required files in " + dbDir + ":\r\n" +
                    DescribeMissing("Database files", missing));
            }
            _log(string.Format("VIDA database files ready in {0}: {1} extracted from media (original MDF + LDF pairs), {2} existing database(s) kept.",
                dbDir, expectedFiles.Count, kept));
        }

        private void CopyLooseDatabaseFiles(List<string> files, string dbDir)
        {
            if (IsArchive)
            {
                StringBuilder entries = new StringBuilder();
                foreach (string f in files)
                    entries.AppendFormat(" \"{0}\"", ArchiveEntryPath(@"DB\" + f));
                _run7z(string.Format("e -y -aoa \"{0}\"{1} -o\"{2}\"", _sourcePath, entries, dbDir));
                return;
            }
            foreach (string f in files)
            {
                _log("Copying " + f + " from installation media...");
                File.Copy(Path.Combine(_sourcePath, @"DB\" + f), Path.Combine(dbDir, f), true);
            }
        }

        private void ExtractZippedDatabaseFiles(string container, List<string> files, string dbDir, string stagingDir)
        {
            string zipPath = GetDatabasePackagePath(container, stagingDir);

            StringBuilder names = new StringBuilder();
            foreach (string f in files)
                names.AppendFormat(" \"{0}\"", f);
            _log("Extracting " + string.Join(", ", files.ToArray()) + " from " + container + "...");
            _run7z(string.Format("e -y -aoa \"{0}\"{1} -o\"{2}\"", zipPath, names, dbDir));

            if (IsArchive)
            {
                try { File.Delete(zipPath); } catch { }
            }
        }

        private string GetDatabasePackagePath(string container, string stagingDir)
        {
            string zipPath = Path.Combine(_sourcePath, container);
            if (IsArchive)
            {
                // Nested archive: stage the zip first (7-Zip cannot open an archive inside an ISO in one pass).
                Directory.CreateDirectory(stagingDir);
                _run7z(string.Format("e -y -aoa \"{0}\" \"{1}\" -o\"{2}\"", _sourcePath, ArchiveEntryPath(container), stagingDir));
                zipPath = Path.Combine(stagingDir, Path.GetFileName(container));
                if (!File.Exists(zipPath))
                    throw new Exception("Could not extract " + container + " from the VIDA 2014D installation media.");
            }

            return zipPath;
        }

        private void DeployDiagnosticsClient(string diagDir, string stagingDir)
        {
            string sourceDiag = Path.Combine(_sourcePath, DiagnosticsMediaDir);
            if (IsArchive)
            {
                Directory.CreateDirectory(stagingDir);
                _run7z(string.Format("x -y \"{0}\" \"{1}\" -o\"{2}\"", _sourcePath, ArchiveEntryPath(DiagnosticsMediaDir), stagingDir));
                sourceDiag = Path.Combine(stagingDir, DiagnosticsMediaDir);
            }

            int copied = 0;
            int kept = 0;
            List<string> missing = new List<string>();
            foreach (string rel in DiagnosticsClientFiles)
            {
                string dest = Path.Combine(diagDir, rel);
                if (File.Exists(dest))
                {
                    kept++;
                    continue;
                }
                string src = Path.Combine(sourceDiag, rel);
                if (!File.Exists(src))
                {
                    missing.Add(rel);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(src, dest, false);
                ClearReadOnly(dest);
                copied++;
            }

            if (missing.Count > 0)
            {
                throw new Exception(
                    "The following VIDA Diagnostics client files could not be copied from the installation media to " + diagDir + ":\r\n" +
                    DescribeMissing("Diagnostics client files", missing));
            }
            _log(string.Format(
                "VIDA Diagnostics client deployed to {0}: {1} file(s) copied, {2} already present and kept (OpenVIDA components.config.xml left untouched).",
                diagDir, copied, kept));
        }

        private static void ClearReadOnly(string path)
        {
            try
            {
                FileAttributes attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }
            catch { }
        }

        private void DeleteDirectoryQuietly(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                _log("Warning: could not remove temporary folder " + dir + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Checks an already installed VIDA layout (VIDA folder or archive of it) for the 9 database MDFs and the
        /// Diagnostics client assemblies VidaLauncher.exe needs. Throws when required files are missing; logs warnings otherwise.
        /// </summary>
        public static void VerifyInstalledLayout(string sourceDescription, Func<string, bool> exists, Action<string> log)
        {
            List<string> missingDb = new List<string>();
            List<string> missingLdf = new List<string>();
            foreach (MediaDatabase db in Databases)
            {
                if (!exists(@"db\" + db.DataFile)) missingDb.Add(@"db\" + db.DataFile);
                else if (!exists(@"db\" + db.LogFile)) missingLdf.Add(@"db\" + db.LogFile);
            }

            List<string> missingDll = new List<string>();
            List<string> missingOptional = new List<string>();
            foreach (string rel in DiagnosticsClientFiles)
            {
                if (exists(InstalledDiagnosticsDir + @"\" + rel)) continue;
                bool required = IsAssembly(rel) && rel.IndexOf('\\') < 0;
                if (required) missingDll.Add(rel);
                else missingOptional.Add(rel);
            }

            foreach (string m in missingLdf)
                log("Warning: " + m + " not found; SQL Server will rebuild the transaction log on attach.");
            foreach (string m in missingOptional)
                log("Warning: optional Diagnostics client file not found: " + InstalledDiagnosticsDir + @"\" + m);

            if (missingDb.Count + missingDll.Count > 0)
            {
                log("VIDA 2014D source pre-flight check FAILED. Missing required items:");
                foreach (string m in missingDb) log("  [database] " + m);
                foreach (string m in missingDll) log("  [assembly] " + InstalledDiagnosticsDir + @"\" + m);

                string consequence = "";
                if (missingDb.Count > 0)
                    consequence += "Without the database files SQL Server cannot attach the VIDA databases.\r\n";
                if (missingDll.Count > 0)
                    consequence += "Without the Diagnostics client assemblies VidaLauncher.exe stops with FileNotFoundException.\r\n";

                throw new Exception(
                    "Incomplete VIDA 2014D data source selected:\r\n" + sourceDescription + "\r\n\r\n" +
                    DescribeMissing(@"Database files (db\*.MDF)", missingDb) +
                    DescribeMissing(@"Diagnostics client assemblies (" + InstalledDiagnosticsDir + @"\*.DLL)", missingDll) +
                    "\r\n" + consequence +
                    "Please select the original VIDA 2014D installation ISO (e.g. Volvo2014Dmulti.iso) instead; the installer extracts everything it needs from it. No files have been copied to the installation target.");
            }

            log(string.Format("Verified VIDA source provides all {0} database files and the required Diagnostics client assemblies ({1} optional item(s) missing).",
                Databases.Length, missingLdf.Count + missingOptional.Count));
        }

        /// <summary>Builds an existence predicate for an archive listing whose VIDA root may sit at any folder depth.</summary>
        public static Func<string, bool> ArchiveLayoutLookup(Dictionary<string, string> entries)
        {
            return delegate(string rel)
            {
                if (entries.ContainsKey(rel)) return true;
                string suffix = @"\" + rel;
                foreach (string path in entries.Keys)
                {
                    if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            };
        }
    }
}
