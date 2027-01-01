using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using OpenVidaInstaller;

static class InstallerTests
{
    private static InstalledDatabase Database(string name, string folder, string logFolder)
    {
        var db = new InstalledDatabase
        {
            Name = name,
            Online = true,
            Primary = Path.Combine(folder, VidaInstallMedia.FindDatabase(name).DataFile),
            Log = Path.Combine(logFolder, name + "_rebuilt.ldf")
        };
        db.Files.Add(db.Primary);
        db.Files.Add(db.Log);
        return db;
    }

    private static void ExpectConflict(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected a database ownership conflict.");
    }

    private static void CheckAttachments(string target)
    {
        var manifest = new DatabaseManifest(target);
        manifest.EnsureCreated();
        var rebuilt = Database("BaseData", manifest.LocalFolder, @"C:\SqlLogs");
        var current = new Dictionary<string, InstalledDatabase> { { rebuilt.Name, rebuilt } };

        ExpectConflict(() => InstalledDatabase.Reusable(manifest, current));
        ExpectConflict(() => manifest.RecordAttachment(rebuilt.Name, rebuilt.Primary, @"C:\Other.ldf", current));
        manifest.RecordAttachment(rebuilt.Name, rebuilt.Primary, null, current);

        var reloaded = new DatabaseManifest(target);
        if (InstalledDatabase.Reusable(reloaded, current).Count != 1 || !reloaded.Owns(rebuilt))
            throw new Exception("Rebuilt logs must be recognized on repair and uninstall.");

        current[rebuilt.Name] = Database(rebuilt.Name, manifest.LocalFolder, manifest.LocalFolder);
        ExpectConflict(() => InstalledDatabase.Reusable(reloaded, current));
        var foreign = Database("AccessServer", @"C:\OtherVida\db", @"C:\OtherVida\db");
        current.Clear();
        current.Add(foreign.Name, foreign);
        if (reloaded.Owns(foreign))
            throw new Exception("Databases outside the installation must not be owned.");
        ExpectConflict(() => InstalledDatabase.Reusable(reloaded, current));
    }

    private static void CheckPackRecovery(string target, string packer)
    {
        string journal = Path.Combine(target, "OpenVidaPack.pending");
        Directory.CreateDirectory(journal);
        string recorded = Path.Combine(journal, "BaseData.offline");
        string replaced = Path.Combine(journal, "EPC.offline");
        File.WriteAllText(recorded, "current registration");
        File.WriteAllText(replaced, "previous registration");
        File.Copy(packer, Path.Combine(target, "pack_data.bat"));
        File.Copy(typeof(InstallerTests).Assembly.Location, Path.Combine(target, "sqlcmd.exe"));

        var run = new ProcessStartInfo("cmd.exe", "/d /c pack_data.bat --recover")
        {
            UseShellExecute = false,
            WorkingDirectory = target,
            CreateNoWindow = true
        };
        run.EnvironmentVariables["PATH"] = target + ";" + Environment.SystemDirectory;
        using (var process = Process.Start(run))
        {
            process.WaitForExit();
            if (process.ExitCode == 0 || File.Exists(recorded) || !File.Exists(replaced))
                throw new Exception("Recovery must keep only the unresolved registration for retry.");
        }
        string[] changes = File.ReadAllLines(Path.Combine(target, "changes.txt"));
        if (changes.Length != 1 || !changes[0].Contains("ALTER DATABASE [BaseData] SET ONLINE"))
            throw new Exception("Only a matching, recorded database may be brought online.");
    }

    private static void CheckUninstallProcessScope()
    {
        const string target = @"C:\OpenVida1";
        if (!Program.IsInstallationProcess("VidaLauncher", @"C:\OpenVida1\VIDA\VidaLauncher.exe", target) ||
            !Program.IsInstallationProcess("java", @"c:\openvida1\java\java.exe", target) ||
            Program.IsInstallationProcess("VidaLauncher", @"C:\OpenVida2\VidaLauncher.exe", target) ||
            Program.IsInstallationProcess("VidaMcp", @"C:\OpenVida1-other\VidaMcp.exe", target) ||
            Program.IsInstallationProcess("java", @"C:\Java\java.exe", target) ||
            Program.IsInstallationProcess("cmd", @"C:\OpenVida1\cmd.exe", target) ||
            Program.IsInstallationProcess("VidaLauncher", null, target))
            throw new Exception("Uninstall must stop only known processes whose executable is inside the installation.");
    }

    static void Main(string[] args)
    {
        // In the isolated packer fixture this executable stands in for sqlcmd.
        if (string.Equals(Path.GetFileName(typeof(InstallerTests).Assembly.Location), "sqlcmd.exe", StringComparison.OrdinalIgnoreCase))
        {
            string query = args[Array.IndexOf(args, "-Q") + 1];
            if (query.Contains("ALTER DATABASE")) File.AppendAllText("changes.txt", query + Environment.NewLine);
            else Console.Write("current registration");
            return;
        }

        var failure = new ProcessStartInfo("cmd.exe", "/d /c exit /b 23") { UseShellExecute = false, CreateNoWindow = true };
        if (Program.RunQuietRunner(failure) != 23)
            throw new Exception("Silent uninstall must return the runner's error before cleanup.");

        CheckUninstallProcessScope();
        string target = Path.Combine(Path.GetTempPath(), "OpenVidaTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        try
        {
            CheckAttachments(target);
            CheckPackRecovery(target, args[0]);
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }
}
