using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

partial class VidaMcpServer
{
    private static Dictionary<string, object> ManualProperties(bool search)
    {
        var fields = new Dictionary<string, object> {
            { "scope", new { type = "string", @enum = new[] { "auto", "vehicle", "library" },
                description = "auto (default) uses the active vehicle when available, otherwise the unrestricted library. vehicle requires a vehicle. library ignores the launcher." } },
            { "vin", new { type = "string", description = "Explicit 17-character VIN. Supply with market on both calls to override the launcher." } },
            { "market", new { type = "integer", description = "VIDA partner group for the explicit VIN, e.g. 1002." } },
            { "profile_id", new { type = "string", description = "Optional expected VIDA profile ID. Reject a different or unavailable profile." } }
        };
        if (search)
        {
            fields.Add("query", new { type = "string", description = "Search words, e.g. timing belt. Vehicle searches also support VCC numbers." });
            fields.Add("limit", new { type = "integer", description = "Maximum results (default 5)." });
        }
        else fields.Add("document_id", new { type = "integer", description = "Exact ID from search_repair_manual. Repeat the same vehicle arguments." });
        return fields;
    }

    private static string ManualDatabase(string catalog)
    {
        return new SqlConnectionStringBuilder(ConnStr) { InitialCatalog = catalog }.ConnectionString;
    }

    private static string ManualRequest(Dictionary<string, object> args, bool search)
    {
        if (search && (!args.ContainsKey("query") || !(args["query"] is string)))
            throw new ArgumentException("Provide a search query.");
        // VIDA document IDs are signed and often negative.
        if (!search && (!args.ContainsKey("document_id") || !(args["document_id"] is int)))
            throw new ArgumentException("Provide an integer document_id.");
        string query = search ? (string)args["query"] : null;
        int id = search ? 0 : (int)args["document_id"];
        int limit = search && args.ContainsKey("limit") ? Convert.ToInt32(args["limit"]) : 5;
        if (limit <= 0) limit = 5;

        string scope = args.ContainsKey("scope") ? args["scope"] as string : "auto";
        bool offline = args.ContainsKey("vin") || args.ContainsKey("market");
        bool pin = args.ContainsKey("profile_id");
        if (scope != "auto" && scope != "vehicle" && scope != "library")
            throw new ArgumentException("Choose auto, vehicle or library scope.");
        if (scope == "library" && (offline || pin))
            throw new ArgumentException("Remove vehicle arguments for library scope.");

        string vin = null, profile = null, warning = null, source = null;
        int market = 0;
        string reason = "explicit library request";
        if (offline)
        {
            if (!args.ContainsKey("vin") || !args.ContainsKey("market") ||
                !(args["market"] is int) || (int)args["market"] <= 0)
                throw new ArgumentException("Provide both vin and a positive integer market.");
            market = (int)args["market"];
            var vehicle = VehicleIdentity.ResolveProfile(args["vin"] as string, market, ManualDatabase("BaseData"));
            vin = vehicle.Vin;
            profile = vehicle.ProfileId;
            warning = vehicle.Warning;
            source = "explicit VIN";
        }
        else if (scope != "library")
        {
            Dictionary<string, object> status;
            if (!TrySendIpcRequest("get_status", null, out status, 300))
                reason = "launcher unavailable";
            else if (!status.ContainsKey("status") || !object.Equals(status["status"], "ok"))
                throw new InvalidOperationException("Launcher did not return valid status.");
            else if (!status.ContainsKey("is_generic"))
                reason = "launcher lacks vehicle scope support";
            else if (object.Equals(status["is_generic"], true))
                reason = "generic browsing";
            else
            {
                if (!object.Equals(status["is_generic"], false) ||
                    !status.ContainsKey("partner_group") || !(status["partner_group"] is int) ||
                    !status.ContainsKey("profile_id") || !status.ContainsKey("vin"))
                    throw new InvalidOperationException("Incomplete vehicle context from OpenVIDA.");
                vin = status["vin"] as string;
                profile = status["profile_id"] as string;
                market = (int)status["partner_group"];
                source = status.ContainsKey("mock_simulation") && object.Equals(status["mock_simulation"], true)
                    ? "mock launcher" : "active launcher";
                if (status.ContainsKey("profile_warning")) warning = status["profile_warning"] as string;
            }
        }

        if (source == null)
        {
            if (scope == "vehicle" || pin)
                throw new InvalidOperationException("Vehicle required (" + reason + "). Supply vin and market.");
            return "Scope: unrestricted library (" + reason + "). Vehicle applicability not checked.\n\n" +
                (search ? ToolSearchRepairManual(query, limit) : ToolGetRepairDocument(id));
        }

        if (market <= 0 || !Regex.IsMatch(profile ?? "", @"\A[0-9a-fA-F]{16}\z") ||
            !Regex.IsMatch(vin ?? "", @"\A[A-HJ-NPR-Z0-9]{11}[0-9]{6}\z"))
            throw new InvalidOperationException("Invalid VIDA vehicle context.");
        if (pin && !string.Equals(profile, args["profile_id"] as string, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("profile_id does not match the selected vehicle.");

        string group = market.ToString(CultureInfo.InvariantCulture);
        var index = new Program.ManualIndex(profile, group, vin, ManualDatabase("servicerep_en-US"));
        var result = new StringBuilder();
        result.AppendLine("Scope: " + source + ", VIDA profile " + profile + ", market " + group + ", chassis filtered.");
        if (!string.IsNullOrEmpty(warning)) result.AppendLine("Profile warning: " + warning);
        result.AppendLine();
        if (!search)
        {
            if (!index.ContainsRow(id))
                throw new InvalidOperationException("Document ID " + id + " is not applicable to this vehicle. Search again.");
            return result.Append(ToolGetRepairDocument(id)).ToString();
        }

        var rows = index.Find(null, query);
        int count = 0;
        foreach (var row in rows.Take(limit))
            result.AppendLine(string.Format("{0}. **[Doc ID: {1}]** {2}", ++count, row.Row, row.Caption));
        result.AppendLine("Showing " + count + " of " + rows.Count + " applicable documents.");
        if (count > 0) result.AppendLine("Use get_repair_document with the same vehicle arguments, scope=vehicle and profile_id=" + profile + ".");
        return result.ToString();
    }
}
