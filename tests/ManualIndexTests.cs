// Read-only integration checks for the English VIDA 2014D databases.
// The VIN-shaped values are synthetic. Only the six-digit chassis suffix is used.
using System;
using System.Linq;

static partial class Program
{
    static void Check(bool passed, string message)
    {
        if (!passed) throw new Exception(message);
    }

    static int Main()
    {
        try
        {
            const string s40 = "0b00c8af84eb8470";
            const string chassis = "00000000000500000";
            var index = new ManualIndex(s40, "1002", chassis);
            var steering = index.Find("641", null);
            Check(index.Filtered && index.Groups.Contains("641") && index.Groups.Contains("64") &&
                index.Groups.Contains("6"), "Missing group or ancestor");
            Check(steering.Any(x => x.Vcc == "VCC-401146-3") &&
                steering.Any(x => x.Title.StartsWith("Steering column")), "Applicable procedures missing");
            Check(steering.All(x => x.Row.HasValue && x.Group == "641") &&
                steering.Select(x => x.Row).Distinct().Count() == steering.Count, "Wrong group or duplicate document");
            Check(index.Find(null, "64-0004").Count == 0 && index.Find(null, "VCC-401146-1").Count == 0,
                "Unrelated bulletin or version leaked into search");
            Check(index.Find(null, "contact REEL VCC-401146-3").Count == 1, "Multi-word search failed");
            Check(index.Find("2", null).Count > 300, "Engine results truncated");
            Check(index.Link("0800c8af84aeff54") == null && index.Link("") == null, "Out-of-profile link");
            var reel = steering.Single(x => x.Vcc == "VCC-401146-3");
            Check(index.Link(reel.Key) != null && index.Link(reel.Key).Row == reel.Row, "Wrong linked row");

            var library = new ManualIndex(null, null, null);
            Check(!library.Filtered && library.Find(null, "64-0004").Count > 0, "Library fallback lost bulletin");
            var v70 = new ManualIndex("0b00c8af84add183", "1002", "00000000000100000");
            Check(v70.Filtered && v70.Find("2", null).Count > 0, "Second profile missing");
            Check(!v70.Find("2", null).Select(x => x.Row).OrderBy(i => i)
                .SequenceEqual(index.Find("2", null).Select(x => x.Row).OrderBy(i => i)), "Identical engine lists");

            Check(index.Find(null, null).Select(x => x.Row)
                .Intersect(v70.Find(null, null).Select(x => x.Row)).Any(), "No shared documents");
            Console.WriteLine("S40 group 641: {0} documents. Engine group: {1}.",
                steering.Count, index.Find("2", null).Count);

            try { new ManualIndex(s40, "1002", "bad"); throw new Exception("Invalid chassis accepted"); }
            catch (ArgumentException) { }
            try { new ManualIndex(s40, "-1", chassis); throw new Exception("Invalid market accepted"); }
            catch (System.Data.SqlClient.SqlException ex) { if (ex.Number != 50000) throw; }
            Console.WriteLine("PASS: S40, V70, group hierarchy, search, revisions, links and library fallback.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
