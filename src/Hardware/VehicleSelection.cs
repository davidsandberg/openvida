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
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.BizServices.VehicleCommProvider;
using Vcc.Vida.DiagSwdl.UI.Diagnostics;
using Vcc.Vida.DiagSwdl.VehCom2;

static partial class Program
{
    internal static VehicleIdentity ActiveVehicle { get; set; }
    static Vcc.Vida.DiagSwdl.ValueObjects.Common.VehicleVO nativeVehicle;
    static string TargetVIN { get { return ActiveVehicle.Vin; } }
    static string TargetProfile { get { return ActiveVehicle.ProfileId; } }
    static string TargetPartnerGroup { get { return ActiveVehicle.PartnerGroup.ToString(CultureInfo.InvariantCulture); } }

    static Func<string> CreateVinReader(CommToolItem adapter)
    {
        // DiagnosticManager owns the native script engine. IdentifyVehicle runs VIDA's
        // ReadVin script with VehicleProfile.Empty, not the last diagnostic profile.
        var sessions = Vcc.Vida.DiagSwdl.Core.SessionManager.Instance;
        sessions.CultureName = TargetCulture;
        // Script lookup reads the current session, which has no language until LoadControl() runs.
        SetFieldOrProp(sessions.Current, "cultureName", TargetCulture);
        object manager = GetDiagnosticManagerInstance();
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
                // Re-assert the session language: the read may run on a worker thread
                // after the session was recreated (edvin-ketabati's finding).
                SetFieldOrProp(Vcc.Vida.DiagSwdl.Core.SessionManager.Instance.Current, "cultureName", TargetCulture);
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

    static async Task<bool> IdentifyVehicleBeforeReadout(Form owner, Action<VehicleIdentity> liveIdentity)
    {
        if (IsMockSimulation) return true;

        var btn = _topBarReadVehicleBtn;
        if (owner.IsDisposed || owner.Disposing || btn == null || btn.IsDisposed || !btn.Enabled) return false;

        var adapter = CommToolManager.CurrentTool;
        var previous = ActiveVehicle;
        var disabled = new List<Control>();
        string caption = btn.Text;
        var cursor = Cursor.Current;
        string vin = null;
        VehicleIdentity vehicle = null;
        try
        {
            // Keep the adapter stable while the worker owns the VIDA connection.
            foreach (var control in new Control[] { btn, internalReadoutBtn, TopBarDeviceSelectButton,
                TopBarDiceConnectButton, TopBarCarStatusLabel, _activeChkMock })
            {
                if (control == null || control.IsDisposed || !control.Enabled) continue;
                disabled.Add(control);
                control.Enabled = false;
            }
            btn.Text = "⏳ Reading VIN...";
            Cursor.Current = Cursors.WaitCursor;
            var readVin = CreateVinReader(adapter);
            vin = (await Task.Run(readVin)).Trim();
            vehicle = string.Equals(vin, previous.Vin, StringComparison.OrdinalIgnoreCase)
                ? previous : VehicleIdentity.ResolveWithMarketFallback(vin, VehicleIdentity.GenericMarket);
        }
        catch (Exception ex)
        {
            Logger.Warn("Vehicle", "VIN read before readout failed: " + ex.GetBaseException().Message);
        }
        finally
        {
            Cursor.Current = cursor;
            if (!btn.IsDisposed && !btn.Disposing) btn.Text = caption;
            foreach (var control in disabled)
                if (!control.IsDisposed && !control.Disposing) control.Enabled = true;
        }

        if (owner.IsDisposed || owner.Disposing || btn.IsDisposed) return false;
        if (IsMockSimulation || adapter != CommToolManager.CurrentTool)
        {
            Logger.Warn("Vehicle", "Adapter or simulation mode changed during identification. Readout cancelled.");
            return false;
        }
        // Only a successful live VIN read can qualify this one scan. Manual
        // selection, startup arguments and restored profiles do not qualify.
        if (CpmIdentification.Eligible(vehicle, vin))
            liveIdentity(vehicle);
        if (vehicle == previous) return true;

        try
        {
            if (vehicle == null)
            {
                // Never silently read a different car using the last or generic profile.
                if (string.IsNullOrEmpty(vin) && previous.Warning == null) vin = previous.Vin;
                vehicle = IdentifyVehicleDialog(owner, vin);
                if (vehicle == null) return false;
            }
            else if (!ConfirmVehicleProfile(owner, vehicle)) return false;

            if (vehicle.Warning != null) Logger.Warn("Vehicle", vehicle.Warning + " " + vehicle.Summary);
            ApplyVehicleIdentity(vehicle);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("Vehicle", "Could not load the vehicle profile.", ex);
            if (ActiveVehicle != previous)
            {
                try { ApplyVehicleIdentity(previous); }
                catch (Exception restoreError) { Logger.Error("Vehicle", "Could not restore the previous profile.", restoreError); }
            }
            MessageBox.Show(owner, "Could not load the vehicle profile:\r\n" + ex.GetBaseException().Message +
                "\r\n\r\nRestart OpenVIDA to load it reliably.", "Vehicle profile",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    static bool ConfirmVehicleProfile(Form owner, VehicleIdentity vehicle)
    {
        return vehicle.Warning == null || MessageBox.Show(owner, vehicle.Warning + "\r\n\r\n" + vehicle.Summary +
            "\r\nEquipment and procedures can differ. Use this profile?", "Approximate vehicle profile",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    static void ApplyVehicleIdentity(VehicleIdentity vehicle)
    {
        var mgr = GetDiagnosticManagerInstance();
        var native = vehicle.CreateVehicle();
        var profile = new VehicleProfile(new[] { vehicle.ProfileId }, vehicle.ProfileId, native);
        ShowCpmReadoutNote(null);
        ActiveVehicle = vehicle;
        nativeVehicle = native;
        vehProfile = profile;
        _cachedVehicleProfile = profile;

        var diag = _mainDiagControl;
        if (diag != null && !diag.IsDisposed)
        {
            diag.PartnerGroup = TargetPartnerGroup;
            diag.VIN = TargetVIN;
            diag.ProfileId = TargetProfile;
            diag.Model = ActiveVehicle.ModelCid.ToString(CultureInfo.InvariantCulture);
            diag.ModelYear = ActiveVehicle.ProfileYear;
            diag.Chassis = TargetVIN.Substring(11);
        }

        BindDiagnosticVehicle(mgr);
        if (_topBarTxtVin != null && !_topBarTxtVin.IsDisposed) _topBarTxtVin.Text = TargetVIN;
        if (_topBarLblInfo != null && !_topBarLblInfo.IsDisposed) _topBarLblInfo.Text = ActiveVehicle.Summary;

        if (_cachedVehInfoInstance != null)
            InitializeCarStatus(_cachedVehInfoInstance, _cachedVehicleProfile);
        RegisterScriptingContext(_cachedVehicleProfile, mgr, null);
        if (_refreshManuals != null) _refreshManuals();
    }

    static object GetDiagnosticManagerInstance()
    {
        var type = typeof(DiagnosticMainForm).Assembly.GetType("Vcc.Vida.DiagSwdl.UI.Diagnostics.DiagnosticManager", true);
        var manager = type.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
        if (manager == null) throw new InvalidOperationException("The VIDA diagnostic manager is not available.");
        return manager;
    }

    static VehicleIdentity IdentifyVehicleDialog(Form owner, string initialVin)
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
            var vin = new TextBox { Left = 92, Top = 84, Width = 215, CharacterCasing = CharacterCasing.Upper, MaxLength = 17, Text = initialVin };
            var read = new Button { Left = 315, Top = 82, Width = 127, Text = "Read VIN" };
            var status = new Label { Left = 14, Top = 120, Width = 428, Height = 50,
                Text = "Read the connected vehicle, or enter its VIN manually." };
            var open = new Button { Left = 235, Top = 180, Width = 100, Text = "Use vehicle" };
            var cancel = new Button { Left = 342, Top = 180, Width = 100, Text = "Cancel", DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { new Label { Left = 14, Top = 15, Text = "Adapter:", AutoSize = true },
                new Label { Left = 14, Top = 51, Text = "Market:", AutoSize = true },
                new Label { Left = 14, Top = 87, Text = "VIN:", AutoSize = true }, adapter, market, vin, read, status, open, cancel });
            // The binding is not live until the form loads; setting it earlier is silently ignored.
            form.Load += (s, e) => market.SelectedValue = defaultMarket;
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
                    var vehicle = VehicleIdentity.ResolveWithMarketFallback(vin.Text, (int)market.SelectedValue);
                    if (!ConfirmVehicleProfile(form, vehicle)) return;
                    var selected = (CommToolItem)adapter.SelectedItem;
                    if (selected == null) { status.Text = "Select a diagnostic adapter."; return; }
                    if (selected != CommToolManager.CurrentTool)
                    {
                        SwitchDiagnosticAdapter(selected);
                        if (selected != CommToolManager.CurrentTool) return;
                    }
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
