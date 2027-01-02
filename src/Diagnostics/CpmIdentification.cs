using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using Vcc.Vida.DiagSwdl.AppServices.Scripting;
using Vcc.Vida.DiagSwdl.AppServices.VehicleAccess;
using Vcc.Vida.DiagSwdl.BizServices.CarCom.DB;
using Vcc.Vida.DiagSwdl.BizServices.CarCom.VehicleServices.Data;
using Vcc.Vida.DiagSwdl.BizServices.Scripting.Components;
using Vcc.Vida.DiagSwdl.BizServices.VehicleCommProvider;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.ValueObjects.EcuData;
using Vcc.Vida.DiagSwdl.VehCom2;
using Vcc.Vida.DiagSwdl.VehCom2.Diagnostics;

// VIDA 2014D. Limit the experiment to the initial identification result, before
// CompleteReadout publishes CurrentEcuStatus. Never change a cached ECU variant.
internal static class CpmIdentification
{
    const int Cpm = 875401, Climate = 871101;
    // Only the known D2 pair. A shared node address alone cannot identify a heater.
    sealed class Variant
    {
        internal readonly string Number;
        internal readonly byte Address;
        internal Variant(string number, byte address) { Number = number; Address = address; }
        public override string ToString() { return string.Format("{0} at 0x{1:X2}", Number, Address); }
    }

    sealed class Replacement
    {
        internal Variant Factory, Earlier;
        internal string Hardware;
        internal int FirstYear;
        internal System.Collections.Generic.Dictionary<int, int> LastYear;
    }

    static readonly Replacement Pair = new Replacement {
        Factory = new Variant("31291862 AA", 0x1f),
        Earlier = new Variant("30733153 AA", 0x18),
        Hardware = "0030639861  F",
        FirstYear = 2011,
        LastYear = new System.Collections.Generic.Dictionary<int, int> {
            {544, 2012}, {545, 2012}, // S40, V50
            {533, 2013}, {542, 2013}  // C30, C70
        }
    };

    internal static bool Eligible(VehicleIdentity vehicle, string liveVin)
    {
        return vehicle != null && !string.IsNullOrEmpty(liveVin) &&
            string.Equals(vehicle.Vin, liveVin, StringComparison.OrdinalIgnoreCase) &&
            vehicle.EngineCid.HasValue && (vehicle.Warning == null || vehicle.HasOnlyTransmissionWarning) &&
            Supports(vehicle.ModelCid, vehicle.ModelYear);
    }

    internal static bool Supports(int model, int year)
    {
        int last;
        return Pair.LastYear.TryGetValue(model, out last) && year >= Pair.FirstYear && year <= last;
    }

    static bool Matches(ICarComRepository repo, string number, byte address)
    {
        int id = repo.GetEcuId(number);
        if (id <= 0) return false;
        var variant = repo.GetEcuVariantData(id);
        if (variant.EcuType != Cpm || variant.DiagnosticNumber != number ||
            variant.ConfigIds.Length != 1 || variant.GatewayConfigId != 0 ||
            !variant.PossibleEcuAddress.SequenceEqual(new[] { address })) return false;
        var config = repo.GetEcuConfig(variant.ConfigIds[0]);
        return config.EcuVariantId == id && config.NodeAddress == address &&
            config.Protocol == "D2" && config.BusType == 0 && config.Net == "CAN";
    }

