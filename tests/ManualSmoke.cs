// Optional offline UI regression. Compile alongside the launcher sources, like LayoutSmokeTest.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

static class ManualSmoke
{
    [STAThread]
    static void Main()
    {
        var timer = new Timer { Interval = 5000 };
        timer.Tick += delegate
        {
            timer.Stop();
            try
            {
                Program.TestManuals();
                Console.WriteLine("PASS: vehicle changes, navigation, paging, search and rendering.");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Environment.Exit(1);
            }
        };
        timer.Start();
        Program.RunMockLauncher();
        Environment.Exit(1);
    }
}

static partial class Program
{
    internal static void RunMockLauncher()
    {
        Main(new[] { "--mock", "--no-ipc" });
    }

    static IEnumerable<Control> ManualControls(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls)
            foreach (Control item in ManualControls(child)) yield return item;
    }

    static void CheckManual(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    internal static void TestManuals()
    {
        var generic = VehicleIdentity.Generic();
        ApplyVehicleIdentity(generic);
        _btnTabManuals.PerformClick();
        Application.DoEvents();
        var controls = ManualControls(_manualExplorerPnl).ToList();
        Func<string, Button> button = text => controls.OfType<Button>().Single(x => x.Text == text);
        var search = controls.OfType<TextBox>().Single();
        Action<string> find = text => { search.Text = text; button("Search").PerformClick(); };
        var results = controls.OfType<TreeView>().Single(x => x.Nodes.Count == 100);
        string first = results.Nodes[0].Text;
        button("Next").PerformClick();
        CheckManual(first != results.Nodes[0].Text, "Next page");
        button("Previous").PerformClick();
        CheckManual(first == results.Nodes[0].Text, "Previous page");
        find("64-0004");
        CheckManual(results.Nodes.Count > 0, "Generic bulletin missing");

        _manualExplorerPnl.Visible = false;
        ApplyVehicleIdentity(new VehicleIdentity {
            Model = "S40 (04-)", ModelYear = 2012, ProfileYear = "2012", ModelCid = 544,
            PartnerGroup = 1002, ProfileId = "0b00c8af84eb8470", Vin = "00000000000500000"
        });
        CheckManual(results.Nodes.Count == 0 && search.Text == "", "Stale results");
        _manualExplorerPnl.Visible = true;
        _navigateToManualFgAction("641");
        CheckManual(results.Nodes.Count == 8, "Unexpected S40 steering group");
        find("VCC-401146-3");
        CheckManual(results.Nodes.Count == 1, "Missing applicable revision");
        var entry = (ManualIndex.Entry)results.Nodes[0].Tag;
        string html = RenderDocumentHtml(entry.Key, null, entry.Row);
        CheckManual(html.Length > 1000 && !html.Contains("Error rendering document") &&
            !html.Contains("960/S90"), "Wrong rendered document");
        find("64-0004");
        CheckManual(results.Nodes.Count == 0, "Unrelated bulletin");
        button("Reset").PerformClick();
        CheckManual(results.Nodes.Count == 8 && search.Text == "", "Reset");
        ApplyVehicleIdentity(generic);
        find("64-0004");
        CheckManual(results.Nodes.Count > 0, "Return to generic browsing");
    }
}
