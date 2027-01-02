using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using Vcc.Vida.DiagSwdl.AppServices.Scripting;
using Vcc.Vida.DiagSwdl.AppServices.VehicleAccess;
using Vcc.Vida.DiagSwdl.AppServices.WorkshopSession;
using Vcc.Vida.DiagSwdl.BizServices.CarCom.DB;
using Vcc.Vida.DiagSwdl.BizServices.CarCom.DB.EcuData;
using Vcc.Vida.DiagSwdl.BizServices.CarCom.VehicleServices.Data;
using Vcc.Vida.DiagSwdl.BizServices.Scripting.Components;
using Vcc.Vida.DiagSwdl.BizServices.Scripting.ScriptContext;
using Vcc.Vida.DiagSwdl.BizServices.VehicleCommProvider;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.ValueObjects.EcuData;
using Vcc.Vida.DiagSwdl.VehCom2.Diagnostics;

// No real workshop or vehicle connection. SQL tests use read-only lookups.
sealed class Stub : RealProxy
{
    readonly Func<string,object[],object> handler;
    Stub(Type type, Func<string,object[],object> handler) : base(type) { this.handler = handler; }
    public static T For<T>(Func<string,object[],object> handler) {
        return (T)new Stub(typeof(T), handler).GetTransparentProxy();
    }
    public override IMessage Invoke(IMessage message) {
        var call = (IMethodCallMessage)message;
        try { return new ReturnMessage(call.MethodName == "GetType" ? GetProxiedType() : handler(call.MethodName, call.Args), null, 0, call.LogicalCallContext, call); }
        catch (Exception ex) { return new ReturnMessage(ex, call); }
    }
}

partial class CpmOffline
{
    const int Cpm = 875401, Factory = 2313, Legacy = 1777;
    const string NewId = "31291862 AA", OldId = "30733153 AA";
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly VehicleProfile Profile = new VehicleProfile("0b00c8af84eb848c");
    static int checks;
    const string Local = @"Server=.\SQLEXPRESS;Integrated Security=True;Database=CarCom;Connection Timeout=3";

    static VehicleServiceDatabase definitions;
    static void Check(bool ok, string description) {
        if (!ok) throw new Exception(description);
        checks++;
    }
    static object Call(object target, string name, params object[] args) {
        return target.GetType().GetMethod(name, Instance).Invoke(target, args);
    }
    static object Field(object target, string name) {
        return target.GetType().GetField(name, Instance).GetValue(target);
    }

    readonly ICarComRepository repo;
    readonly DiagnosticVehCommServiceProvider services;
    readonly EcuVariant factory, legacy;
    readonly List<string> trace = new List<string>();
    readonly Queue<string> replies = new Queue<string>();
    EcuInfoListVO session = new EcuInfoListVO();
    readonly IWorkshopSession workshop;
    readonly IVehicleConnectionProvider connection;
    CpmOffline() {
        repo = new CarComRepository(Local);
        factory = repo.GetEcuVariantData(Factory);
        legacy = repo.GetEcuVariantData(Legacy);
        Check(factory.ConfigIds.SequenceEqual(new[]{1976}) && legacy.ConfigIds.SequenceEqual(new[]{1488}), "stock configs");
        Check(factory.DiagnosticNumber == NewId && legacy.DiagnosticNumber == OldId, "stock identities");
        workshop = Stub.For<IWorkshopSession>((name, args) => {
            if (name == "get_CurrentEcuStatus") return session;
            throw new NotSupportedException(name);
        });
        var transport = Stub.For<IDiagnosticConnection>(Send);
        connection = Stub.For<IVehicleConnectionProvider>((name, args) => {
            if (name == "get_VehicleProfile") return connectedProfile;
            if (name == "set_VehicleProfile" && ((VehicleProfile)args[0]).CondensedProfileString == connectedProfile.CondensedProfileString) return null;
            if (name == "GetDiagnosticConnection") return transport;
            if (name == "get_CommToolConnected") return connected;
            if (name == "CheckCommToolConnection") return true;
            throw new NotSupportedException(name);
        });
        services = new DiagnosticVehCommServiceProvider(repo, connection, definitions);
        services.EcuDataResolver = new EcuInfoResolver(workshop, false);
    }
    object Send(string name, object[] args) {
        if (name != "SendData") throw new NotSupportedException(name);
        var setting = ((ISettingsResolver)args[0]).GetSettings();
        byte address = (byte)Field(setting.Address, "_ecuAddress");
        string reply = replies.Count == 0 ? "unexpected" : replies.Dequeue();
        trace.Add(address.ToString("X2") + "/" + setting.EcuVariantId + ":" + reply);
        if (afterSend != null) afterSend();
        if (reply.StartsWith("j2534")) throw MongooseFailure(reply);
        switch (reply) {
            case "timeout": throw new Vcc.Vida.DiagSwdl.VehCom2.TimeoutException();
            case "adapter": throw new Vcc.Vida.DiagSwdl.VehCom2.CommToolException("fixture");
            case "io": throw new IOException("fixture");
            case "empty": return new ServiceResponseList();
            case "dtc":
            case "my2004":
            case "badHardware":
            case "old":
            case "new":
            case "unknown":
            case "negative":
                byte[] data = reply == "negative" ? new byte[] {0x7f,0xb9,0x22} :
                    new byte[] {0xf9,0xf0,0,0x30,0x63,0x98,0x61,0x20,0x20,0x46,0x30,0x73,0x31,0x53,0x20,0x41,0x41};
                if (reply == "badHardware") data[6] = 0x62;
                if (reply == "my2004") Array.Copy(new byte[]{0x30,0x66,0x70,0x53,0x20,0x20,0x41},0,data,10,7);
                if (reply == "dtc") data = new byte[] {0xee,0x11};
                if (reply == "new") Array.Copy(new byte[]{0x31,0x29,0x18,0x62},0,data,10,4);
                if (reply == "unknown") Array.Copy(new byte[]{0x42,0x42,0x42,0x42},0,data,10,4);
                var result = new ServiceResponseList();
                result.Add((ServiceResponse)typeof(ServiceResponse).GetConstructors(Instance).Single()
                    .Invoke(new object[] {(ushort)0, data}));
                return result;
            default: throw new NotSupportedException(reply);
        }
    }

    void Prepare(string[] results) {
        trace.Clear();
        replies.Clear();
        foreach (var r in results) replies.Enqueue(r);
    }
    void ExpectTrace(string expected) {
        string actual = string.Join(" ", trace);
        Console.WriteLine("  " + actual);
        Check(actual == expected, "expected " + expected + ", saw " + actual);
    }
    EcuInfo ScriptInfo(bool useSession) {
        var ctx = new ScriptingContextAdapter(repo, services, new EcuInfoResolver(workshop, useSession),
            null, connectedProfile, null, null, null, null, null, "en-US");
        return ctx.GetCurrentEcuInformation();
    }

    void ReadDtc(string expected, params string[] results) {
        Prepare(results);
        var service = services.CreateFromEcuType(Cpm, 5);
        string request, response;
        var parsed = service.Execute(out request, out response);
        Check(parsed != null, "DTC response parsed");
        ExpectTrace(expected);
    }
    static int Main() {
        try {
            DiagApplication.Instance.RootUrl = AppDomain.CurrentDomain.BaseDirectory;
            definitions = new VehicleServiceDatabase("en-US", Local);
            ReadoutTests();
            Console.WriteLine("PASS: {0} checks", checks);
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
