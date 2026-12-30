using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Shared by OpenVidaSetup.exe (AnyCPU) and VidaLauncher.exe (x86).
// DummyIsoView.dll and VidaLauncher.exe are x86-only, so the IsoView CLSID must be registered in the
// 32-bit registry view. Writing through Registry.CurrentUser from the 64-bit installer process lands in
// the 64-bit view, which 32-bit COM activation never consults (REGDB_E_CLASSNOTREG in NavImage.init()).
// The "Assembly" value must equal the DLL's manifest identity, which is not tied to its file name
// (build.bat compiles DummyIsoView_new.dll and renames it); a mismatch fails with FUSION_E_REF_DEF_MISMATCH.
internal static class DummyIsoViewComRegistration
{
    public const string IsoViewClsid = "{865B2280-2B71-11D1-BC01-006097AC382A}";
    const string ClassName = "IsoViewStub.DummyIsoView";

    static string ClsidKeyPath(string clsid)
    {
        return @"Software\Classes\CLSID\" + clsid;
    }

    // Reads the manifest identity from metadata only; the assembly is not loaded into the AppDomain or executed.
    static string GetAssemblyFullName(string dllPath)
    {
        return AssemblyName.GetAssemblyName(dllPath).FullName;
    }

    public static string Register(string dllPath)
    {
        return Register(dllPath, IsoViewClsid);
    }

    // Returns the Assembly identity that was registered.
    public static string Register(string dllPath, string clsid)
    {
        string fullPath = Path.GetFullPath(dllPath);
        string assemblyFullName = GetAssemblyFullName(fullPath);
        using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry32))
        using (RegistryKey clsidKey = hkcu.CreateSubKey(ClsidKeyPath(clsid)))
        {
            clsidKey.SetValue("", ClassName);
            using (RegistryKey ipsKey = clsidKey.CreateSubKey("InprocServer32"))
            {
                ipsKey.SetValue("", "mscoree.dll");
                ipsKey.SetValue("ThreadingModel", "Both");
                ipsKey.SetValue("Class", ClassName);
                ipsKey.SetValue("Assembly", assemblyFullName);
                ipsKey.SetValue("RuntimeVersion", "v4.0.30319");
                ipsKey.SetValue("CodeBase", new Uri(fullPath).AbsoluteUri);
            }
            using (RegistryKey ctrlKey = clsidKey.CreateSubKey("Control")) { }
            using (RegistryKey miscKey = clsidKey.CreateSubKey("MiscStatus"))
            {
                miscKey.SetValue("", "0");
                using (RegistryKey m1 = miscKey.CreateSubKey("1"))
                {
                    m1.SetValue("", "131473");
                }
            }
        }
        return assemblyFullName;
    }

    // Publishes the class object to COM for this process, which takes precedence over any registry lookup.
    // The HKCU registration alone loses when the original ITEDO IsoView is installed: its MSI leaves an
    // "InprocServer32" install descriptor in HKLM that shows through the merged view and still activates
    // IsoViewX.ocx. Call on the STA thread that creates the forms.
    public static void RegisterForCurrentProcess(string dllPath)
    {
        Type type = Assembly.LoadFrom(Path.GetFullPath(dllPath)).GetType(ClassName, true);
        new RegistrationServices().RegisterTypeForComClients(
            type, RegistrationClassContext.InProcessServer, RegistrationConnectionType.MultipleUse);
    }

    public static void Unregister()
    {
        Unregister(IsoViewClsid);
    }

    // Removes the per-user registration from both views; earlier installers wrote it to the 64-bit view.
    public static void Unregister(string clsid)
    {
        foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
            {
                hkcu.DeleteSubKeyTree(ClsidKeyPath(clsid), false);
            }
        }
    }

    // True when 32-bit COM activation (merged HKCU/HKLM view) resolves the CLSID to dllPath with a matching
    // Class and an Assembly value equal to the DLL's manifest identity.
    public static bool IsRegisteredFor32Bit(string clsid, string dllPath)
    {
        using (RegistryKey hkcr = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry32))
        using (RegistryKey ipsKey = hkcr.OpenSubKey(@"CLSID\" + clsid + @"\InprocServer32"))
        {
            if (ipsKey == null) return false;
            if (!string.Equals(ipsKey.GetValue("Class") as string, ClassName, StringComparison.Ordinal)) return false;

            string codeBase = ipsKey.GetValue("CodeBase") as string;
            string registeredAssembly = ipsKey.GetValue("Assembly") as string;
            if (string.IsNullOrEmpty(codeBase) || string.IsNullOrEmpty(registeredAssembly)) return false;
            try
            {
                string fullPath = Path.GetFullPath(dllPath);
                if (!string.Equals(new Uri(codeBase).LocalPath, fullPath, StringComparison.OrdinalIgnoreCase)) return false;
                if (!File.Exists(fullPath)) return false;
                return string.Equals(new AssemblyName(registeredAssembly).FullName, GetAssemblyFullName(fullPath), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public static bool EnsureRegistered(string dllPath)
    {
        return EnsureRegistered(dllPath, IsoViewClsid);
    }

    // Repairs registrations that are missing from the 32-bit view, point elsewhere or carry a stale Assembly
    // identity. Returns true if it wrote one.
    public static bool EnsureRegistered(string dllPath, string clsid)
    {
        if (!File.Exists(dllPath) || IsRegisteredFor32Bit(clsid, dllPath)) return false;
        Register(dllPath, clsid);
        return true;
    }
}
