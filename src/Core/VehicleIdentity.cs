using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Vcc.Vida.DiagSwdl.Util;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.ValueObjects.Common;

internal sealed class VehicleIdentity
{
    internal string Vin, ProfileId, Model, ProfileYear, Engine, Transmission;
    internal int ModelCid, ModelYear, PartnerGroup;
    internal int? EngineCid, TransmissionCid;
    internal string Warning;
    internal bool IsGeneric;
    internal const string AmbiguousEquipment = "VIDA could not uniquely identify the vehicle's equipment.";

    // Resolve only selects an engine-specific row when the VIN has a unique engine.
    // Generic, extrapolated-year and market-fallback warnings do not qualify.
    internal bool HasOnlyTransmissionWarning
    {
        get { return Warning == AmbiguousEquipment && EngineCid.HasValue && !TransmissionCid.HasValue; }
    }

    internal string Summary
    {
        get { return Model + ", MY " + ModelYear + (Engine == "" ? "" : ", " + Engine)
            + (Warning == null ? "" : " (VIDA profile: " + ProfileYear + ")"); }
    }

    internal const string Database = @"Server=localhost\SQLEXPRESS;Database=BaseData;Integrated Security=True";

    // Known-good Volvo VIN used as a generic browse-mode profile when no vehicle is identified.
    internal const string GenericVin = "YV1BW5250B9168000";
    internal const int GenericMarket = 1002;

    internal static VehicleIdentity Generic()
    {
        var vehicle = Resolve(GenericVin, GenericMarket);
        vehicle.IsGeneric = true;
        vehicle.Warning = "No vehicle identified - generic profile for browsing documents and wiring diagrams.";
        return vehicle;
    }

    internal VehicleVO CreateVehicle()
    {
        var id = new ComplexVehicleId(Vin.Substring(11), new VehicleModelVO(ModelCid, Model), new ModelYearVO(ProfileYear));
        return new VehicleVO(Vin, id,
            EngineCid.HasValue ? new EngineVO(EngineCid.Value, Engine) : null,
            TransmissionCid.HasValue ? new TransmissionVO(TransmissionCid.Value, Transmission) : null);
    }

