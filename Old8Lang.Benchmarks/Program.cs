using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Benchmarks.Entry;

// IL 稳态测量是独立入口，不经过 BenchmarkCommand 命令表。
Environment.ExitCode = args is [IlSteadyStateRunner.CommandSwitch, .. var steadyArgs]
    ? IlSteadyStateRunner.Run(steadyArgs)
    : BenchmarkProgram.Run(args);
