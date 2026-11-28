using System;
using System.Collections.Generic;
using System.Text;

// Offline Volvo VIN decoder used by the decode_vin MCP tool.
//
// The model is identified from the two-character model code at VIN positions 4-5,
// following the Volvo VIN decode rules shipped with VIDA 2014D (cross-checked against
// NHTSA vPIC). Model-year spans come from the same data, which ends at model year 2015.
// For models still in production at that point, LastYear is the final model year
// published by Volvo Cars; such years are reported as outside VIDA 2014D coverage.
static class VinDecoder
{
    public const int VidaLastModelYear = 2015;

    // Position-10 model-year codes for the 1980-2009 cycle; each code repeats every 30 years.
    private const string YearCodes = "ABCDEFGHJKLMNPRSTVWXY123456789";

    private sealed class VinModel
    {
        public readonly string[] Codes;
        public readonly string Name;
        public readonly int FirstYear;
        public readonly int LastYear;

        public VinModel(string codes, string name, int firstYear, int lastYear)
        {
            Codes = codes.Split(' ');
            Name = name;
            FirstYear = firstYear;
            LastYear = lastYear;
        }
    }

    private static readonly VinModel[] Models = new VinModel[]
    {
        new VinModel("JA JS JT JW JX", "940", 1991, 1998),
        new VinModel("KS KW", "940 SE", 1992, 1992),
        new VinModel("KS KT KW KX", "960", 1992, 1997),
        new VinModel("KS", "S90", 1997, 1998),
        new VinModel("KW", "V90", 1997, 1998),
        new VinModel("LS", "850", 1992, 1997),
        new VinModel("LW", "850", 1993, 1997),
        new VinModel("GS LA LS LT", "S70", 1997, 2000),
        new VinModel("GW LV LW", "V70 (-00)", 1997, 2000),
        new VinModel("LZ", "V70 XC (-00)", 1998, 2000),
        new VinModel("NC", "C70 Conv (-05)", 1998, 2005),
        new VinModel("NK", "C70 Coupe (-02)", 1998, 2002),
        new VinModel("VS", "S40 (-04)", 1996, 2004),
        new VinModel("VW", "V40 (-04)", 1996, 2004),
        new VinModel("KU KV PE PF PG PL PR TA TH TP TR TS", "S80 (-06)", 1999, 2006),
        new VinModel("HU HV RA RH RS", "S60 (-09)", 2001, 2009),
        new VinModel("JB JU JV SB SJ SW", "V70 (00-08)", 2000, 2008),
        new VinModel("SD SZ", "V70 XC (01-) / XC70 (-07)", 2001, 2007),
        new VinModel("CE CF CM CN CR CT CY CZ", "XC90", 2003, 2015),
        new VinModel("MH MS", "S40 (04-)", 2004, 2012),
        new VinModel("MJ MW", "V50", 2004, 2012),
        new VinModel("MC", "C70 (06-)", 2006, 2013),
        new VinModel("MK", "C30", 2007, 2013),
        new VinModel("EK", "C30 Electric", 2011, 2013),
        new VinModel("AH AR AS", "S80 (07-)", 2007, 2016),
        new VinModel("BJ BW", "V70 (08-)", 2008, 2016),
        new VinModel("BL BZ", "XC70 (08-)", 2008, 2016),
        new VinModel("DE DF DL DZ", "XC60", 2009, 2017),
        new VinModel("FS", "S60 (11-)", 2011, 2018),
        new VinModel("FC FD", "S60L", 2013, 2018),
        new VinModel("FW", "V60", 2011, 2018),
        new VinModel("GW", "V60", 2013, 2018),
        new VinModel("MV", "V40 (13-)", 2013, 2019),
        new VinModel("MZ", "V40 Cross Country", 2013, 2019)
    };

    public static string Decode(string vin)
    {
        return Decode(vin, DateTime.Now.Year);
    }