    internal static VehicleIdentity Resolve(string input, int partnerGroup)
    {
        string vin = (input ?? "").Trim().ToUpperInvariant();
        if (!Regex.IsMatch(vin, @"\A[A-HJ-NPR-Z0-9]{11}[0-9]{6}\z") || !VinValidator.IsValidVIN(vin))
            throw new ArgumentException("Enter a 17-character Volvo VIN supported by VIDA.");

        using (var db = new SqlConnection(Database))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.CommandText = "dbo.getVINComponentsByPartnerGroupId";
                cmd.Parameters.Add("@vin", SqlDbType.Char, 17).Value = vin;
                cmd.Parameters.Add("@partnerGroupId", SqlDbType.Int).Value = partnerGroup;
                var decoded = new DataTable();
                using (var reader = cmd.ExecuteReader()) decoded.Load(reader);

                int modelId, yearId, actualYear;
                int? engine = null, transmission = null;
                string warning = null;
                if (decoded.Rows.Count != 0)
                {
                    var rows = decoded.Rows.Cast<DataRow>();
                    modelId = UniqueKey(rows, "fkVehicleModel");
                    yearId = UniqueKey(rows, "fkModelYear");
                    actualYear = UniqueKey(rows, "YCid");
                    // VIDA returns separate rows for engine and gearbox. A conflicting
                    // variant is unknown, not permission to pick the first one.
                    engine = OptionalKey(rows, "fkEngine");
                    transmission = OptionalKey(rows, "fkTransmission");
                    if (engine == null && transmission == null ||
                        engine == null && rows.Any(r => !r.IsNull("fkEngine")) ||
                        transmission == null && rows.Any(r => !r.IsNull("fkTransmission")))
                        warning = AmbiguousEquipment;
                }
                else
                {
                    cmd.CommandType = CommandType.Text;
                    cmd.CommandText = @"SELECT DISTINCT d.fkVehicleModel, d.fkModelYear, y.Cid,
                        CASE WHEN (d.YearCode IS NULL OR SUBSTRING(@vin,d.YearCodePos,1)=d.YearCode)
                          AND CAST(RIGHT(@vin,6) AS int) BETWEEN d.ChassisNoFrom AND d.ChassisNoTo
                          THEN 1 ELSE 0 END AS MatchesYearAndChassis, d.YearCodePos
                        FROM dbo.VINDecodeModel d JOIN dbo.ModelYear y ON y.Id=d.fkModelYear
                        WHERE d.fkPartnerGroup=@partnerGroupId AND d.VinStartPos>0
                        AND SUBSTRING(@vin,d.VinStartPos,d.VinEndPos-d.VinStartPos+1)=d.VinCompare";
                    var rules = new DataTable();
                    using (var reader = cmd.ExecuteReader()) rules.Load(reader);
                    var matching = rules.Select("MatchesYearAndChassis=1");
                    if (matching.Length != 0)
                    {
                        modelId = UniqueKey(matching, "fkVehicleModel");
                        yearId = UniqueKey(matching, "fkModelYear");
                        actualYear = UniqueKey(matching, "Cid");
                        warning = "VIDA has no matching variant; using the model/year profile.";
                    }
                    else
                    {
                        if (rules.Rows.Count == 0)
                            throw new InvalidOperationException("No matching model in this VIDA market. Check the VIN and market.");
                        var rows = rules.Rows.Cast<DataRow>();
                        modelId = UniqueKey(rows, "fkVehicleModel");
                        int newest = rows.Max(r => (int)r["Cid"]);
                        // The standard year code repeats every 30 years. Only extrapolate
                        // forward from this model's coverage, not across an ambiguous cycle.
                        int code = "ABCDEFGHJKLMNPRSTVWXY123456789".IndexOf(vin[9]);
                        int gap = code < 0 ? 0 : (1980 + code - newest) % 30;
                        if (gap < 0) gap += 30;
                        if (gap == 0 || gap >= 15 || rules.Select("YearCodePos=10").Length == 0 ||
                            newest + gap > DateTime.UtcNow.Year + 1)
                            throw new InvalidOperationException("VIDA cannot uniquely match the VIN year and chassis. Check the market.");
                        actualYear = newest + gap;
                        yearId = 0;
                        warning = "Model year " + actualYear + " is outside VIDA coverage; using a same-model profile.";
                    }
                }

                cmd.CommandType = CommandType.Text;
                cmd.CommandText = @"SELECT TOP 1 p.Id, m.Cid, m.Description, y.Description,
                        e.Description AS Engine, t.Description AS Transmission, e.Cid, t.Cid
                    FROM dbo.VehicleProfile p JOIN dbo.VehicleModel m ON m.Id=p.fkVehicleModel
                    JOIN dbo.ModelYear y ON y.Id=p.fkModelYear
                    LEFT JOIN dbo.Engine e ON e.Id=p.fkEngine
                    LEFT JOIN dbo.Transmission t ON t.Id=p.fkTransmission
                    WHERE p.fkVehicleModel=@model AND (p.fkModelYear=@year OR (@year=0 AND y.Cid<=@actualYear))
                    AND (p.fkEngine IS NULL OR p.fkEngine=@engine)
                    AND (p.fkTransmission IS NULL OR p.fkTransmission=@transmission)
                    AND p.FolderLevel=2 + CASE WHEN p.fkEngine IS NULL THEN 0 ELSE 1 END
                                        + CASE WHEN p.fkTransmission IS NULL THEN 0 ELSE 1 END
                    AND p.fkBodyStyle IS NULL AND p.fkSteering IS NULL AND p.fkBrakeSystem IS NULL
                    AND p.fkSuspension IS NULL AND p.fkPartnerGroup IS NULL AND p.fkSpecialVehicle IS NULL
                    AND p.fkStructureWeek IS NULL AND p.fkNodeECU IS NULL AND p.ChassisNoFrom IS NULL AND p.ChassisNoTo IS NULL
                    ORDER BY y.Cid DESC, CASE WHEN y.Description=CONVERT(varchar(4),y.Cid) THEN 0 ELSE 1 END,
                        p.FolderLevel DESC, CASE WHEN p.fkEngine IS NULL THEN 1 ELSE 0 END, p.Id";
                cmd.Parameters.Add("@model", SqlDbType.Int).Value = modelId;
                cmd.Parameters.Add("@year", SqlDbType.Int).Value = yearId;
                cmd.Parameters.Add("@actualYear", SqlDbType.Int).Value = actualYear;
                cmd.Parameters.Add("@engine", SqlDbType.Int).Value = (object)engine ?? DBNull.Value;
                cmd.Parameters.Add("@transmission", SqlDbType.Int).Value = (object)transmission ?? DBNull.Value;
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) throw new InvalidOperationException("No compatible vehicle profile in the installed VIDA data.");
                    return new VehicleIdentity {
                        Vin = vin, PartnerGroup = partnerGroup, ProfileId = r.GetString(0).Trim(),
                        ModelCid = r.GetInt32(1), Model = r.GetString(2).Trim(), ModelYear = actualYear,
                        ProfileYear = r.GetString(3).Trim(), Engine = Convert.ToString(r[4]).Trim(),
                        Transmission = Convert.ToString(r[5]).Trim(), Warning = warning,
                        EngineCid = r.IsDBNull(6) ? (int?)null : r.GetInt32(6),
                        TransmissionCid = r.IsDBNull(7) ? (int?)null : r.GetInt32(7)
                    };
                }
            }
        }
    }

    // The selected market may not cover this VIN (e.g. a North-American car looked up
    // in the European market), so try the remaining VIDA markets before giving up.
    internal static VehicleIdentity ResolveWithMarketFallback(string input, int preferredPartnerGroup)
    {
        try { return Resolve(input, preferredPartnerGroup); }
        catch (InvalidOperationException) { }

        using (var db = new SqlConnection(Database))
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Description FROM dbo.PartnerGroup ORDER BY Id";
            db.Open();
            var groups = new DataTable();
            using (var reader = cmd.ExecuteReader()) groups.Load(reader);
            foreach (DataRow row in groups.Rows)
            {
                int market = Convert.ToInt32(row["Id"], CultureInfo.InvariantCulture);
                if (market == preferredPartnerGroup) continue;
                try
                {
                    var vehicle = Resolve(input, market);
                    vehicle.Warning = (vehicle.Warning == null ? "" : vehicle.Warning + " ")
                        + "No match in the selected market; profile taken from VIDA market "
                        + Convert.ToString(row["Description"]).Trim() + ".";
                    return vehicle;
                }
                catch (InvalidOperationException) { }
            }
        }
        throw new InvalidOperationException("No matching model in any installed VIDA market. Check the VIN.");
    }

    private static int? OptionalKey(IEnumerable<DataRow> rows, string column)
    {
        int[] values = rows.Where(r => !r.IsNull(column))
            .Select(r => Convert.ToInt32(r[column], CultureInfo.InvariantCulture)).Distinct().ToArray();
        return values.Length == 1 ? (int?)values[0] : null;
    }

    private static int UniqueKey(IEnumerable<DataRow> rows, string column)
    {
        var value = OptionalKey(rows, column);
        if (!value.HasValue) throw new InvalidOperationException("Ambiguous VIDA model/year. Check the VIN and market.");
        return value.Value;
    }
}
