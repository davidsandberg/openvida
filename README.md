<p align="center">
  <img src="assets/openvida_icon.png" alt="OpenVIDA Logo" width="190" height="190" />
</p>

<h1 align="center">OpenVIDA</h1>

<p align="center">
  <strong>A modern, standalone, native C# / .NET reimagining of Volvo VIDA 2014D</strong><br />
  <em>Liberated from Internet Explorer, virtual machines, and legacy browser plugins.</em>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-blue.svg" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-Framework%204.7.2-purple.svg" alt=".NET Version" />
  <img src="https://img.shields.io/badge/Hardware-Volvo%20DiCE%20%2F%20J2534-orange.svg" alt="Hardware" />
  <img src="https://img.shields.io/badge/Renderer-Microsoft%20Edge%20WebView2-teal.svg" alt="WebView2" />
  <img src="https://img.shields.io/badge/License-Research%20%26%20Diagnostic-success.svg" alt="License" />
</p>

<p align="center">
  <a href="https://github.com/davidsandberg/openvida/releases/latest">
    <img src="https://img.shields.io/badge/Release-v0.2.2-blue.svg" alt="Latest Release" />
  </a>
  <a href="https://github.com/davidsandberg/openvida/releases/download/v0.2.2/OpenVidaSetup.exe">
    <img src="https://img.shields.io/badge/Download-OpenVidaSetup.exe%20(v0.2.2)-success.svg?logo=windows" alt="Download OpenVidaSetup.exe" />
  </a>
</p>

---

