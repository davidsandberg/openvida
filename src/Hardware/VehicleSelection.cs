using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Vcc.Vida.DiagSwdl.AppServices.VehicleAccess;
using Vcc.Vida.DiagSwdl.BizServices.VehicleCommProvider;
using Vcc.Vida.DiagSwdl.UI.Diagnostics;
using Vcc.Vida.DiagSwdl.VehCom2;

static partial class Program
{
    internal static VehicleIdentity ActiveVehicle { get; private set; }
    static Vcc.Vida.DiagSwdl.ValueObjects.Common.VehicleVO nativeVehicle;
    static string TargetVIN { get { return ActiveVehicle.Vin; } }
    static string TargetProfile { get { return ActiveVehicle.ProfileId; } }
    static string TargetPartnerGroup { get { return ActiveVehicle.PartnerGroup.ToString(CultureInfo.InvariantCulture); } }

    static Func<string> CreateVinReader(CommToolItem adapter)
    {
        // DiagnosticManager owns the native script engine. IdentifyVehicle runs VIDA's
        // ReadVin script with VehicleProfile.Empty, not the last diagnostic profile.
        var type = typeof(DiagnosticMainForm).Assembly.GetType("Vcc.Vida.DiagSwdl.UI.Diagnostics.DiagnosticManager", true);
        Vcc.Vida.DiagSwdl.Core.SessionManager.Instance.CultureName = TargetCulture;
        object manager = type.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
        var access = (IVehicleAccess)GetFieldValue(manager, "_vehicleAccess");
        var provider = (IVehicleConnectionProvider)GetFieldValue(manager, "_vehicleConnectionProvider");
        var tool = (ICurrentCommTool)GetFieldValue(manager, "_currentCommTool");
        if (access == null || provider == null || tool == null)
            throw new InvalidOperationException("The installed VIDA diagnostics do not provide vehicle identification.");
        tool.CommToolName = provider.CommTool.CommToolName = adapter.Name;
        tool.CommToolType = provider.CommTool.CommToolType = adapter.IsDice ? CommToolType.DICE : CommToolType.J2534;
        return () => {
            try
            {
                var identity = access.IdentifyVehicle();
                if (identity == null || !identity.IsIdentityVin || string.IsNullOrEmpty(identity.Identity))
                    throw new InvalidOperationException("No VIN returned. Check the adapter and ignition, or enter the VIN.");
                return identity.Identity;
            }
            finally { provider.CloseConnection(); }
        };
    }

