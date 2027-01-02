using System;
using System.Linq;
using System.Reflection;
using Vcc.Vida.DiagSwdl.AppServices.Dro;
using Vcc.Vida.DiagSwdl.AppServices.WorkshopSession;
using Vcc.Vida.DiagSwdl.ValueObjects.Common;
using Vcc.Vida.DiagSwdl.Workflow.VehicleInformation;
using Vcc.Vida.DiagSwdl.AppServices.VehicleAccess;
using Vcc.Vida.DiagSwdl.BizServices.Scripting.Components;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.VehCom2.Diagnostics;
using Vcc.Vida.DiagSwdl.ValueObjects.EcuData;

partial class CpmOffline
{
    bool connected = true;
    string adapter = "MongoosePro JLR";

    // Reproduce the trace via VIDA's own logger, without a driver or car.
    static Exception MongooseFailure(string scenario) {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var assembly = typeof(DiagnosticException).Assembly;
        const string prefix = "Vcc.Vida.DiagSwdl.VehCom2.J2534.";
        var logger = assembly.GetType(prefix+"J2534Logger", true);
        logger.GetMethod("GetLogger",flags).Invoke(null,new object[]{assembly.GetType(prefix+"J2534ChannelManager",true)});
        var line = logger.GetMethod("WriteLine",flags,null,new[]{typeof(string),typeof(object[])},null);
        Action read = () => line.Invoke(null,new object[]{"PassThruReadMsgs({0}, PASSTHRU_MSG, {1}, {2} ) - {3}",
            new object[]{13,1,60,"ProgressWaitThread"}});
        Action emit = () => {
            if (scenario != "j2534NoRead") read();
            if (scenario == "j2534Partial") read();
            var code = scenario == "j2534Other" ? "ERR_FAILED" : "ERR_BUFFER_EMPTY";
            logger.GetMethod("LogJ2534Error", flags).Invoke(null,new object[]{
                scenario == "j2534Write" ? "PassThruWriteMsgs" : "PassThruReadMsgs",
                Enum.Parse(assembly.GetType(prefix+"ERROR_CODES"),code), "Zero messages received"});
        };
        if (scenario == "j2534Thread") {
            var thread = new System.Threading.Thread(() => emit());
            thread.Start();
            thread.Join();
        } else if (scenario != "j2534Silent") emit();
        return (Exception)typeof(DiagnosticException).GetConstructor(Instance,null,new[]{typeof(string),typeof(ushort)},null)
            .Invoke(new object[]{"J2534 diagnostic error",(ushort)(scenario == "j2534WrongCode" ? 0 : 25419)});
    }
    VehicleProfile connectedProfile = Profile;
    Action afterSend;

    sealed class Workflow
    {
        IVehicleAccess _vehicleAccess;
        internal Workflow(IVehicleAccess access) { _vehicleAccess = access; }
        internal IVehicleAccess Access { get { return _vehicleAccess; } }
    }

    EcuInfoListVO Missing(VehicleProfile profile) {
        var output = new EcuIdentificationOutput();
        output.EcuType = Cpm;
        output.SetEcuNotAlive();
        var result = new ScriptOutputConverter(repo, null).CreateEcuIdentificationResult(profile, new[] { output });
        result.Add(new EcuInfoVO(871101) { EcuAddress = 0x29, Status = EcuInfoVO.EcuStatus.Alive });
        return result;
    }

    EcuInfoListVO Scan(EcuInfoListVO original, VehicleProfile profile, Func<bool> current, params string[] answers) {
        Prepare(answers);
        int calls = 0;
        var access = Stub.For<IVehicleAccess>((name, args) => {
            if (name != "PerformEcuIdentification") throw new NotSupportedException(name);
            calls++;
            return original;
        });
        var wf = new Workflow(access);
        EcuInfoListVO first = null;
        var messages = new System.Collections.Generic.List<string>();
        var note = CpmIdentification.DuringReadout(wf, profile.CondensedProfileString, repo, definitions,
            connection, current, () => {
                first = wf.Access.PerformEcuIdentification(profile, null);
                Check(wf.Access.PerformEcuIdentification(profile, null) == original, "one-shot only");
            }, messages.Add, adapter);
        bool changed = !ReferenceEquals(first, original);
        Check(changed ? note == "Last readout: earlier CPM 30733153 AA at 0x18" : note == null, "readout note");
        Check(messages.Count(m => m.Contains("Accepted earlier CPM")) == (changed ? 1 : 0), "acceptance log");
        if (changed) Check(messages.Last().Contains("31291862 AA at 0x1F") &&
            messages.Last().Contains("30733153 AA at 0x18") && messages.Last().Contains("0030639861  F"), "swap details");
        Check(calls == 2 && ReferenceEquals(wf.Access, access), "original workflow restored");
        return first;
    }

