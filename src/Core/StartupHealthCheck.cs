using System;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

static partial class Program
{
    public static bool PerformStartupHealthCheck(string vidaPath)
    {
        Console.WriteLine("[HealthCheck] Running OpenVIDA " + AppVersion.Tag + " startup pre-flight health probe...");

        // 1. Verify SQL Server Responsiveness
        if (!EnsureSqlServerResponsive(vidaPath))
        {
            Console.WriteLine("[HealthCheck] User chose not to proceed without SQL Server. Exiting.");
            return false;
        }

        // 2. Informational Check: Edge WebView2 Runtime
        CheckWebView2Runtime();

        // 3. IsoView ActiveX replacement must be visible to this x86 process
        EnsureIsoViewComRegistration();

        // 4. Network diagrams used by Fault Trace, Network and Vehicle Comm
        EnsureNavImages();

        Console.WriteLine("[HealthCheck] Pre-flight checks passed successfully!");
        return true;
    }

    // VIDA loads the network diagrams from <Diagnostics>\navimage\*.cgm. Its web server used to serve them out of
    // the imagerepository database; without it, write the missing files next to the launcher.
    private static void EnsureNavImages()
    {
        try
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "navimage");
            Directory.CreateDirectory(dir);
            int written = 0;
            using (SqlConnection conn = new SqlConnection(@"Server=localhost\SQLEXPRESS;Database=imagerepository;Integrated Security=True;Connection Timeout=5"))
            {
                conn.Open();
                var missing = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (SqlCommand cmd = new SqlCommand("SELECT Path FROM DiagSwdlRepository.dbo.Image", conn))
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string name = Path.GetFileName(reader.GetString(0).Trim());
                        if (name.Length > 0 && !File.Exists(Path.Combine(dir, name))) missing.Add(name);
                    }
                }
                foreach (string name in missing)
                {
                    using (SqlCommand cmd = new SqlCommand("SELECT TOP 1 imageData FROM dbo.LocalizedGraphics WHERE fkGraphic = @id AND path = @path", conn))
                    {
                        cmd.Parameters.AddWithValue("@id", name.Split('_')[0]);
                        cmd.Parameters.AddWithValue("@path", name);
                        byte[] data = cmd.ExecuteScalar() as byte[];
                        if (data == null || data.Length == 0) continue;
                        string temp = Path.Combine(dir, name + ".tmp");
                        File.WriteAllBytes(temp, data);
                        File.Move(temp, Path.Combine(dir, name));
                        written++;
                    }
                }
                Console.WriteLine("[HealthCheck] Network diagrams: " + written + " extracted, " + (missing.Count - written) + " not available.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HealthCheck] Warning: could not prepare network diagrams: " + ex.Message);
        }
    }

    private static void EnsureIsoViewComRegistration()
    {
        try
        {
            string dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DummyIsoView.dll");
            if (!File.Exists(dllPath))
            {
                Console.WriteLine("[HealthCheck] Warning: IsoView COM (DummyIsoView) not checked, DummyIsoView.dll not found at " + dllPath);
            }
            else if (DummyIsoViewComRegistration.EnsureRegistered(dllPath))
            {
                Console.WriteLine("[HealthCheck] IsoView COM (DummyIsoView): 32-bit registration was missing or stale, re-registered in HKCU -> " + dllPath);
            }
            else
            {
                Console.WriteLine("[HealthCheck] IsoView COM (DummyIsoView): Registered.");
            }

            if (File.Exists(dllPath))
            {
                DummyIsoViewComRegistration.RegisterForCurrentProcess(dllPath);
                Console.WriteLine("[HealthCheck] IsoView COM (DummyIsoView): Active for this process.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HealthCheck] Warning: IsoView COM (DummyIsoView) registration check failed: " + ex.Message);
        }
    }

    private static bool ProbeSqlConnection(string serverName, int timeoutSeconds)
    {
        try
        {
            string connStr = string.Format("Server={0};Database=master;Integrated Security=True;Connection Timeout={1}", serverName, timeoutSeconds);
            using (var conn = new SqlConnection(connStr))
            {
                conn.Open();
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    private static bool EnsureSqlServerResponsive(string vidaPath)
    {
        // Fast probe localhost\SQLEXPRESS, then (local)\SQLEXPRESS
        if (ProbeSqlConnection(@"localhost\SQLEXPRESS", 2) || ProbeSqlConnection(@"(local)\SQLEXPRESS", 2) || ProbeSqlConnection(@".\SQLEXPRESS", 2))
        {
            Console.WriteLine("[HealthCheck] SQL Server (SQLEXPRESS): Responding normally.");
            return true;
        }

        Console.WriteLine("[HealthCheck] WARNING: SQL Server is not responding to connections (possible socket hang or stopped).");

        // Show recovery dialog to the user
        while (true)
        {
            using (Form dlg = new Form())
            {
                dlg.Text = "OpenVIDA — Database Sentinel";
                dlg.Size = new Size(520, 270);
                dlg.StartPosition = FormStartPosition.CenterScreen;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = Color.White;
                dlg.Font = new Font("Segoe UI", 9.0f);

                try
                {
                    string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vida_icon.ico");
                    if (File.Exists(icoPath)) dlg.Icon = new Icon(icoPath);
                }
                catch {}

                Panel header = new Panel { Dock = DockStyle.Top, Height = 60, BackColor = Color.FromArgb(254, 243, 199) };
                Label lblIcon = new Label { Text = "⚠️", Font = new Font("Segoe UI", 20f), Location = new Point(14, 10), Size = new Size(46, 42), AutoSize = false, BackColor = Color.Transparent };
                Label lblTitle = new Label { Text = "SQL Server (SQLEXPRESS) Not Responding", Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Color.FromArgb(146, 64, 14), Location = new Point(68, 12), AutoSize = true, BackColor = Color.Transparent };
                Label lblSub = new Label { Text = "The database service is stopped or stuck in a socket timeout.", Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(180, 83, 9), Location = new Point(68, 35), AutoSize = true, BackColor = Color.Transparent };
                header.Controls.AddRange(new Control[] { lblIcon, lblTitle, lblSub });

                Label lblMsg = new Label
                {
                    Text = "OpenVIDA requires local SQL Express databases to access vehicle communication mappings, diagnostic sessions, and repair manuals.\n\nThis connection timeout commonly occurs after Windows sleep or network adapter changes. Would you like to restart the SQL service now?",
                    Location = new Point(20, 75),
                    Size = new Size(465, 80),
                    ForeColor = Color.FromArgb(51, 65, 85)
                };

                Panel btnPanel = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Color.FromArgb(248, 250, 252) };

                Button btnRestart = new Button
                {
                    Text = "🔄 Auto-Restart Service (Admin)",
                    Location = new Point(20, 14),
                    Size = new Size(205, 34),
                    BackColor = Color.FromArgb(0, 102, 204),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9.0f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnRestart.FlatAppearance.BorderSize = 0;

                Button btnRetry = new Button
                {
                    Text = "🔁 Retry",
                    Location = new Point(235, 14),
                    Size = new Size(80, 34),
                    BackColor = Color.FromArgb(226, 232, 240),
                    ForeColor = Color.FromArgb(30, 41, 59),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnRetry.FlatAppearance.BorderSize = 0;

                Button btnIgnore = new Button
                {
                    Text = "Ignore",
                    Location = new Point(325, 14),
                    Size = new Size(80, 34),
                    BackColor = Color.FromArgb(241, 245, 249),
                    ForeColor = Color.FromArgb(100, 116, 139),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnIgnore.FlatAppearance.BorderSize = 0;

                Button btnExit = new Button
                {
                    Text = "Exit",
                    Location = new Point(415, 14),
                    Size = new Size(80, 34),
                    BackColor = Color.FromArgb(241, 245, 249),
                    ForeColor = Color.FromArgb(100, 116, 139),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand
                };
                btnExit.FlatAppearance.BorderSize = 0;

                int actionChosen = 0;

                btnRestart.Click += (s, e) => {
                    actionChosen = 1;
                    dlg.Close();
                };
                btnRetry.Click += (s, e) => {
                    actionChosen = 2;
                    dlg.Close();
                };
                btnIgnore.Click += (s, e) => {
                    actionChosen = 3;
                    dlg.Close();
                };
                btnExit.Click += (s, e) => {
                    actionChosen = 4;
                    dlg.Close();
                };

                btnPanel.Controls.AddRange(new Control[] { btnRestart, btnRetry, btnIgnore, btnExit });
                dlg.Controls.AddRange(new Control[] { header, lblMsg, btnPanel });

                WindowLayout.PrepareDialog(dlg, null);
                dlg.ShowDialog();

                if (actionChosen == 1)
                {
                    // Attempt elevated restart of SQL service
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = "/c net stop MSSQL$SQLEXPRESS & net start MSSQL$SQLEXPRESS",
                            Verb = "runas",
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Normal
                        };
                        Process p = Process.Start(psi);
                        if (p != null) p.WaitForExit();

                        // Short delay to let socket bind
                        Thread.Sleep(1500);
                        if (ProbeSqlConnection(@"localhost\SQLEXPRESS", 3) || ProbeSqlConnection(@"(local)\SQLEXPRESS", 3))
                        {
                            Console.WriteLine("[HealthCheck] SQL Server successfully restarted and responding!");
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Could not elevate SQL Server restart: " + ex.Message, "SQL Restart", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                else if (actionChosen == 2)
                {
                    if (ProbeSqlConnection(@"localhost\SQLEXPRESS", 3) || ProbeSqlConnection(@"(local)\SQLEXPRESS", 3))
                    {
                        Console.WriteLine("[HealthCheck] SQL Server is now responding!");
                        return true;
                    }
                }
                else if (actionChosen == 3)
                {
                    Console.WriteLine("[HealthCheck] User chose to ignore SQL warning and continue.");
                    return true;
                }
                else
                {
                    return false;
                }
            }
        }
    }

    private static void CheckWebView2Runtime()
    {
        try
        {
            string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
            Console.WriteLine("[HealthCheck] Edge WebView2 Runtime: Detected version " + ver);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HealthCheck] Warning: Edge WebView2 Runtime not detected: " + ex.Message);
        }
    }
}
