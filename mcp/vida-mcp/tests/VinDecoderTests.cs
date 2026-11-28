using System;

// Headless regression tests for VinDecoder (decode_vin MCP tool).
// Run with mcp\vida-mcp\tests\run_vin_decoder_tests.bat. All VINs use synthetic serials.
static class VinDecoderTests
{
    private const int RefYear = 2026;
    private static int _failures;
    private static int _checks;

    static int Main()
    {
        // Reported regression: BW + G must be the V70 (08-) and model year 2016, not XC90 / "G".
        string r = Decode("YV1BW0000G1000000");
        Has(r, "BW/G model", "- **Vehicle Model Series:** V70 (08-) (model code `BW`)");
        Has(r, "BW/G year", "- **Model Year:** 2016 (year code `G`)");
        Has(r, "BW/G coverage note", "covers model years up to 2015");
        Lacks(r, "BW/G not XC90", "XC90");
        Has(r, "header", "### \uD83D\uDE97 Volvo VIN Decode: `YV1BW0000G1000000`");
        Has(r, "origin", "- **Manufacturer & Origin:** Sweden (Gothenburg) (`YV1`)");
        Has(r, "plant", "- **Assembly Plant:** Torslanda, Sweden");
        Has(r, "serial", "- **Production Serial Number:** 000000");

        r = Decode("YV1BZ0000G1000000");
        Has(r, "BZ/G model", "XC70 (08-) (model code `BZ`)");
        Has(r, "BZ/G year", "- **Model Year:** 2016 (year code `G`)");

        // Supported model years up to 2015 keep working and carry no coverage note.
        r = Decode("YV1CZ000081000000");
        Has(r, "CZ/8 model", "- **Vehicle Model Series:** XC90 (model code `CZ`)");
        Has(r, "CZ/8 year", "- **Model Year:** 2008 (year code `8`)");
        Lacks(r, "CZ/8 no note", "**Note:**");

        r = Decode("YV1AS0000F1000000");
        Has(r, "AS/F model", "S80 (07-) (model code `AS`)");
        Has(r, "AS/F year", "- **Model Year:** 2015 (year code `F`)");
        Lacks(r, "AS/F no note", "**Note:**");

        Has(Decode("YV1FS0000B2000000"), "FS/B", "S60 (11-) (model code `FS`)");
        Has(Decode("YV1FW0000C2000000"), "FW/C", "V60 (model code `FW`)");
        Has(Decode("YV1MS00006J000000"), "MS/6", "S40 (04-) (model code `MS`)");
        Has(Decode("YV1MK0000A2000000"), "MK/A", "C30 (model code `MK`)");
        r = Decode("YV1SW00005J000000");
        Has(r, "SW/5 (previously XC70)", "V70 (00-08) (model code `SW`)");
        Has(r, "SW/5 year", "- **Model Year:** 2005 (year code `5`)");

        // The same model code is reused by different generations; the year code disambiguates.
        r = Decode("YV1GW0000Y1000000");
        Has(r, "GW/Y model", "V70 (-00) (model code `GW`)");
        Has(r, "GW/Y year", "- **Model Year:** 2000 (year code `Y`)");
        r = Decode("YV1GW0000D2000000");
        Has(r, "GW/D model", "V60 (model code `GW`)");
        Has(r, "GW/D year", "- **Model Year:** 2013 (year code `D`)");

        // Shared code in one model year: report the ambiguity instead of guessing.
        r = Decode("YV1LS0000V1000000");
        Has(r, "LS/V ambiguous", "850 / S70 (model code `LS`; shared by these models in model year 1997)");
        Has(r, "LS/V year", "- **Model Year:** 1997 (year code `V`)");

        // Year resolved by the model span, not by the 30-year cycle closest to today.
        r = Decode("YV1LW0000T1000000");
        Has(r, "LW/T model", "850 (model code `LW`)");
        Has(r, "LW/T year", "- **Model Year:** 1996 (year code `T`)");

        // Known model code outside its production span.
        r = Decode("YV1BW0000J1000000");
        Has(r, "BW/J model", "Not determined (model code `BW` is used for V70 (08-) 2008-2016, which does not match year code `J`)");
        Has(r, "BW/J year", "- **Model Year:** 2018 (year code `J`; without a matching model the 30-year VIN cycle also allows 1988)");

        r = Decode("YV1MV0000K2000000");
        Has(r, "MV/K model", "V40 (13-) (model code `MV`)");
        Has(r, "MV/K year", "- **Model Year:** 2019 (year code `K`)");
        Has(r, "MV/K note", "Model year 2019 is decoded from the VIN only");
        Has(Decode("YV1MV0000L2000000"), "MV/L", "Not determined (model code `MV`");

        // Unknown model codes: generic year rule and cycle alternative.
        r = Decode("YV1XX0000G1000000");
        Has(r, "XX/G model", "Not determined (unrecognized model code `XX` at VIN positions 4-5)");
        Has(r, "XX/G year", "- **Model Year:** 2016 (year code `G`; without a matching model the 30-year VIN cycle also allows 1986)");
        Has(r, "XX/G note", "Model year 2016 is decoded from the VIN only");

        r = Decode("YV1XX000011000000");
        Has(r, "XX/1 year", "- **Model Year:** 2001 (year code `1`)");
        Lacks(r, "XX/1 no alternative", "also allows");
        Has(VinDecoder.Decode("YV1XX0000T1000000", 2026), "XX/T ref 2026", "- **Model Year:** 2026 (year code `T`; without a matching model the 30-year VIN cycle also allows 1996)");
        Has(VinDecoder.Decode("YV1XX0000T1000000", 2020), "XX/T ref 2020", "- **Model Year:** 1996 (year code `T`)");

        // Invalid year codes (I, O, Q, U, Z and 0 are never used at position 10).
        foreach (char c in new char[] { 'U', 'Z', '0', 'I', 'O', 'Q' })
        {
            r = Decode("YV1BW0000" + c + "1000000");
            Has(r, "invalid year " + c, "- **Model Year:** Unknown (invalid year code `" + c + "` at VIN position 10)");
            Has(r, "invalid year " + c + " model", "V70 (08-) (model code `BW`; model year not verifiable)");
            Lacks(r, "invalid year " + c + " no note", "**Note:**");
        }

        // Input validation and normalization.
        const string invalid = "Invalid VIN. A standard Volvo VIN must be exactly 17 characters.";
        Equal(Decode(null), "null VIN", invalid);
        Equal(Decode(""), "empty VIN", invalid);
        Equal(Decode("YV1BW0000G100000"), "16-char VIN", invalid);
        Equal(Decode("YV1BW0000G10000000"), "18-char VIN", invalid);
        r = Decode("yv1bw0000g1000000");
        Has(r, "lowercase header", "`YV1BW0000G1000000`");
        Has(r, "lowercase model", "V70 (08-) (model code `BW`)");
        Has(r, "lowercase year", "- **Model Year:** 2016 (year code `G`)");

        // Year-code table spans the whole 30-year cycle.
        Equal(VinDecoder.CycleYear('A').ToString(), "cycle A", "1980");
        Equal(VinDecoder.CycleYear('Y').ToString(), "cycle Y", "2000");
        Equal(VinDecoder.CycleYear('1').ToString(), "cycle 1", "2001");
        Equal(VinDecoder.CycleYear('9').ToString(), "cycle 9", "2009");
        Equal(VinDecoder.CycleYear('0').ToString(), "cycle 0", "0");

        Console.WriteLine();
        Console.WriteLine("{0} checks, {1} failures", _checks, _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static string Decode(string vin)
    {
        return VinDecoder.Decode(vin, RefYear);
    }

    private static void Has(string actual, string name, string expected)
    {
        Check(actual != null && actual.Contains(expected), name, "expected to contain: " + expected, actual);
    }

    private static void Lacks(string actual, string name, string unexpected)
    {
        Check(actual != null && !actual.Contains(unexpected), name, "expected not to contain: " + unexpected, actual);
    }

    private static void Equal(string actual, string name, string expected)
    {
        Check(actual == expected, name, "expected: " + expected, actual);
    }

    private static void Check(bool ok, string name, string expectation, string actual)
    {
        _checks++;
        if (ok)
        {
            Console.WriteLine("PASS " + name);
            return;
        }
        _failures++;
        Console.WriteLine("FAIL " + name + " - " + expectation);
        Console.WriteLine("     actual: " + actual);
    }
}
