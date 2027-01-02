using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;

static partial class Program
{
    // One metadata snapshot for the tree, search results and document links.
    internal sealed class ManualIndex
    {
        internal sealed class Entry
        {
            internal string Group, Parent, Key, Title, Vcc, Project, Nevis, Category, Detail;
            internal int? Row;

            internal string Caption
            {
                get
                {
                    bool left = Detail.Contains("L.H.D"), right = Detail.Contains("R.H.D");
                    string side = left == right ? "" : (left ? "Left-hand drive | " : "Right-hand drive | ");
                    return side + Title + (Vcc.Length == 0 ? "" : " [" + Vcc + "]");
                }
            }
        }

        internal readonly HashSet<string> Groups = new HashSet<string>();
        internal readonly bool Filtered;
        readonly List<Entry> entries = new List<Entry>();

        // Both the navigation item and its target document must apply. A tree
        // item can link to several procedures via projectDocumentTo.
        const string ScopedSql = @"
DECLARE @marketProfile varchar(16), @list varchar(255);
SELECT TOP (1) @marketProfile = Id
FROM BaseData.dbo.VehicleProfile
WHERE fkPartnerGroup = @market AND FolderLevel = 1 AND fkVehicleModel IS NULL
ORDER BY Id;

IF @marketProfile IS NULL
    SELECT TOP (1) @marketProfile = p.Id
    FROM BaseData.dbo.VehicleProfile p
    JOIN BaseData.dbo.VehicleProfile car ON car.Id = @vehicle
        AND p.fkVehicleModel = car.fkVehicleModel AND p.fkModelYear = car.fkModelYear
    WHERE p.fkPartnerGroup = @market AND p.FolderLevel = 3
    ORDER BY p.Id;
IF @marketProfile IS NULL
BEGIN
    RAISERROR('No VIDA profile for the selected market.', 16, 1);
    RETURN;
END;

SET @list = @vehicle + ',' + @marketProfile;
DECLARE @valid TABLE (id char(16) PRIMARY KEY, detail varchar(255));
INSERT @valid
SELECT v.Id, v.Description
FROM BaseData.dbo.GetValidProfilesForSelected(@list) a
JOIN BaseData.dbo.VehicleProfile v ON v.Id = a.ProfileId
WHERE (v.ChassisNoFrom IS NULL OR v.ChassisNoFrom <= @chassis)
  AND (v.ChassisNoTo IS NULL OR v.ChassisNoTo >= @chassis);
IF NOT EXISTS (SELECT 1 FROM @valid WHERE id = @vehicle)
BEGIN
    RAISERROR('No applicable VIDA profile. Check vehicle and market.', 16, 2);
    RETURN;
END;

DECLARE @trees TABLE (id int PRIMARY KEY);
INSERT @trees
SELECT DISTINCT p.fkTreeItem FROM TreeItemProfile p JOIN @valid a ON a.id = p.profileId;

WITH matched AS (
    SELECT p.fkDocument,
           STUFF((SELECT ' / ' + a2.detail
                  FROM DocumentProfile p2 JOIN @valid a2 ON a2.id = p2.profileId
                  WHERE p2.fkDocument = p.fkDocument AND a2.detail IS NOT NULL
                  ORDER BY a2.id
                  FOR XML PATH(''), TYPE).value('.', 'varchar(max)'), 1, 3, '') AS details
    FROM DocumentProfile p JOIN @valid a ON a.id = p.profileId
    GROUP BY p.fkDocument
), links AS (
    SELECT x.id, d.id AS doc FROM @trees x
    JOIN TreeItem t ON t.id = x.id JOIN Document d ON t.chronicleId = d.chronicleId
    WHERE t.chronicleId <> ''
    UNION
    SELECT x.id, d.id FROM @trees x
    JOIN TreeItemDocument l ON l.fkTreeItem = x.id
    JOIN Document d ON d.projectDocumentId = l.projectDocumentTo
)
SELECT t.functionGroup1, t.functionGroup2, t.functionGroup3, t.title, d.chronicleId,
       d.title, d.vccNumber, d.projectDocumentId, d.nevisId, q.title, m.details, d.id
FROM links l JOIN TreeItem t ON t.id = l.id JOIN Document d ON d.id = l.doc
JOIN matched m ON m.fkDocument = d.id LEFT JOIN Qualifier q ON q.id = t.fkQualifier
WHERE d.chronicleId <> '' AND d.XmlContent IS NOT NULL
ORDER BY t.id, d.id OPTION (RECOMPILE)";

        const string LibrarySql = @"
SELECT functionGroup1, functionGroup2, functionGroup3, title, chronicleId, title,
       vccNumber, '', nevisId, '', '', NULL
FROM TreeItem WHERE title <> '' AND chronicleId <> '' ORDER BY id";

        internal ManualIndex(string profile, string market, string vin,
            string connectionString = @"Server=localhost\SQLEXPRESS;Database=servicerep_en-US;Integrated Security=True")
        {
            Filtered = !string.IsNullOrEmpty(profile);
            using (var db = new SqlConnection(connectionString))
            using (var cmd = new SqlCommand(Filtered ? ScopedSql : LibrarySql, db))
            {
                if (Filtered)
                {
                    int partner, chassis;
                    if (profile.Length != 16 || !int.TryParse(market, out partner) ||
                        vin == null || vin.Length != 17 ||
                        !int.TryParse(vin.Substring(11), NumberStyles.None, CultureInfo.InvariantCulture, out chassis))
                        throw new ArgumentException("Incomplete vehicle profile, market or chassis.");
                    cmd.Parameters.Add("@market", SqlDbType.Int).Value = partner;
                    cmd.Parameters.Add("@vehicle", SqlDbType.VarChar, 16).Value = profile;
                    cmd.Parameters.Add("@chassis", SqlDbType.Int).Value = chassis;
                }
                db.Open();
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        Func<int, string> col = i => r[i].ToString().Trim();
                        string group = col(2);
                        if (group == "") group = col(1);
                        if (group == "") group = col(0);
                        for (int i = 1; i <= group.Length; i++) Groups.Add(group.Substring(0, i));
                        entries.Add(new Entry {
                            Group = group, Parent = col(3), Key = col(4),
                            Title = col(5) == "" ? col(3) : col(5), Vcc = col(6),
                            Project = col(7), Nevis = col(8), Category = col(9),
                            Detail = col(10), Row = r.IsDBNull(11) ? (int?)null : r.GetInt32(11)
                        });
                    }
                }
            }
            if (entries.Count == 0) throw new InvalidOperationException("No manual links for this selection.");
        }

        internal List<Entry> Find(string group, string term)
        {
            string[] words = (term ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return entries.Where(x => group == null || x.Group.StartsWith(group, StringComparison.Ordinal))
                .Where(x => words.All(w => (x.Title + " " + x.Parent + " " + x.Vcc + " " + x.Key + " " + x.Category)
                    .IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .GroupBy(x => x.Row.HasValue ? x.Row.Value.ToString(CultureInfo.InvariantCulture) : x.Key)
                .Select(g => g.First()).OrderBy(x => x.Title).ThenBy(x => x.Vcc).ToList();
        }

        internal bool ContainsRow(int id) { return entries.Any(x => x.Row == id); }

        internal Entry Link(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var matches = entries.Where(x => x.Key == id || x.Project == id || x.Nevis == id)
                .GroupBy(x => x.Row).Take(2).ToList();
            return matches.Count == 1 ? matches[0].First() : null;
        }
    }
}
