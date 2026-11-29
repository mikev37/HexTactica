using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

/// <summary>
/// PROBE=schema OUT=Tools/Missions/schema.json: the scenario script's classes as ScenarioJson writes them, for the
/// command-line scenario tool (Tools/Missions/scenario.py). For each class: its fields in order, with type, default
/// value and the inspector attributes that say what a field holds (a side, a unit kind, a trigger name...). Plus the
/// names of every enum those fields use. Rule check "scenario-schema" fails when the committed file is stale.
/// </summary>
public static class ScenarioSchema {
    public static string Dump() {
        var types = new List<Type>(); var enums = new List<Type>();
        Collect(typeof(ScenarioScriptData), types, enums);
        var b = new StringBuilder("{\n\"classes\":{");
        for (int i = 0; i < types.Count; i++) {
            Type t = types[i]; object def = Activator.CreateInstance(t);
            b.Append(i > 0 ? ",\n" : "\n").Append(Q(t.Name)).Append(":[");
            bool first = true;
            foreach (FieldInfo f in Fields(t)) {
                b.Append(first ? "\n  " : ",\n  "); first = false;
                b.Append("{\"name\":").Append(Q(f.Name)).Append(",\"type\":").Append(Q(TypeName(f.FieldType)));
                b.Append(",\"default\":").Append(Value(f.FieldType, f.GetValue(def)));
                var tags = new List<string>();
                foreach (object a in f.GetCustomAttributes(false)) {
                    string n = a.GetType().Name.Replace("Attribute", "");
                    if (a is ResourceNameAttribute) n += ":" + ((ResourceNameAttribute)a).folder;
                    if (n == "ScenarioState" || n == "SideChoice" || n == "TriggerName" || n == "MarkerName" || n == "UnitName" || n == "TileField" || n.StartsWith("ResourceName")) tags.Add(n);
                }
                b.Append(",\"tags\":[");
                for (int k = 0; k < tags.Count; k++) b.Append(k > 0 ? "," : "").Append(Q(tags[k]));
                b.Append("]}");
            }
            b.Append("\n]");
        }
        b.Append("\n},\n\"enums\":{");
        for (int i = 0; i < enums.Count; i++) {
            b.Append(i > 0 ? ",\n" : "\n").Append(Q(enums[i].Name)).Append(":{");
            string[] names = Enum.GetNames(enums[i]);
            for (int k = 0; k < names.Length; k++)
                b.Append(k > 0 ? "," : "").Append(Q(names[k])).Append(":").Append(Convert.ToInt64(Enum.Parse(enums[i], names[k])));
            b.Append("}");
        }
        b.Append("\n},\n\"sides\":{\"Any\":").Append(TriggerSide.Any).Append(",\"Human\":").Append(TriggerSide.Human)
         .Append(",\"AI\":").Append(TriggerSide.AI).Append(",\"Neutral\":").Append(TriggerSide.Neutral).Append("}\n}\n");
        return b.ToString();
    }

    static void Collect(Type t, List<Type> types, List<Type> enums) {
        if (types.Contains(t)) return;
        types.Add(t);
        foreach (FieldInfo f in Fields(t)) {
            Type ft = f.FieldType;
            if (typeof(IList).IsAssignableFrom(ft) && ft.IsGenericType) ft = ft.GetGenericArguments()[0];
            if (ft.IsEnum) { if (!enums.Contains(ft)) enums.Add(ft); }
            else if (ft.IsClass && ft != typeof(string) && ft.GetCustomAttributes(typeof(SerializableAttribute), false).Length > 0) Collect(ft, types, enums);
        }
    }
    static IEnumerable<FieldInfo> Fields(Type t) {
        foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (!f.IsInitOnly && !f.IsLiteral) yield return f;
    }
    static string TypeName(Type t) {
        if (t == typeof(string)) return "string";
        if (t == typeof(int)) return "int";
        if (t == typeof(long)) return "long";
        if (t == typeof(float)) return "float";
        if (t == typeof(bool)) return "bool";
        if (t.IsEnum) return "enum:" + t.Name;
        if (typeof(IList).IsAssignableFrom(t) && t.IsGenericType) return "list:" + TypeName(t.GetGenericArguments()[0]);
        return "class:" + t.Name;
    }
    static string Value(Type t, object v) {
        if (t == typeof(string)) return Q((string)v ?? "");
        if (t == typeof(bool)) return (bool)v ? "true" : "false";
        if (t == typeof(float)) return ((float)v).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        if (t.IsEnum) return Convert.ToInt64(v).ToString();
        if (t.IsPrimitive) return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        if (typeof(IList).IsAssignableFrom(t)) return "[]";
        return "null";   // (a nested class: its own defaults)
    }
    static string Q(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }
}