    static EcuInfoListVO Identify(EcuInfoListVO result, VehicleProfile profile,
        ICarComRepository repo, IVehicleServiceDatabase definitions, IVehicleConnectionProvider link,
        Func<bool> current, Action<string> log, string adapterName)
    {
        if (result == null || !current()) return result;
        var factory = Pair.Factory;
        var earlier = Pair.Earlier;
        var all = result.Cast<EcuInfoVO>().ToArray();
        var heaters = all.Where(e => e.EcuType == Cpm).ToArray();
        if (heaters.Length != 1) {
            log("No fallback. CPM entries in native identification: " + heaters.Length);
            return result;
        }
        log(string.Format("Native CPM status {0}, variant {1}, address 0x{2:X2}.",
            heaters[0].Status, heaters[0].EcuVariantIdentifier, heaters[0].EcuAddress));
        if (heaters[0].Status != EcuInfoVO.EcuStatus.NotAlive ||
            heaters[0].EcuAddress != factory.Address || heaters[0].EcuVariantIdentifier != factory.Number ||
            all.Any(e => e.EcuAddress == earlier.Address) ||
            !all.Any(e => e.EcuType == Climate && e.EcuAddress == 0x29 &&
                          e.Status == EcuInfoVO.EcuStatus.Alive)) {
            log("No fallback. Expected a missing factory CPM, free replacement address and responding CCM.");
            return result;
        }

        var rows = repo.GetEcuDataForProfile(profile.CondensedProfileString);
        if (rows.GetAvailableEcuAddresses().Contains(earlier.Address) ||
            rows.GetEcuTypeForAddress(factory.Address) != Cpm || rows.GetEcuTypeForAddress(0x29) != Climate ||
            repo.GetDefaultEcuId(Cpm, profile) != repo.GetEcuId(factory.Number) ||
            !Matches(repo, factory.Number, factory.Address) || !Matches(repo, earlier.Number, earlier.Address) ||
            !link.CommToolConnected || link.VehicleProfile.CondensedProfileString != profile.CondensedProfileString) {
            log("No fallback. Profile, address availability or connection checks failed.");
            return result;
        }

        // Confirm silence on a fresh factory request before trying the earlier unit.
        var probe = new IdentityConnection(link, profile, current,
            string.Equals(adapterName, "MongoosePro JLR", StringComparison.OrdinalIgnoreCase));
        var provider = new DiagnosticVehCommServiceProvider(repo,
            (IVehicleConnectionProvider)probe.GetTransparentProxy(), definitions);
        provider.EcuDataResolver = new EcuInfoResolver(null, false);
        try {
            log("CPM reported NotAlive. Rechecking " + factory + ".");
            Read(provider, probe, factory.Number, repo.GetEcuId(factory.Number), factory.Address);
            log("Factory address responded. Keeping original identification.");
            return result;
        } catch (VehicleCommException) {
            if (probe.NoResponse == null || !current() || !link.CommToolConnected) {
                log("No fallback. Unconfirmed silence or changed connection. " + probe.Failure);
                return result;
            }
        }

        log(probe.NoResponse + " at factory address. Checking " + earlier + ".");
        var output = Read(provider, probe, earlier.Number, repo.GetEcuId(earlier.Number), earlier.Address);
        var identified = new ScriptOutputConverter(repo, null)
            .CreateEcuIdentificationResult(profile, new[] { output });
        if (identified.Count != 1 || identified[0].Status != EcuInfoVO.EcuStatus.Alive ||
            identified[0].EcuType != Cpm || identified[0].EcuAddress != earlier.Address ||
            identified[0].DiagNumber != earlier.Number || identified[0].PartNumber != Pair.Hardware ||
            identified[0].EcuVariantIdentifier != earlier.Number || !current()) {
            log("Legacy CPM identity unverified. Keeping the original readout.");
            return result;
        }
        var copy = new EcuInfoListVO();
        foreach (var item in all) copy.Add(item == heaters[0] ? identified[0] : item);
        log("Accepted earlier CPM " + earlier + " (hardware " + Pair.Hardware + ") in place of " + factory + " for this readout only.");
        return copy;
    }

    static EcuIdentificationOutput Read(DiagnosticVehCommServiceProvider provider,
        IdentityConnection probe, string number, int id, byte address)
    {
        probe.Expect(id, address);
        var service = provider.CreateFromEcuVariant(number, 2);
        service.AddParameter("Identifier", "F0");
        string request, response;
        var parsed = service.Execute(out request, out response);
        var output = new EcuIdentificationOutput();
        output.EcuType = Cpm;
        output.AddIdentificationD2(parsed);
        return output;
    }

    // VIDA 2014D maps several D2 failures (including writes) to DiagnosticException
    // 25419. Its synchronous J2534 trace retains the actual driver result. Observe
    // only this thread during the one recheck. Missing or ambiguous evidence fails closed.
    sealed class MongooseRead : System.Diagnostics.TraceListener
    {
        readonly int owner = Thread.CurrentThread.ManagedThreadId;
        int reads;
        bool empty, invalid;
        internal bool Confirmed { get { return reads == 1 && empty && !invalid; } }
        public override void Write(string message) { }
        public override void WriteLine(string message)
        {
            if (Thread.CurrentThread.ManagedThreadId != owner || message == null) return;
            if (message.StartsWith("PassThruReadMsgs(", StringComparison.Ordinal)) reads++;
            else if (message.StartsWith("J2534 function:PassThruReadMsgs failed with return value:ERR_BUFFER_EMPTY (", StringComparison.Ordinal)
                && reads == 1 && !empty) empty = true;
            else if (message.StartsWith("J2534 function:", StringComparison.Ordinal) ||
                     message.StartsWith("<---", StringComparison.Ordinal)) invalid = true;
        }
    }

    // Only the two identification requests may reach the existing VIDA connection.
    // Check the route at SendData: the converted status infers it from the ID.
    sealed class IdentityConnection : RealProxy, IDiagnosticConnection
    {
        readonly IVehicleConnectionProvider link;
        readonly VehicleProfile profile;
        readonly Func<bool> current;
        int variant;
        byte address;
        readonly bool mongoose;
        public string NoResponse { get; private set; }
        public string Failure { get; private set; }

        internal IdentityConnection(IVehicleConnectionProvider link, VehicleProfile profile, Func<bool> current, bool mongoose)
            : base(typeof(IVehicleConnectionProvider))
        {
            this.link = link;
            this.profile = profile;
            this.current = current;
            this.mongoose = mongoose;
        }

        internal void Expect(int id, byte node) { variant = id; address = node; NoResponse = null; Failure = null; }

        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            object value;
            switch (call.MethodName) {
                case "get_VehicleProfile": value = profile; break;
                case "GetDiagnosticConnection": value = this; break;
                case "CheckCommToolConnection": value = link.CheckCommToolConnection(); break;
                default: return new ReturnMessage(new NotSupportedException(call.MethodName), call);
            }
            return new ReturnMessage(value, null, 0, call.LogicalCallContext, call);
        }

