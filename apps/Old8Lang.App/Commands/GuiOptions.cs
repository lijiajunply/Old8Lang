namespace Old8Lang.App.Commands;

/// <summary>
/// 全局 GUI 选项解析：<c>--gui &lt;avalonia|web&gt;</c>、<c>--gui-port &lt;port&gt;</c>、<c>--no-open</c>。
/// 出现在 <c>--</c> 之后的参数保留给脚本运行期。
/// </summary>
internal static class GuiOptions
{
    public static (string[] Args, string? Backend, int? Port, bool NoOpen) Parse(string[] args)
    {
        string? backend = null;
        int? port = null;
        var noOpen = false;
        var processed = new List<string>(args.Length);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                for (var j = i; j < args.Length; j++)
                {
                    processed.Add(args[j]);
                }

                break;
            }

            if (arg.Equals("--gui", StringComparison.OrdinalIgnoreCase))
            {
                var value = CliOptionValue.Require(args, ref i, "avalonia 或 web");
                var normalized = value.ToLowerInvariant();
                if (normalized is not ("avalonia" or "web"))
                {
                    throw CliOptionValue.Invalid("--gui", value, "avalonia, web");
                }

                backend = normalized;
                continue;
            }

            if (arg.Equals("--gui-port", StringComparison.OrdinalIgnoreCase))
            {
                var value = CliOptionValue.Require(args, ref i, "端口号");
                if (!int.TryParse(value, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsedPort) ||
                    parsedPort is < 1 or > 65535)
                {
                    throw new CliOptionException($"--gui-port 取值无效: {value}（需为 1..65535 的整数）");
                }

                port = parsedPort;
                continue;
            }

            if (arg.Equals("--no-open", StringComparison.OrdinalIgnoreCase))
            {
                noOpen = true;
                continue;
            }

            processed.Add(arg);
        }

        return ([.. processed], backend, port, noOpen);
    }
}
