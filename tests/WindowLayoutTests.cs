using System;
using System.Drawing;
using System.Windows.Forms;

static class WindowLayoutTests
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        TestWorkingAreas();
        TestToolbarWrapping();
        TestLegacyViewport();
        TestDialog();
        Console.WriteLine("PASS: working areas, toolbar wrapping, legacy scrolling and dialog layout.");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void TestWorkingAreas()
    {
        Rectangle[] areas = {
            new Rectangle(1920, 0, 1366, 728),
            new Rectangle(-1366, 40, 1366, 728),
            new Rectangle(0, 0, 1920, 1040),
            new Rectangle(0, 0, 1093, 582),
            new Rectangle(0, 0, 911, 485)
        };
        foreach (Rectangle area in areas)
        {
            Rectangle fitted = WindowLayout.FitBounds(new Rectangle(-100, -100, 1366, 860), area);
            Check(area.Contains(fitted), "Window must fit including taskbar and monitor origin: " + area);
            Check(fitted.Width == Math.Min(1366, area.Width), "Unexpected window width.");
            Check(fitted.Height == Math.Min(860, area.Height), "Unexpected window height.");
        }
    }

    static void TestToolbarWrapping()
    {
        using (Form form = new Form())
        {
            Panel toolbar = new Panel { Dock = DockStyle.Top, Height = 74 };
            Button read = new Button { Text = "READ VEHICLE (DiCE OBD-II)", Size = new Size(240, 28) };
            Label info = new Label { Text = new string('W', 120), AutoSize = true };
            Button adapter = new Button { Text = new string('W', 100), AutoSize = true, Size = new Size(130, 24) };
            Button logs = new Button { Text = "Logs", Size = new Size(72, 24) };
            Control[] tabs = new Control[8];
            for (int i = 0; i < tabs.Length; i++)
                tabs[i] = new Button { Text = "Navigation tab " + i, Size = new Size(160, 30) };
            toolbar.Controls.Add(adapter);
            WindowLayout.WrapToolbar(toolbar,
                new Control[] { read, new Label { Text = "VIN:" }, new TextBox { Width = 175 }, info, adapter, logs },
                tabs);
            form.Controls.Add(toolbar);
            form.Show();
            foreach (int width in new int[] { 1350, 1090, 895, 624, 1904, 1350 })
            {
                form.ClientSize = new Size(width, 600);
                adapter.Text = new string('W', 100);
                Application.DoEvents();
                Check(toolbar.Height < form.ClientSize.Height, "Toolbar consumes entire window.");
                foreach (Control row in toolbar.Controls)
                {
                    Check(toolbar.ClientRectangle.Contains(row.Bounds), "Toolbar row is clipped at " + width + ": toolbar=" + toolbar.ClientRectangle + ", row=" + row.Bounds);
                    foreach (Control child in row.Controls)
                    {
                        Check(row.ClientRectangle.Contains(child.Bounds), "Toolbar control is clipped: " + child.Text);
                        foreach (Control other in row.Controls)
                            if (child != other) Check(!child.Bounds.IntersectsWith(other.Bounds), "Toolbar controls overlap.");
                    }
                }
                Check(tabs[7].Top > 0 && logs.Visible, "Last buttons are not available.");
            }
            form.Close();
        }
    }

    static void TestLegacyViewport()
    {
        using (Form form = new Form())
        {
            Panel content = new Panel { Size = new Size(1350, 747) };
            Button last = new Button { Text = "Last legacy action", Bounds = new Rectangle(1190, 705, 150, 30) };
            content.Controls.Add(last);
            Panel viewport = WindowLayout.CreateViewport(content, content.Size);
            form.Controls.Add(viewport);
            form.Show();
            foreach (Size size in new Size[] { new Size(1350, 550), new Size(895, 300), new Size(1500, 850), new Size(1350, 550) })
            {
                form.ClientSize = size;
                Application.DoEvents();
                Check(content.Width >= 1350 && content.Height >= 747, "Legacy layout was compressed.");
                viewport.ScrollControlIntoView(last);
                Application.DoEvents();
                Rectangle buttonBounds = viewport.RectangleToClient(last.RectangleToScreen(last.ClientRectangle));
                Check(viewport.ClientRectangle.Contains(buttonBounds), "Last legacy button cannot be scrolled into view: " + buttonBounds);
                if (size.Width > 1350 && size.Height > 747)
                {
                    Check(!viewport.HorizontalScroll.Visible && !viewport.VerticalScroll.Visible, "Scrollbars remain on a large window.");
                    Check(content.Size == viewport.ClientSize, "Legacy content does not expand with the window.");
                }
            }
            form.Close();
        }
    }

    static void TestDialog()
    {
        using (Form owner = new Form())
        using (Form dialog = new Form())
        {
            Screen screen = Screen.AllScreens[Screen.AllScreens.Length - 1];
            owner.StartPosition = FormStartPosition.Manual;
            owner.Bounds = new Rectangle(screen.WorkingArea.Location, new Size(700, 450));
            owner.Show();
            dialog.Size = new Size(1150, 800);
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 50 };
            Button close = new Button { Text = "Close", Bounds = new Rectangle(990, 10, 100, 30) };
            bottom.Controls.Add(close);
            dialog.Controls.Add(bottom);
            WindowLayout.PrepareDialog(dialog, owner);
            dialog.Show(owner);
            Application.DoEvents();
            Check(screen.WorkingArea.Contains(dialog.Bounds), "Dialog not fitted to owner's monitor.");
            Panel viewport = (Panel)dialog.Controls[0];
            dialog.Size = new Size(600, 400);
            viewport.ScrollControlIntoView(close);
            Application.DoEvents();
            Check(viewport.ClientRectangle.Contains(viewport.RectangleToClient(close.RectangleToScreen(close.ClientRectangle))),
                "Dialog close button cannot be scrolled into view.");
            dialog.Close();
            owner.Close();
        }
    }
}
