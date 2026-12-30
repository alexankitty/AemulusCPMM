#:property PublishAot=false

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

var (additionsDir, librariesDir) = (args[0], args[1]);
foreach (var additionsPath in Directory.GetFiles(additionsDir, "*.json").Order()) {
    var library = Read(Path.Combine(librariesDir, Path.GetFileName(additionsPath)));
    var files = Read(PathIn(library["FlowScriptModulesPath"])).AsArray().Select(module => PathIn(module!["FunctionsPath"])).Where(File.Exists).ToDictionary(path => path, path => Read(path).AsArray());
    var functions = files.Values.SelectMany(file => file).Select(function => function!.AsObject()).ToList();
    foreach (var addition in Read(additionsPath).AsArray().Select(function => function!.AsObject())) {
        var name = (string)addition["Name"]!;
        if (functions.Any(function => NamesOf(function).Contains(name))) continue;
        var target = functions.FirstOrDefault(function => IndexOf(function) == IndexOf(addition));
        if (target == null) return Fail($"{Path.GetFileName(additionsPath)}: there is no function {addition["Index"]} for {name}");
        var oldName = (string)target["Name"]!;
        var isUnnamed = Regex.IsMatch(oldName, "^FUNCTION_[0-9A-F]{4}$");
        if (!isUnnamed && SignatureOf(target) != SignatureOf(addition)) return Fail($"{Path.GetFileName(additionsPath)}: {name} doesn't fit {oldName}");
        if (target["Aliases"] is not JsonArray aliases) target["Aliases"] = aliases = new JsonArray();
        aliases.Add((JsonNode)(isUnnamed ? oldName : name));
        if (!isUnnamed) continue;
        foreach (var key in new[] { "Name", "ReturnType", "Description", "Parameters" })
            target[key] = addition[key]!.DeepClone();
    }
    foreach (var (path, file) in files)
        File.WriteAllText(path, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
}
return 0;

string PathIn(JsonNode? path) => Path.Combine(librariesDir, ((string?)path ?? "").Replace('\\', '/'));
JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })!;
uint IndexOf(JsonObject function) => Convert.ToUInt32((string)function["Index"]!, 16);
IEnumerable<string> NamesOf(JsonObject function) => (function["Aliases"] as JsonArray ?? []).Prepend(function["Name"]).Select(name => (string)name!);
string SignatureOf(JsonObject function) => $"{function["ReturnType"]}({string.Join(", ", (function["Parameters"] as JsonArray ?? []).Select(parameter => parameter!["Type"]))})";
int Fail(string message) {
    Console.Error.WriteLine($"AddScriptFunctions : error : {message}");
    return 1;
}
