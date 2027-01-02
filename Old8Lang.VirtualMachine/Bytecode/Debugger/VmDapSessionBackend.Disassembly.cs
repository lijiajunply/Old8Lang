using System.Globalization;
using System.Text.Json.Nodes;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Debugger;

public sealed partial class VmDapSessionBackend
{
    /// <inheritdoc />
    protected override void HandleDisassemble(int requestSeq, JsonObject? args)
    {
        var bytecodeFile = _bytecodeFile;
        if (bytecodeFile is null)
        {
            Protocol.SendErrorResponse(requestSeq, "disassemble", "当前没有已加载的字节码。");
            return;
        }

        FunctionMetadata? function = null;
        var baseOffset = 0;
        var memoryReference = args?["memoryReference"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(memoryReference))
        {
            var separator = memoryReference.LastIndexOf('@');
            var functionName = separator > 0 ? memoryReference[..separator] : memoryReference;
            if (separator > 0 && int.TryParse(memoryReference[(separator + 1)..], out var parsedOffset))
            {
                baseOffset = parsedOffset;
            }

            function = bytecodeFile.Functions.FirstOrDefault(f => f.Name == functionName);
        }
        else
        {
            var frames = _vm?.GetLiveCallStackFrames();
            if (frames is { Count: > 0 })
            {
                function = frames[0].Function;
                baseOffset = Math.Max(0, frames[0].IP - 1);
            }
        }

        if (function is null)
        {
            Protocol.SendErrorResponse(requestSeq, "disassemble", $"找不到函数: {memoryReference}");
            return;
        }

        var offset = args?["offset"]?.GetValue<int>() ?? 0;
        var requestedCount = args?["count"]?.GetValue<int>() ?? 0;
        var start = Math.Clamp(baseOffset + offset, 0, function.Instructions.Count);
        var take = requestedCount > 0
            ? Math.Min(requestedCount, function.Instructions.Count - start)
            : function.Instructions.Count - start;
        take = Math.Min(take, 2000);

        var instructions = new JsonArray();
        for (var i = start; i < start + take; i++)
        {
            var instruction = function.Instructions[i];
            var entry = new JsonObject
            {
                ["address"] = i,
                ["instruction"] = FormatDisassembledInstruction(instruction)
            };

            if (instruction.LineNumber is { } line)
            {
                entry["line"] = line;
                entry["column"] = (instruction.ColumnNumber ?? 0) + 1;
                if (!string.IsNullOrWhiteSpace(instruction.SourceFile))
                {
                    entry["location"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(instruction.SourceFile),
                        ["path"] = Mapper.MapServerToClient(instruction.SourceFile)
                    };
                }
            }

            instructions.Add(entry);
        }

        Protocol.SendSuccessResponse(requestSeq, "disassemble", new JsonObject
        {
            ["instructions"] = instructions
        });
    }

    private static string FormatDisassembledInstruction(Instruction instruction)
    {
        var operand = instruction.Operand switch
        {
            null => string.Empty,
            string text => $"\"{text}\"",
            int[] offsets => "[" + string.Join(", ", offsets) + "]",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => instruction.Operand.ToString() ?? string.Empty
        };

        return string.IsNullOrEmpty(operand)
            ? instruction.OpCode.ToString()
            : $"{instruction.OpCode} {operand}";
    }
}
