# SHRINCS signatures

NBitcoin provides experimental support for the SHRINCS draft v0.2.0 byte formats and signing algorithms in `NBitcoin.Crypto` for `netstandard2.1` and `net10.0`. The library exposes key generation, signing, and verification for application-defined messages. Interoperability is pinned to [draft commit `9a04e765`](https://github.com/SHRINCS/shrincs-bip/blob/9a04e765197b8699ba694a9e4be7e29d257aae34/SHRINCS.md). For the revised BIP 363 encoding in C2 transactions, see [Hashstone](hashstone.md). The [Hashcover guide](hashcover.md) also covers the earlier script rules.

## Formats and limits

- Key generation uses a 48-byte secret seed from a cryptographically secure random number generator. Treat the seed and the 82-byte serialized secret key as private key material.
- `ShrincsPrivateKey.Import` validates the serialized secret key by re-deriving both tree roots. A serialized secret key carries no signing state.
- The 48-byte public key contains the public seed, the stateless root, and the stateful root. Callers pass the message as bytes and use the same context at signing and verification. A context is an application-defined byte string of up to 255 bytes. Set a distinct context for each protocol or purpose.
- The optional `randomness` argument is empty for deterministic stateless signing or exactly 16 fresh random bytes for randomized stateless signing. Stateful signing is deterministic.
- The first signature byte identifies the path. Stateless signatures use `0xFF` and are 5,777 bytes. Stateful signatures encode the signing leaf height. The original raw API allows 548 to 4,619 bytes.
- Balanced key generation accepts depths 1 through 16 and allows 2<sup>depth</sup> stateful signatures. Unbalanced key generation accepts depths 1 through 255 and allows depth plus one stateful signatures. The default depths are 8 for balanced and 255 for unbalanced, yielding 256 stateful signatures with either shape. The original raw API supports indexes up to 64 bits. [BIP 363](https://github.com/bitcoin/bips/pull/2407) caps the wire index at 32 bits for C2 transactions. Their compact signatures range from 548 to 4,615 bytes. Use `ShrincsTransactionSignature.StatefulSize(depth, TapLeafVersion.C2)` before adding any optional sighash byte.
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

The [.NET 10 console example](../examples/ShrincsWallet/Program.cs) exercises a single-input spend using the [Hashcover P2MR v0.13.0 draft](https://github.com/bitcoin-hashcover/bips/blob/a38ff544a5ccfe96fea45fcbaf6b53d0b0e5ddbd/bip-0360.mediawiki) and its [companion OP_CHECKSHRINCS draft](https://github.com/bitcoin-hashcover/bips/blob/a38ff544a5ccfe96fea45fcbaf6b53d0b0e5ddbd/bip-checkshrincs.md). **Keep the example outputs unfunded.** The example uses synthetic outpoints and emits a regtest address by default. P2MR and the opcode require the corresponding consensus rules to be enforced before use with funds.

```sh
dotnet run -c Release --project docs/examples/ShrincsWallet
```

A watch-only component can derive a Bech32m address and a witness v2 scriptPubKey from the 48-byte public key. The output commits directly to the TapLeaf hash of a single version `0xc0` script containing a 48-byte key push and `OP_CHECKSHRINCS` (`0xd2` in the pinned draft). P2MR v0.13.0 executes single-leaf scripts at depth zero. The earlier v0.12.0 draft treated those outputs as anyone-can-spend.

The example constructs an unsigned transaction with one prevout, a payment, and change to a fresh SHRINCS key. It checks the intended payment, change script, and fee before signing. The fee estimate includes a 5,777-byte fallback signature by default. The known fresh, depth-one demo key has a 548-byte first stateful signature, so that path can use a smaller estimate. If the signed transaction falls below the requested fee rate, discard it and keep any leaf reservation spent. The console reports payment, change, signature size, virtual size, fee, and effective fee rate for each path.

The signer commits to the prevout and both outputs with `SIGHASH_DEFAULT`, tapscript key version `0x03`, and the SHRINCS context `bitcoin/tapscript`. It builds the witness from the signature, leaf script, and control block, then serializes and parses the transaction. The example uses NBitcoin's script interpreter with `ScriptVerify.Hashcover` to verify the result. See the [pinned Hashcover node fixtures](https://github.com/bitcoin-hashcover/bitcoin/blob/f546324fd461e0794273c7cbe0f2c5e1cf1195ce/src/test/data/pq_script_assets.json) for the corresponding witness format.

The demo allocates one stateful leaf on a fresh disposable key, then restores the same key from its seed and spends a different synthetic coin using stateless signing. A wallet backup should preserve the seed or serialized private key and the policy and key metadata needed to reconstruct the scripts. A backup must never silently resume stateful signing from an old counter. Real stateful signers need the durable, rollback-resistant allocator described above.

### SHRINCSnet test signet

The same project can build and locally verify two alternative spends of a synthetic SHRINCSnet coin. It prints a witness v2 Bech32m receive address and change address with the `tb1z` prefix. **Do not fund the demo addresses.** The example uses random local keys and synthetic outpoints.

```sh
dotnet run -c Release --project docs/examples/ShrincsWallet -- --shrincsnet
```

[SHRINCSnet](https://shrincsnet.com/) restarted with a new signet challenge and activates [Hashstone](hashstone.md) at height 1. Opt into the custom signet with `Bitcoin.Instance.Shrincsnet`. Its genesis and address prefix are shared. Check the [block 1 checkpoint](https://mempool.shrincsnet.com/api/block-height/1) against `ShrincsnetSettings.ActivationBlockHash` and use a node enforcing the deployed rules.

The offline example uses two `0xc2` leaves. One checks a BIP 32 child's x-only Schnorr key. The other drops a chain-code tag before checking the SHRINCS key. Both use `OP_CHECKSIG`. Each proof starts with `0xc3` and carries the sibling's 32-byte hash. Both synthetic spends use the default sighash and are verified with `ScriptVerify.ShrincsnetHashstone`.

The [BIP 363 state guide](https://github.com/SHRINCS/bips/blob/19e39029f73ff8a1b096ec67798d8d9675955406/bip-0363/docs/state.md) requires durable reservation before signing. An abandoned PSBT can contain a valid signature that never reaches the chain. Never recover the next counter from confirmed transactions alone.
