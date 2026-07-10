using System.Reflection;
using System.Reflection.Emit;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnit;
using Ca1063.Sample;
using Xunit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ReflectionAssembly = System.Reflection.Assembly;
using RuntimeType = System.Type;

namespace Ca1063.ArchitectureTests;

public sealed class DisposablePatternArchitectureTests
{
    private static readonly ReflectionAssembly SampleAssembly = typeof(ArticleBuffer).Assembly;

    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(SampleAssembly)
        .Build();

    [Fact]
    public void IDisposable_implementations_should_follow_CA1063_dispose_pattern()
    {
        IArchRule rule = Classes()
            .That()
            .AreAssignableTo(typeof(IDisposable))
            .Should()
            .FollowCustomCondition(new Ca1063DisposablePatternCondition(SampleAssembly))
            .Because("CA1063 requires IDisposable types to implement the dispose pattern correctly.");

        rule.Check(Architecture);
    }

    private sealed class Ca1063DisposablePatternCondition : ICondition<Class>
    {
        private readonly IReadOnlyDictionary<string, RuntimeType> _runtimeTypes;

        public Ca1063DisposablePatternCondition(params ReflectionAssembly[] assemblies)
        {
            _runtimeTypes = assemblies
                .SelectMany(assembly => assembly.GetTypes())
                .Where(type => type is { IsClass: true, FullName: not null })
                .ToDictionary(type => type.FullName!, StringComparer.Ordinal);
        }

        public string Description => "implement IDisposable correctly according to CA1063";

        public IEnumerable<ConditionResult> Check(IEnumerable<Class> objects, Architecture architecture)
        {
            foreach (Class @class in objects)
            {
                if (!_runtimeTypes.TryGetValue(@class.FullName, out RuntimeType? runtimeType))
                {
                    yield return new ConditionResult(
                        @class,
                        pass: false,
                        failDescription: $"could not resolve runtime type '{@class.FullName}'");
                    continue;
                }

                string[] violations = Ca1063DisposablePatternValidator
                    .GetViolations(runtimeType)
                    .ToArray();

                yield return violations.Length == 0
                    ? new ConditionResult(@class, pass: true)
                    : new ConditionResult(@class, pass: false, failDescription: string.Join("; ", violations));
            }
        }

        public bool CheckEmpty() => true;
    }

    private static class Ca1063DisposablePatternValidator
    {
        private static readonly MethodInfo SuppressFinalizeMethod =
            typeof(GC).GetMethod(nameof(GC.SuppressFinalize), [typeof(object)])
            ?? throw new MissingMethodException(typeof(GC).FullName, nameof(GC.SuppressFinalize));

        public static IEnumerable<string> GetViolations(RuntimeType type)
        {
            if (!typeof(IDisposable).IsAssignableFrom(type))
            {
                yield break;
            }

            MethodInfo? interfaceDispose = GetIDisposableImplementation(type);
            MethodInfo? declaredDispose = GetDeclaredDispose(type);
            MethodInfo? declaredDisposeBool = GetDeclaredDisposeBool(type);
            MethodInfo? declaredFinalizer = GetDeclaredFinalizer(type);

            bool ownsIDisposableImplementation = interfaceDispose?.DeclaringType == type;
            bool baseTypeIsDisposable = type.BaseType is not null && typeof(IDisposable).IsAssignableFrom(type.BaseType);
            bool declaresDisposablePatternPart =
                ownsIDisposableImplementation ||
                declaredDispose is not null ||
                declaredDisposeBool is not null ||
                declaredFinalizer is not null;

            if (!declaresDisposablePatternPart)
            {
                yield break;
            }

            if (baseTypeIsDisposable && ownsIDisposableImplementation)
            {
                yield return "reimplements IDisposable in a derived disposable type; override Dispose(bool) instead";
            }

            if (baseTypeIsDisposable && declaredFinalizer is not null)
            {
                yield return "declares a finalizer in a derived disposable type; put finalization logic in Dispose(bool) instead";
            }

            if (ownsIDisposableImplementation)
            {
                foreach (string violation in ValidateDisposeMethod(type, interfaceDispose!, declaredDisposeBool))
                {
                    yield return violation;
                }
            }

            if (declaredDisposeBool is not null)
            {
                foreach (string violation in ValidateDisposeBoolMethod(type, declaredDisposeBool))
                {
                    yield return violation;
                }
            }
            else if (ownsIDisposableImplementation && !type.IsSealed)
            {
                yield return "unsealed IDisposable type must declare protected virtual void Dispose(bool disposing)";
            }

            if (declaredFinalizer is not null)
            {
                if (declaredDisposeBool is null)
                {
                    yield return "finalizer must delegate cleanup to Dispose(false), but Dispose(bool) is missing";
                }
                else if (!CallsDisposeBoolWithArgument(declaredFinalizer, declaredDisposeBool, expectedArgument: false))
                {
                    yield return "finalizer must call Dispose(false)";
                }
            }
        }

