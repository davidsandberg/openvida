using System;
using System.Data;
using System.Globalization;
using System.Data.SqlClient;
using Vcc.Vida.DiagSwdl.Util;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.ValueObjects.Common;

internal sealed partial class VehicleIdentity
{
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
        string vin = NormalizeVin(input);
        if (!VinValidator.IsValidVIN(vin))
            throw new ArgumentException("Enter a 17-character Volvo VIN supported by VIDA.");
        return ResolveProfile(vin, partnerGroup, Database);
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
}