    static void ProfileTests() {
        int[] models = {533, 542, 544, 545};
        string[][] profiles = {
            new[] {"0b00c8af84c5a378","0b00c8af84ebe83e","0b00c8af85227944"},
            new[] {"0b00c8af84adc72c","0b00c8af84ebe983","0b00c8af8520c343"},
            new[] {"0b00c8af84c5a342","0b00c8af84eb848c"},
            new[] {"0b00c8af84c5a2fe","0b00c8af84eb868a"}
        };
        var fixture = new CpmOffline();
        for (int i = 0; i < models.Length; i++) {
            for (int year = 2004; year <= 2014; year++) {
                int pos = year - 2011;
                bool eligible = pos >= 0 && pos < profiles[i].Length;
                Check(CpmIdentification.Supports(models[i], year) == eligible, "model/year gate");
                if (!eligible) continue;
                var profile = new VehicleProfile(profiles[i][pos]);
                fixture.connectedProfile = profile;
                var before = fixture.Missing(profile);
                var after = fixture.Scan(before, profile, () => true, "timeout", "old");
                Console.WriteLine("Model {0}, MY {1}", models[i], year);
                fixture.ExpectTrace("1F/2313:timeout 18/1777:old");
                Check(after[0].DiagNumber == OldId, "eligible legacy identity");
            }
        }
        // Broad profiles and TF-80SC profiles can include a different node at 18.
        foreach (var id in new[]{"0b00c8af847139c0", "0b00c8af84eb8409", "0b00c8af84ebe961"}) {
            var profile = new VehicleProfile(id);
            fixture.connectedProfile = profile;
            Check(fixture.repo.GetEcuDataForProfile(id).GetAvailableEcuAddresses().Contains((byte)0x18), "address collision fixture");
            Check(fixture.Scan(fixture.Missing(profile), profile, () => true) != null && fixture.trace.Count == 0, "collision skipped");
        }
        foreach (var other in new[]{530, 0, 124, 999})
            Check(!CpmIdentification.Supports(other, 2012), "unsupported model");
        foreach (var id in new[]{"0b00c8af8414dfad","0b00c8af8414e27e","0b00c8af8415509d",
                                 "0b00c8af841552ad","0b00c8af84afe107","0b00c8af84afe1a0"}) {
            var profile = new VehicleProfile(id);
            fixture.connectedProfile = profile;
            var missing = fixture.Missing(profile);
            Check(missing[0].EcuAddress == 0x18, "older factory definition");
            Check(fixture.Scan(missing, profile, () => true) == missing && fixture.trace.Count == 0,
                "do not re-probe factory legacy profile");
        }
    }

    // Stop the real CompleteReadout method at its first publication. All vehicle
    // and workshop interfaces are doubles. Never enter store/upload or actual I/O.
    sealed class Published : Exception {}
    void NativeWorkflow() {
        var before = Missing(Profile);
        Prepare(new[]{"timeout","old"});
        var access = Stub.For<IVehicleAccess>((name, args) => {
            if (name == "SetTransportMode") return false;
            if (name == "PerformEcuIdentification") return before;
            throw new NotSupportedException(name);
        });
        var fakeSession = Stub.For<IWorkshopSession>((name, args) => {
            if (name == "get_Vehicle") return new VehicleVO("YV1MS0000C2000000");
            if (name == "get_VehicleProfileObject") return Profile;
            if (name == "set_CurrentEcuStatus") {
                session = (EcuInfoListVO)args[0];
                throw new Published();
            }
            throw new NotSupportedException(name);
        });
        var logger = Stub.For<IDroLogger>((name, args) => {
            if (name == "EmptyBuffer") return null;
            throw new NotSupportedException(name);
        });
        var upload = Stub.For<IDroUploadService>((name, args) => {
            if (name == "Start") return null;
            throw new NotSupportedException(name);
        });
        var workflow = new VehicleInformationWF(fakeSession, access, logger, upload, definitions, null, repo);
        bool stopped = false;
        try {
            CpmIdentification.DuringReadout(workflow, Profile.CondensedProfileString, repo, definitions,
                connection, () => true, () => Call(workflow, "CompleteReadout", new object[]{null}), Console.WriteLine);
        } catch (TargetInvocationException ex) {
            if (!(ex.InnerException is Published)) throw;
            stopped = true;
        }
        Check(stopped && ReferenceEquals(Field(workflow, "_vehicleAccess"), access), "workflow restored on unwind");
        ExpectTrace("1F/2313:timeout 18/1777:old");
        Check(session[0].DiagNumber == OldId && session[1] == before[1], "native CurrentEcuStatus handoff");
        Check(ScriptInfo(true).GetByEcuType(Cpm).EcuAddress == 0x18, "native session address");
        ReadDtc("18/1777:dtc", "dtc");
    }

