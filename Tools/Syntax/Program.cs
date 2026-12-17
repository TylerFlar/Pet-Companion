using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Use the compiler shipped with the .NET SDK. The full SDK build runs inside Unity.
var root = new DirectoryInfo(Environment.CurrentDirectory);
if (!File.Exists(Path.Combine(root.FullName, "package.json")))
    throw new InvalidOperationException("Run the check from the repository root.");

var groups = new Dictionary<string, string[]>
{
    ["Player"] = new[] { "UNITY_STANDALONE_WIN" },
    ["Editor without dependencies"] = new[] { "UNITY_EDITOR" },
    ["Avatar project"] = new[] { "UNITY_EDITOR", "UNITY_STANDALONE_WIN", "LWP_AVATARS", "LWP_MA", "LWP_NDMF" },
    ["Mobile build"] = new[] { "UNITY_EDITOR", "UNITY_ANDROID", "LWP_AVATARS", "LWP_MA", "LWP_NDMF" },
};
var errors = new HashSet<Diagnostic>();
foreach (var (name, symbols) in groups)
{
    var options = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: symbols);
    var directories = symbols.Contains("UNITY_EDITOR")
        ? new[] { "Editor", "Runtime", "Setup", "Tests", "Preview" }
        : new[] { "Runtime" };
    int count = 0;
    foreach (var folder in directories)
    foreach (var path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
    {
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path);
        foreach (var d in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            if (errors.Add(d)) Console.Error.WriteLine($"{name} {d}");
        count++;
    }
    Console.WriteLine($"{name} checked {count} scripts");
}
return errors.Count == 0 ? 0 : 1;
