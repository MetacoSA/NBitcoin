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

A balanced-depth-8 run used BenchmarkDotNet 0.15.8, .NET 10.0.16, and Debian 13
x64 on an AMD EPYC 9V74 shared host. These medians and managed allocations are
from one launch with three warmup iterations and seven measured iterations.
Short runs on shared CPUs give an indication of scale.

| Operation | Median | Managed allocation |
| --- | ---: | ---: |
| Key generation | 253.1 ms | 9,000 B/op |
| Cached stateful signing | 290.8 µs | 1,752 B/op |
| Stateless signing | 1.097 s | 6,872 B/op |
| Stateful verification | 163.6 µs | 392 B/op |
| Stateless verification | 1.435 ms | 393 B/op |

```sh
dotnet run -c Release -f net10.0 --project NBitcoin.Bench -- --filter '*ShrincsBench*Balanced8*' --job short --iterationTime 200 --iterationCount 7
```

## Hashcover

These benchmarks verify a depth-one P2MR input with the Hashcover script flags.
They include witness and Merkle proof checks, the signature hash, and signature
verification. The fixtures have prebuilt witnesses and cached prevout hashes.
Schnorr, stateful SHRINCS, and stateless SHRINCS use signatures of 64, 548, and
5,777 bytes respectively.

```sh
dotnet run -c Release -f net10.0 --project NBitcoin.Bench -- --filter '*HashcoverBench*' --job short
```

A short smoke run on Windows 11 x64, .NET 10.0.9 and an AMD Ryzen AI 9 365 gave
these medians with one launch and three 100 ms iterations. The small sample
shows the measured paths and allocations.

| Witness | Median | Managed allocation |
| --- | ---: | ---: |
| Schnorr | 285.6 µs | 7.38 KiB/op |
| Stateful SHRINCS | 57.7 µs | 7.42 KiB/op |
| Stateless SHRINCS | 344.1 µs | 12.53 KiB/op |

## P-521

These benchmarks cover the managed packed66 P-521 implementation from
`bip-p521-schnorr`: key generation, deterministic signing, and verification.
The fixture uses the public secret key `3`, a 32-byte zero message, and zero
auxiliary randomness. Signing includes the specification's verification check
after deriving the signature.

```sh
dotnet run -c Release -f net10.0 --project NBitcoin.Bench -- --filter '*P521Bench*' --job short --iterationTime 100 --iterationCount 3
dotnet run -c Release -f net10.0 --project NBitcoin.Bench -- --filter '*HashstoneBench*' --job short --iterationTime 100 --iterationCount 3
```

A short run on Windows 11 x64, .NET 10.0.9, and an AMD Ryzen AI 9 365 shared
host produced the following three-iteration medians. This is a managed
BigInteger reference implementation, not libsecp521r1, so these figures give a
working baseline for correctness and wallet UX rather than consensus-node
performance.

| Operation | Median | Managed allocation |
| --- | ---: | ---: |
| P-521 key generation | 802.5 µs | 10.91 KiB/op |
| P-521 signing | 23.44 ms | 8.45 MiB/op |
| P-521 verification | 15.74 ms | 5.70 MiB/op |
| Hashstone hybrid witness verification | 37.67 ms | 5.63 MiB/op |

## Hashstone

`HashstoneBench` verifies a depth-one P2MR input whose leaf requires both a
P-521 signature (132 bytes) and a stateless SHRINCS signature (5,777 bytes)
under `ScriptVerify.Hashstone`. It includes the P2MR proof, tree and signature
checks, witness parsing, and the shared signature hash.