## 📖 Table of Contents
- [1. What is OpenVIDA?](#1-what-is-openvida)
- [2. Key Capabilities & The 6 Pillars](#2-key-capabilities--the-6-pillars)
- [3. Supported Vehicles & Hardware](#3-supported-vehicles--hardware)
- [4. Installation, Setup Wizard & Quick Start](#4-installation-setup-wizard--quick-start)
- [5. Building from Source](#5-building-from-source)
- [6. Model Context Protocol (MCP) AI Integration](#6-model-context-protocol-mcp-ai-integration)
- [7. Behind the Scenes: Modernizing Legacy VIDA](#7-behind-the-scenes-modernizing-legacy-vida)
- [8. Codebase & Project Architecture](#8-codebase--project-architecture)
- [9. Roadmap & Upcoming Milestones](#9-roadmap--upcoming-milestones)

---

## 1. What is OpenVIDA?

For more than a decade, owners and independent technicians maintaining Volvo vehicles from the 1999–2015 era (P1, P2, and P3 platforms) have had to rely on **Volvo VIDA 2014D**. 

Operating original VIDA in the modern era has become notoriously difficult:
- **The Legacy VM Trap**: Users were forced to spin up bloated 32-bit Windows 7 VirtualBox or VMware images just to launch a diagnostic session.
- **Internet Explorer 8/9 & ActiveX**: The original client was deeply coupled to obsolete ActiveX plugins (notably IsoView for vector graphics) and ancient Internet Explorer rendering engines that crash or refuse to load on modern Windows 10/11.
- **Complex Multi-Tier Stack**: Original VIDA ran a heavy JBoss/Java backend communicating through fragile SOAP proxies, slow database abstractions, and erratic session locks.

**OpenVIDA** liberates the system completely. It extracts the raw diagnostic core and business assemblies into a clean, standalone, native Windows Forms application with Microsoft Edge WebView2 rendering, a custom GDI+ CGM vector engine, direct SQL database integration, high-performance DiCE J2534 CAN communication, and a **first-of-its-kind Model Context Protocol (MCP) AI bridge** that gives AI coding and reasoning agents live access to your car's CAN bus and the entire Volvo factory technical library.

---

## 2. Key Capabilities & The 6 Pillars

OpenVIDA runs natively on modern 64-bit Windows 10 and Windows 11 without virtual machines, Internet Explorer, or legacy browser plugins. It delivers full dealer-level bidirectional diagnostics, ECU service functions, live telemetry plotting, and instant access to the complete Volvo factory technical library.

<p align="center">
  <img src="screenshots/vehicle_comm_advanced.png" alt="OpenVIDA Vehicle Communication & Advanced Service Routines" width="900" />
  <br>
  <em>Figure 1: Vehicle Communication & Advanced Service Functions — Live ECU network topology, module status, and factory service routines (DPF soot burn, particle filter counter reset, injector adaptation, throttle calibration, and transmission learning).</em>
</p>

<p align="center">
  <img src="screenshots/workshop_repair_manual.png" alt="OpenVIDA OEM Workshop Service Manuals & DTC Diagnostics" width="900" />
  <br>
  <em>Figure 2: Reference Information & Fault Tracing — Direct OEM repair documentation, DTC diagnostic decision trees, circuit conditions, and workshop procedures loaded instantaneously without legacy JBoss or Internet Explorer.</em>
</p>

### 📊 Pillar 1: Live Sensor Telemetry & Streaming
- **Multi-ECU Concurrent Polling**: Read and decode live CAN parameters simultaneously from engine (ECM), transmission (TCM), brakes (BCM), central electronics (CEM), and climate (CCM).
- **Auto-Scaling Graph View**: Live time-series plotter with dynamic 20% visual headroom padding to prevent clipping during sudden throttle or boost spikes.
- **Watchlist Controls**: Rapidly add and remove parameters with top-bar actions (`[❌ Remove Item]`, `[🗑️ Clear All]`), <kbd>Delete</kbd> keyboard shortcuts, or right-click context menus.
- **Continuous Top-Bar Battery Voltage Monitoring**: Real-time readout of Terminal 30 battery voltage directly in the top status bar (`🟢 DiCE-206751  |  ⚡ 12.4 V`) with color-coded safety thresholds (🟢 Normal $\ge 12.0\text{V}$, ⚠️ Warning $11.5 - 11.9\text{V}$, 🛑 Critical $< 11.5\text{V}$) to prevent battery depletion during flash routines or fault tracing.
- **Resilient DiCE Disconnect & Auto-Recovery**: Gracefully handles unexpected USB or OBD-II disconnection without log floods or driver lockups; automatically detects hardware reconnection and restores polling without restarting the application.

### ⚡ Pillar 2: Bidirectional Actuators & Component Testing
- **Physical Relay & Solenoid Control**: Command vehicle components directly over DiCE J2534 (e.g., fuel flap solenoid, front & rear washer sprinklers, stop lights, windshield wipers, cooling fans).
- **Pre-Flight Prerequisite Verification**: Modern safety popup intercepts actuation triggers to warn the user of necessary preconditions (e.g., Key-On-Engine-Off vs. Key-On-Engine-Running, transmission in Park/Neutral, battery voltage thresholds) with `[▶️ Proceed]` and `[Cancel]` guards.
- **VehComm Sub-Tabs**: 1-click toggling between **📊 Parameters**, **⚡ Activations**, and **🔧 Advanced** (Special Tools & Adaptations).

### 🌐 Pillar 3: Interactive ECU Network Topology Map
- **Chassis Architecture Map**: Displays the full bus architecture (High-Speed CAN, Low-Speed CAN, and LIN subnetworks) across up to 36 onboard control modules.
- **Live Module Status Coloring**: Color-coded diagnostic health:
  - 🟢 **Green**: Module communicating normally, zero faults.
  - 🟠 **Orange / Red**: DTCs stored in non-volatile memory.
  - 🟡 **Yellow**: Intermittent communication or unconfirmed fault.
  - ⚪ **Gray**: Module not fitted or unpowered.
- **Interactive Filtering**: Clicking any ECU node on the vector map automatically filters the fault readout table.

### 📚 Pillar 4: Service & Workshop Repair Manuals
- **68,000+ Genuine Workshop Procedures**: Extracted and indexed directly from the `servicerep_en-US` database.
- **Volvo Function Group Hierarchy**: Navigable tree structured by genuine engineering function groups:
  - `0 - General`, `1 - Service & Maintenance`, `2 - Engine & Equipment`, `3 - Electrical`, `4 - Power Transmission`, `5 - Brakes`, `6 - Suspension & Steering`, `7 - Springs & Wheels`, `8 - Body & Interior`, `9 - Miscellaneous`.
- **Embedded Technical Diagrams**: Illustrations rendered cleanly in-line alongside procedure text, torques, and warning callouts.

### 📦 Pillar 5: Electronic Parts Catalog (EPC) & Wiring Diagrams (EWD)
- **150,000+ Parts Catalog (EPC)**: Full parts database with model/engine filters (e.g. V70 D5204T2), exploded component assemblies, callout numbers, Volvo part numbers, fitment notes, and 1-click clipboard copying.
- **Edge WebView2 Wiring Diagrams (EWD)**: Integrated official wiring diagrams from `Volvo_EWD_2014D.iso` featuring 680+ indexed electrical components across all 54 publications (relays, fuses, splices, grounds, ECUs) with fast keyword search and high-DPI vector SVG/PDF rendering.

### 🤖 Pillar 6: AI Diagnostic Co-Pilot via Model Context Protocol (MCP)
- **Live CAN Bus + Factory Knowledge in One AI Loop**: Connects AI agents (Claude Desktop, Google Antigravity, Cursor, Windsurf, etc.) directly to the running OpenVIDA diagnostic session over a Named Pipe IPC bridge (`\\.\pipe\openvida_rpc`) and to the 9 local SQL Server databases.
- **Closed-Loop Interactive Troubleshooting**: Your AI assistant doesn't just guess — it can read active DTCs from the car, sample live ECU parameters before and after you rev the engine or actuate a switch, pull the exact factory fault-tracing procedure, trace the circuit in the Electronic Wiring Diagrams, and hand you the OEM replacement part number and tightening torques.
- **Hardware-Safe Arbitration**: All DiCE J2534 bus operations are routed through the running `VidaLauncher.exe` session so you can watch the OpenVIDA GUI and talk to your AI agent simultaneously without USB lock collisions.

---

## 3. Supported Vehicles & Hardware

### Supported Hardware
- **Volvo DiCE (Diagnostic Communication Equipment)**: Genuine or high-quality clone hardware communicating over native USB (`dice_usb.dll` / J2534 PassThru).
  - *Validation*: **Verified on Physical Vehicle** (tested on Volvo V70 P3 with live CAN telemetry, UDS 0x14 fault clear, and relay actuations).
- **Alternative SAE J2534 PassThru Devices (v0.1.1+ / Enhanced in v0.1.3)**:
  - OpenVIDA automatically scans 32-bit Windows registry entries (`HKLM\SOFTWARE\WOW6432Node\PassThruSupport.04.04`) on startup — and during setup in `OpenVidaSetup.exe` — and provides a top-bar **`[🔌 Adapter ▾]`** dropdown to switch interfaces and run a built-in **`🔍 Test Selected Adapter...`** diagnostic probe.
  - Automatically toggles VIDA's underlying `VehCom2` stack between `CommToolType.DICE` (`1`) and generic `CommToolType.J2534` (`0`), handles adapters that do not report `READ_VBATT` battery voltage (`0 V`), and persists your preference in `openvida_settings.json`.
  - **Drew Technologies MongoosePro JLR**: **Verified on Physical Vehicle** (community-tested on 2015 XC60 3.0T & P3 vehicles for readouts and live actuations).
  - **Tactrix OpenPort 2.0**: Supported (*Community Testing*).
  - **Scanmatik 2 Pro (SM2)**: Supported (*Community Testing*).
  - **VXDIAG VCX Nano**: Supported (*Community Testing*).
  - *Have another J2534 adapter? Plug it in, pick it from the dropdown, click **`🔍 Test Selected Adapter...`**, and share your compatibility report!*

#### 🔧 J2534 Setup Tips & Troubleshooting (Mongoose, Tactrix, SM2, VCX Nano)
1. **32-bit (x86) Driver Required:** VIDA 2014D and `VidaLauncher.exe` run as 32-bit x86 processes, so your adapter's **32-bit J2534 PassThru DLL** must be registered under `HKLM\SOFTWARE\WOW6432Node\PassThruSupport.04.04` (64-bit-only drivers are invisible to VIDA). Clicking **`[🔌 Adapter ▾]` → `🔍 Test Selected Adapter...`** checks DLL existence, 32-bit vs 64-bit PE architecture, protocol flags (`CAN` / `ISO15765` / `ISO9141`), `PassThruOpen`, firmware version, and `READ_VBATT` automatically.
2. **Windows 11 Driver Signing / Mongoose Notes:** Some older Mongoose JLR J2534 drivers require installing the vendor's legacy 32-bit PassThru package (or a compatible Windows 10/11 driver revision) so `monpj432.dll` loads cleanly on Windows 11.
3. **DiCE Checkbox in `OpenVidaSetup.exe`:** If you already have a Mongoose or other J2534 driver installed before running `OpenVidaSetup.exe`, the installer detects it automatically, lets you pick it as your **Default Diagnostic Adapter**, and makes installing the Volvo DiCE driver optional.
4. **Vehicle Year / Platform Scope (Pre-SPA Only):** VIDA 2014D supports **P80, P2, P1, and P3** Volvos up to ~MY 2014/2015 over legacy HS-CAN / MS-CAN. Newer **2016+ SPA/CMA** vehicles (XC90 II, S90/V90, XC60 II, XC40) use DoIP (Diagnostics over Ethernet) and are not supported by VIDA 2014D databases regardless of J2534 cable.

### Supported Volvo Platforms
- **P3 Platform**: V70 (08-), XC70 (08-), S80 (07-), XC60 (-17), S60 (11-18), V60 (-18).
- **P2 Platform**: V70 (00-08), XC70 (01-07), S60 (01-09), S80 (99-06), XC90 (03-14).
- **P1 Platform**: C30 (07-13), C70 (06-13), S40 (04-12), V50 (04-12).

---

## 4. Installation, Setup Wizard & Quick Start

OpenVIDA uses a **"Bring Your Own Data"** installation model via a single, self-contained **~4 MB Windows Setup Wizard (`OpenVidaSetup.exe`)**. 

All OpenVIDA native binaries (`VidaLauncher.exe`, `DummyIsoView.dll`, `VidaMcp.exe`), the embedded extraction engine (`7z.exe` + `7z.dll`), the signed 64-bit Volvo DiCE USB driver, and the pre-indexed 54-publication EWD component navigation tables (`assets/ewd_nav_index.zip`) are compiled directly inside `OpenVidaSetup.exe`. You only need to point the installer to your VIDA 2014D data source and (optionally) the Electronic Wiring Diagrams archive.

### Step-by-Step Setup Procedure (`OpenVidaSetup.exe`)

Run **`OpenVidaSetup.exe`** (running as Administrator is recommended so the installer can stage the 64-bit DiCE USB driver and configure SQL Server TCP/IP registry settings):

#### Step 1: System Prerequisites Check
The wizard automatically probes your system and displays live status indicators for:
1. **.NET Framework 4.x Runtime**: Built into Windows 10 and Windows 11.
2. **Microsoft Edge WebView2 Runtime**: Required for high-DPI vector PDF rendering in the Electronic Wiring Diagrams tab (includes a 1-click download button if missing).
3. **Microsoft SQL Server Express (`localhost\SQLEXPRESS`)**: Hosts the 9 Volvo relational databases (includes a 1-click download link to the free Microsoft SQL Server Express installer if not yet installed).
4. **Administrator Privileges**: Indicates whether the wizard has elevation to stage kernel drivers and configure `HKLM` registry keys.

#### Step 2: Target Directory, Data Sources & Options
Configure where OpenVIDA should be installed and select your data sources:

1. **Target Installation Directory**:
   - Defaults to `C:\OpenVIDA` (or any custom path you choose).
2. **VIDA 2014D Data Source (Required)**:
   - The installer supports four different input formats out of the box:
     - **Option A — Original VIDA 2014D Installation ISO (`Volvo2014Dmulti.iso`)**: Point directly to the original VIDA 2014D DVD image. No VIDA installation is needed: using its bundled `7z.exe` engine, the installer reads the ISO without mounting it, extracts the 9 SQL databases (original `.MDF` + `.LDF` pairs from the zipped `DB\*.zip` packages plus the loose `imagerepository` files) and the 63 original VIDA Diagnostics client files (`Application\Deploy\VidaEar.ear\VidaWeb.war\Diagnostics\*`, the assemblies `VidaLauncher.exe` loads). A mounted or copied ISO folder (containing `DB\` and `Application\`) works the same way. Requires roughly 11 GB of free space on the target drive, plus temporary space for the largest compressed database package during ISO pre-flight.
     - **Option B — Portable Data Archive (`.7z`, `.zip`, `.rar`)**: Point to an `OpenVIDA_Data_2014D.7z` archive created by `pack_data.bat` (or any compressed archive of the `VIDA\` directory).
     - **Option C — VirtualBox Appliance (`Win7-x86-Vida.ova` or `.vmdk`)**: Point directly to the common VIDA 2014D VirtualBox `.ova` or `.vmdk` image. Using its bundled `7z.exe` engine, the installer automatically opens the virtual disk partition and extracts the `VIDA\` directory and all 9 SQL databases without needing VirtualBox installed.
     - **Option D — Existing `VIDA` Folder**: Point to an already unpacked `VIDA\` folder on your disk or external drive containing `db\` and `jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics\`.
3. **Electronic Wiring Diagrams Source (Optional)**:
   - Point to **`Volvo_EWD_2014D.iso`**, the multi-part **`Volvo_EWD_2014D.part1.rar`** archive, or an already extracted **`US_Eng`** folder.
   - During installation, the wizard extracts the `US_Eng` schematics and automatically overlays OpenVIDA's pre-indexed component schematic and placement page tables (`assets/ewd_nav_index.zip`) across all 54 publications.
   - **Skipping EWD**: You can leave this field blank if you do not have or need the wiring diagrams. OpenVIDA will install normally and automatically **grey out (disable) the `⚡ WIRING DIAGRAMS` button** in the top navigation bar.
4. **Installation & Configuration Checkboxes**:
   - **`[x] Install Volvo DiCE 64-bit USB Driver & J2534 Interface`**:
     - When **checked** (default): Stages and installs the bundled, signed 64-bit (`amd64`) Volvo DiCE USB driver (`DiCE\Tools\Driver_amd64\DiceUsb.inf`) into the Windows DriverStore via `pnputil.exe` and writes the SAE J2534-1 PassThru registry entries (`SETEK - DiCE` and `DiCE-206751`) pointing to `TSDiCE32.dll`.
     - When **unchecked**: Skips the DiCE driver and J2534 registry setup so you can use another compatible SAE J2534 PassThru interface without conflict.
   - **`[x] Create Desktop Shortcut (`OpenVIDA Diagnostics`)`**
   - **`[x] Create Start Menu Program Shortcut`**

#### Step 3: Automated Validation, Extraction, SQL Attachment & Logging
When you click **Install Now ⚡**, the wizard performs a 7-stage automated deployment:
1. **Pre-Flight Structural Content Verification**: Before creating or modifying the target folder, the wizard prepares only `7z.exe` and `7z.dll` in a temporary directory and checks the selected sources. For original installation media, it opens every required database ZIP to verify the actual MDF and LDF entries (including both databases in `VidaLocalDatabases.zip`), checks the loose database pair, and checks all 63 Diagnostics client files. ISO database ZIPs are staged one at a time in temporary storage and removed after inspection; no databases are extracted into the target at this stage. Existing VIDA folders and portable archives require all 9 MDFs and the main Diagnostics assemblies; the existing virtual-disk checks remain unchanged. The optional EWD source is also checked. Missing files or unreadable ZIPs stop installation with a grouped list in the error message and a full list in the temporary setup log. Temporary tools and packages are cleaned up on success or failure.
2. **Core Payload Deployment**: Only after pre-flight succeeds, unpacks the embedded OpenVIDA binaries, tools, and scripts into the target folder.
3. **VIDA Runtime & Database Extraction**: Copies or extracts the VIDA database files and the original VIDA Diagnostics client with real-time console output. OpenVIDA's own `components.config.xml` is never overwritten by the VIDA original.
4. **Native Patch Overlay**: Overlays `VidaLauncher.exe`, `DummyIsoView.dll`, `VidaMcp.exe`, and `components.config.xml` (no legacy 2050 web license patch is needed because `VidaLauncher.exe` connects directly to SQL Server and bypasses the legacy web login).
5. **EWD Extraction & Component Indexing**: Extracts `US_Eng` (if selected) and unpacks the 54-publication `*_nav.tsv` index.
6. **Automated SQL Server Express Configuration**:
   - Starts the `MSSQL$SQLEXPRESS` service if stopped.
   - Checks the running instance's authentication mode. If Windows-only, setup requires administrator privileges and confirmation to enable mixed mode and restart SQLEXPRESS (disconnecting all clients). Login errors never trigger a restart. Elevated setup also configures TCP/IP port `1433`.
   - Before deployment, checks SQL Server metadata (`VIEW ANY DEFINITION` required). Setup asks before reusing existing VIDA databases, skips their extraction, and stops on offline databases or conflicting installations. Choose **No** to cancel without deploying files.
   - Attaches the 9 VIDA databases (`BaseData`, `EPC`, `AccessServer`, `DiagSwdlRepository`, `CarCom`, `DiagSwdlSession`, `DiceTiming`, `imagerepository`, `servicerep_en-US`) from `<TargetDir>\VIDA\db\`. Before attaching, setup grants Full Control on that folder to the SQL Server service and to the user running setup, because SQL Server opens the files as the Windows login performing the attach. If access is still denied, setup stops and names the folder. After each attach, setup verifies the actual MDF and LDF locations in SQL Server and records them in `OpenVidaDatabase.id`. Keep this file with the installation: SQL Server can rebuild a missing log outside the MDF directory.
   - Configures the `ASUser` and `PPUsers` logins and applies the `DiagSwdlSession.dbo.Dtc` nullable `fkEcuInfoId` schema fix. Setup verifies `ASUser` access and `db_owner` membership in every VIDA database before reporting success. A failed check identifies the affected database and prevents automatic launch.
7. **COM, Driver & Shortcut Registration**: Registers `DummyIsoView.dll` in the **32-bit** per-user COM view (`HKCU\Software\Classes\WOW6432Node\CLSID` on 64-bit Windows) so the x86 `VidaLauncher.exe` can create the IsoView control (eliminating IsoView ActiveX / `REGDB_E_CLASSNOTREG` errors; `VidaLauncher.exe` also re-registers it at startup if the entry is missing or stale; the `Assembly` value is read from the DLL manifest), installs the 64-bit DiCE driver (if checked), and creates Desktop/Start Menu shortcuts.

> **Persistent Setup Logging & Error Diagnostics (`OpenVidaSetup.log`)**  
> Pre-flight logs are written to **`%TEMP%\OpenVidaSetup.log`** without touching the target. After pre-flight succeeds, the log is copied to **`<TargetDir>\OpenVidaSetup.log`**, and subsequent commands, file operations and error traces are mirrored to both locations. Both the installation progress screen and completion screen include a **`[📄 Open Setup Log]`** button, and if any error occurs during installation, the wizard presents a clear diagnostic message and offers to open the active setup log directly in Notepad.

---

### Packing a Portable VIDA Data Archive (`pack_data.bat`)

> **Check active database locations before packing.** `pack_data.bat` uses `sqlcmd` over local shared memory to verify that all nine databases are online and all active files are in this installation's `VIDA\db`. If verification fails, or if any files are outside `VIDA\db`, it stops before taking databases offline or creating an archive. Use SQL Server backup for databases whose files are elsewhere.

If you already have a working OpenVIDA installation and want to package its `VIDA\` folder into a single clean archive (`OpenVIDA_Data_2014D.7z`) for backup or installing on another PC:

```cmd
pack_data.bat "D:\Backups\OpenVIDA_Data_2014D.7z"
```
- The script temporarily takes the 9 SQL Server databases `OFFLINE` so SQL Server flushes and releases all `.mdf`/`.ldf` file locks, compresses the `VIDA\` folder using `tools\7z.exe` (excluding temporary log files and excluding `wiring_diagrams` by default so `Volvo_EWD_2014D.iso` can be kept separate), and immediately brings all 9 databases back `ONLINE`.
- If packing is interrupted or restoring a database fails, run **`pack_data.bat --recover`** from the same installation before starting another archive. Recovery does not require 7-Zip. It checks the database IDs, creation dates and file paths in `OpenVidaPack.pending` against SQL Server and restores only databases the packer took offline. It keeps unresolved records for retry. A `.current` file without a matching `.offline` record means the transition was not confirmed. Resolve that database's state manually in SQL Server before removing the lone `.current` file and retrying recovery.
- To bundle the extracted Electronic Wiring Diagrams inside the same archive, pass `--include-ewd` as the second argument:
  ```cmd
  pack_data.bat "D:\Backups\OpenVIDA_Data_2014D_Full.7z" --include-ewd
  ```

---

### Launching OpenVIDA & Mock Mode
- **Desktop / Start Menu**: Double-click the **OpenVIDA Diagnostics** shortcut (or run `VidaLauncher.exe`).
- **Service Checker Batch Launcher**: Run `run_diagnostics.bat` to verify SQL Server responsiveness and launch `VidaLauncher.exe`.
- **Browse without a vehicle**: By default, OpenVIDA opens with a generic V70 profile. You can browse **Service Manuals**, **Parts Catalog**, and **Wiring Diagrams** without an adapter or VIN. The V70 is a placeholder, not a detected vehicle.
- **READ VEHICLE**: Select your adapter in the top bar and click **READ VEHICLE**. OpenVIDA reads the VIN in the background and looks for a profile in the European market first, then in other installed VIDA markets if needed.
- **Manual identification**: If automatic identification fails, choose an adapter and market, retry **Read VIN** or enter the VIN manually, then click **Use vehicle**. OpenVIDA asks for confirmation before using an approximate profile or a match from another market. Choosing **No** or **Cancel** prevents the readout.
- **Mock Simulation Mode (Desk Testing without a Vehicle)**: Uses a test VIN and skips hardware VIN identification.
  ```cmd
  Vida.bat --mock
  ```

### Uninstalling OpenVIDA
OpenVIDA includes a built-in GUI & CLI uninstaller that cleanly stops background services and releases database file locks before removing the installation folder:
- **Option 1 — Windows Settings (Installed Apps)**: Open **Windows Settings → Apps → Installed apps**, find **OpenVIDA Diagnostics (Volvo VIDA 2014D)**, and click **Uninstall**.
- **Option 2 — From the Installation Folder**: Double-click **`<TargetDir>\OpenVidaUninstall.exe`** or **`<TargetDir>\uninstall.bat`**.
- **Option 3 — Command Line / Silent Uninstall**:
  ```cmd
  OpenVidaSetup.exe --uninstall "C:\OpenVIDA" --quiet
  ```
  Silent uninstall (including the registered `QuietUninstallString`) returns a nonzero exit code on database verification or detach failure and writes details to `%TEMP%\OpenVidaUninstall.log`. When run from the installation directory, it waits for the database steps to succeed before handing off final folder removal to the temporary process.

The uninstaller stops recognized OpenVIDA processes whose executable is inside `<TargetDir>`, detaches its VIDA databases, removes shortcuts and registry entries, and deletes `<TargetDir>`. It does not stop command shells or Java installed elsewhere; close any such processes using this installation manually. **Back up your data first.** Close other database clients and leave SQL Express running: setup stops before deleting the installation if SQL metadata cannot be checked, recorded paths no longer match, or detach fails. Rebuilt logs outside the installation are left on disk after detach.

---

## 5. Building from Source

OpenVIDA is organized into clean, modular C# files inside [`src/`](src/) and can be compiled in seconds without requiring heavy IDE installations:

```cmd
build.bat
```

The build script invokes the native Microsoft .NET Framework C# compiler (`csc.exe`) in four steps:
1. **`[1/4]` Compiles `DummyIsoView.dll`**: The custom GDI+ CGM vector network renderer.
2. **`[2/4]` Compiles `VidaLauncher.exe`**: Incorporates all source modules in `src/`, links required references, and embeds `vida_icon.ico`.
3. **`[3/4]` Compiles `VidaMcp.exe`**: Builds the standalone Model Context Protocol (MCP) bridge in [`mcp/vida-mcp/`](mcp/vida-mcp/).
4. **`[4/4]` Packages Payload & Compiles `OpenVidaSetup.exe`**: Bundles all OpenVIDA binaries, `7z.exe`/`7z.dll`, `DiCE\Tools\Driver_amd64`, and `assets/ewd_nav_index.zip` into an embedded payload and compiles the standalone Windows Setup Wizard ([`src/Installer/OpenVidaSetup.cs`](src/Installer/OpenVidaSetup.cs)).

Alternatively, you can open and build the project in Visual Studio using [`src/OpenVida.csproj`](src/OpenVida.csproj).

Run `src\Installer\tests\run_installer_tests.bat` to check database ownership, silent uninstall error handling and archive recovery without a live SQL instance or VIDA files.

### 🏷️ Releases & Version Synchronization

OpenVIDA maintains a single-source revision model synchronized across `VidaLauncher.exe`, `OpenVidaSetup.exe`, `VidaMcp.exe`, and Windows Add/Remove Programs:

1. **`VERSION`**: Plain text file at repository root specifying the active semantic version (e.g., `1.0.0`).
2. **`build.bat`**: Automatically generates [`src/Core/VersionInfo.cs`](src/Core/VersionInfo.cs) on every build, baking the version attributes into all executables, installer banners, and MCP server info.
3. **`set_version.ps1`**: One-step script to bump version, recompile suite and installer, and prepare GitHub release tags:

```powershell
# Bump revision and recompile all binaries & installer:
.\set_version.ps1 1.1.0

# Publish GitHub release tag:
git commit -am "Release v1.1.0"
git tag v1.1.0
git push origin main --tags
```

---

## 6. Model Context Protocol (MCP) AI Integration

OpenVIDA includes a dedicated **Model Context Protocol (MCP)** server ([`VidaMcp.exe`](mcp/vida-mcp/VidaMcp.cs)) that connects modern AI assistants (such as Claude Desktop, Google Antigravity, Cursor, and ChatGPT MCP clients) directly to your Volvo vehicle and the factory VIDA technical knowledge base.

### What is it?
The [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) is an open standard that allows large language models (LLMs) to securely access local tools, inspect data, and interact with desktop environments. The OpenVIDA MCP bridge turns your AI assistant into an expert Volvo Master Technician that can autonomously query vehicle telemetry, read Diagnostic Trouble Codes (DTCs), look up factory torque specs, locate parts in the EPC, and pinpoint wiring schematics in real time.

### Why is it useful?
- **AI-Guided Troubleshooting**: Instead of manually cross-referencing DTC codes across manuals, ask your AI assistant: *"My car threw ECM-2000 and CCM-0070. What are the common failure modes and what should I inspect first?"* The AI fetches the real DTC definitions, failure conditions, and factory test steps directly from the database.
- **Zero Hallucination with Grounded Data**: Torque values, wire colors, pinouts, and OEM part numbers are pulled directly from Volvo factory databases (`servicerep_en-US`, `EPC`, `DiagSwdlRepository`), ensuring factual diagnostic guidance.
- **Hardware Conflict-Free**: All physical communication with the DiCE interface is arbitrated through OpenVIDA to eliminate `ERR_DEVICE_IN_USE` hardware crashes.
- **Works 100% Offline for Research**: Even with no car connected and OpenVIDA closed, the technical library tools (DTC lookup, workshop procedures, parts catalog, wiring diagrams, VIN decoder) remain fully operational offline.

### How to use it

#### 1. Configure your MCP Client
Add the `vida-mcp` server definition to your client configuration file (e.g. `claude_desktop_config.json` or `mcp_config.json`):

```json
{
  "mcpServers": {
    "vida-mcp": {
      "command": "C:\\OpenVIDA\\mcp\\vida-mcp\\VidaMcp.exe",
      "args": []
    }
  }
}
```

#### 2. Available MCP Tools

##### 🔌 Live Vehicle Diagnostics (Powered via OpenVIDA IPC)
*Requires `VidaLauncher.exe` running with DiCE connected (or in Mock mode). If OpenVIDA is not running, the tool provides a friendly prompt reminding you to launch it.*

| Tool | Parameters | Description |
| :--- | :--- | :--- |
| **`dice_status`** | *None* | Checks physical DiCE connection, real-time terminal 30 battery voltage (mV and V), ignition key position, and profile. |
| **`scan_network`** | *None* | Scans HS-CAN (500 kbps) and LS-CAN (125 kbps) buses for all responding ECUs (ECM, TCM, BCM, CEM, DIM, CCM, REM, etc.). |
| **`read_active_dtcs`** | *None* | Reads currently active Diagnostic Trouble Codes (DTCs), fault states (Permanent / Intermittent), and ECU sources directly from the car. |
| **`clear_dtcs`** | `ecu` *(optional, default "ALL")*, `force` *(optional)* | Broadcasts UDS Service 0x14 over CAN to clear stored DTCs, verifies battery voltage, prompts ignition cycle, and executes post-clear verification readout. |
| **`read_parameters`** | `ecu` *(optional, e.g. "ECM", "CCM", "BCM")* | Streams real-time ECU live sensor data (RPM, coolant temperature, mass air flow, throttle angle, damper angles, wheel speeds). |

##### 📚 Factory Technical Library & Knowledge Base (100% Offline)
*Direct SQL Server Express & TSV index integration. Runs with sub-millisecond response times whether OpenVIDA is open or closed.*

| Tool | Parameters | Description |
| :--- | :--- | :--- |
| **`lookup_dtc`** | `code` *(required)*, `language` *(optional)* | Searches factory knowledge base for DTC definitions, root causes, trigger conditions, and CarCom symptoms. |
| **`search_repair_manual`** | `query`, optional `limit` and vehicle scope | Searches 68,000+ official Volvo workshop procedures by keyword (e.g. *"timing belt"*, *"alternator replacement"*). |
| **`get_repair_document`** | `document_id`, optional vehicle scope | Retrieves full step-by-step repair instructions, tightening torque specifications, and safety warnings by Document ID. |
| **`get_wiring_schematic`** | `component` *(required)*, `publication_id` *(optional)* | Searches Electronic Wiring Diagrams (EWD) by component name or code (e.g. `1/1` Battery, `10/1` Alternator, `4/56` CEM) returning both electrical schematic and physical placement pages. |
| **`search_parts_catalog`** | `query` *(required)*, `limit` *(optional)* | Searches the Electronic Parts Catalog (`EPC`) database for official Volvo part numbers, descriptions, unit types, and assembly groups. |
| **`decode_vin`** | `vin` *(required)* | Decodes 17-character Volvo VINs into vehicle model series, model year, assembly plant, and serial number. |
| **`list_ecus`** | `query` *(optional)* | Lists standard Volvo ECU abbreviations, full names, and system functions. |

##### Vehicle scope for repair manuals

Both manual tools accept the same optional arguments. Each response identifies its scope.

- `scope: "auto"` (default) checks the selected vehicle through launcher IPC. With no launcher, a generic selection or an older launcher without scope metadata, the tools label results as **unrestricted**.
- `scope: "vehicle"` requires a vehicle. Use this on both calls for vehicle-specific work. If the launcher closes or returns to generic browsing, the request fails.
- `scope: "library"` skips IPC and uses the original full library. Omit vehicle inputs in this mode.
- Supply `vin` and an integer VIDA `market` (partner group) together to bypass IPC and resolve a profile locally. Repeat both inputs when opening a result. Read any profile warnings, especially for uncertain equipment.
- Optionally pass the returned `profile_id` as a check on the selected or resolved profile. It cannot identify a chassis by itself. A mismatch fails the request.

For example, with a vehicle selected, call `search_repair_manual` with
`{"query":"contact reel","scope":"vehicle","limit":5}`. Pass the exact signed
`document_id` from the result to `get_repair_document` with the same scope.
Each call checks the current profile, partner group and chassis, including shared
procedures and linked documents. A different revision is never substituted.

Run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\mcp\vida-mcp\tests\Test-ManualTools.ps1`
against the English VIDA 2014D databases to exercise both tools with a private test pipe.

#### 3. Example Prompts & Interactive Troubleshooting Workflows

Because `vida-mcp` bridges **live vehicle telemetry** with the **offline factory databases**, you can run interactive, multi-step diagnostic sessions with your AI assistant right from the driver's seat or workshop bench:

##### 📈 Scenario A: Live Sensor Measurements & Interactive Stimulus Testing
Instead of staring at raw numbers on a laptop screen while trying to operate pedals or test under the hood, ask the AI to sample live parameters before and after a physical action:
- **Charging & Cranking Voltage Drop Test**:
  > *"Check `dice_status` and `read_parameters` on the ECM right now with the engine off and record the resting battery voltage. Tell me when you're ready, then I'll start the engine and you can read it again to verify if the alternator (ACM) is regulating properly around 14.2V–14.5V."*
- **Live Boost, MAF & Throttle Correlation**:
  > *"Read the live ECM parameters while I'm idling, and then take another reading while I hold the engine at 2,500 RPM. Compare the Mass Air Flow (MAF), Throttle Angle, and Intake Air Temp values against normal factory expectations for a D5 diesel."*
- **Interactive Brake / Wheel Speed Sensor Check**:
  > *"Poll the live parameters from the Brake Control Module (BCM). I'm going to spin the front-left wheel by hand on the lift — check whether the front-left wheel speed reading responds or stays stuck at 0 km/h."*
- **HVAC Damper Motor Sweep Verification**:
  > *"Read the live parameters on the Climate Control Module (CCM). Look at the temperature and defroster damper motor positions, and tell me if any damper is stuck out of range when I switch from full cold to full heat."*

##### 🔍 Scenario B: End-to-End DTC Triage (Fault Code → Live Data → Wiring → Repair → Part Number)
Let the AI chain multiple tools automatically in a single prompt to go from a symptom to a complete repair plan:
- **Full Diagnostic Triage in One Prompt**:
  > *"Scan the vehicle for all active DTCs. For every Permanent fault code you find: (1) look up its factory DTC definition and trigger conditions, (2) read the relevant ECU's live parameters to see if the sensor value is currently implausible, (3) find the component in the Electronic Wiring Diagrams (`39180202`) with its schematic and connector placement pages, and (4) pull the workshop replacement procedure and OEM part number."*
- **Chasing a Parasitic Draw or Charging Fault**:
  > *"My car has stored CEM-1A53 (Communication with Alternator Control Module missing). Check the current battery voltage via DiCE, look up CEM-1A53 in the VIDA database, find the LIN bus wiring schematic between CEM (`4/56`) and the Alternator (`6/26`), and tell me which pin and wire color I should probe with my multimeter."*

##### 🌐 Scenario C: CAN Bus Network & "No-Crank / No-Comms" Diagnosis
When a module drops off the bus or the car won't start:
- **Bus Topology & Missing ECU Isolation**:
  > *"Run `scan_network` and `dice_status` to see which ECUs are responding on HS-CAN and LS-CAN and what key position the CEM sees. If any module is missing or reporting bus-off faults, check the wiring diagram for the CAN splice blocks and tell me where the physical splice is located in the car."*

##### 🔧 Scenario D: Offline Bench Research & Maintenance Planning (No Vehicle Connected)
Even at your desk inside the house with the car parked outside, all database and schematic tools run 100% offline:
- **Pre-Job Torque & Part Number Sheet**:
  > *"I'm planning to replace the timing belt, auxiliary belt tensioner, and water pump on my 2011 Volvo V70 D5 (VIN `YV1BW5251B1189886`). Decode the VIN, pull the official VIDA step-by-step removal and installation instructions, extract every tightening torque in Nm, and list the genuine Volvo OEM part numbers from the EPC."*
- **Pinout & Ground Location Lookup**:
  > *"Where is the physical ground point for the fuel pump and Rear Electronic Module (REM) on a 2011 V70? Search the EWD schematics and give me both the circuit page and the 3D harness placement page."*

---

## 7. Behind the Scenes: Modernizing Legacy VIDA

Building OpenVIDA required deep reverse-engineering of the legacy Volvo diagnostic suite. Below are the key engineering breakthroughs that made this standalone architecture possible:

```mermaid
flowchart TD
    subgraph Legacy["Original VIDA 2014D Architecture"]
        VM["Virtual Machine (Win7 x86)"]
        IE["Internet Explorer 8/9"]
        AX["ActiveX IsoViewX.ocx"]
        JB["JBoss 4 Application Server"]
        SOAP["SOAP XML Web Services"]
    end

    subgraph OpenVIDA["Modern OpenVIDA Architecture"]
        WIN["Native Windows 10 / 11 Host"]
        NET[".NET 4.7.2 Standalone Binary"]
        GDI["Pure GDI+ CGM Vector Engine (DummyIsoView)"]
        WV2["Microsoft Edge WebView2 (High-DPI PDF/HTML)"]
        SQL["Direct Local SQL Express Integration"]
        DICE["Native DiCE J2534 Hardware Communication"]
    end

    VM -.->|Replaced by| WIN
    IE -.->|Replaced by| WV2
    AX -.->|Replaced by| GDI
    JB -.->|Bypassed for Diagnostics| NET
    SOAP -.->|Direct Database Access| SQL
```

### 1. Reverse-Engineering CGM & Replacing ActiveX IsoView
Original VIDA relied on a proprietary 1990s ActiveX control (`IsoViewX.ocx`) to render the interactive vehicle network diagram. In modern Windows and outside Internet Explorer, this control causes access violations, hangs, and memory corruption.

By analyzing the binary **CGM (Computer Graphics Metafile)** format used by Volvo (`v70_diesel_0920.cgm`), we constructed **`DummyIsoView`**:
- Implements the COM event interfaces (`_DIsoViewX`, `_DIsoViewXEvents`).
- Parses CGM element classes (Drawing primitives, Polylines, Text, Application Data markers).
- Employs double-buffered GDI+ rendering to draw the vehicle chassis, bus routes, and interactive ECU nodes with hover effects and click interception.

### 2. Eliminating the ProgressControler Thread-Race Crash
Original VIDA suffered from a critical race condition: during ECU scanning and communications, `ProgressControler` would dispatch status updates across threads without ensuring the underlying Windows Forms handle was created, triggering fatal `InvalidOperationException` or `TargetInvocationException` crashes.

OpenVIDA introduces **`SafeProgressListener`** and **`SafeListenerList`**:
- Intercepts listeners before registration.
- Wraps all progress, message, and busy-bar notifications with safe marshaling checks (`InvokeRequired`).
- Catches and drops asynchronous UI disposal exceptions cleanly.

### 3. Liberating Diagnostics from Browser Frames
Original VIDA ran inside an HTML `<frame>` wrapper, orchestrating diagnostics via JavaScript-to-ActiveX bridges. OpenVIDA instantiates `DiagnosticMainForm` directly inside a modern Windows Forms workspace:
- Wires custom tab activation controllers (`ITabActivation`).
- Injects a responsive modern top toolbar and tab bar with high-legibility Segoe UI typography.
- Solves locale-specific formatting bugs (such as Swedish comma delimiters displaying `12.3V` as `125.0V`).

### 4. Direct SQL & XML-to-HTML Technical Document Pipeline
Rather than relying on sluggish SOAP requests to fetch repair procedures, OpenVIDA connects directly to `servicerep_en-US` and `DiagSwdlRepository`:
- Resolves symptom codes and DTC IDs directly to Information Element (IE) records.
- Converts proprietary Volvo SGML/XML markup into modern, responsive HTML with custom CSS.
- Automatically extracts and base64-inlines technical schematic diagrams (`.png`/`.cgm`).

### 5. How It Works: Unified MCP Architecture & Named Pipe IPC (Single Hardware Owner Model)

Connecting external AI assistants directly to physical automotive hardware introduces a critical concurrency challenge: the SAE J2534 PassThru standard and Volvo's `TSDiCE32.dll` driver are strictly **single-client**. If an external process attempts to open the DiCE USB handle while `VidaLauncher` is communicating with the vehicle, the driver returns `ERR_DEVICE_IN_USE` (Error 8), locking the device or crashing the diagnostic session.

OpenVIDA resolves this with a **Single Exclusive Hardware Owner** architecture powered by local Windows Named Pipe IPC:

```mermaid
flowchart TD
    subgraph AI["AI Assistant Environment"]
        Agent["AI Assistant (Claude Desktop / Antigravity / Cursor)"]
    end

    subgraph MCPBridge["VidaMcp.exe (MCP Bridge)"]
        Server["MCP Server (JSON-RPC stdio)"]
        Router{"Tool Dispatcher"}
        LiveTools["Live Telemetry Tools\n(dice_status, scan_network,\nread_active_dtcs, clear_dtcs,\nread_parameters)"]
        OfflineTools["Technical Library Tools\n(lookup_dtc, search_repair_manual,\nsearch_parts_catalog, get_wiring_schematic)"]
    end

    subgraph OpenVIDAApp["OpenVIDA (VidaLauncher.exe) - Exclusive DiCE Owner"]
        IPCServer["OpenVidaIpcServer\n(\\.\\pipe\\openvida_rpc)"]
        DiagMgr["DiagnosticManager / VehicleCommunicationWF"]
        HardwareLock["DiCE J2534 Driver (TSDiCE32.dll)"]
    end

    subgraph LocalDB["Local Factory Databases (Offline)"]
        SQL["SQL Express (servicerep_en-US, EPC, DiagSwdl)"]
        EWD["EWD TSV & Vector PDF Navigation Indices"]
    end

    subgraph Vehicle["Physical Vehicle"]
        DiCE["Volvo DiCE Hardware (OBD-II / USB)"]
        CAN["High-Speed & Low-Speed CAN Bus"]
    end

    Agent <-->|stdio JSON-RPC| Server
    Server --> Router
    Router -->|Live Query| LiveTools
    Router -->|Offline Query| OfflineTools

    LiveTools <-->|Named Pipe IPC| IPCServer
    IPCServer <--> DiagMgr
    DiagMgr <--> HardwareLock
    HardwareLock <-->|USB / J2534| DiCE
    DiCE <-->|CAN Bus| CAN

    OfflineTools <-->|Direct SQL Query| SQL
    OfflineTools <-->|Direct File Lookup| EWD
```

#### Dual-Path Execution Model
1. **Live Car Path (Arbitrated via IPC)**:
   - When the AI invokes `dice_status`, `scan_network`, `read_active_dtcs`, `clear_dtcs`, or `read_parameters`, `VidaMcp.exe` connects to the local Windows Named Pipe `\\.\pipe\openvida_rpc` hosted by [`OpenVidaIpcServer.cs`](src/Core/OpenVidaIpcServer.cs).
   - `VidaLauncher` streams live telemetry, active DTCs, and network status directly from its active in-memory session without relinquishing the physical DiCE J2534 hardware lock.
   - If `VidaLauncher` is closed, `VidaMcp.exe` intercepts the call and returns an informative prompt guiding the user to start OpenVIDA, completely avoiding device contention or unhandled exceptions.

2. **Technical Library Path (Direct & 100% Offline)**:
   - When the AI invokes `lookup_dtc`, `search_repair_manual`, `get_repair_document`, `get_wiring_schematic`, `search_parts_catalog`, `decode_vin`, or `list_ecus`, `VidaMcp.exe` queries the local SQL Express databases and EWD navigation tables directly.
   - Queries execute with sub-millisecond latency and require neither an active car connection nor `VidaLauncher` to be running.

---

## 8. Codebase & Project Architecture

The codebase is cleanly separated into focused modules under [`src/`](src/) and [`mcp/`](mcp/):

```
openvida/
├── assets/                          # Branding, icons (.vectorcraft, .svg, .png, .ico) & ewd_nav_index.zip
├── DiCE/                            # J2534 PassThru tools & signed 64-bit DiCE USB driver (Driver_amd64)
├── mcp/                             # Model Context Protocol (MCP) server
│   └── vida-mcp/                    # Standalone MCP bridge server
│       ├── VidaMcp.cs               # Dual-path MCP bridge (Named Pipe IPC + offline SQL)
│       ├── VinDecoder.cs            # Offline Volvo VIN decoder used by decode_vin
│       ├── tests/                   # Headless VinDecoder regression tests (run_vin_decoder_tests.bat)
│       └── VidaMcp.exe              # Compiled MCP executable
├── src/                             # Modular C# source code
│   ├── OpenVida.csproj              # MSBuild project definition
│   ├── Program.cs                   # Entry point, CLI args, shell layout, navigation
│   ├── Core/                        # Core runtime infrastructure
│   │   ├── OpenVidaIpcServer.cs     # Named Pipe IPC server (\\.\pipe\openvida_rpc)
│   │   ├── StartupHealthCheck.cs    # Pre-flight SQL, JBoss & WebView2 health sentinel
│   │   ├── SafeProgressListener.cs  # Thread-safe UI progress listeners
│   │   ├── FallbackHashtable.cs     # Fault-tolerant localization lookup
│   │   ├── ReflectionHelpers.cs     # Assembly inspection & reflection helpers
│   │   └── ScriptingContext.cs      # Scripting engine & hotspot wire-up
│   ├── Hardware/                    # Hardware communication & safety
│   │   ├── CarStatusManager.cs      # DiCE status polling (VBatt, Key Position)
│   │   └── ActuationPreflightDialog.cs # Pre-actuation prerequisite verification
│   ├── Diagnostics/                 # Diagnostic sessions & vehicle readout
│   │   ├── DiagnosticsLoader.cs     # DiagApplication initialization & session binding
│   │   ├── VehicleReadoutHandler.cs # All-ECU fault readout & DTC processing
│   │   ├── DtcEraseManager.cs       # Pre-flight safeguards, ignition cycling & all-ECU DTC clear
│   ├── Documents/                   # Documentation & rendering engine
│   │   ├── DocumentResolver.cs      # Symptom & DTC to document ID mapper
│   │   ├── DocumentHtmlRenderer.cs  # XML-to-HTML parser with inline images & notes
│   │   ├── DocumentViewerWindow.cs  # Standalone documentation viewer dialog
│   │   └── DtcExtendedDialogModernizer.cs # Enhanced DTC timeline & freeze-frame viewer
│   ├── Tabs/                        # Feature tab implementations
│   │   ├── TabControls.cs           # Common panel wrappers & models
│   │   ├── VehicleCommTab.cs        # Sensor streaming, activations, programmed values, graph plotter
│   │   ├── ServiceManualsTab.cs     # Genuine Workshop Repair Manuals (Function Groups 0-9)
│   │   ├── PartsCatalogTab.cs       # Electronic Parts Catalog (EPC)
│   │   └── WiringDiagramsTab.cs     # Edge WebView2 Wiring Diagram viewer
│   ├── Installer/                   # Standalone Windows Setup Wizard
│   │   └── OpenVidaSetup.cs         # Self-contained 4-step Setup Wizard & SQL configurator
│   ├── Testing/                     # Automated regression testing
│   │   └── AutomatedTestRunner.cs   # Visual round-trip screenshot regression runner
│   └── IsoView/                     # Vector graphics subsystem
│       └── DummyIsoView.cs          # Native GDI+ CGM vector network map
├── build.bat                        # 1-click native compiler (VidaLauncher + VidaMcp + OpenVidaSetup)
├── pack_data.bat                    # Prerequisite VIDA data archive packer (.7z)
├── run_diagnostics.bat              # Service checker and application launcher
├── OpenVidaSetup.exe                # Compiled standalone Windows Setup Wizard
└── README.md                        # Documentation
```

---

## 9. Roadmap & Upcoming Milestones

- [x] **Live CAN Sensor Streaming**: Real-time parameter streaming from vehicle ECUs with auto-scaling graph view.
- [x] **Bidirectional Actuations**: Tested on vehicle hardware (fuel flap, wipers, washers, stop lights).
- [x] **Pre-Flight Prerequisites Verification**: Interactive safety warnings for KOEO/KOER requirements.
- [x] **Electronic Parts Catalog (EPC)**: Full parts database with model filtering and exploded diagrams.
- [x] **Electronic Wiring Diagrams (EWD)**: High-DPI vector PDF rendering via Edge WebView2 with 54-publication component navigation index.
- [x] **Brand Visual Identity**: Custom vector emblem and Windows icon integration via VectorCraft.
- [x] **Codebase Modularization**: Clean split into `src/` modular components with `OpenVida.csproj`.
- [x] **Startup JBoss & SQL Service Health Probe**: Health sentinel checking database and backend readiness at launch with auto-recovery prompts.
- [x] **MCP Server Evolution & In-App IPC Integration**: Built in-app Named Pipe server and unified Volvo MCP bridge connecting AI assistants to live car telemetry and offline factory data.
- [x] **Standalone Windows Installer (`OpenVidaSetup.exe`)**: Turnkey 4-step Windows Setup Wizard with "Bring Your Own Data" archive/OVA/folder extraction, automated SQL Server database attachment, bundled 64-bit DiCE USB driver installation, persistent logging (`OpenVidaSetup.log`), and `pack_data.bat`.
- [x] **Responsive Layout & Small Screen Audit**: Consolidated top status bar into single row with compact DiCE connect toggle; eliminated 450px of unused right boxes; removed redundant 28px legacy gray navigation ribbon across all tabs.
- [x] **Diagnostic Readout Export & Backup (`readouts/`)**: Dual-format export of complete vehicle diagnostics in human-readable `.json` and native Volvo DRO `.xml` (`<Dro Version="1.0">`) with 1-click `[📁 Readouts]` top-bar button and auto-export on scan.
- [x] **Post-Mortem Logging & Community Guidelines (`logs/`, `CONTRIBUTING.md`)**: Centralized rolling log system (`logs/openvida.log`), automated crash dump reports (`logs/crash_*.log`), in-app `[📋 Logs]` button, contribution guidelines, and GitHub issue templates encouraging AI coding assistant collaboration and alternative J2534 adapter testing.
- [x] **All-ECU DTC Clear ("Clear All Faults")**: High-speed broadcast UDS 0x14 fault clearing across all alive ECUs over DiCE J2534, featuring pre-flight battery voltage safeguards, KOEO ignition cycling guidance, post-erase verification readout (`ReadAllForDelivery`), prominent UI action bar, CLI test runner (`--clear-dtc-test`), and MCP AI tool (`clear_dtcs`).
- [x] **Dynamic J2534 Hardware Discovery & Adapter Selector (v0.1.1)**: Automatic registry scanning for installed J2534 PassThru drivers (`HKLM\SOFTWARE\WOW6432Node\PassThruSupport.04.04`), top-bar `[🔌 Adapter ▾]` dropdown menu, dynamic runtime session configuration (`CommToolType.DICE` vs `CommToolType.J2534`), and persistent adapter choice in `openvida_settings.json`.
- [x] **Direct VIDA 2014D ISO Installer & 32-bit IsoView COM Self-Heal (v0.1.2)**: Direct installation from `Volvo2014Dmulti.iso` (with full pre-flight verification of all 9 DB pairs and 63 Diagnostics client files before modifying the target folder) and 32-bit per-user `DummyIsoView` COM registration with DLL manifest identity matching & startup self-heal (eliminating `REGDB_E_CLASSNOTREG` / `FUSION_E_REF_DEF_MISMATCH` errors and missing Vehicle Comm icons).
- [x] **Enhanced J2534 / Mongoose Usability & Diagnostics (v0.1.3)**: Fixed `0 V` / unsupported `READ_VBATT` connection & DTC-erase handling for non-DiCE J2534 adapters, smart default adapter selection, built-in **`🔍 Test Selected Adapter...`** J2534 DLL/PE/PassThruOpen probe, full `CommToolSetting` & live-switch synchronization, installer J2534 auto-detection with default adapter picker, and J2534 compatibility guide.
- [x] **Network & Vehicle Comm Diagram Rendering Fixes (v0.1.4)**: In-process `DummyIsoView` COM registration (beating legacy ITEDO IsoView 4 `HKLM` MSI descriptors), automatic startup extraction of all 99 `navimage\*.cgm` diagrams from `imagerepository`, and 32-bit IEEE float CGM coordinate parsing (`VDC TYPE = 1`).
- [x] **Fault Trace & Extended View High-DPI Layout Fixes (v0.1.5)**: Constrained Fault Trace `Related CSC` panel width with word-wrapping & tooltips, and dynamically measured DPI-scaled `ComputedDtcPropertiesControl` bounds with an `AutoScroll` host in `VIEW INFORMATION` (`DtcExtendedViewDialog`) so status icons and the `Mileage` column are never clipped.
- [x] **Laptop-Screen Layout, Scrollable Dialogs & MCP VIN Decoder Fixes (v0.1.6)**: Wrapped top navigation/action bars, constrained windows and dialogs to monitor working areas with scrollable viewports for `1366×728` and high-DPI laptop screens (`WindowLayout`, `--no-ipc`, `test-layout.ps1`), and fixed MCP `decode_vin` Volvo model and model-year decoding.
- [x] **Dynamic VIN & Vehicle Profile Resolution (v0.2.0)**: Removed the hardcoded V70 MY2011 profile; OpenVIDA now opens in non-blocking browse mode, reads the connected car's VIN asynchronously on **READ VEHICLE**, resolves vehicle profiles dynamically from VIDA's `BaseData` VIN tables with automatic cross-market fallback (including North American VINs), supports manual VIN entry and `/vin:` / `/market:` startup flags, swaps vehicle sessions in place without restarting, and updates the top bar, readout exports, Parts Catalog, Wiring Diagrams, and MCP IPC metadata.
- [x] **Installer SQL Attach Permissions, Safe Uninstall & Packer Recovery (v0.2.1)**: Fixed `OS error 5` SQL attach failures under drive roots (e.g. `C:\OpenVIDA`) by granting Full Control on `VIDA\db` to the installing user (by SID) as well as `NT SERVICE\MSSQL$SQLEXPRESS`, added `OpenVidaDatabase.id` ownership tracking, safe reinstall reuse prompts, LDF preservation, live SQL mixed-mode + `ASUser`/`db_owner` verification across all 9 DBs, installation-scoped process cleanup & silent uninstall error propagation, `pack_data.bat` active-path verification + `--recover` journal, and headless `InstallerTests.cs`.
- [x] **Profile-Filtered Service Manuals & Paged Browsing (v0.2.2)**: Filtered Service Manuals function-group trees, keyword search, and cross-document links by the active VIDA vehicle/market profile and chassis range (`BaseData.dbo.GetValidProfilesForSelected`, compatible across SQL Server 2008 R2–2025), kept unfiltered browsing in generic mode with automatic in-place refresh on vehicle identity changes, replaced the 300-document cap with 100-item paging, and added offline integration & GUI smoke tests (`ManualIndexTests.cs`, `ManualSmoke.cs`).
- [ ] **Service Reset & Adaptations**: SRI reset, Battery Monitoring Sensor (BMS) reset, transmission adaptation counters.

---

## 10. Contributing, Community & Hardware Support

OpenVIDA is in **active Community Technical Preview (Alpha)**. We welcome contributions from Volvo owners, independent mechanics, and software developers!

- 📖 **Contribution Guidelines**: Read [`CONTRIBUTING.md`](CONTRIBUTING.md) for code conventions, C# 4.0 architecture, and PR guidelines.
- 🔌 **Alternative J2534 Adapters**: We actively encourage testing and compatibility reports for non-DiCE adapters (**Tactrix OpenPort 2.0**, **Scanmatik 2**, **VXDIAG VCX Nano**, **Mongoose JLR**).
- 🤖 **AI-Assisted Contributions**: Feel free to use AI coding assistants (**Google Antigravity**, **Claude**, **ChatGPT**, **GitHub Copilot**) when exploring code, debugging, or submitting bug reports and pull requests!
- 📋 **Logs & Crash Reports**: Find diagnostic logs anytime in `logs/openvida.log` or by clicking **`[📋 Logs]`** in OpenVIDA's top toolbar.

---

<p align="center">
  <em>Developed with ❤️ for the Volvo enthusiast and engineering community.</em>
</p>
