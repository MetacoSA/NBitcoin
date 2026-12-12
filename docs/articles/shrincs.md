# SHRINCS signatures

NBitcoin provides experimental support for the SHRINCS draft v0.2.0 byte formats and signing algorithms in `NBitcoin.Crypto` for `netstandard2.1` and `net10.0`. The library exposes key generation, signing, and verification for application-defined messages. This API makes no changes to Bitcoin consensus rules, scripts, transaction serialization, or wallet formats. Interoperability is pinned to [draft commit `9a04e765`](https://github.com/SHRINCS/shrincs-bip/blob/9a04e765197b8699ba694a9e4be7e29d257aae34/SHRINCS.md).

## Formats and limits

- Key generation uses a 48-byte secret seed from a cryptographically secure random number generator. Treat the seed and the 82-byte serialized secret key as private key material.
- `ShrincsPrivateKey.Import` validates the serialized secret key by re-deriving both tree roots. A serialized secret key carries no signing state.
- The 48-byte public key contains the public seed, the stateless root, and the stateful root. Callers pass the message as bytes and use the same context at signing and verification. A context is an application-defined byte string of up to 255 bytes. Set a distinct context for each protocol or purpose.
- The optional `randomness` argument is empty for deterministic stateless signing or exactly 16 fresh random bytes for randomized stateless signing. Stateful signing is deterministic.
- The first signature byte identifies the path. Stateless signatures use `0xFF` and are 5,777 bytes. Stateful signatures encode the signing leaf height and range from 548 to 4,619 bytes.
- Balanced key generation accepts depths 1 through 16 and allows 2<sup>depth</sup> stateful signatures. Unbalanced key generation accepts depths 1 through 255 and allows depth plus one stateful signatures. The default depths are 8 for balanced and 255 for unbalanced, yielding 256 stateful signatures with either shape. Verification accepts the draft's full depth range through 255 and parses leaf indexes up to 64 bits.
- The draft specifies a stateless security budget of 2<sup>40</sup> signatures per public key. An application is responsible for staying within this budget.

## Stateless signing

`Generate` samples the secret seed. Dispose the private key after use to clear the secret bytes it holds.

```csharp
using System.Text;
using NBitcoin.Crypto;

using var signer = ShrincsPrivateKey.Generate(ShrincsTreeShape.Unbalanced, depth: 1);
byte[] message = Encoding.UTF8.GetBytes("message to sign");
byte[] context = Encoding.UTF8.GetBytes("example-app/v1");
byte[] signature = signer.Sign(message, context);
byte[] publicKeyBytes = signer.PubKey.ToBytes();

var verifier = new ShrincsPublicKey(publicKeyBytes);
bool valid = verifier.Verify(message, signature, context);
```

## Stateful signing

Stateful signing uses each leaf's one-time key for a single signature. Reusing the same leaf for different inputs can permit forgeries under the public key. Supply an `IShrincsState` whose durable storage is bound to this key and protected from rollback. Serialize signing per key, including across threads, processes, and machines.

Pass the application's state store to `Sign` to enable stateful signing.

```csharp
static byte[] SignWithState(
    ShrincsPrivateKey signer, IShrincsState durableState, byte[] message, byte[] context)
{
    return signer.Sign(message, context, state: durableState);
}
```

`ReserveLeaf(publicKey, leafCount)` must atomically allocate the next unused counter for that public key and persist the advance before returning it. Counters start at zero and end at `leafCount - 1`. Record exhaustion when reserving the final counter. Return `null` to select stateless signing when the counter is exhausted or trustworthy state is unavailable.

A crash or signing failure after reservation may cost a leaf. Treat the leaf as spent, including when a caller never received the signature. A storage failure or uncertain outcome must never make that reservation available again. Keep the counter out of backup and restore, import and export, snapshots, and replication workflows that could resume an old counter. Use stateless signing after restoring a secret key without trustworthy live signing state. See the draft's [state management guidance](https://github.com/SHRINCS/shrincs-bip/blob/9a04e765197b8699ba694a9e4be7e29d257aae34/docs/state.md).

## Computation faults

This implementation assumes fault-free computation. Hardware fault countermeasures are outside its scope. A fault during stateless signing can cause a WOTS-TW key to sign different values, permitting forgeries. A faulted signature can still pass verification, so verification before release cannot detect every such fault. See the draft's [computation fault requirements](https://github.com/SHRINCS/shrincs-bip/blob/9a04e765197b8699ba694a9e4be7e29d257aae34/SHRINCS.md#computation-faults).

## Computational cost

Key generation computes both trees. The balanced tree needs exponentially more work and public-node cache space as depth increases. The unbalanced tree grows linearly with depth. Stateless signing performs substantially more hashing than stateful signing and returns a larger signature. The public-node cache makes authentication paths available without rebuilding subtrees for each stateful signature.

See the [benchmark scenarios](../../NBitcoin.Bench/README.md#shrincs) for key generation, signing, and verification workloads.

The [interoperability fixtures](../../NBitcoin.Tests/data/shrincs/README.md) document the reference inputs and pinned provenance.

## Offline wallet example

The [.NET 10 console example](../examples/ShrincsWallet/Program.cs) exercises a single-input spend using the [Hashcover P2MR v0.13.0 draft](https://github.com/bitcoin-hashcover/bips/blob/4419bc3d6027cd6222b1774e1b37e110b4c41a2a/bip-0360.mediawiki) and its [companion OP_CHECKSHRINCS draft](https://github.com/bitcoin-hashcover/bips/blob/4419bc3d6027cd6222b1774e1b37e110b4c41a2a/bip-checkshrincs.md). **Do not fund the example outputs.** The example uses synthetic outpoints, emits a regtest address by default, and has no node or broadcast integration. P2MR and the opcode require the corresponding consensus rules to be enforced before use with funds.

```sh
dotnet run -c Release --project docs/examples/ShrincsWallet
```

A watch-only component can derive a Bech32m address and a witness v2 scriptPubKey from the 48-byte public key. The output commits directly to the TapLeaf hash of a single version `0xc0` script containing a 48-byte key push and `OP_CHECKSHRINCS` (`0xd2` in the pinned draft). P2MR v0.13.0 executes single-leaf scripts at depth zero. The earlier v0.12.0 draft treated those outputs as anyone-can-spend.

The example constructs an unsigned transaction with one prevout, a payment, and change to a fresh SHRINCS key. It checks the intended payment, change script, and fee before signing. The fee estimate includes a 5,777-byte fallback signature by default. The known fresh, depth-one demo key has a 548-byte first stateful signature, so that path can use a smaller estimate. If the signed transaction falls below the requested fee rate, discard it and keep any leaf reservation spent. The console reports payment, change, signature size, virtual size, fee, and effective fee rate for each path.

The signer commits to the prevout and both outputs with `SIGHASH_DEFAULT`, tapscript key version `0x03`, and the SHRINCS context `bitcoin/tapscript`. It builds the witness from the signature, leaf script, and control block, then serializes, parses, and verifies the result. The sample verifier checks that the witness commits to the coin's scriptPubKey before checking the signature. It covers this signature template and default sighash without an annex. See the [pinned Hashcover node fixtures](https://github.com/bitcoin-hashcover/bitcoin/blob/81b42da2ec52a6f0a7514cc5867e3a6d68ec232b/src/test/data/pq_script_assets.json) for the corresponding witness format.

The demo allocates one stateful leaf on a fresh disposable key, then restores the same key from its seed and spends a different synthetic coin using stateless signing. A wallet backup should preserve the seed or serialized private key and the policy and key metadata needed to reconstruct the scripts. A backup must never silently resume stateful signing from an old counter. Real stateful signers need the durable, rollback-resistant allocator described above.

### SHRINCSnet test signet

The same project can build and locally verify two alternative spends of a synthetic SHRINCSnet coin. It prints a witness v2 Bech32m receive address and change address with the `tb1z` prefix. **Do not fund the demo addresses.** The example uses random local keys and synthetic outpoints.

```sh
dotnet run -c Release --project docs/examples/ShrincsWallet -- --shrincsnet
```

[SHRINCSnet](https://shrincsnet.com/llms-full.txt) enabled Hashcover at block 1850. The signet shares its genesis block and address prefix with other signets and test networks. An application connecting to SHRINCSnet should verify the signet challenge at its node or compare the stable [block 1850 checkpoint](https://mempool.shrincsnet.com/api/block-height/1850) against `ShrincsnetSettings.ActivationBlockHash` when using the explorer API. Opt into the custom signet with `Bitcoin.Instance.Shrincsnet`. It registers on first use and supplies the address encodings, wire magic, peer, and chain parameters for SHRINCSnet. Configure any RPC credentials and endpoint explicitly. The network adapter uses the standard Bitcoin transaction serializer. A compatible node is responsible for draft script and consensus validation. The example runs offline.

For relay, the [pinned SHRINCSnet node](https://github.com/shrincsnet/bitcoin-dev/tree/52785a92f5cbfa7af4be66354b151d7717b0b38f) expects a depth-one or deeper tree and allows large initial stack elements in scripts containing CHECKSHRINCS. The example uses two `0xc0` leaves. One checks a BIP32 child's x-only Schnorr key with `OP_CHECKSIG`. The other pushes the SHA-256 hash of that child's chain code and drops it before checking the SHRINCS key with `OP_CHECKSHRINCS`. The tag gives each child a distinct PQ leaf commitment even when the PQ public key is shared. Each control block is `0xc1` followed by the other leaf's 32-byte hash.

The Schnorr and stateless SHRINCS witnesses use `SIGHASH_DEFAULT` without a suffix and commit to the same synthetic prevout. Either Schnorr or SHRINCS can authorize a spend. The Tripwire applies to the separate Delving Bitcoin `0xc4` leaf and leaves Hashcover paths available. SHRINCSnet's Delving Bitcoin `0xc2` and `0xc4` formats use different checks, outside this example.
