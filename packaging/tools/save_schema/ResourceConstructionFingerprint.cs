using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

// Release-time metadata inspection only. No resource constructors, attribute
// constructors, loaders, or game methods are executed by this audit.
internal static class ResourceConstructionFingerprint
{
    const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static readonly string[] LoadingTypeNames =
    {
        "OpenRA.FieldLoader, OpenRA.Game",
        "OpenRA.ActorInfo, OpenRA.Game",
        "OpenRA.Ruleset, OpenRA.Game",
        "OpenRA.Graphics.SequenceSet, OpenRA.Game"
    };

    public static JsonObject Describe(Type resourceType)
    {
        var types = new HashSet<Type>();
        for (var current = resourceType; current != null && IsApplicationType(current); current = current.BaseType)
            AddType(current);

        var methods = types.SelectMany(type => type.GetConstructors(DeclaredMembers).Cast<MethodBase>()
                .Concat(type.GetMethods(DeclaredMembers)))
            .Where(method => !method.IsAbstract)
            .OrderBy(CallbackFingerprint.MemberName, StringComparer.Ordinal);
        var methodRecords = new JsonArray(methods.Select(method => (JsonNode)new JsonObject
        {
            ["member"] = CallbackFingerprint.MemberName(method),
            ["bodyHash"] = CallbackFingerprint.Compute(method)
        }).ToArray());
        var fieldRecords = new JsonArray();
        foreach (var field in types.SelectMany(type => type.GetFields(DeclaredMembers))
            .OrderBy(CallbackFingerprint.MemberName, StringComparer.Ordinal))
        {
            var attributes = field.GetCustomAttributesData().Where(attribute => IsLoaderAttribute(attribute.AttributeType))
                .OrderBy(attribute => CallbackFingerprint.TypeName(attribute.AttributeType), StringComparer.Ordinal)
                .Select(attribute => (JsonNode)new JsonObject
                {
                    ["constructor"] = CallbackFingerprint.MemberName(attribute.Constructor),
                    ["arguments"] = new JsonArray(attribute.ConstructorArguments.Select(DescribeArgument).ToArray()),
                    ["namedArguments"] = new JsonArray(attribute.NamedArguments.OrderBy(argument => argument.MemberName, StringComparer.Ordinal)
                        .Select(argument => (JsonNode)new JsonObject
                        {
                            ["member"] = argument.MemberName,
                            ["value"] = DescribeArgument(argument.TypedValue)
                        }).ToArray())
                }).ToArray();
            if (attributes.Length != 0)
                fieldRecords.Add(new JsonObject
                {
                    ["member"] = CallbackFingerprint.MemberName(field),
                    ["attributes"] = new JsonArray(attributes)
                });
        }

        return new JsonObject { ["methods"] = methodRecords, ["fieldAttributes"] = fieldRecords };

        void AddType(Type type)
        {
            if (!types.Add(type))
                return;
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                AddType(nested);
        }
    }

    static JsonNode DescribeArgument(CustomAttributeTypedArgument argument) => new JsonObject
    {
        ["type"] = CallbackFingerprint.TypeName(argument.ArgumentType),
        ["value"] = argument.Value switch
        {
            Type type => JsonValue.Create(CallbackFingerprint.TypeName(type)),
            IEnumerable<CustomAttributeTypedArgument> values => new JsonArray(values.Select(DescribeArgument).ToArray()),
            _ => JsonSerializer.SerializeToNode(argument.Value)
        }
    };

    static bool IsLoaderAttribute(Type type)
    {
        for (var current = type; current != null; current = current.BaseType)
            if (current.FullName == "OpenRA.FieldLoader+SerializeAttribute")
                return true;
        return false;
    }

    static bool IsApplicationType(Type type) => type.Assembly.GetName().Name is
        "OpenRA.Game" or "OpenRA.Mods.Common" or "OpenRA.Mods.Cnc" or "OpenRA.Mods.RA2";
}
