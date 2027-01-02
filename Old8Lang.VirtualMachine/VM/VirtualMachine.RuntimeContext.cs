namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private VmRuntimeContext RuntimeContext =>
        field ??= new VmRuntimeContext(_standardLibraries, _bytecodeFile.SourceFilePath ?? _baseDirectory);

}
