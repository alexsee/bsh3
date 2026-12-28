// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace BSH.Test.Helpers;

/// <summary>
/// Finds methods that no code in the given assemblies calls. The compiler only reports unused private members.
/// </summary>
internal sealed class UnusedMethodFinder
{
    private static readonly Dictionary<ushort, OpCode> OpCodesByValue = typeof(OpCodes).GetFields()
        .Select(field => (OpCode)field.GetValue(null))
        .ToDictionary(code => (ushort)code.Value);

    private readonly HashSet<string> declared = [];
    private readonly HashSet<string> called = [];

    public static string[] Find(IEnumerable<string> assemblyFiles)
    {
        var finder = new UnusedMethodFinder();
        foreach (var file in assemblyFiles)
        {
            finder.ReadAssembly(file);
        }

        return finder.declared.Except(finder.called).Order().ToArray();
    }

    private void ReadAssembly(string file)
    {
        using var executable = new PEReader(File.OpenRead(file));
        var metadata = executable.GetMetadataReader();
        foreach (var typeHandle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(typeHandle);
            var isIgnored = IsInterface(type) || IsGenerated(metadata, typeHandle);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = metadata.GetMethodDefinition(methodHandle);
                if (!isIgnored && !IsCalledByTheRuntime(metadata, method))
                {
                    declared.Add(GetName(metadata, methodHandle));
                }

                if (method.RelativeVirtualAddress != 0)
                {
                    // A method that only calls itself is still unused.
                    called.UnionWith(ReadCalls(metadata, executable.GetMethodBody(method.RelativeVirtualAddress))
                        .Where(call => call != methodHandle)
                        .Select(call => GetName(metadata, call)));
                }
            }
        }
    }

    private static bool IsInterface(TypeDefinition type) => type.Attributes.HasFlag(TypeAttributes.Interface);

    private static bool IsCalledByTheRuntime(MetadataReader metadata, MethodDefinition method)
    {
        // Properties can be used by a binding. Virtual methods are called through their base type or interface.
        const MethodAttributes external = MethodAttributes.Virtual | MethodAttributes.SpecialName | MethodAttributes.PinvokeImpl;
        return (method.Attributes & external) != 0
            || metadata.GetString(method.Name) is "Main"
            || HasGeneratedAttribute(metadata, method.GetCustomAttributes());
    }

    private static bool IsGenerated(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        for (; !handle.IsNil; handle = metadata.GetTypeDefinition(handle).GetDeclaringType())
        {
            if (HasGeneratedAttribute(metadata, metadata.GetTypeDefinition(handle).GetCustomAttributes()))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasGeneratedAttribute(MetadataReader metadata, CustomAttributeHandleCollection attributes) =>
        attributes
            .Select(attribute => metadata.GetCustomAttribute(attribute).Constructor)
            .Where(constructor => constructor.Kind == HandleKind.MemberReference)
            .Select(constructor => GetTypeName(metadata, metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent))
            .Any(name => name is "System.Runtime.CompilerServices.CompilerGeneratedAttribute"
                or "System.CodeDom.Compiler.GeneratedCodeAttribute");

    private static IEnumerable<EntityHandle> ReadCalls(MetadataReader metadata, MethodBodyBlock body)
    {
        var calls = new List<EntityHandle>();
        var code = body.GetILReader();
        while (code.RemainingBytes > 0)
        {
            ushort value = code.ReadByte();
            if (value == 0xFE)
            {
                value = (ushort)((value << 8) | code.ReadByte());
            }

            switch (OpCodesByValue[value].OperandType)
            {
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                    calls.Add(MetadataTokens.EntityHandle(code.ReadInt32()));
                    break;

                case OperandType.InlineSwitch:
                    var targets = code.ReadInt32();
                    code.Offset += targets * sizeof(int);
                    break;

                case OperandType.InlineNone:
                    break;

                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    code.Offset += sizeof(byte);
                    break;

                case OperandType.InlineVar:
                    code.Offset += sizeof(short);
                    break;

                case OperandType.InlineI8:
                case OperandType.InlineR:
                    code.Offset += sizeof(long);
                    break;

                default:
                    code.Offset += sizeof(int);
                    break;
            }
        }

        return calls;
    }

    private static string GetName(MetadataReader metadata, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.MethodSpecification:
                return GetName(metadata, metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method);

            case HandleKind.MethodDefinition:
                var method = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
                return GetTypeName(metadata, method.GetDeclaringType()) + "." + metadata.GetString(method.Name);

            case HandleKind.MemberReference:
                var member = metadata.GetMemberReference((MemberReferenceHandle)handle);
                return GetTypeName(metadata, member.Parent) + "." + metadata.GetString(member.Name);

            default:
                return "";
        }
    }

    private static string GetTypeName(MetadataReader metadata, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                var definition = metadata.GetTypeDefinition((TypeDefinitionHandle)handle);
                return GetTypeName(metadata, definition.GetDeclaringType(), definition.Namespace, definition.Name);

            case HandleKind.TypeReference:
                var reference = metadata.GetTypeReference((TypeReferenceHandle)handle);
                var declaringType = reference.ResolutionScope.Kind == HandleKind.TypeReference ? reference.ResolutionScope : default;
                return GetTypeName(metadata, declaringType, reference.Namespace, reference.Name);

            case HandleKind.TypeSpecification:
                // A generic type such as List<T> starts with two markers before the type itself.
                var signature = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                {
                    return "";
                }

                signature.ReadByte();
                return GetTypeName(metadata, signature.ReadTypeHandle());

            default:
                return "";
        }
    }

    private static string GetTypeName(MetadataReader metadata, EntityHandle declaringType, StringHandle @namespace, StringHandle name) =>
        declaringType.IsNil
            ? metadata.GetString(@namespace) + "." + metadata.GetString(name)
            : GetTypeName(metadata, declaringType) + "." + metadata.GetString(name);
}
