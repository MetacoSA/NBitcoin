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
