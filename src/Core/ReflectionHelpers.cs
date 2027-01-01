using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Vcc.Vida.DiagSwdl.Core;
using Vcc.Vida.DiagSwdl.ProgressHandler;
using Vcc.Vida.DiagSwdl.UI.Diagnostics;

static partial class Program
{
    static void ConfigureAllCommTools(object obj, HashSet<object> visited, object diceEnum)

    {

        if (obj == null) return;

        if (visited.Contains(obj)) return;

        Type t = obj.GetType();

        if (t.IsPrimitive || t == typeof(string) || t.IsValueType) return;

        visited.Add(obj);

        if (t.Name == "CurrentCommTool" || t.GetInterface("ICurrentCommTool") != null)

        {

            try

            {

                var nameProp = t.GetProperty("CommToolName");

                if (nameProp != null && nameProp.CanWrite) nameProp.SetValue(obj, TargetCommTool, null);

                var typeProp = t.GetProperty("CommToolType");

                if (typeProp != null && typeProp.CanWrite) typeProp.SetValue(obj, CurrentCommToolEnumValue ?? diceEnum, null);

            }

            catch {}

        }

        BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        for (Type cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)

        {

            if (cur.Namespace != null && cur.Namespace.StartsWith("System.Windows.Forms") && cur.Name != "DiagnosticMainForm" && cur.Name != "VehicleInformationForm")

                continue;

            foreach (var field in cur.GetFields(flags))

            {

                if (field.FieldType.IsPointer) continue;

                try

                {

                    object val = field.GetValue(obj);

                    if (val != null)

                    {

                        if (val is System.Collections.IEnumerable && !(val is string))

                        {

                            foreach (var item in (System.Collections.IEnumerable)val)

                            {

                                ConfigureAllCommTools(item, visited, diceEnum);

                            }

                        }

                        else

                        {

                            ConfigureAllCommTools(val, visited, diceEnum);

                        }

                    }

                }

                catch {}

            }

        }

    }

    static void SetFieldOrProp(object target, string name, object val)

    {

        if (target == null) return;

        Type t = target.GetType();

        try

        {

            PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.IgnoreCase);

            if (p != null && p.CanWrite) p.SetValue(target, val, null);

        }

        catch {}

        try

        {

            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.IgnoreCase);

            if (f != null) f.SetValue(target, val);

        }

        catch {}

    }

    static void BindVehicle(ISessionParameters session)
    {
        if (session == null) return;
        session.CommToolName = TargetCommTool;
        session.CommToolType = CommToolManager.IsCurrentToolDice
            ? Settings.CommToolType.DICE : Settings.CommToolType.J2534;
        session.Vehicle = nativeVehicle;
        session.ProfileId = TargetProfile;
        session.ProfileIds = new[] { TargetProfile };
        session.Profile = vehProfile;
        session.VehicleCommAvailable = true;
    }

    static void BindCurrentVehicle()
    {
        SessionManager.Instance.PartnerGroup = TargetPartnerGroup;
        SessionManager.Instance.CultureName = TargetCulture;
        BindVehicle(SessionManager.Instance.Current);
    }

    static void BindDiagnosticVehicle(object manager)
    {
        if (manager == null) return;
        BindCurrentVehicle();
        // DiagnosticManager and WorkshopSession keep their own session clones.
        BindVehicle((ISessionParameters)GetFieldValue(manager, "_currentSession"));
        BindVehicle((ISessionParameters)GetFieldValue(manager, "_session"));
        BindVehicle((ISessionParameters)GetFieldValue(GetFieldValue(manager, "_workshopSession"), "_session"));
        var provider = (Vcc.Vida.DiagSwdl.BizServices.VehicleCommProvider.IVehicleConnectionProvider)
            GetFieldValue(manager, "_vehicleConnectionProvider");
        if (provider != null) provider.VehicleProfile = vehProfile;
    }

    static void SetProp(Type t, object target, string propName, object val)

    {

        SetFieldOrProp(target, propName, val);

    }

    static string lastSelectedParameter = "";

    static object GetFieldValue(object obj, string name)

    {

        if (obj == null) return null;

        var f = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        return f != null ? f.GetValue(obj) : null;

    }

    static object GetPropValue(object obj, string name)

    {

        if (obj == null) return null;

        var p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        return p != null ? p.GetValue(obj, null) : null;

    }

}