    static void EligibilityTests() {
        var car = new VehicleIdentity {
            Vin = "YV1MS0000C2000000", ModelCid = 544, ModelYear = 2012, EngineCid = 227,
            Warning = VehicleIdentity.AmbiguousEquipment
        };
        Check(CpmIdentification.Eligible(car, car.Vin), "gearbox ambiguity allowed");
        Check(!CpmIdentification.Eligible(car, null) && !CpmIdentification.Eligible(car, "other"), "live VIN required");
        car.EngineCid = null;
        Check(!CpmIdentification.Eligible(car, car.Vin), "unknown engine");
        car.EngineCid = 227;
        car.Warning += " No match in the selected market.";
        Check(!CpmIdentification.Eligible(car, car.Vin), "combined warning");
        car.Warning = "Extrapolated year";
        Check(!CpmIdentification.Eligible(car, car.Vin), "other warning");
        car.Warning = null;
        car.TransmissionCid = 51;
        Check(CpmIdentification.Eligible(car, car.Vin), "exact profile");
        car.ModelYear = 2010;
        Check(!CpmIdentification.Eligible(car, car.Vin), "unsupported year");
    }

    static void ReadoutTests() {
        EligibilityTests();
        new CpmOffline().NativeWorkflow();
        ProfileTests();
        var test = new CpmOffline();
        var original = test.Missing(Profile);
        Vcc.Vida.DiagSwdl.Core.Logging.Configuration.Path = AppDomain.CurrentDomain.BaseDirectory;
        Vcc.Vida.DiagSwdl.Core.Logging.Configuration.setDefaultName("offline");
        Vcc.Vida.DiagSwdl.Core.Logging.Configuration.setDefaultCommToolName("MongoosePro JLR");
        var listeners = System.Diagnostics.Trace.Listeners.Count;
        var engineOnly = new VehicleProfile("0b00c8af84eb8366");
        test.connectedProfile = engineOnly;
        var automatic = test.Scan(test.Missing(engineOnly),engineOnly,()=>true,"j2534Empty","old");
        test.ExpectTrace("1F/2313:j2534Empty 18/1777:old");
        Check(automatic[0].DiagNumber == OldId, "unspecified gearbox identification");
        test.session = automatic;
        Check(test.ScriptInfo(true).GetByEcuType(Cpm).EcuAddress == 0x18, "unspecified gearbox session");
        test.ReadDtc("18/1777:dtc","dtc");
        var b6 = new VehicleProfile("0b00c8af84eb8470");
        test.connectedProfile = b6;
        var recovered = test.Scan(test.Missing(b6),b6,()=>true,"j2534Empty","old");
        test.ExpectTrace("1F/2313:j2534Empty 18/1777:old");
        Check(recovered[0].DiagNumber == OldId, "Mongoose B6 identification");
        test.session = recovered;
        Check(test.ScriptInfo(true).GetByEcuType(Cpm).EcuAddress == 0x18, "B6 session script address");
        test.ReadDtc("18/1777:dtc","dtc");
        test.connectedProfile = Profile;
        foreach (var failure in new[]{"j2534Silent","j2534WrongCode","j2534NoRead","j2534Other",
                                      "j2534Write","j2534Thread","j2534Partial"}) {
            Check(test.Scan(original,Profile,()=>true,failure,"old") == original,"no retry " + failure);
            test.ExpectTrace("1F/2313:" + failure);
        }
        test.adapter = "Other J2534";
        Check(test.Scan(original,Profile,()=>true,"j2534Empty","old")==original,"different adapter");
        test.ExpectTrace("1F/2313:j2534Empty");
        test.adapter = "MongoosePro JLR";
        foreach (var second in new[]{"j2534Empty","badHardware","negative","timeout"}) {
            Check(test.Scan(original,Profile,()=>true,"j2534Empty",second)==original,"reject legacy " + second);
            test.ExpectTrace("1F/2313:j2534Empty 18/1777:"+second);
        }
        Check(System.Diagnostics.Trace.Listeners.Count == listeners, "trace listener detached");
        var wf = new Workflow(Stub.For<IVehicleAccess>((name, args) => original));
        IVehicleAccess stale = null;
        test.Prepare(new[]{"timeout","old"});
        CpmIdentification.DuringReadout(wf, Profile.CondensedProfileString, test.repo, definitions,
            test.connection, () => true, () => stale = wf.Access, Console.WriteLine);
        Check(stale.PerformEcuIdentification(Profile, null) == original && test.trace.Count == 0,
            "expired hook cannot probe");
        int normalCalls = 0;
        CpmIdentification.DuringReadout(new object(), Profile.CondensedProfileString, test.repo, definitions,
            test.connection, () => true, () => normalCalls++, Console.WriteLine);
        Check(normalCalls == 1, "unknown workflow still runs once");
        Console.WriteLine("Missing: {0} {1:X2} {2}",original[0].Status,original[0].EcuAddress,original[0].EcuVariantIdentifier);
        var result = test.Scan(original, Profile, () => true, "timeout", "old");
        test.ExpectTrace("1F/2313:timeout 18/1777:old");
        Check(result != original && result[0].DiagNumber == OldId, "fallback accepted");
        Check(result.Count == original.Count && result[1] == original[1] &&
              original[0].Status == EcuInfoVO.EcuStatus.NotAlive, "preserve all non-CPM entries and input");
        test.session = result;
        Check(test.ScriptInfo(true).GetByEcuType(Cpm).EcuAddress == 0x18, "session route");
        test.ReadDtc("18/1777:dtc", "dtc");
        Check(test.ScriptInfo(false).GetByEcuType(Cpm).EcuAddress == 0x1f, "next identification starts stock");
        Check(test.factory.ConfigIds.SequenceEqual(new[]{1976}), "factory cache unchanged");

        foreach (var first in new[]{"new","old","negative","io","adapter","empty"}) {
            Check(test.Scan(original, Profile, () => true, first, "old") == original, "unexpected retry");
            test.ExpectTrace("1F/2313:" + first);
        }
        foreach (var second in new[]{"new","unknown","my2004","badHardware","negative","io","adapter","empty","timeout"}) {
            Check(test.Scan(original, Profile, () => true, "timeout", second) == original, "reject " + second);
            test.ExpectTrace("1F/2313:timeout 18/1777:" + second);
        }
        foreach (var status in new[]{EcuInfoVO.EcuStatus.Alive, EcuInfoVO.EcuStatus.NotPresent,
                                     EcuInfoVO.EcuStatus.AliveStatusUnknown, EcuInfoVO.EcuStatus.AliveNoImpl}) {
            var other = test.Missing(Profile);
            other[0].Status = status;
            test.NoProbe(other);
        }
        var climate = test.Missing(Profile);
        climate[1].Status = EcuInfoVO.EcuStatus.NotAlive;
        test.NoProbe(climate);
        var duplicate = test.Missing(Profile);
        duplicate.Add(duplicate[0]);
        test.NoProbe(duplicate);
        var collision = test.Missing(Profile);
        collision.Add(new EcuInfoVO(1) { EcuAddress = 0x18 });
        test.NoProbe(collision);
        test.NoProbe(new EcuInfoListVO());
        test.connected = false;
        test.NoProbe(original);
        test.connected = true;
        test.connectedProfile = new VehicleProfile("0b00c8af8414dfad");
        test.NoProbe(original);
        test.connectedProfile = Profile;
        bool current = true;
        test.afterSend = () => current = false;
        Check(test.Scan(original, Profile, () => current, "timeout","old") == original, "cancel after timeout");
        test.ExpectTrace("1F/2313:timeout");
        current = true;
        test.afterSend = () => current = test.trace.Count < 2;
        Check(test.Scan(original, Profile, () => current, "timeout","old") == original, "cancel before publishing");
        test.ExpectTrace("1F/2313:timeout 18/1777:old");
        test.afterSend = null;
        var normal = test.Missing(Profile);
        normal[0].Status = EcuInfoVO.EcuStatus.Alive;
        test.NoProbe(normal);
    }

    void NoProbe(EcuInfoListVO result) {
        Check(Scan(result, Profile, () => true) == result && trace.Count == 0, "no additional reads");
    }
}
