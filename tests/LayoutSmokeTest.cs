using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Vcc.Vida.DiagSwdl.GuiComponents;

static class LayoutSmokeTest
{
    static readonly string[] Tabs = {
        "VEHICLE PROFILE", "FAULT TRACE", "NETWORK", "VEHICLE COMM",
        "REFERENCE INFO", "SERVICE MANUALS", "PARTS CATALOG", "WIRING DIAGRAMS"
    };
    static readonly Size[] Sizes = {
        new Size(1366, 728), new Size(1920, 1040),
        new Size(1093, 582), new Size(911, 485)
    };
    static int step = -1;
    static int failures;
    static int skips;
    static Form main;
    static Timer timer;
    static DateTime started;
    static DateTime firstSeen;
    static bool shown;
    static HashSet<Control> inactivePages = new HashSet<Control>();

    [STAThread]
    static void Main()
    {
        started = DateTime.UtcNow;
        timer = new Timer { Interval = 2000 };
        timer.Tick += Tick;
        timer.Start();
        typeof(Program).GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { new string[] { "--mock", "--no-ipc" } });
        Environment.Exit(1);
    }

    static void Report(string text)
    {
        Console.WriteLine("[Layout] " + text);
        File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layout-report.txt"), text + Environment.NewLine);
    }

    static void Check(bool condition, string message)
    {
        if (condition) return;
        failures++;
        Report("FAIL: " + message);
    }

    static Button FindButton(Control root, string text)
    {
        Button button = root as Button;
        if (button != null && button.Text.Contains(text)) return button;
        foreach (Control child in root.Controls)
        {
            button = FindButton(child, text);
            if (button != null) return button;
        }
        return null;
    }

    static void Tick(object sender, EventArgs e)
    {
        timer.Stop();
        try
        {
            if (main == null)
            {
                main = typeof(Program).GetField("_mainLauncherForm", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) as Form;
                if (main != null)
                {
                    firstSeen = DateTime.UtcNow;
                    main.Shown += delegate { shown = true; };
                }
            }
            if (main == null || !main.Visible || (!shown && (DateTime.UtcNow - firstSeen).TotalSeconds < 15))
            {
                if ((DateTime.UtcNow - started).TotalSeconds > 90)
                    throw new InvalidOperationException("Launcher did not become ready.");
                timer.Start();
                return;
            }
            if (step >= 0)
            {
                string label = Sizes[step / Tabs.Length] + " " + Tabs[step % Tabs.Length];
                Check(Screen.FromControl(main).WorkingArea.Contains(main.Bounds), "Window outside monitor: " + main.Bounds);
                int actions = CheckControls(main);
                Report("Checked " + label + ": " + actions + " visible actions.");
                if (step % Tabs.Length == 4)
                {
                    Control reference = typeof(Program).GetField("_refFormCtrl", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) as Control;
                    FlatTabControl tabs = reference.GetType().GetField("_tab", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(reference) as FlatTabControl;
                    tabs.SelectedIndex = 1;
                    Application.DoEvents();
                    Report("Checked DTC-based reference page: " + CheckControls(main) + " visible actions.");
                }
                if (step < Tabs.Length)
                {
                    foreach (Control control in main.Controls)
                    {
                        ScrollableControl viewport = control as ScrollableControl;
                        if (viewport != null && viewport.AutoScroll) viewport.AutoScrollPosition = Point.Empty;
                    }
                    Program.MaskVinInControls(main);
                    main.Invalidate(true);
                    main.Update();
                    Application.DoEvents();
                    using (Bitmap bitmap = new Bitmap(main.Width, main.Height))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.CopyFromScreen(main.Location, Point.Empty, main.Size);
                        bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layout-tab-" + step + ".png"), ImageFormat.Png);
                    }
                }
            }
            step++;
            if (step == Sizes.Length * Tabs.Length)
            {
                TestDialogs();
                Report("Finished: " + failures + " failures, " + skips + " unavailable tabs.");
                // UI.DLL's finalizer tries to reopen a physical J2534 driver even
                // in mock mode. This short-lived geometry harness owns no device.
                foreach (Control viewport in main.Controls)
                    foreach (Control child in viewport.Controls)
                        if (child.GetType().Name == "DiagnosticMainForm") GC.SuppressFinalize(child);
                Environment.Exit(failures == 0 ? 0 : 1);
            }
            int tab = step % Tabs.Length;
            int scenario = step / Tabs.Length;
            if (tab == 0)
            {
                Screen screen = scenario == 0 ? Screen.AllScreens[Screen.AllScreens.Length - 1] : Screen.PrimaryScreen;
                main.WindowState = FormWindowState.Normal;
                main.Bounds = new Rectangle(screen.WorkingArea.Location, Sizes[scenario]);
                WindowLayout.FitWindow(main, null, false);
            }
            Button nav = FindButton(main, Tabs[tab]);
            Check(nav != null, "Missing navigation button: " + Tabs[tab]);
            if (nav != null && nav.Enabled) nav.PerformClick();
            else
            {
                skips++;
                Report("SKIP: " + Tabs[tab] + " unavailable (data not installed).");
            }
            timer.Start();
        }
        catch (Exception ex)
        {
            Report("FAIL: " + ex);
            Environment.Exit(1);
        }
    }

    static int CheckControls(Control root)
    {
        if (root is Form)
        {
            inactivePages.Clear();
            FindInactivePages(root);
        }
        int count = 0;
        foreach (Control child in root.Controls)
        {
            if (!child.Visible || child.Width == 0 || child.Height == 0 || inactivePages.Contains(child)) continue;
            bool action = child is ButtonBase || child is ComboBox || child is TextBoxBase
                || child.GetType().Name == "FlatButton";
            if (action)
            {
                count++;
                Rectangle rect = child.RectangleToScreen(child.ClientRectangle);
                for (Control parent = child.Parent; parent != null; parent = parent.Parent)
                {
                    ScrollableControl scroll = parent as ScrollableControl;
                    if (scroll != null && scroll.AutoScroll)
                    {
                        Point previous = scroll.AutoScrollPosition;
                        scroll.ScrollControlIntoView(child);
                        Check(scroll.ClientRectangle.Contains(scroll.RectangleToClient(child.RectangleToScreen(child.ClientRectangle))),
                            "Cannot scroll to " + child.GetType().Name + " '" + child.Text + "'.");
                        scroll.AutoScrollPosition = new Point(-previous.X, -previous.Y);
                        break;
                    }
                    Check(parent.RectangleToScreen(parent.ClientRectangle).Contains(rect),
                        child.GetType().Name + " '" + child.Text + "' " + rect + " clipped by " + parent.GetType().Name + " " + parent.Name + " " + parent.RectangleToScreen(parent.ClientRectangle));
                }
            }
            count += CheckControls(child);
        }
        return count;
    }

    static void FindInactivePages(Control root)
    {
        FlatTabControl tabs = root as FlatTabControl;
        if (tabs != null)
            foreach (Control page in tabs.TabPages)
                if (page != tabs.SelectedTab) inactivePages.Add(page);
        foreach (Control child in root.Controls) FindInactivePages(child);
    }

    static void TestDialogs()
    {
        main.Bounds = new Rectangle(Screen.AllScreens[Screen.AllScreens.Length - 1].WorkingArea.Location, Sizes[0]);
        using (Timer closer = new Timer { Interval = 300 })
        {
            closer.Tick += delegate
            {
                List<Form> dialogs = new List<Form>();
                foreach (Form form in Application.OpenForms)
                    if (form != main && form.Visible) dialogs.Add(form);
                foreach (Form dialog in dialogs)
                {
                    Check(Screen.FromControl(main).WorkingArea.Contains(dialog.Bounds), "Dialog outside owner screen: " + dialog.Text);
                    Report("Checked dialog " + dialog.Text + ": " + CheckControls(dialog) + " visible actions.");
                    dialog.DialogResult = DialogResult.Cancel;
                    dialog.Close();
                }
            };
            closer.Start();
            Program.ShowDtcClearPreflightDialog(main, 12.6, 13);
            Program.ShowIgnitionCycleDialog(main);
            Program.ShowVehicleRequiredDialog(main, "Layout check");
            typeof(Program).GetMethod("ShowPrerequisitePreflightDialog", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { "Layout check", "", null, main });
            closer.Stop();
        }
    }
}
