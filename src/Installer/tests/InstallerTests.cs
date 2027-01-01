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

    static void Main()
    {
        var failure = new ProcessStartInfo("cmd.exe", "/d /c exit /b 23") { UseShellExecute = false, CreateNoWindow = true };
        if (Program.RunQuietRunner(failure) != 23)
            throw new Exception("Silent uninstall must return the runner's error before cleanup.");

        string target = Path.Combine(Path.GetTempPath(), "OpenVidaTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        try { CheckAttachments(target); }
        finally
        {
            File.Delete(Path.Combine(target, "OpenVidaDatabase.id"));
            Directory.Delete(target);
        }
    }
}
