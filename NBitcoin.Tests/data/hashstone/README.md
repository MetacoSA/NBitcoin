# Hashstone C2 interpreter vectors

The signet and draft suites contain unmodified UTF-8 test vectors from [bitcoin-hashstone/bips](https://github.com/bitcoin-hashstone/bips), under the accompanying MIT [license](LICENSE). Each suite contains 118 valid spends and 82 failures. The tests verify each decompressed SHA-256 digest and check the exact script result under the requested flags and applicable deployment subsets.

| File | Source and SHRINCS validation weights | Decompressed SHA-256 |
| --- | --- | --- |
| `signet.json.gz` | [671fbe6](https://github.com/bitcoin-hashstone/bips/blob/671fbe665158357c942cd202cb410f351c672d3a/bip-tapscript-c2/test-vectors.json) with 160 and 750 | `e95ab161ba9947f15cfe127ff19bd408a40b03d63850fe846b39f1a9961c64a3` |
| `draft.json.gz` | [8d59a4c](https://github.com/bitcoin-hashstone/bips/blob/8d59a4c3c6c27efced5787d1cfd1ecf293539473/bip-tapscript-c2/test-vectors.json) with 250 and 1,000 | `d65614c00c2aa321d211c12dec489df85a81a50c908e3627d5cba26cababcb62` |

The [public block at height 3,692](https://mempool.shrincsnet.com/block/0000007bd0131cd22c3d8ed8dd35cfb7ab52b3a85df819ead3cbe458bce0255c) supplies a separate live-network fixture. `block-3692.json.gz` holds the [raw block](https://mempool.shrincsnet.com/api/block/0000007bd0131cd22c3d8ed8dd35cfb7ab52b3a85df819ead3cbe458bce0255c/raw) as hex and the spent outputs serialized in transaction and input order from the explorer. Its decompressed SHA-256 is `5de3c1c56f807c2fb1de16c680b1c263cc81317c2b2da91b5d65923704186bda`. The test checks the block hash, Merkle root, script results and witness relay limits for 46 P2MR inputs and nine Taproot inputs. It does not validate the full chain or derive the UTXO set.

Run from the repository root with .NET 10.

```sh
dotnet test NBitcoin.Tests/NBitcoin.Tests.csproj -c Release -f net10.0 --filter 'FullyQualifiedName~HashstoneReferenceVector|FullyQualifiedName~ShrincsnetHashstoneBlock'
```
