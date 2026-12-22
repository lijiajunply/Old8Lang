using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Verification;

namespace Old8Lang.Compiler.Roslyn;

/// <summary>从 Roslyn Portable PDB 序列点回填 IlDebugMap，供 --disasm 穿插 .old8 源码行。</summary>
internal static class RoslynDebugLocations
{
    public static void Populate(IlDebugMap debugMap, byte[]? pdbBytes, Assembly assembly,
        BlockStatement program, string path)
    {
        if (pdbBytes is null || pdbBytes.Length == 0) return;
        var columns = new Dictionary<(string File, int Line), int>();
        CollectStatementPositions(program, path, columns);
        if (columns.Count == 0) return;

        try
        {
            using var stream = new MemoryStream(pdbBytes, writable: false);
            using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
            var reader = provider.GetMetadataReader();
            var module = assembly.ManifestModule;
            foreach (var handle in reader.MethodDebugInformation)
            {
                MethodDefinitionHandle definitionHandle;
                try
                {
                    definitionHandle = handle.ToDefinitionHandle();
                }
                catch (BadImageFormatException)
                {
                    continue;
                }

                var methodToken = MetadataTokens.GetToken(definitionHandle);
                MethodBase? method;
                try
                {
                    method = module.ResolveMethod(methodToken);
                }
                catch (Exception exception) when (exception is ArgumentException or BadImageFormatException
                                                      or MissingMethodException or NotSupportedException)
                {
                    continue;
                }

                if (method is null) continue;
                var info = reader.GetMethodDebugInformation(handle);
                foreach (var point in info.GetSequencePoints())
                {
                    if (point.IsHidden || point.StartLine <= 0) continue;
                    var document = reader.GetDocument(point.Document);
                    var file = reader.GetString(document.Name);
                    if (!columns.TryGetValue((file, point.StartLine), out var column))
                    {
                        continue;
                    }

                    debugMap.AddMethodLocation(method, point.Offset,
                        new SourcePosition(point.StartLine, column, file));
                }
            }
        }
        catch (Exception exception) when (exception is BadImageFormatException or IOException
                                              or NotSupportedException or InvalidOperationException)
        {
            // PDB 解析失败只影响源码行注释，不影响编译执行。
        }
    }

    private static void CollectStatementPositions(OldStatement statement, string fallbackPath,
        Dictionary<(string File, int Line), int> columns)
    {
        Add(statement.Position);
        switch (statement)
        {
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectStatementPositions(child, fallbackPath, columns);
                break;
            case FuncInit func:
                CollectStatementPositions(func.Body, fallbackPath, columns);
                break;
            case AsyncFuncInit asyncFunc:
                CollectStatementPositions(asyncFunc.Body, fallbackPath, columns);
                break;
            case ClassInit classInit:
                CollectStatementPositions(classInit.Body, fallbackPath, columns);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                    CollectStatementPositions(child.Block, fallbackPath, columns);
                if (ifStatement.ElseBlock is not null)
                    CollectStatementPositions(ifStatement.ElseBlock, fallbackPath, columns);
                break;
            case WhileStatement whileStatement:
                CollectStatementPositions(whileStatement.Block, fallbackPath, columns);
                break;
            case ForStatement forStatement:
                CollectStatementPositions(forStatement.Block, fallbackPath, columns);
                break;
            case ForInStatement forIn:
                CollectStatementPositions(forIn.Body, fallbackPath, columns);
                break;
            case AsyncForInStatement asyncFor:
                CollectStatementPositions(asyncFor.Body, fallbackPath, columns);
                break;
            case TryStatement tryStatement:
                CollectStatementPositions(tryStatement.TryBlock, fallbackPath, columns);
                foreach (var clause in tryStatement.CatchClauses)
                    CollectStatementPositions(clause.Body, fallbackPath, columns);
                if (tryStatement.ElseBlock is not null)
                    CollectStatementPositions(tryStatement.ElseBlock, fallbackPath, columns);
                if (tryStatement.FinallyBlock is not null)
                    CollectStatementPositions(tryStatement.FinallyBlock, fallbackPath, columns);
                break;
            case SwitchStatement switchStatement:
                foreach (var switchCase in switchStatement.SwitchCaseList)
                    CollectStatementPositions(switchCase.BlockStatement, fallbackPath, columns);
                if (switchStatement.DefaultBlockStatement is not null)
                    CollectStatementPositions(switchStatement.DefaultBlockStatement, fallbackPath, columns);
                break;
            case SelectStatement selectStatement:
                foreach (var selectCase in selectStatement.Cases)
                    CollectStatementPositions(selectCase.BlockStatement, fallbackPath, columns);
                if (selectStatement.DefaultCase is not null)
                    CollectStatementPositions(selectStatement.DefaultCase, fallbackPath, columns);
                break;
            case UsingStatement usingStatement:
                CollectStatementPositions(usingStatement.BlockStatement, fallbackPath, columns);
                break;
            case DeferStatement deferStatement:
                CollectStatementPositions(deferStatement.Statement, fallbackPath, columns);
                break;
        }

        void Add(SourcePosition position)
        {
            if (position.Line <= 0) return;
            var file = string.IsNullOrEmpty(position.FileName) ? fallbackPath : position.FileName;
            columns.TryAdd((file, position.Line), Math.Max(0, position.Column));
        }
    }
}