        private static IEnumerable<string> ValidateDisposeMethod(
            RuntimeType type,
            MethodInfo dispose,
            MethodInfo? disposeBool)
        {
            if (dispose.Name != nameof(IDisposable.Dispose))
            {
                yield return "Dispose() implementation must be named Dispose and be public, not explicit";
            }

            if (!dispose.IsPublic)
            {
                yield return "Dispose() must be public";
            }

            if (dispose.ReturnType != typeof(void) || dispose.GetParameters().Length != 0)
            {
                yield return "Dispose() must have signature public void Dispose()";
            }

            if (dispose.IsVirtual && !dispose.IsFinal)
            {
                yield return "Dispose() must not be virtual; seal overrides or use a non-virtual public method";
            }

            if (disposeBool is not null && !CallsDisposeBoolWithArgument(dispose, disposeBool, expectedArgument: true))
            {
                yield return "Dispose() must call Dispose(true)";
            }

            if (!type.IsSealed && disposeBool is null)
            {
                yield return "Dispose() cannot delegate to Dispose(true) because Dispose(bool) is missing";
            }

            if (!CallsMethod(dispose, SuppressFinalizeMethod))
            {
                yield return "Dispose() must call GC.SuppressFinalize(this)";
            }
        }

        private static IEnumerable<string> ValidateDisposeBoolMethod(RuntimeType type, MethodInfo disposeBool)
        {
            ParameterInfo[] parameters = disposeBool.GetParameters();

            if (disposeBool.ReturnType != typeof(void) ||
                parameters.Length != 1 ||
                parameters[0].ParameterType != typeof(bool))
            {
                yield return "Dispose(bool) must have signature void Dispose(bool disposing)";
            }

            if (type.IsSealed)
            {
                yield break;
            }

            if (!disposeBool.IsFamily)
            {
                yield return "Dispose(bool) must be protected";
            }

            if (!disposeBool.IsVirtual)
            {
                yield return "Dispose(bool) must be virtual";
            }

            if (disposeBool.IsFinal)
            {
                yield return "Dispose(bool) must be unsealed";
            }
        }

