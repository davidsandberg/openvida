using System;
using System.IO;
using Microsoft.Win32;

// Shared by OpenVidaSetup.exe (AnyCPU) and VidaLauncher.exe (x86).
// DummyIsoView.dll and VidaLauncher.exe are x86-only, so the IsoView CLSID must be registered in the
// 32-bit registry view. Writing through Registry.CurrentUser from the 64-bit installer process lands in
// the 64-bit view, which 32-bit COM activation never consults (REGDB_E_CLASSNOTREG in NavImage.init()).
internal static class DummyIsoViewComRegistration
{
    public const string IsoViewClsid = "{865B2280-2B71-11D1-BC01-006097AC382A}";
    const string ClassName = "IsoViewStub.DummyIsoView";
    const string AssemblyFullName = "DummyIsoView, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";

    static string ClsidKeyPath(string clsid)
    {
        return @"Software\Classes\CLSID\" + clsid;
    }

    public static void Register(string dllPath)
    {
        Register(dllPath, IsoViewClsid);
    }

    public static void Register(string dllPath, string clsid)
    {
        using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry32))
        using (RegistryKey clsidKey = hkcu.CreateSubKey(ClsidKeyPath(clsid)))
        {
            clsidKey.SetValue("", ClassName);
            using (RegistryKey ipsKey = clsidKey.CreateSubKey("InprocServer32"))
            {
                ipsKey.SetValue("", "mscoree.dll");
                ipsKey.SetValue("ThreadingModel", "Both");
                ipsKey.SetValue("Class", ClassName);
                ipsKey.SetValue("Assembly", AssemblyFullName);
                ipsKey.SetValue("RuntimeVersion", "v4.0.30319");
                ipsKey.SetValue("CodeBase", new Uri(dllPath).AbsoluteUri);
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

    // True when 32-bit COM activation resolves the CLSID (HKCU or HKLM) to DummyIsoView in an existing file.
    public static bool IsRegisteredFor32Bit(string clsid)
    {
        using (RegistryKey hkcr = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry32))
        using (RegistryKey ipsKey = hkcr.OpenSubKey(@"CLSID\" + clsid + @"\InprocServer32"))
        {
            if (ipsKey == null) return false;
            if (!string.Equals(ipsKey.GetValue("Class") as string, ClassName, StringComparison.Ordinal)) return false;

            string codeBase = ipsKey.GetValue("CodeBase") as string;
            if (string.IsNullOrEmpty(codeBase)) return true;
            try
            {
                return File.Exists(new Uri(codeBase).LocalPath);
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

    // Repairs installs whose registration is missing from the 32-bit view. Returns true if it wrote one.
    public static bool EnsureRegistered(string dllPath, string clsid)
    {
        if (IsRegisteredFor32Bit(clsid) || !File.Exists(dllPath)) return false;
        Register(dllPath, clsid);
        return true;
    }
}