    // Startup never blocks on vehicle identification: with /vin the profile is resolved
    // directly, otherwise OpenVIDA opens in browse mode with a generic VIDA profile so
    // documents and wiring diagrams stay available without a connected car.
    static void InitStartupVehicle(string[] args)
    {
        if (IsMockSimulation)
        {
            // A synthetic fixture is only used when simulation was explicitly requested.
            ActiveVehicle = VehicleIdentity.Resolve(VehicleIdentity.GenericVin, VehicleIdentity.GenericMarket);
            return;
        }

        string vin = null;
        int market = VehicleIdentity.GenericMarket;
        foreach (var arg in args ?? new string[0])
        {
            if (arg.StartsWith("/vin:", StringComparison.OrdinalIgnoreCase)) vin = arg.Substring(5);
            else if (arg.StartsWith("/market:", StringComparison.OrdinalIgnoreCase))
            {
                int parsed;
                if (int.TryParse(arg.Substring(8), out parsed)) market = parsed;
            }
        }

        if (vin != null)
        {
            try
            {
                ActiveVehicle = VehicleIdentity.Resolve(vin, market);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not resolve VIN " + vin.ToUpperInvariant() + ": " + ex.GetBaseException().Message +
                    "\r\n\r\nOpenVIDA will open with a generic profile for browsing documents and wiring diagrams.",
                    "Vehicle profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        ActiveVehicle = VehicleIdentity.Generic();
    }

    // Runs the identification dialog on demand (from the adapter menu) and restarts
    // OpenVIDA with the identified VIN so the whole profile stack reloads cleanly.
    static void IdentifyVehicleAndReload(Form owner)
    {
        var vehicle = IdentifyVehicleDialog(owner);
        if (vehicle == null) return;
        if (MessageBox.Show(owner, "Load the identified vehicle profile?\r\n\r\n" + vehicle.Summary +
            "\r\n\r\nOpenVIDA will restart to load it.", "Vehicle identified",
            MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;

        var restartArgs = new List<string>();
        if (IsMockSimulation) restartArgs.Add("/mock");
        restartArgs.Add("/vin:" + vehicle.Vin);
        restartArgs.Add("/market:" + vehicle.PartnerGroup.ToString(CultureInfo.InvariantCulture));
        try
        {
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", restartArgs)) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not restart OpenVIDA: " + ex.Message, "Restart", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        ActiveVehicle = vehicle;
        if (vehicle.Warning != null) Logger.Warn("Vehicle", vehicle.Warning + " " + vehicle.Summary);
        Application.Exit();
    }

    static VehicleIdentity IdentifyVehicleDialog(Form owner)
    {
        const int defaultMarket = 1002;
        VehicleIdentity result = null;

        using (var form = new Form { Text = "OpenVIDA - Identify vehicle", ClientSize = new Size(460, 220),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
            MaximizeBox = false, MinimizeBox = false })
        using (var markets = new DataTable())
        {
            using (var db = new SqlConnection(VehicleIdentity.Database))
            using (var cmd = new SqlCommand("SELECT Id, Description FROM dbo.PartnerGroup ORDER BY Description", db))
            {
                db.Open();
                using (var reader = cmd.ExecuteReader()) markets.Load(reader);
            }
            var adapter = new ComboBox { Left = 92, Top = 12, Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var item in CommToolManager.AvailableTools) adapter.Items.Add(item);
            adapter.SelectedItem = CommToolManager.CurrentTool;
            var market = new ComboBox { Left = 92, Top = 48, Width = 350, DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = "Description", ValueMember = "Id", DataSource = markets };
            var vin = new TextBox { Left = 92, Top = 84, Width = 215, CharacterCasing = CharacterCasing.Upper, MaxLength = 17 };
            var read = new Button { Left = 315, Top = 82, Width = 127, Text = "Read VIN" };
            var status = new Label { Left = 14, Top = 120, Width = 428, Height = 50,
                Text = "Read the connected vehicle, or enter its VIN manually." };
            var open = new Button { Left = 235, Top = 180, Width = 100, Text = "Use vehicle" };
            var cancel = new Button { Left = 342, Top = 180, Width = 100, Text = "Cancel", DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { new Label { Left = 14, Top = 15, Text = "Adapter:", AutoSize = true },
                new Label { Left = 14, Top = 51, Text = "Market:", AutoSize = true },
                new Label { Left = 14, Top = 87, Text = "VIN:", AutoSize = true }, adapter, market, vin, read, status, open, cancel });
            market.SelectedValue = defaultMarket;
            form.AcceptButton = open;
            form.CancelButton = cancel;
            adapter.SelectedIndexChanged += (s, e) => vin.Clear();
            read.Click += async (s, e) => {
                form.Enabled = false;
                vin.Clear();
                status.Text = "Reading VIN from the selected adapter...";
                try
                {
                    var readVin = CreateVinReader((CommToolItem)adapter.SelectedItem);
                    vin.Text = await Task.Run(readVin);
                    status.Text = "VIN read. Choose Use vehicle to open its profile.";
                }
                catch (Exception ex) { status.Text = "VIN read failed: " + ex.GetBaseException().Message; }
                finally { form.Enabled = true; }
            };
            form.FormClosing += (s, e) => { if (!form.Enabled) e.Cancel = true; };
            open.Click += (s, e) => {
                try
                {
                    var vehicle = VehicleIdentity.Resolve(vin.Text, (int)market.SelectedValue);
                    if (vehicle.Warning != null && MessageBox.Show(form, vehicle.Warning + "\r\n\r\n" + vehicle.Summary +
                        "\r\nEquipment and procedures can differ. Use this profile?", "Approximate vehicle profile",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    if (adapter.SelectedItem != CommToolManager.CurrentTool)
                        CommToolManager.SelectTool((CommToolItem)adapter.SelectedItem);
                    result = vehicle;
                    form.DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
            };
            if (form.ShowDialog(owner) != DialogResult.OK) return null;
        }
        return result;
    }
}
