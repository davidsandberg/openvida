using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

public class J2534ProbeResult
{
    public string AdapterName { get; set; }
    public string KeyName { get; set; }
    public string Vendor { get; set; }
    public string DllPath { get; set; }
    public bool IsDice { get; set; }
    public bool DllExists { get; set; }
    public string DllArchitecture { get; set; }
    public bool Is32BitDll { get; set; }
    public bool HasCan { get; set; }
    public bool HasIso15765 { get; set; }
    public bool HasIso9141 { get; set; }
    public bool HasCanPs { get; set; }
    public bool HasIso15765Ps { get; set; }

    public bool DllLoaded { get; set; }
    public bool OpenSucceeded { get; set; }
    public int OpenStatusCode { get; set; }
    public string OpenStatusName { get; set; }
    public string DriverLastError { get; set; }

    public string FirmwareVersion { get; set; }
    public string DllVersion { get; set; }
    public string ApiVersion { get; set; }

    public bool VoltageSupported { get; set; }
    public double BatteryVoltage { get; set; }
    public int VoltageStatusCode { get; set; }

    public string Hint { get; set; }
    public List<string> Only64BitDrivers { get; set; }

    public J2534ProbeResult()
    {
        Only64BitDrivers = new List<string>();
    }
}

public static class J2534Probe
{
    private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;
    private const uint IOCTL_READ_VBATT = 0x03;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr hModule);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PassThruOpenDelegate(IntPtr pName, out uint pDeviceID);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PassThruCloseDelegate(uint deviceID);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PassThruReadVersionDelegate(uint deviceID, StringBuilder pFirmwareVersion, StringBuilder pDllVersion, StringBuilder pApiVersion);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PassThruIoctlDelegate(uint channelOrDeviceID, uint ioctlID, IntPtr pInput, ref uint pOutput);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PassThruGetLastErrorDelegate(StringBuilder pErrorDescription);

    public static string GetDllArchitecture(string dllPath, out bool is32Bit)
    {
        is32Bit = false;
        if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath))
            return "Missing";

        try
        {
            using (FileStream fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (BinaryReader br = new BinaryReader(fs))
            {
                if (fs.Length < 64) return "Invalid PE";
                ushort mz = br.ReadUInt16();
                if (mz != 0x5A4D) return "Not a PE binary";
                fs.Seek(60, SeekOrigin.Begin);
                int peOffset = br.ReadInt32();
                if (peOffset < 0 || peOffset + 6 > fs.Length) return "Invalid PE header";
                fs.Seek(peOffset, SeekOrigin.Begin);
                uint peSig = br.ReadUInt32();
                if (peSig != 0x00004550) return "Invalid PE signature";
                ushort machine = br.ReadUInt16();
                if (machine == 0x014C)
                {
                    is32Bit = true;
                    return "32-bit (x86)";
                }
                if (machine == 0x8664) return "64-bit (x64)";
                if (machine == 0xAA64) return "64-bit (ARM64)";
                return string.Format("Unknown (0x{0:X4})", machine);
            }
        }
        catch (Exception ex)
        {
            return "Unreadable (" + ex.Message + ")";
        }
    }

    public static List<string> Find64BitOnlyDrivers()
    {
        var result = new List<string>();
        try
        {
            var keys32 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var base32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var pt32 = base32.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04"))
            {
                if (pt32 != null)
                {
                    foreach (string s in pt32.GetSubKeyNames()) keys32.Add(s);
                }
            }

            using (var base64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var pt64 = base64.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04"))
            {
                if (pt64 != null)
                {
                    foreach (string s in pt64.GetSubKeyNames())
                    {
                        if (!keys32.Contains(s))
                        {
                            result.Add(s);
                        }
                    }
                }
            }
        }
        catch {}
        return result;
    }

    public static string GetStatusName(int code)
    {
        switch (code)
        {
            case 0x00: return "STATUS_NOERROR";
            case 0x01: return "ERR_NOT_SUPPORTED";
            case 0x02: return "ERR_INVALID_CHANNEL_ID";
            case 0x03: return "ERR_INVALID_PROTOCOL_ID";
            case 0x04: return "ERR_NULL_PARAMETER";
            case 0x05: return "ERR_INVALID_IOCTL_VALUE";
            case 0x06: return "ERR_INVALID_FLAGS";
            case 0x07: return "ERR_FAILED";
            case 0x08: return "ERR_DEVICE_NOT_CONNECTED";
            case 0x09: return "ERR_TIMEOUT";
            case 0x0A: return "ERR_INVALID_MSG";
            case 0x0B: return "ERR_INVALID_TIME_INTERVAL";
            case 0x0C: return "ERR_EXCEEDED_LIMIT";
            case 0x0D: return "ERR_INVALID_MSG_ID";
            case 0x0E: return "ERR_DEVICE_IN_USE";
            case 0x0F: return "ERR_INVALID_IOCTL_ID";
            case 0x10: return "ERR_BUFFER_EMPTY";
            case 0x11: return "ERR_BUFFER_FULL";
            case 0x12: return "ERR_BUFFER_OVERFLOW";
            case 0x13: return "ERR_PIN_INVALID";
            case 0x14: return "ERR_CHANNEL_IN_USE";
            case 0x15: return "ERR_MSG_PROTOCOL_ID";
            case 0x16: return "ERR_INVALID_FILTER_ID";
            case 0x17: return "ERR_NO_FLOW_CONTROL";
            case 0x18: return "ERR_NOT_UNIQUE";
            case 0x19: return "ERR_INVALID_BAUDRATE";
            case 0x1A: return "ERR_INVALID_DEVICE_ID";
            default: return string.Format("ERR_0x{0:X2}", code);
        }
    }

    public static J2534ProbeResult ProbeAdapter(CommToolItem tool)
    {
        var res = new J2534ProbeResult();
        if (tool == null)
        {
            res.Hint = "No adapter selected.";
            return res;
        }

        res.AdapterName = tool.Name ?? "";
        res.KeyName = tool.KeyName ?? "";
        res.Vendor = tool.Vendor ?? "";
        res.DllPath = tool.FunctionLibrary ?? "";
        res.IsDice = tool.IsDice;
        res.Only64BitDrivers = Find64BitOnlyDrivers();

        // Inspect 32-bit registry protocol flags
        try
        {
            using (var base32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var ptKey = base32.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04\" + res.KeyName))
            {
                if (ptKey != null)
                {
                    if (string.IsNullOrEmpty(res.DllPath))
                        res.DllPath = ptKey.GetValue("FunctionLibrary") as string ?? "";
                    res.HasCan = ReadDwordFlag(ptKey, "CAN");
                    res.HasIso15765 = ReadDwordFlag(ptKey, "ISO15765");
                    res.HasIso9141 = ReadDwordFlag(ptKey, "ISO9141");
                    res.HasCanPs = ReadDwordFlag(ptKey, "CAN_PS");
                    res.HasIso15765Ps = ReadDwordFlag(ptKey, "ISO15765_PS");
                }
            }
        }
        catch {}

        res.DllExists = !string.IsNullOrEmpty(res.DllPath) && File.Exists(res.DllPath);
        bool is32;
        res.DllArchitecture = GetDllArchitecture(res.DllPath, out is32);
        res.Is32BitDll = is32;

        if (!res.DllExists)
        {
            res.Hint = "The J2534 FunctionLibrary DLL does not exist at the registered path. Reinstall the adapter's 32-bit J2534 PassThru driver.";
            return res;
        }

        if (!res.Is32BitDll)
        {
            res.Hint = "This DLL is " + res.DllArchitecture + ", but OpenVIDA / VIDA 2014D runs as a 32-bit (x86) process. Install the 32-bit J2534 PassThru driver (registered under HKLM\\SOFTWARE\\WOW6432Node\\PassThruSupport.04.04).";
            return res;
        }

        IntPtr hMod = IntPtr.Zero;
        uint deviceId = 0;
        bool opened = false;

        try
        {
            hMod = LoadLibraryEx(res.DllPath, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
            if (hMod == IntPtr.Zero)
            {
                int winErr = Marshal.GetLastWin32Error();
                res.DllLoaded = false;
                res.DriverLastError = "LoadLibraryEx failed (Win32 error " + winErr + ")";
                res.Hint = "Windows could not load the J2534 DLL (Win32 error " + winErr + "). Check if Visual C++ 32-bit runtime or vendor driver dependencies are missing.";
                return res;
            }
            res.DllLoaded = true;

            IntPtr pOpen = GetProcAddress(hMod, "PassThruOpen");
            IntPtr pClose = GetProcAddress(hMod, "PassThruClose");
            IntPtr pReadVer = GetProcAddress(hMod, "PassThruReadVersion");
            IntPtr pIoctl = GetProcAddress(hMod, "PassThruIoctl");
            IntPtr pLastErr = GetProcAddress(hMod, "PassThruGetLastError");

            if (pOpen == IntPtr.Zero || pClose == IntPtr.Zero)
            {
                res.DriverLastError = "DLL does not export PassThruOpen / PassThruClose.";
                res.Hint = "The configured DLL is not a valid SAE J2534-1 04.04 PassThru library.";
                return res;
            }

            var fnOpen = (PassThruOpenDelegate)Marshal.GetDelegateForFunctionPointer(pOpen, typeof(PassThruOpenDelegate));
            var fnClose = (PassThruCloseDelegate)Marshal.GetDelegateForFunctionPointer(pClose, typeof(PassThruCloseDelegate));
            var fnReadVer = pReadVer != IntPtr.Zero ? (PassThruReadVersionDelegate)Marshal.GetDelegateForFunctionPointer(pReadVer, typeof(PassThruReadVersionDelegate)) : null;
            var fnIoctl = pIoctl != IntPtr.Zero ? (PassThruIoctlDelegate)Marshal.GetDelegateForFunctionPointer(pIoctl, typeof(PassThruIoctlDelegate)) : null;
            var fnLastErr = pLastErr != IntPtr.Zero ? (PassThruGetLastErrorDelegate)Marshal.GetDelegateForFunctionPointer(pLastErr, typeof(PassThruGetLastErrorDelegate)) : null;

            // Standard J2534-1 04.04 PassThruOpen(NULL, &deviceId)
            int status = fnOpen(IntPtr.Zero, out deviceId);

            // Some DiCE / multi-device drivers accept the device name ANSI string instead of NULL
            if (status != 0 && !string.IsNullOrEmpty(res.AdapterName))
            {
                IntPtr pName = Marshal.StringToHGlobalAnsi(res.AdapterName);
                try
                {
                    int statusNamed = fnOpen(pName, out deviceId);
                    if (statusNamed == 0) status = 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(pName);
                }
            }

            res.OpenStatusCode = status;
            res.OpenStatusName = GetStatusName(status);

            if (status != 0)
            {
                if (fnLastErr != null)
                {
                    try
                    {
                        var sbErr = new StringBuilder(256);
                        if (fnLastErr(sbErr) == 0) res.DriverLastError = sbErr.ToString().Trim();
                    }
                    catch {}
                }

                if (status == 0x08) // ERR_DEVICE_NOT_CONNECTED
                {
                    res.Hint = "The 32-bit J2534 driver loaded fine, but no physical adapter was detected on USB. Plug the adapter into USB (and OBD-II if bus-powered) and click Re-test.";
                }
                else if (status == 0x0E) // ERR_DEVICE_IN_USE
                {
                    res.Hint = "The adapter is currently held open by an active OpenVIDA / VIDA session (or another diagnostic app). Click 'Disconnect' in the top bar and click Re-test.";
                }
                else
                {
                    res.Hint = "Driver loaded, but PassThruOpen returned " + res.OpenStatusName + ". Verify USB driver installation and cable connection.";
                }
                return res;
            }

            opened = true;
            res.OpenSucceeded = true;

            if (fnReadVer != null)
            {
                try
                {
                    var fw = new StringBuilder(256);
                    var dll = new StringBuilder(256);
                    var api = new StringBuilder(256);
                    if (fnReadVer(deviceId, fw, dll, api) == 0)
                    {
                        res.FirmwareVersion = fw.ToString().Trim();
                        res.DllVersion = dll.ToString().Trim();
                        res.ApiVersion = api.ToString().Trim();
                    }
                }
                catch {}
            }

            if (fnIoctl != null)
            {
                try
                {
                    uint mv = 0;
                    int vStatus = fnIoctl(deviceId, IOCTL_READ_VBATT, IntPtr.Zero, ref mv);
                    res.VoltageStatusCode = vStatus;
                    if (vStatus == 0 && mv > 0)
                    {
                        res.VoltageSupported = true;
                        res.BatteryVoltage = mv / 1000.0;
                    }
                }
                catch {}
            }

            if (!res.HasCan || !res.HasIso15765)
            {
                res.Hint = "Adapter opened successfully, but registry flags for CAN/ISO15765 appear unset. VIDA requires CAN and ISO15765 support.";
            }
            else if (!res.VoltageSupported)
            {
                res.Hint = "Adapter opened and responded cleanly! Battery voltage (READ_VBATT) is not reported by this adapter (or OBD-II is unplugged) — OpenVIDA handles this automatically for J2534 devices.";
            }
            else if (res.BatteryVoltage < 5.0)
            {
                res.Hint = "Adapter opened cleanly via USB! OBD-II voltage is " + res.BatteryVoltage.ToString("F2", CultureInfo.InvariantCulture) + " V (plug into the vehicle OBD-II port with ignition ON to diagnose).";
            }
            else
            {
                res.Hint = "Adapter opened and vehicle battery voltage detected (" + res.BatteryVoltage.ToString("F2", CultureInfo.InvariantCulture) + " V). Ready for vehicle diagnostics!";
            }
        }
        catch (Exception ex)
        {
            res.DriverLastError = ex.Message;
            res.Hint = "Exception during J2534 probe: " + ex.Message;
        }
        finally
        {
            if (opened && hMod != IntPtr.Zero)
            {
                try
                {
                    IntPtr pClose = GetProcAddress(hMod, "PassThruClose");
                    if (pClose != IntPtr.Zero)
                    {
                        var fnClose = (PassThruCloseDelegate)Marshal.GetDelegateForFunctionPointer(pClose, typeof(PassThruCloseDelegate));
                        fnClose(deviceId);
                    }
                }
                catch {}
            }
            if (hMod != IntPtr.Zero)
            {
                try { FreeLibrary(hMod); } catch {}
            }
        }

        return res;
    }

    private static bool ReadDwordFlag(RegistryKey key, string valueName)
    {
        try
        {
            object v = key.GetValue(valueName);
            if (v != null) return Convert.ToInt32(v) >= 1;
        }
        catch {}
        return false;
    }

    public static string FormatReport(J2534ProbeResult r, bool isSessionActive)
    {
        var sb = new StringBuilder();
        sb.AppendLine("OpenVIDA J2534 PassThru Adapter Diagnostic");
        sb.AppendLine("==========================================");
        sb.AppendLine("Adapter:        " + r.AdapterName + (r.IsDice ? " [DiCE]" : " [J2534 PassThru]"));
        if (!string.IsNullOrEmpty(r.Vendor))
            sb.AppendLine("Vendor:         " + r.Vendor);
        sb.AppendLine("Registry Key:   HKLM\\SOFTWARE\\WOW6432Node\\PassThruSupport.04.04\\" + r.KeyName);
        sb.AppendLine("FunctionLibrary:" + (string.IsNullOrEmpty(r.DllPath) ? " (not set)" : " " + r.DllPath));
        sb.AppendLine("DLL Present:    " + (r.DllExists ? "PASS" : "FAIL (File not found)"));
        sb.AppendLine("DLL Arch:       " + r.DllArchitecture + (r.Is32BitDll ? " [PASS]" : " [FAIL — x86 required]"));
        sb.AppendLine(string.Format("Protocols:      CAN={0}, ISO15765={1}, ISO9141={2}, CAN_PS={3}, ISO15765_PS={4}",
            r.HasCan ? "Yes" : "No",
            r.HasIso15765 ? "Yes" : "No",
            r.HasIso9141 ? "Yes" : "No",
            r.HasCanPs ? "Yes" : "No",
            r.HasIso15765Ps ? "Yes" : "No"));
        sb.AppendLine();

        if (isSessionActive && !r.OpenSucceeded)
        {
            sb.AppendLine("Note:           OpenVIDA currently has an active connection open to this adapter.");
        }

        sb.AppendLine("DLL Load:       " + (r.DllLoaded ? "PASS" : "FAIL"));
        if (r.DllLoaded)
        {
            sb.AppendLine(string.Format("PassThruOpen:   {0} ({1} / 0x{2:X2})",
                r.OpenSucceeded ? "PASS" : "FAIL",
                r.OpenStatusName ?? "N/A",
                r.OpenStatusCode));
        }

        if (!string.IsNullOrEmpty(r.DriverLastError))
            sb.AppendLine("Driver Message: " + r.DriverLastError);

        if (r.OpenSucceeded)
        {
            sb.AppendLine("Firmware Ver:   " + (string.IsNullOrEmpty(r.FirmwareVersion) ? "(not reported)" : r.FirmwareVersion));
            sb.AppendLine("DLL Version:    " + (string.IsNullOrEmpty(r.DllVersion) ? "(not reported)" : r.DllVersion));
            sb.AppendLine("API Version:    " + (string.IsNullOrEmpty(r.ApiVersion) ? "(not reported)" : r.ApiVersion));
            if (r.VoltageSupported)
                sb.AppendLine("Battery (VBATT):" + string.Format(CultureInfo.InvariantCulture, " {0:F2} V", r.BatteryVoltage));
            else
                sb.AppendLine("Battery (VBATT): Not supported / 0 V (" + GetStatusName(r.VoltageStatusCode) + ")");
        }

        if (r.Only64BitDrivers != null && r.Only64BitDrivers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("64-bit-only J2534 registry entries detected (invisible to 32-bit VIDA):");
            foreach (string k in r.Only64BitDrivers)
                sb.AppendLine("  - " + k);
        }

        if (!string.IsNullOrEmpty(r.Hint))
        {
            sb.AppendLine();
            sb.AppendLine("Summary / Next Step:");
            sb.AppendLine("  " + r.Hint);
        }

        return sb.ToString();
    }

    public static void ShowAdapterDiagnosticDialog(CommToolItem tool, IWin32Window owner, bool isSessionActive)
    {
        using (Form dlg = new Form())
        {
            dlg.Text = "J2534 Adapter Diagnostics — " + (tool != null ? tool.Name : "None");
            dlg.Size = new Size(640, 440);
            dlg.MinimumSize = new Size(520, 340);
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.Font = new Font("Segoe UI", 9f);
            dlg.BackColor = Color.White;

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 46;
            header.BackColor = Color.FromArgb(240, 244, 248);

            Label lblTitle = new Label();
            lblTitle.Text = "🔍 Testing J2534 PassThru Adapter: " + (tool != null ? tool.DisplayName : "(none)");
            lblTitle.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(30, 41, 59);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(14, 13);
            header.Controls.Add(lblTitle);

            TextBox txtReport = new TextBox();
            txtReport.Multiline = true;
            txtReport.ReadOnly = true;
            txtReport.ScrollBars = ScrollBars.Vertical;
            txtReport.Dock = DockStyle.Fill;
            txtReport.Font = new Font("Consolas", 9.25f);
            txtReport.BackColor = Color.FromArgb(250, 251, 252);
            txtReport.ForeColor = Color.FromArgb(30, 35, 42);
            txtReport.Text = "Probing 32-bit J2534 DLL and opening PassThru device...\r\nPlease wait...";

            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.Padding = new Padding(12);
            body.Controls.Add(txtReport);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 48;
            footer.BackColor = Color.FromArgb(245, 247, 250);

            Button btnRetest = new Button();
            btnRetest.Text = "🔄 Re-test";
            btnRetest.SetBounds(14, 10, 96, 28);
            btnRetest.FlatStyle = FlatStyle.Flat;
            btnRetest.BackColor = Color.FromArgb(230, 240, 250);
            btnRetest.ForeColor = Color.FromArgb(0, 102, 204);
            btnRetest.FlatAppearance.BorderColor = Color.FromArgb(160, 200, 240);
            btnRetest.Cursor = Cursors.Hand;

            Button btnCopy = new Button();
            btnCopy.Text = "📋 Copy Report";
            btnCopy.SetBounds(118, 10, 118, 28);
            btnCopy.FlatStyle = FlatStyle.Flat;
            btnCopy.BackColor = Color.White;
            btnCopy.FlatAppearance.BorderColor = Color.FromArgb(195, 200, 205);
            btnCopy.Cursor = Cursors.Hand;
            btnCopy.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(txtReport.Text);
                    btnCopy.Text = "✔ Copied!";
                }
                catch {}
            };

            Button btnClose = new Button();
            btnClose.Text = "Close";
            btnClose.DialogResult = DialogResult.OK;
            btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClose.SetBounds(dlg.ClientSize.Width - 96, 10, 82, 28);
            btnClose.FlatStyle = FlatStyle.Flat;
            btnClose.BackColor = Color.White;
            btnClose.FlatAppearance.BorderColor = Color.FromArgb(195, 200, 205);
            btnClose.Cursor = Cursors.Hand;

            footer.Controls.Add(btnRetest);
            footer.Controls.Add(btnCopy);
            footer.Controls.Add(btnClose);

            dlg.Controls.Add(body);
            dlg.Controls.Add(footer);
            dlg.Controls.Add(header);
            dlg.AcceptButton = btnClose;
            dlg.CancelButton = btnClose;

            Action runProbe = () =>
            {
                btnRetest.Enabled = false;
                btnCopy.Text = "📋 Copy Report";
                txtReport.Text = "Probing 32-bit J2534 DLL and opening PassThru device...\r\nPlease wait...";

                ThreadPool.QueueUserWorkItem(state =>
                {
                    J2534ProbeResult result = ProbeAdapter(tool);
                    string report = FormatReport(result, isSessionActive);
                    Logger.Info("J2534Probe", string.Format("Adapter '{0}' probe: DllLoaded={1}, Open={2} ({3}), VBatt={4}",
                        result.AdapterName, result.DllLoaded, result.OpenSucceeded, result.OpenStatusName,
                        result.VoltageSupported ? result.BatteryVoltage.ToString("F2", CultureInfo.InvariantCulture) + "V" : "N/A"));

                    try
                    {
                        if (!dlg.IsDisposed && dlg.IsHandleCreated)
                        {
                            dlg.BeginInvoke((Action)(() =>
                            {
                                if (dlg.IsDisposed) return;
                                txtReport.Text = report;
                                txtReport.SelectionStart = 0;
                                txtReport.SelectionLength = 0;
                                lblTitle.Text = result.OpenSucceeded
                                    ? "✅ J2534 Adapter Ready: " + result.AdapterName
                                    : "⚠️ J2534 Adapter Check: " + result.AdapterName;
                                btnRetest.Enabled = true;
                            }));
                        }
                    }
                    catch {}
                });
            };

            btnRetest.Click += (s, e) => runProbe();
            dlg.Shown += (s, e) => runProbe();

            if (owner != null) dlg.ShowDialog(owner);
            else dlg.ShowDialog();
        }
    }
}