        public ServiceResponseList SendData(ISettingsResolver resolver, RequestDataVO request)
        {
            var settings = resolver.GetSettings();
            var node = settings.Address as EcuAddress;
            if (variant <= 0 || !current() || node == null || (byte)node != address ||
                settings.EcuVariantId != variant || settings.Protocol != "D2" || settings.BusType != 0 ||
                !request.Bytes.SequenceEqual(new byte[] { 0xb9, 0xf0 }) ||
                !link.CommToolConnected || link.VehicleProfile.CondensedProfileString != profile.CondensedProfileString)
                throw new InvalidOperationException("Unexpected CPM identification route.");
            variant = 0;
            var channel = link.GetDiagnosticConnection();
            ServiceResponseList replies;
            var watch = mongoose && address == Pair.Factory.Address ? new MongooseRead() : null;
            if (watch != null) System.Diagnostics.Trace.Listeners.Add(watch);
            try { replies = channel.SendData(resolver, request); }
            catch (Vcc.Vida.DiagSwdl.VehCom2.TimeoutException) { NoResponse = "Timeout"; throw; }
            catch (DiagnosticException ex) {
                if (ex.ErrorCode == 25419 && watch != null && watch.Confirmed)
                    NoResponse = "MongoosePro JLR PassThruReadMsgs ERR_BUFFER_EMPTY";
                Failure = "VIDA diagnostic code " + ex.ErrorCode + ".";
                throw;
            }
            finally {
                if (watch != null) {
                    System.Diagnostics.Trace.Listeners.Remove(watch);
                    watch.Dispose();
                }
            }
            if (replies == null || replies.Count != 1 || replies[0].IsNegativeResponse ||
                replies[0].ErrorCode != 0 || replies[0].Data.Length != 17 ||
                replies[0].Data[0] != 0xf9 || replies[0].Data[1] != 0xf0)
                throw new InvalidOperationException("Unexpected CPM identification response.");
            return replies;
        }

        public bool Connect() { throw new NotSupportedException(); }
        public bool Disconnect() { throw new NotSupportedException(); }
        public bool IsCanMsSupported() { throw new NotSupportedException(); }
        public void SetupTester(int speed, bool relay) { throw new NotSupportedException(); }
    }

    // Install only on the current form's workflow for the duration of its modal
    // readout. All other calls go straight to the original IVehicleAccess.
    sealed class Access : RealProxy
    {
        readonly IVehicleAccess original;
        readonly Func<VehicleProfile, EcuInfoListVO, EcuInfoListVO> complete;
        int used;
        internal Access(IVehicleAccess original, Func<VehicleProfile, EcuInfoListVO, EcuInfoListVO> complete)
            : base(typeof(IVehicleAccess)) { this.original = original; this.complete = complete; }
        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            object result;
            try { result = call.MethodBase.Invoke(original, call.Args); }
            catch (TargetInvocationException ex) { return new ReturnMessage(ex.InnerException, call); }
            if (call.MethodName == "PerformEcuIdentification" && Interlocked.Exchange(ref used, 1) == 0)
                result = complete((VehicleProfile)call.Args[0], (EcuInfoListVO)result);
            return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
        }
    }

    internal static string DuringReadout(object workflow, string profileId, ICarComRepository repo,
        IVehicleServiceDatabase definitions, IVehicleConnectionProvider link, Func<bool> current,
        Action readout, Action<string> log, string adapterName = null)
    {
        var field = workflow == null ? null : workflow.GetType().GetField("_vehicleAccess",
            BindingFlags.NonPublic | BindingFlags.Instance);
        var original = field == null ? null : field.GetValue(workflow) as IVehicleAccess;
        if (original == null || repo == null || definitions == null || link == null) {
            log("CPM identification unavailable. Using normal readout.");
            readout();
            return null;
        }
        string note = null;
        int active = 1;
        Func<bool> valid = () => Volatile.Read(ref active) != 0 && current();
        var access = new Access(original, (profile, result) => {
            try {
                if (profile != null && profile.CondensedProfileString == profileId)
                {
                    var updated = Identify(result, profile, repo, definitions, link, valid, log, adapterName);
                    if (!ReferenceEquals(updated, result))
                        note = "Last readout: earlier CPM " + Pair.Earlier;
                    return updated;
                }
            } catch (Exception ex) {
                log("CPM identification skipped (" + ex.GetBaseException().GetType().Name + ").");
            }
            return result;
        });
        try { field.SetValue(workflow, access.GetTransparentProxy()); }
        catch (Exception ex) {
            log("CPM hook unavailable (" + ex.GetType().Name + "). Using normal readout.");
            readout();
            return null;
        }
        try { readout(); }
        finally {
            Interlocked.Exchange(ref active, 0);
            field.SetValue(workflow, original);
        }
        return note != null && current() ? note : null;
    }
}
