using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--runtime")
    throw new ArgumentException("Pass the directory containing the packaged managed assemblies.");
var directory = Path.GetFullPath(args[0]);
if (args.Length == 2)
{
    var major = 8;
    foreach (var assemblyPath in Directory.EnumerateFiles(directory, "OpenRA.*.dll"))
    {
        using var assemblyFile = File.OpenRead(assemblyPath);
        using var assembly = new PEReader(assemblyFile);
        var assemblyMetadata = assembly.GetMetadataReader();
        foreach (var reference in assemblyMetadata.AssemblyReferences.Select(assemblyMetadata.GetAssemblyReference))
            if (assemblyMetadata.GetString(reference.Name) is "System.Runtime" or "System.Private.CoreLib")
                major = Math.Max(major, reference.Version.Major);
    }
    Console.Write(JsonSerializer.Serialize(new { major }));
    return;
}
var common = Path.Combine(directory, "OpenRA.Mods.Common.dll");
using var file = File.OpenRead(common);
using var pe = new PEReader(file);
var metadata = pe.GetMetadataReader();
var resource = metadata.ManifestResources.Select(metadata.GetManifestResource)
    .Single(entry => metadata.GetString(entry.Name) == "OpenRA.Mods.Common.Saves.snapshot-schema-v1.json");
if (!resource.Implementation.IsNil || resource.Offset > int.MaxValue)
    throw new InvalidDataException("The trusted save schema must be an embedded assembly resource.");
var resourceDirectory = pe.PEHeaders.CorHeader!.ResourcesDirectory;
var block = pe.GetSectionData(resourceDirectory.RelativeVirtualAddress);
var blob = block.GetReader(checked((int)resource.Offset), checked(resourceDirectory.Size - (int)resource.Offset));
var size = blob.ReadInt32();
if (size <= 0 || size > 16 * 1024 * 1024 || size > blob.RemainingBytes)
    throw new InvalidDataException("Invalid embedded save schema size.");
var schema = blob.ReadBytes(size);
using var document = JsonDocument.Parse(schema);
var root = document.RootElement;
if (root.GetProperty("bodyHashFormat").GetInt32() != CallbackFingerprint.Format)
    throw new InvalidDataException("Unsupported saved callback fingerprint format.");

// Inspection never invokes game methods or creates game objects. Packaged game
// assemblies are isolated from the auditor and resolved from this directory only.
var context = new AssemblyLoadContext("save-schema-inspection", isCollectible: true);
var frameworkAssemblies = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
    .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
    .Where(path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
    .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
context.Resolving += (_, name) => ResolveAssembly(name);
Assembly ResolveAssembly(AssemblyName name)
{
    // Framework types must belong to the running inspector's framework. Other
    // dependencies (including Eluant) must come from the actual package.
    var path = Path.Combine(directory, name.Name + ".dll");
    if (frameworkAssemblies.Contains(name.Name))
        return AssemblyLoadContext.Default.LoadFromAssemblyName(name);
    if (File.Exists(path))
        return context.LoadFromAssemblyPath(path);
    throw new FileNotFoundException("A packaged save dependency is missing: " + name.Name, path);
}
Type Resolve(string name) => Type.GetType(name, ResolveAssembly, null, throwOnError: true)!;
void CheckConstruction(JsonElement entry, Type type)
{
    var actual = ResourceConstructionFingerprint.Describe(type);
    var expected = JsonNode.Parse(entry.GetProperty("construction").GetRawText());
    if (!JsonNode.DeepEquals(actual, expected))
        throw new InvalidDataException("The packaged resource construction differs from its schema: " + type);
}
var loaders = root.GetProperty("resourceLoading").EnumerateArray().ToArray();
if (!loaders.Select(entry => entry.GetProperty("runtimeType").GetString())
    .SequenceEqual(ResourceConstructionFingerprint.LoadingTypeNames))
    throw new InvalidDataException("The saved resource loading contract is incomplete.");
foreach (var loader in loaders)
    CheckConstruction(loader, Resolve(loader.GetProperty("runtimeType").GetString()!));
foreach (var type in root.GetProperty("resourceTypes").EnumerateArray())
{
    var runtimeType = Resolve(type.GetProperty("runtimeType").GetString()!);
    var actualFields = OpenRA.Mods.Common.Saves.SnapshotResourceFields.GetFields(runtimeType);
    var declaredFields = type.GetProperty("fields").EnumerateArray().ToArray();
    if (actualFields.Length != declaredFields.Length)
        throw new InvalidDataException("The packaged resource has added or obsolete binding fields: " + runtimeType);
    for (var index = 0; index < actualFields.Length; index++)
    {
        var field = actualFields[index];
        var declared = declaredFields[index];
        if (field.DeclaringType != Resolve(declared.GetProperty("declaringType").GetString()!) ||
            field.Name != declared.GetProperty("name").GetString() ||
            field.FieldType != Resolve(declared.GetProperty("type").GetString()!))
            throw new InvalidDataException("The packaged resource field path differs from its schema: " + runtimeType);
    }
    CheckConstruction(type, runtimeType);
}
foreach (var type in root.GetProperty("types").EnumerateArray())
{
    var runtimeType = Resolve(type.GetProperty("runtimeType").GetString()!);
    var mappedFields = new HashSet<FieldInfo>();
    foreach (var field in type.GetProperty("fields").EnumerateArray())
    {
        var declaringType = Resolve(field.GetProperty("declaringType").GetString()!);
        var member = declaringType.GetField(field.GetProperty("name").GetString()!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (member == null || !declaringType.IsAssignableFrom(runtimeType) ||
            member.FieldType != Resolve(field.GetProperty("type").GetString()!))
            throw new InvalidDataException("The packaged save field differs from its schema: " + field.GetProperty("id"));
        if (!mappedFields.Add(member))
            throw new InvalidDataException("The packaged save schema repeats a field: " + field.GetProperty("id"));
    }
    if (type.GetProperty("kind").GetString() is "object" or "struct" &&
        !mappedFields.SetEquals(SaveSchemaFields.Enumerate(runtimeType)))
        throw new InvalidDataException("The packaged type has unsaved or obsolete state fields: " + runtimeType);
}
foreach (var callback in root.GetProperty("callbacks").EnumerateArray())
{
    var declaringType = Resolve(callback.GetProperty("declaringType").GetString()!);
    var generic = callback.GetProperty("genericArguments").EnumerateArray().Select(value => Resolve(value.GetString()!)).ToArray();
    var parameters = callback.GetProperty("parameters").EnumerateArray().Select(value => Resolve(value.GetString()!)).ToArray();
    var returns = Resolve(callback.GetProperty("returnType").GetString()!);
    var method = declaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(member => member.Name == callback.GetProperty("name").GetString() && member.IsStatic == callback.GetProperty("isStatic").GetBoolean())
        .Where(member => member.GetGenericArguments().Length == generic.Length)
        .Select(member => generic.Length == 0 ? member : member.MakeGenericMethod(generic))
        .Single(member => member.ReturnType == returns && member.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters));
    if (CallbackFingerprint.Compute(method) != callback.GetProperty("bodyHash").GetString())
        throw new InvalidDataException("The packaged saved callback differs from its schema: " + callback.GetProperty("id") + "; expected=" + callback.GetProperty("bodyHash").GetString() + "; actual=" + CallbackFingerprint.Compute(method));
}
Console.Write(System.Text.Encoding.UTF8.GetString(schema));
context.Unload();
