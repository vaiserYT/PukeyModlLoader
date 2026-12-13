using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Reflux;

static class SdkGenerator
{
    sealed record TypeInfo(string Tag, string Path, string Name, string Parent)
    {
        public string Cs = "";
        public List<string[]> Members = [];
    }

    static readonly Dictionary<string,string> Scalars = new()
    {
        ["BoolProperty"]="bool", ["IntProperty"]="int", ["Int64Property"]="long",
        ["FloatProperty"]="float", ["DoubleProperty"]="double", ["Int8Property"]="sbyte",
        ["Int16Property"]="short", ["UInt16Property"]="ushort", ["UInt32Property"]="uint",
        ["ByteProperty"]="byte", ["StrProperty"]="string", ["NameProperty"]="string", ["TextProperty"]="string"
    };
    static bool Writable(string kind) => kind is "BoolProperty" or "IntProperty" or "FloatProperty" or "DoubleProperty";
    static bool Argument(string kind) => Writable(kind) || kind is "StrProperty" or "TextProperty";
    static bool Valid(string value) => Regex.IsMatch(value, @"\A[A-Za-z][A-Za-z0-9_]{0,127}\z");
    static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);
    static string Unique(string name, HashSet<string> used)
    {
        string stem = Regex.Replace(name, "[^A-Za-z0-9_]", "_");
        if (!SyntaxFacts.IsValidIdentifier(stem) || SyntaxFacts.GetKeywordKind(stem) != SyntaxKind.None ||
            SyntaxFacts.GetContextualKeywordKind(stem) != SyntaxKind.None) stem = "UE_" + stem;
        string id = stem;
        for (int i=2; !used.Add(id); i++) id = stem + "_" + i;
        return id;
    }

    public static void Run(string home, string command, Action<string> log)
    {
        var dir = Directory.CreateDirectory(Path.Combine(home, "SDK")).FullName;
        if (command == "capture")
        {
            string request = Path.Combine(dir, "capture.request");
            using var file = File.Open(request, FileMode.CreateNew);
            log("Capture queued. Open the title screen and wait for SDK/capture.tsv, then run sdk generate.");
            return;
        }
        if (command != "generate") throw new ArgumentException("Usage: sdk capture | sdk generate");
        string snapshot = Path.Combine(dir, "capture.tsv");
        if (File.Exists(Path.Combine(dir,"capture.request")) || File.Exists(Path.Combine(dir,"capture.tmp")))
            throw new IOException("Capture pending. Wait for it to finish before generating.");
        if (!File.Exists(snapshot)) throw new FileNotFoundException("Run sdk capture, then open the title screen.");
        var source = Generate(File.ReadLines(snapshot), log);
        string assembly = Path.Combine(dir, "Pukey.Game.dll");
        string temp = assembly + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var code = CSharpSyntaxTree.ParseText(source);
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, deterministic:true);
            var compilation = CSharpCompilation.Create("Pukey.Game", [code], PluginAssembly.References.Value, options);
            using (var output = File.Create(temp))
            {
                var result = compilation.Emit(output);
                if (!result.Success)
                    throw new InvalidDataException(string.Join(Environment.NewLine,
                        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
            }
            File.WriteAllText(temp + ".cs",source);
            File.Move(temp + ".cs",Path.Combine(dir,"Pukey.Game.g.cs"),true);
            File.Move(temp,assembly,true);
            log($"Generated {assembly}");
        }
        finally { File.Delete(temp); File.Delete(temp + ".cs"); }
    }

    internal static string Generate(IEnumerable<string> lines, Action<string> log)
    {
        var types = new SortedDictionary<string,TypeInfo>(StringComparer.Ordinal);
        using var it = lines.GetEnumerator();
        if (!it.MoveNext() || it.Current != "PUKEY\t1") throw new InvalidDataException("Invalid SDK header.");
        TypeInfo? current = null;
        bool end = false;
        while (it.MoveNext())
        {
            var f = it.Current.Split('\t');
            if (end) throw new InvalidDataException("Unexpected trailing SDK records.");
            switch (f[0])
            {
                case "C" or "S" when f.Length==4 && f[1].StartsWith('/') && f[2].Length>0:
                    current = new(f[0],f[1],f[2],f[3]);
                    types.Add(current.Path,current);
                    break;
                case "P" when current!=null && f.Length==4:
                case "F" when current!=null && f.Length>=3 && f.Length%3==0:
                    current.Members.Add(f);
                    break;
                case "END" when f.Length==3 && int.TryParse(f[1],out int count) && count==types.Count && f[2]=="0":
                    end = true;
                    break;
                default: throw new InvalidDataException("Malformed or incomplete SDK capture. Capture again.");
            }
        }
        if (!end || types.Count==0) throw new InvalidDataException("Incomplete capture. Previous SDK preserved.");

        HashSet<string> used = ["UnrealView", "UnrealField", "UnrealVariable", "UnrealType", "IGameObject", "Task"];
        foreach (var t in types.Values) t.Cs = Unique(t.Name,used);
        var src = new StringBuilder("// Generated from Unreal reflection. Regenerate with sdk generate.\n#pragma warning disable CS0108, CS0114\nnamespace Pukey.Game;\n");
        int fields=0, functions=0, omitted=0;
        foreach (var t in types.Values)
        {
            string parent = types.TryGetValue(t.Parent, out var baseType) ? baseType.Cs : "global::Reflux.Api.UnrealView";
            if (t.Tag=="C")
                src.AppendLine($"[global::Reflux.Api.UnrealTypeAttribute({Literal(t.Path)}, {Literal(t.Name)})]");
            src.AppendLine($"public class {t.Cs} : {parent} {{");
            src.AppendLine($"public {t.Cs}(global::Reflux.Api.IGameObject target, string path) : base(target, path) {{}}");
            HashSet<string> names = [t.Cs, "UnrealTarget","UnrealPath","MemberPath","InvokeUE","Equals","GetType","ToString","GetHashCode","Finalize","MemberwiseClone"];
            foreach (var f in t.Members)
            {
                if (!Valid(f[1])) { omitted++; continue; }
                string name = Unique(f[1], names);
                if (f[0]=="P")
                {
                    string path = $"MemberPath({Literal(f[1])})";
                    if (Scalars.TryGetValue(f[2],out string? scalar))
                    {
                        string field = Writable(f[2]) && t.Tag=="C" ? "UnrealVariable" : "UnrealField";
                        src.AppendLine($"public global::Reflux.Api.{field}<{scalar}> {name} => new(UnrealTarget,{path},{Literal(f[2])});");
                    }
                    else if (f[2] is "ObjectProperty" or "StructProperty" && types.TryGetValue(f[3], out var other))
                        src.AppendLine($"public global::Pukey.Game.{other.Cs} {name} => new(UnrealTarget,{path});");
                    else { omitted++; continue; }
                    fields++;
                }
                else if (Method(f,name) is string method) { src.AppendLine(method); functions++; }
                else omitted++;
            }
            src.AppendLine("}");
        }
        log($"SDK: {types.Count} types, {fields} properties, {functions} callable functions. {omitted} unsupported members retained in capture.tsv.");
        return src.ToString();
    }

    static string? Method(string[] f, string name)
    {
        // Only public native BlueprintCallable instance functions, with no network,
        // static, delegate or out parameters. Blueprint bytecode also lists locals.
        if (!uint.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint flags) ||
            (flags & 0x04020400) != 0x04020400 || (flags & 0x00512040) != 0 || f.Length>30) return null;
        string result = "", retKind="void";
        List<string> args=[], values=[], kinds=[];
        HashSet<string> used = ["InvokeUE"];
        for (int i=3; i<f.Length; i+=3)
        {
            string kind = f[i+1];
            if (!Argument(kind)) return null;
            if (f[i]=="ReturnValue")
            {
                if (result.Length!=0 || i+3!=f.Length) return null;
                result = "<" + Scalars[kind] + ">";
                retKind=kind;
            }
            else
            {
                var id = Unique(f[i],used);
                args.Add(Scalars[kind]+" "+id);
                values.Add(", "+id);
                kinds.Add(kind);
            }
        }
        string signature = retKind + ":" + string.Join(',', kinds);
        return $"public global::System.Threading.Tasks.Task{result} {name}({string.Join(", ", args)}) => InvokeUE{result}({Literal(f[1])},{Literal(signature)}{string.Concat(values)});";
    }
}