        private static MethodInfo? GetIDisposableImplementation(RuntimeType type)
        {
            try
            {
                InterfaceMapping interfaceMap = type.GetInterfaceMap(typeof(IDisposable));
                return interfaceMap.TargetMethods.SingleOrDefault();
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static MethodInfo? GetDeclaredDispose(RuntimeType type)
        {
            return type
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .SingleOrDefault(method =>
                    method.Name == nameof(IDisposable.Dispose) &&
                    method.ReturnType == typeof(void) &&
                    method.GetParameters().Length == 0);
        }

        private static MethodInfo? GetDeclaredDisposeBool(RuntimeType type)
        {
            return type
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .SingleOrDefault(method =>
                    method.Name == nameof(IDisposable.Dispose) &&
                    method.ReturnType == typeof(void) &&
                    method.GetParameters() is [{ ParameterType: var parameterType }] &&
                    parameterType == typeof(bool));
        }

        private static MethodInfo? GetDeclaredFinalizer(RuntimeType type)
        {
            return type
                .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .SingleOrDefault(method =>
                    method.Name == "Finalize" &&
                    method.ReturnType == typeof(void) &&
                    method.GetParameters().Length == 0);
        }

        private static bool CallsDisposeBoolWithArgument(MethodInfo method, MethodInfo disposeBool, bool expectedArgument)
        {
            IReadOnlyList<IlInstruction> instructions = IlReader.Read(method);

            for (int index = 0; index < instructions.Count; index++)
            {
                IlInstruction instruction = instructions[index];

                if (!IsCall(instruction.OpCode) || !IsSameMethod(instruction.Operand, disposeBool))
                {
                    continue;
                }

                if (index > 0 && IsBooleanConstant(instructions[index - 1], expectedArgument))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool CallsMethod(MethodInfo method, MethodInfo expectedMethod)
        {
            return IlReader
                .Read(method)
                .Any(instruction => IsCall(instruction.OpCode) && IsSameMethod(instruction.Operand, expectedMethod));
        }

        private static bool IsCall(OpCode opCode)
        {
            return opCode == OpCodes.Call || opCode == OpCodes.Callvirt;
        }

        private static bool IsSameMethod(object? operand, MethodInfo expectedMethod)
        {
            if (operand is not MethodInfo actualMethod)
            {
                return false;
            }

            return actualMethod.Module == expectedMethod.Module &&
                actualMethod.MetadataToken == expectedMethod.MetadataToken;
        }

        private static bool IsBooleanConstant(IlInstruction instruction, bool expectedValue)
        {
            return instruction.OpCode == (expectedValue ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0) ||
                instruction.Operand is int intValue && intValue == (expectedValue ? 1 : 0) ||
                instruction.Operand is sbyte sbyteValue && sbyteValue == (expectedValue ? 1 : 0);
        }
    }

    private readonly record struct IlInstruction(OpCode OpCode, object? Operand);

    private static class IlReader
    {
        private static readonly OpCode[] SingleByteOpCodes = new OpCode[0x100];
        private static readonly OpCode[] MultiByteOpCodes = new OpCode[0x100];

        static IlReader()
        {
            foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is not OpCode opCode)
                {
                    continue;
                }

                ushort value = (ushort)opCode.Value;
                if (value < 0x100)
                {
                    SingleByteOpCodes[value] = opCode;
                }
                else if ((value & 0xff00) == 0xfe00)
                {
                    MultiByteOpCodes[value & 0xff] = opCode;
                }
            }
        }

        public static IReadOnlyList<IlInstruction> Read(MethodInfo method)
        {
            byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
            var instructions = new List<IlInstruction>();
            Module module = method.Module;
            int offset = 0;

            while (offset < il.Length)
            {
                OpCode opCode = ReadOpCode(il, ref offset);
                object? operand = ReadOperand(il, module, opCode.OperandType, ref offset);

                instructions.Add(new IlInstruction(opCode, operand));
            }

            return instructions;
        }

        private static OpCode ReadOpCode(byte[] il, ref int offset)
        {
            byte value = il[offset++];

            if (value != 0xfe)
            {
                return SingleByteOpCodes[value];
            }

            return MultiByteOpCodes[il[offset++]];
        }

        private static object? ReadOperand(byte[] il, Module module, OperandType operandType, ref int offset)
        {
            switch (operandType)
            {
                case OperandType.InlineNone:
                    return null;

                case OperandType.ShortInlineI:
                    return (sbyte)il[offset++];

                case OperandType.InlineI:
                    offset += 4;
                    return BitConverter.ToInt32(il, offset - 4);

                case OperandType.InlineI8:
                    offset += 8;
                    return BitConverter.ToInt64(il, offset - 8);

                case OperandType.ShortInlineR:
                    offset += 4;
                    return BitConverter.ToSingle(il, offset - 4);

                case OperandType.InlineR:
                    offset += 8;
                    return BitConverter.ToDouble(il, offset - 8);

                case OperandType.ShortInlineBrTarget:
                    return (sbyte)il[offset++];

                case OperandType.InlineBrTarget:
                    offset += 4;
                    return BitConverter.ToInt32(il, offset - 4);

                case OperandType.InlineSwitch:
                    int count = BitConverter.ToInt32(il, offset);
                    offset += 4 + (count * 4);
                    return count;

                case OperandType.InlineString:
                    offset += 4;
                    return null;

                case OperandType.InlineSig:
                    offset += 4;
                    return null;

                case OperandType.InlineField:
                    offset += 4;
                    return null;

                case OperandType.InlineType:
                    offset += 4;
                    return null;

                case OperandType.InlineTok:
                    offset += 4;
                    return null;

                case OperandType.InlineMethod:
                    int token = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    return module.ResolveMethod(token);

                case OperandType.InlineVar:
                    offset += 2;
                    return null;

                case OperandType.ShortInlineVar:
                    offset += 1;
                    return null;

                default:
                    throw new NotSupportedException($"Unsupported IL operand type '{operandType}'.");
            }
        }
    }
}
