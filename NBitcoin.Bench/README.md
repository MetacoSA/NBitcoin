# NBitcoin.Bench

This project use BenchmarkDotnet to measure performance of parts of NBitcoin implementation.

You can generate flamegraph to view with [PerfView](https://github.com/microsoft/perfview) on Windows with the following command:

```powershell
dotnet run -c Release -- --runtimes net10.0 --filter *GolombRiceFilters* --profiler ETW
```

Where `GolombRiceFilters` is the name of the benchmark class you are interested in.

For generating flamegraph on linux, see [this comment](https://github.com/MetacoSA/NBitcoin/pull/656#issuecomment-462927805).

## SHRINCS

Run from the repository root:

```sh
dotnet run -c Release -f net10.0 --project NBitcoin.Bench -- --filter '*ShrincsBench*' --job short
```

The benchmark measures deterministic key generation, signing, and verification for
unbalanced trees of depths 4 and 255 and a balanced tree of depth 8. The stateful
signing case imports the key before each measured iteration to prepare its node
cache. It times one signature using the first leaf at unbalanced depth 4 and the
last leaf for the other structures. This covers the 548-byte and 4,619-byte
stateful signature sizes. The measurement excludes key import and durable state
storage. The seed and message are fixed public test data. The in-memory state
provider is for benchmarks only.
