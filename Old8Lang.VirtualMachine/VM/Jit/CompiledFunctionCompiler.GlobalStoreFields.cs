using System.Reflection;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private sealed partial class CompiledFunctionCompiler
    {
        private static readonly FieldInfo GlobalSlotLastStoreLineField =
            typeof(GlobalSlot).GetField(nameof(GlobalSlot.LastStoreLine),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo GlobalSlotLastStoreColumnField =
            typeof(GlobalSlot).GetField(nameof(GlobalSlot.LastStoreColumn),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo GlobalSlotLastStoreFromNestedField =
            typeof(GlobalSlot).GetField(nameof(GlobalSlot.LastStoreFromNested),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    }
}
