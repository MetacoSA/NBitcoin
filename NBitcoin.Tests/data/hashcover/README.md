# Hashcover interpreter vectors

The complete unmodified [Bitcoin Hashcover script assets](https://github.com/bitcoin-hashcover/bitcoin/blob/f546324fd461e0794273c7cbe0f2c5e1cf1195ce/src/test/data/pq_script_assets.json) at commit `f546324fd461e0794273c7cbe0f2c5e1cf1195ce` are stored as gzip. The fixture is distributed under the accompanying MIT license. The decompressed SHA-256 is `0374e53734064933ae10211b383f603b7fb5424608deaf12423e7352bb221868`, verified during test discovery.

Run the fixture and interpreter tests from the repository root.

```sh
dotnet test NBitcoin.Tests/NBitcoin.Tests.csproj -c Release -f net10.0 --filter 'FullyQualifiedName~HashcoverInterpreterTests'
```

All 90 vectors run offline. The test checks the result and expected script error with the source flags, then repeats successes with applicable subsets and failures with the required deployment flags. The `ShrincsnetHashcover` tests exercise the network's different large element rules separately.
