using BenchmarkDotNet.Running;
using MavLink.Net.Benchmarks;
using MavLink.Net;
using System.Runtime.CompilerServices;

// Several very different kinds of measurement live here:
//   (default)   BenchmarkDotNet microbenchmarks of the two parsers.
//   --socket    a loopback throughput/drop comparison of the two receive loops. BenchmarkDotNet is a
//               poor fit for that one: the work happens on other threads and the interesting output
//               is lost datagrams, not nanoseconds.
//   --wrappers  BenchmarkDotNet microbenchmarks of the typed-message wrapper shapes.
//   --sizes     struct sizes for those shapes. Not a benchmark: it is exact, so measuring it would
//               only add noise.
if (args.Contains("--socket"))
{
    int count = 100_000;

    int index = Array.IndexOf(args, "--count");
    if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int parsed))
    {
        count = parsed;
    }

    SocketComparison.Run(count);
    return;
}

if (args.Contains("--sizes"))
{
    PrintSizes();
    return;
}

// BenchmarkDotNet rejects switches it does not know, so our own are stripped before forwarding.
string[] forwarded = args.Where(a => a is not ("--wrappers" or "--sizes")).ToArray();

if (args.Contains("--wrappers"))
{
    PrintSizes();

    // BenchmarkSwitcher rather than BenchmarkRunner: the wrapper benchmarks are an open generic
    // (one instantiation per payload size, via [GenericTypeArguments]), which Runner's analyzer
    // rejects. The switcher prompts for a selection when given no filter, so supply one.
    string[] selected = forwarded.Contains("--filter") ? forwarded : [.. forwarded, "--filter", "*"];
    BenchmarkSwitcher.FromTypes([typeof(WrapperBenchmarks<>)]).Run(selected);
    return;
}

// The legacy MavlinkParse baselines were removed when the generator moved to the split layout,
// which no longer emits MavlinkParse; historical legacy numbers remain in README.md. Everything
// measured here is compiled Release from source, so BenchmarkDotNet's optimizations validator
// is left on.

// args are forwarded so BenchmarkDotNet switches like "--job short" or "--filter" work.
BenchmarkRunner.Run<ParseBenchmarks>(args: forwarded);

static void PrintSizes()
{
    Console.WriteLine();
    Console.WriteLine("Struct sizes (bytes), as copied by value:");
    Console.WriteLine();
    Console.WriteLine($"  MavlinkMessage                      {Unsafe.SizeOf<MavlinkMessageFrame>(),5}");
    Console.WriteLine();

    Report<mavlink_attitude_t>("ATTITUDE");
    Report<mavlink_position_target_global_int_t>("POSITION_TARGET_GLOBAL_INT");
    Console.WriteLine();

    static void Report<T>(string name)
        where T : unmanaged
    {
        Console.WriteLine($"  {name} (payload {Unsafe.SizeOf<T>()} B)");
        Console.WriteLine($"    MsgReadonly<T>  (readonly struct) {Unsafe.SizeOf<MsgReadonly<T>>(),5}");
        Console.WriteLine($"    MsgCached<T>    (mutable struct)  {Unsafe.SizeOf<MsgCached<T>>(),5}");
        Console.WriteLine($"    MsgClass<T>     (reference)       {Unsafe.SizeOf<MsgClass<T>>(),5}   + heap object");
    }
}
