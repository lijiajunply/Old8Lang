using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void WriteUnionOverrides(CSharpSourceWriter writer, ClassDecl decl)
    {
        var syntax = decl.Node.Syntax;
        var tags = syntax.UnionTags;
        var maxArity = tags.Count == 0 ? 0 : tags.Max(tag => tag.Fields.Count);
        var tagField = UnionFieldCSharpName(decl, UnionRuntimeSyntax.TagFieldName);
        var genericParams = syntax.GenericParameters?.Select(parameter => parameter.Name).ToArray() ?? [];
        var identity = "global::Old8Lang.Execution.UnionRuntime.CreateDeclarationIdentity(" +
                       $"{PositionExpression(syntax.Position)}, {CSharpLiteralEncoder.String(decl.Name)}).ToString()!";
        writer.WriteLine($"private string[] __unionTypeArgs = global::System.Array.Empty<string>();");
        writer.WriteLine("public override bool IsUnionInstance => true;");
        writer.WriteLine($"public override string? UnionTypeName => {CSharpLiteralEncoder.String(decl.Name)};");
        writer.WriteLine($"public override string? UnionTagName => {tagField} as string;");
        var payloadFields = string.Join(", ", Enumerable.Range(0, maxArity)
            .Select(index => UnionFieldCSharpName(decl, UnionRuntimeSyntax.ArgFieldName(index))));
        writer.WriteLine($"public override global::System.Collections.Generic.IReadOnlyList<object?>? UnionPayload => " +
                         $"new object?[] {{ {payloadFields} }};");
        writer.WriteLine("public override string[] UnionTypeArguments => __unionTypeArgs;");
        writer.WriteLine(
            $"public override string[] UnionGenericParameters => new string[] {{ {string.Join(", ", genericParams.Select(CSharpLiteralEncoder.String))} }};");
        writer.WriteLine($"public override string? UnionDeclarationIdentity => {identity};");
        writer.WriteLine("public override void SetUnionTypeArguments(string[] typeArguments) => __unionTypeArgs = typeArguments;");
        var tagMetadata = string.Join(", ", tags.Select(tag =>
        {
            var fields = string.Join(", ", tag.Fields.Select(field =>
                $"({CSharpLiteralEncoder.String(field.Name)}, {CSharpLiteralEncoder.String(field.Type)})"));
            return $"({CSharpLiteralEncoder.String(tag.Name)}, " +
                   $"new (string Name, string Type)[] {{ {fields} }})";
        }));
        writer.WriteLine(
            "public override global::System.Collections.Generic.IReadOnlyList<(string Name, " +
            "global::System.Collections.Generic.IReadOnlyList<(string Name, string Type)> Fields)> UnionTags => " +
            "new (string Name, global::System.Collections.Generic.IReadOnlyList<(string Name, string Type)> Fields)[] " +
            $"{{ {tagMetadata} }};");
        writer.WriteLine("public override global::Old8Lang.Runtime.IlSupport.IlClassInstance CreateUnionFromTemplate(" +
                         "string tagName, global::System.Collections.Generic.IReadOnlyList<object?> payload)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"var clone = new {decl.CSharpName}();");
        writer.WriteLine("clone.__module = __module;");
        writer.WriteLine("clone.__unionTypeArgs = __unionTypeArgs;");
        writer.WriteLine("clone.__initFields();");
        writer.WriteLine($"clone.{tagField} = tagName;");
        for (var index = 0; index < maxArity; index++)
        {
            var field = UnionFieldCSharpName(decl, UnionRuntimeSyntax.ArgFieldName(index));
            writer.WriteLine($"clone.{field} = payload.Count > {index} ? payload[{index}] : null;");
        }

        writer.WriteLine("return clone;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("public override bool Equals(object? obj) =>");
        writer.WriteLine($"    obj is {decl.CSharpName} other && " +
                         "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.UnionEquals(this, other);");
        writer.WriteLine("public override int GetHashCode() => " +
                         "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.UnionHash(this);");
        writer.WriteLine("public override string ToString() => " +
                         "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.UnionToString(this);");
    }

    private static string UnionFieldCSharpName(ClassDecl decl, string fieldName)
    {
        var backingName = PropertyRuntime.BackingFieldName(fieldName);
        var field = decl.Fields.FirstOrDefault(candidate => candidate.Name == backingName);
        return field?.CSharpName ?? CSharpIdentifierEscaper.Escape("__f_" + backingName);
    }

    private string EmitUnionTagSpecs(ClassDecl decl)
    {
        var tags = decl.Node.Syntax.UnionTags;
        var specs = tags.Select(tag =>
        {
            var parts = new List<string> { CSharpLiteralEncoder.String(tag.Name) };
            foreach (var field in tag.Fields)
            {
                parts.Add(CSharpLiteralEncoder.String(field.Name));
                parts.Add(CSharpLiteralEncoder.String(field.Type));
            }

            return "new string[] { " + string.Join(", ", parts) + " }";
        });
        return "new string[][] { " + string.Join(", ", specs) + " }";
    }

    private static bool IsUnionTag(ClassDecl decl, string name) =>
        decl.Node.Syntax.UnionTags.Any(tag => string.Equals(tag.Name, name, StringComparison.Ordinal));

    private static string EmitGenericParameterArray(ClassDecl decl)
    {
        var parameters = decl.Node.Syntax.GenericParameters;
        if (parameters is not { Count: > 0 }) return "global::System.Array.Empty<string>()";
        return "new string[] { " + string.Join(", ", parameters.Select(parameter =>
            CSharpLiteralEncoder.String(parameter.Name))) + " }";
    }

    private string EmitUnionTypeArgumentsExpression(ClassDecl decl, IReadOnlyList<string>? typeArguments)
    {
        var typeArgsArray = typeArguments is { Count: > 0 }
            ? "new string[] { " + string.Join(", ", typeArguments.Select(CSharpLiteralEncoder.String)) + " }"
            : "global::System.Array.Empty<string>()";
        var genericParameters = decl.Node.Syntax.GenericParameters;
        if (!_inInstanceMethod || genericParameters is not { Count: > 0 } || typeArguments is not { Count: > 0 })
        {
            return typeArgsArray;
        }

        if (!typeArguments.Any(argument => genericParameters.Any(parameter =>
                string.Equals(parameter.Name, argument, StringComparison.Ordinal))))
        {
            return typeArgsArray;
        }

        return "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.ResolveTypeArguments(" +
               $"this, {typeArgsArray}, {EmitGenericParameterArray(decl)})";
    }

    private string EmitUnionFactoryCall(
        ClassDecl decl,
        string tagName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        IReadOnlyList<string>? typeArguments,
        SourcePosition position)
    {
        var syntax = decl.Node.Syntax;
        var tag = syntax.UnionTags.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, tagName, StringComparison.Ordinal));
        var fieldNames = tag?.Fields.Select(field => CSharpLiteralEncoder.String(field.Name)).ToArray() ?? [];
        var fieldTypes = tag?.Fields.Select(field => CSharpLiteralEncoder.String(field.Type)).ToArray() ?? [];
        var typeArgsArray = EmitUnionTypeArgumentsExpression(decl, typeArguments);
        var method = decl.Methods.FirstOrDefault(candidate => candidate.IsStatic && candidate.Name == tagName)
                     ?? throw new CompilerException($"union 标签 '{decl.Name}.{tagName}' 缺少静态工厂", position);
        var callExpression = EmitCallArguments(arguments, namedArguments, position);
        return "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.InvokeFactory(" +
               $"{CSharpLiteralEncoder.String(decl.Name)}, {CSharpLiteralEncoder.String(tagName)}, " +
               $"new string[] {{ {string.Join(", ", fieldNames)} }}, " +
               $"new string[] {{ {string.Join(", ", fieldTypes)} }}, " +
               $"{EmitGenericParameterArray(decl)}, {typeArgsArray}, {callExpression}, " +
               $"__call => {_globalPrefix}{method.CSharpMethodName}(__call), " +
               $"{PositionExpression(position)})";
    }

    private string EmitUnionConstructorCall(
        ClassDecl decl,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        IReadOnlyList<string>? typeArguments,
        SourcePosition position)
    {
        var typeArgsArray = EmitUnionTypeArgumentsExpression(decl, typeArguments);
        var callExpression = EmitCallArguments(arguments, namedArguments, position);
        return "global::Old8Lang.Runtime.IlSupport.IlUnionIntrinsics.InvokeConstructor(" +
               $"{CSharpLiteralEncoder.String(decl.Name)}, {EmitUnionTagSpecs(decl)}, " +
               $"{EmitGenericParameterArray(decl)}, {typeArgsArray}, {callExpression}, " +
               $"__call => {_globalPrefix}{decl.FactoryName}(__call), " +
               $"{PositionExpression(position)})";
    }

    private bool TryResolveNamedClass(LangId id, out ClassDecl classDecl, out ImportedModuleSymbol? symbol)
    {
        classDecl = null!;
        symbol = null;
        if (FindLocal(id.IdName) is not null || _plan.TopLevel.ContainsKey(id.IdName)) return false;
        if (_imports.Classes.TryGetValue(id.IdName, out var importedSymbol))
        {
            symbol = importedSymbol;
            var imported = _classOrder.FirstOrDefault(candidate =>
                string.Equals(candidate.ModulePrefix, importedSymbol.ModulePrefix, StringComparison.Ordinal) &&
                string.Equals(candidate.Name, importedSymbol.Name, StringComparison.Ordinal));
            if (imported is not null && (imported.IsClass || imported.IsMixin))
            {
                classDecl = imported;
                return true;
            }
        }

        if (_classes.TryGetValue(id.IdName, out var local) && (local.IsClass || local.IsMixin) &&
            !local.IsExternal)
        {
            classDecl = local;
            return true;
        }

        return false;
    }

    private bool TryFindImportedClass(ImportedModuleRef moduleRef, string name, out ClassDecl classDecl)
    {
        var found = _classOrder.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, moduleRef.ModulePrefix, StringComparison.Ordinal) &&
            string.Equals(candidate.Name, name, StringComparison.Ordinal) &&
            (candidate.IsClass || candidate.IsMixin));
        if (found is not null)
        {
            classDecl = found;
            return true;
        }

        classDecl = null!;
        return false;
    }

    private bool TryResolveStaticClassReceiver(LangExpression? expression,
        out ClassDecl classDecl, out IReadOnlyList<string>? typeArguments)
    {
        if (expression is LangId id && TryResolveNamedClass(id, out classDecl, out _))
        {
            typeArguments = null;
            return true;
        }

        if (expression is GenericInstanceExpression { IsFunctionCall: false, BaseExpression: LangId genericId } generic &&
            TryResolveNamedClass(genericId, out classDecl, out _))
        {
            typeArguments = generic.TypeArguments;
            return true;
        }

        if (expression is Operation
            {
                Opera: LangTokenType.Dot,
                Left: LangId moduleAliasId,
                Right: var right
            } &&
            FindLocal(moduleAliasId.IdName) is null &&
            !_plan.TopLevel.ContainsKey(moduleAliasId.IdName) &&
            _imports.ModuleAliases.TryGetValue(moduleAliasId.IdName, out var moduleRef))
        {
            if (right is LangId member && TryFindImportedClass(moduleRef, member.IdName, out classDecl))
            {
                typeArguments = null;
                return true;
            }

            if (right is GenericInstanceExpression
                {
                    IsFunctionCall: false,
                    BaseExpression: LangId genericMember
                } genericMemberExpr &&
                TryFindImportedClass(moduleRef, genericMember.IdName, out classDecl))
            {
                typeArguments = genericMemberExpr.TypeArguments;
                return true;
            }
        }

        classDecl = null!;
        typeArguments = null;
        return false;
    }
}
