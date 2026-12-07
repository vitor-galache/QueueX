using BenchmarkDotNet.Running;

// Publish benchmarks need a broker: `docker compose up -d` at the repository root,
// or set QUEUEX_BENCH_HOST / QUEUEX_BENCH_PORT.
// Run: dotnet run -c Release --project benchmarks/QueueX.Benchmarks -- --filter '*'
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
