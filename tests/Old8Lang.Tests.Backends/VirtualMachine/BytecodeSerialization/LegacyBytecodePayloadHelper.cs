using System.Text;
using Old8Lang.Bytecode;

namespace Old8Lang.Tests.Backends.VirtualMachine.BytecodeSerialization;

internal static class LegacyBytecodePayloadHelper
{
        internal static byte[] DowngradePayloadToVersion21(byte[] current)
        {
            using var input = new MemoryStream(current);
            using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
            using var output = new MemoryStream();
            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);

            writer.Write(reader.ReadUInt32());
            writer.Write(reader.ReadUInt16());
            writer.Write(reader.ReadUInt16());
            Bytecode.Metadata.ConstantPool.ReadFrom(reader).WriteTo(writer);

            var globalCount = reader.ReadInt32();
            writer.Write(globalCount);
            for (var i = 0; i < globalCount; i++)
                writer.Write(reader.ReadString());

            var functionCount = reader.ReadInt32();
            writer.Write(functionCount);
            for (var i = 0; i < functionCount; i++)
            {
                var function = Bytecode.Metadata.FunctionMetadata.ReadFrom(
                    reader, legacyFormat: false, hasContractMetadata: true,
                    hasDefaultInitializerMetadata: true);
                function.WriteTo(writer, includeContractMetadata: false,
                    includeDefaultInitializerMetadata: false);
            }

            var classCount = reader.ReadInt32();
            writer.Write(classCount);
            for (var i = 0; i < classCount; i++)
            {
                var classMetadata = Bytecode.Metadata.ClassMetadata.ReadFrom(
                    reader, legacyFormat: false, hasRecordMetadata: true,
                    hasUnionMetadata: true, hasContractMetadata: true,
                    hasDefaultInitializerMetadata: true);
                classMetadata.WriteTo(writer, includeUnionMetadata: false,
                    includeContractMetadata: false, includeDefaultInitializerMetadata: false);
            }

            var interfaceCount = reader.ReadInt32();
            writer.Write(interfaceCount);
            for (var i = 0; i < interfaceCount; i++)
                Old8Lang.Bytecode.Metadata.InterfaceMetadata.ReadFrom(reader).WriteTo(writer);

            var mixinCount = reader.ReadInt32();
            writer.Write(mixinCount);
            for (var i = 0; i < mixinCount; i++)
                Old8Lang.Bytecode.Metadata.MixinMetadata.ReadFrom(reader, false, true, true).WriteTo(writer);

            var extensionCount = reader.ReadInt32();
            writer.Write(extensionCount);
            for (var i = 0; i < extensionCount; i++)
                Old8Lang.Bytecode.Metadata.ExtensionMetadata.ReadFrom(reader, false, true, true).WriteTo(writer);

            writer.Write(reader.ReadInt32());
            var hasModuleName = reader.ReadBoolean();
            writer.Write(hasModuleName);
            if (hasModuleName)
                writer.Write(reader.ReadString());

            var dependencyCount = reader.ReadInt32();
            writer.Write(dependencyCount);
            for (var i = 0; i < dependencyCount; i++)
            {
                writer.Write(reader.ReadString());
                writer.Write(reader.ReadBoolean());
                writer.Write(reader.ReadString());
                var hasImportedSymbols = reader.ReadBoolean();
                writer.Write(hasImportedSymbols);
                if (!hasImportedSymbols) continue;
                var symbolCount = reader.ReadInt32();
                writer.Write(symbolCount);
                for (var j = 0; j < symbolCount; j++)
                {
                    writer.Write(reader.ReadString());
                    writer.Write(reader.ReadString());
                }
            }

            var hasExports = reader.ReadBoolean();
            writer.Write(hasExports);
            if (hasExports)
            {
                var exportCount = reader.ReadInt32();
                writer.Write(exportCount);
                for (var i = 0; i < exportCount; i++)
                {
                    writer.Write(reader.ReadString());
                    writer.Write(reader.ReadInt32());
                    writer.Write(reader.ReadInt32());
                }
            }

            var hasDebugInfo = reader.ReadBoolean();
            writer.Write(hasDebugInfo);
            if (hasDebugInfo)
                Old8Lang.Bytecode.Metadata.DebugInfo.ReadFrom(reader).WriteTo(writer);

            // 2.6 的预定义符号段在 2.1 布局中不存在，降级时跳过。
            var predefinedSymbolCount = reader.ReadInt32();
            for (var i = 0; i < predefinedSymbolCount; i++)
                reader.ReadString();

            // 2.7 的重绑定函数名段同样不属于旧布局。
            var reboundCount = reader.ReadInt32();
            for (var i = 0; i < reboundCount; i++)
            {
                reader.ReadString();
                reader.ReadBoolean();
            }

            var restStart = (int)input.Position;
            output.Write(current, restStart, current.Length - restStart);
            var downgraded = output.ToArray();
            downgraded[6] = 0x01;
            downgraded[7] = 0x00;
            return downgraded;
        }
}