    // currentYear bounds the newest plausible model year (currentYear + 1) when the
    // 30-year year-code cycle cannot be resolved from a recognized model code.
    public static string Decode(string vin, int currentYear)
    {
        if (string.IsNullOrEmpty(vin) || vin.Length != 17)
        {
            return "Invalid VIN. A standard Volvo VIN must be exactly 17 characters.";
        }

        vin = vin.ToUpperInvariant();
        var sb = new StringBuilder();
        sb.AppendLine("### \uD83D\uDE97 Volvo VIN Decode: `" + vin + "`");
        sb.AppendLine();

        string wmi = vin.Substring(0, 3);
        string country = (wmi == "YV1") ? "Sweden (Gothenburg)" : (wmi == "YV4") ? "Sweden (Torslanda)" : (wmi == "YB1") ? "Belgium (Ghent)" : "Volvo Manufacturer";
        sb.AppendLine("- **Manufacturer & Origin:** " + country + " (`" + wmi + "`)");

        string modelCode = vin.Substring(3, 2);
        char yearChar = vin[9];
        int cycleYear = CycleYear(yearChar);

        var matches = new List<VinModel>();
        var codeModels = new List<VinModel>();
        int year = 0;
        foreach (VinModel m in Models)
        {
            if (Array.IndexOf(m.Codes, modelCode) < 0) continue;
            codeModels.Add(m);
            int y = YearInSpan(m, cycleYear);
            if (y == 0) continue;
            if (matches.Count > 0 && y != year) continue;
            matches.Add(m);
            year = y;
        }

        string model;
        if (matches.Count > 0)
        {
            model = JoinNames(matches) + " (model code `" + modelCode + "`";
            if (matches.Count > 1) model += "; shared by these models in model year " + year;
            model += ")";
        }
        else if (codeModels.Count > 0 && cycleYear == 0)
        {
            model = JoinNames(codeModels) + " (model code `" + modelCode + "`; model year not verifiable)";
        }
        else if (codeModels.Count > 0)
        {
            var spans = new List<string>();
            foreach (VinModel m in codeModels) spans.Add(m.Name + " " + m.FirstYear + "-" + m.LastYear);
            model = "Not determined (model code `" + modelCode + "` is used for " + string.Join(", ", spans.ToArray()) +
                    ", which does not match year code `" + yearChar + "`)";
        }
        else
        {
            model = "Not determined (unrecognized model code `" + modelCode + "` at VIN positions 4-5)";
        }
        sb.AppendLine("- **Vehicle Model Series:** " + model);

        string yearText;
        if (cycleYear == 0)
        {
            yearText = "Unknown (invalid year code `" + yearChar + "` at VIN position 10)";
        }
        else if (matches.Count > 0)
        {
            yearText = year + " (year code `" + yearChar + "`)";
        }
        else
        {
            int later = cycleYear + 30;
            if (later <= currentYear + 1)
            {
                year = later;
                yearText = year + " (year code `" + yearChar + "`; without a matching model the 30-year VIN cycle also allows " + cycleYear + ")";
            }
            else
            {
                year = cycleYear;
                yearText = year + " (year code `" + yearChar + "`)";
            }
        }
        sb.AppendLine("- **Model Year:** " + yearText);

        char plantChar = vin[10];
        string plant = (plantChar == '1') ? "Torslanda, Sweden" : (plantChar == '2') ? "Ghent, Belgium" : (plantChar == 'J') ? "Uddevalla, Sweden" : "Factory Code " + plantChar;
        sb.AppendLine("- **Assembly Plant:** " + plant);

        string serial = vin.Substring(11, 6);
        sb.AppendLine("- **Production Serial Number:** " + serial);

        if (year > VidaLastModelYear)
        {
            sb.AppendLine(string.Format("- **Note:** OpenVIDA uses VIDA 2014D data, which covers model years up to {0}. Model year {1} is decoded from the VIN only; diagnostic, repair and parts data for it may be missing or incomplete.", VidaLastModelYear, year));
        }

        return sb.ToString();
    }

    // Returns the 1980-2009 year for a position-10 code, or 0 if the character is not a valid year code.
    public static int CycleYear(char code)
    {
        int index = YearCodes.IndexOf(code);
        return index < 0 ? 0 : 1980 + index;
    }

    private static int YearInSpan(VinModel m, int cycleYear)
    {
        if (cycleYear == 0) return 0;
        for (int y = cycleYear; y <= cycleYear + 30; y += 30)
        {
            if (y >= m.FirstYear && y <= m.LastYear) return y;
        }
        return 0;
    }

    private static string JoinNames(List<VinModel> models)
    {
        var names = new List<string>();
        foreach (VinModel m in models)
        {
            if (!names.Contains(m.Name)) names.Add(m.Name);
        }
        return string.Join(" / ", names.ToArray());
    }
}
