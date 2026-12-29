using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Build-time inspection only. Mobile runtimes do not expose IL method bodies.
internal static class CallbackFingerprint
{
    public const int Format = 1;
    static readonly Dictionary<short, OpCode> Opcodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opcode => opcode.Value);

    public static string TypeName(Type type)
    {
        if (type.IsGenericParameter)
            return (type.DeclaringMethod == null ? "!" : "!!") + type.GenericParameterPosition;
        if (type.HasElementType)
        {
            var suffix = type.IsByRef ? "&" : type.IsPointer ? "*" :
                type.IsSZArray ? "[]" : "[" + new string(',', type.GetArrayRank() - 1) + ":]";
            return TypeName(type.GetElementType()!) + suffix;
        }

        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var name = definition.Assembly.GetName().Name + "/" + definition.FullName;
        return type.IsGenericType ? name + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">" : name;
    }

    public static string MemberName(MemberInfo member) => member switch
    {
        Type type => TypeName(type),
        FieldInfo field => TypeName(field.DeclaringType!) + "::" + field.Name + ":" + TypeName(field.FieldType),
        MethodBase method => TypeName(method.DeclaringType!) + "::" + method.Name +
            "<" + string.Join(",", (method is MethodInfo generic ? generic.GetGenericArguments() : Type.EmptyTypes).Select(TypeName)) + ">(" +
            string.Join(",", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType))) + ")" +
            (method is MethodInfo info ? TypeName(info.ReturnType) : "") + "/" + method.CallingConvention,
        _ => throw new InvalidDataException("Unsupported callback metadata reference.")
    };

    public static string Compute(MethodBase method) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Describe(method)))).ToLowerInvariant();

    public static string Describe(MethodBase method)
    {
        var body = method.GetMethodBody() ?? throw new InvalidDataException("Saved callback has no managed body: " + method);
        var bytes = body.GetILAsByteArray() ?? throw new InvalidDataException("Saved callback has no IL: " + method);
        var output = new StringBuilder();
        output.Append(MemberName(method)).Append('\n');
        output.Append(body.InitLocals.ToString()).Append('\n');
        foreach (var local in body.LocalVariables)
            output.Append(TypeName(local.LocalType) + "/" + local.IsPinned).Append('\n');
        var typeArguments = method.DeclaringType!.GetGenericArguments();
        var methodArguments = method is MethodInfo genericMethod ? genericMethod.GetGenericArguments() : Type.EmptyTypes;
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        while (reader.BaseStream.Position < bytes.Length)
        {
            var offset = reader.BaseStream.Position;
            short key = reader.ReadByte();
            if (key == 0xfe)
                key = unchecked((short)(0xfe00 | reader.ReadByte()));
            if (!Opcodes.TryGetValue(key, out var opcode))
                throw new InvalidDataException("Unknown saved callback opcode.");
            output.Append(offset).Append(':').Append(opcode.Name).Append(' ');
            switch (opcode.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: output.Append(reader.ReadByte()); break;
                case OperandType.InlineVar: output.Append(reader.ReadUInt16()); break;
                case OperandType.ShortInlineBrTarget:
                    var shortDelta = reader.ReadSByte();
                    output.Append(reader.BaseStream.Position + shortDelta);
                    break;
                case OperandType.InlineBrTarget:
                    var delta = reader.ReadInt32();
                    output.Append(reader.BaseStream.Position + delta);
                    break;
                case OperandType.InlineI:
                case OperandType.ShortInlineR: output.Append(reader.ReadUInt32()); break;
                case OperandType.InlineI8:
                case OperandType.InlineR: output.Append(reader.ReadUInt64()); break;
                case OperandType.InlineString:
                    output.Append(JsonSerializer.Serialize(method.Module.ResolveString(reader.ReadInt32())));
                    break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    output.Append(MemberName(method.Module.ResolveMember(reader.ReadInt32(), typeArguments, methodArguments)!));
                    break;
                case OperandType.InlineSwitch:
                    var count = reader.ReadInt32();
                    if (count < 0 || count > (bytes.Length - reader.BaseStream.Position) / 4)
                        throw new InvalidDataException("Invalid saved callback switch.");
                    var end = reader.BaseStream.Position + count * 4L;
                    for (var index = 0; index < count; index++)
                        output.Append(end + reader.ReadInt32()).Append(',');
                    break;
                default:
                    throw new InvalidDataException("Unsupported saved callback operand: " + opcode.OperandType);
            }
            output.Append('\n');
        }
        foreach (var clause in body.ExceptionHandlingClauses)
            output.Append(string.Join("/", clause.Flags, clause.TryOffset, clause.TryLength,
                clause.HandlerOffset, clause.HandlerLength,
                clause.Flags == ExceptionHandlingClauseOptions.Filter ? clause.FilterOffset : -1,
                clause.Flags == ExceptionHandlingClauseOptions.Clause ? TypeName(clause.CatchType!) : "")).Append('\n');
        return output.ToString();
    }
}
