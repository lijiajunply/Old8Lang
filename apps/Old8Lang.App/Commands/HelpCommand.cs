using Old8Lang.Runtime;
namespace Old8Lang.App.Commands;

/// <summary>
/// 帮助命令
/// </summary>
public class HelpCommand : ICommand
{
    public string Name => "-h";
    public string Description => "显示帮助信息";
    public string Help => "使用: Old8Lang.App -h";

    public int Execute(string[] args)
    {
        ExecutionOutput.WriteLine(BasicInfo.Help);
        return 0;
    }
}
